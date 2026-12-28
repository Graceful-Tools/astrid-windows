using System.IO;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The microphone in the comment box, with the real offline recogniser listening to a recording
/// (task e9e417ef, ADEV-1354).
/// </summary>
[Collection("ui")]
public sealed class CommentDictationUITests
{
    private const string Start = "Comment by voice";
    private const string Stop = "Stop listening";
    private const string FileVariable = "ASTRID_SPEECH_FILE";

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public CommentDictationUITests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void Spoken_words_follow_the_typed_ones_task_e9e417ef()
    {
        using var app = LaunchHearing(Recording("The meeting is on Tuesday."));
        if (app is null)
        {
            return;
        }
        SetComment(app, "Typed first.");
        Save(app, "idle");
        app.Invoke(Start);

        var text = WaitForComment(app, value => value.Contains("Tuesday", StringComparison.OrdinalIgnoreCase));
        Assert.StartsWith("Typed first. ", text);
        Save(app, "heard");
        // The recording ran out, which is the end of listening and not a failure.
        Assert.True(app.Sees(Start, 8000), "it went on listening after the recording ended");
        Assert.False(app.Sees("The microphone couldn't be used. Check that one is connected and that Windows lets apps use it.", 0));
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    [Fact]
    public void Editing_while_it_listens_stops_it_task_e9e417ef()
    {
        // Long enough that it is still listening when the edit is made.
        using var app = LaunchHearing(Recording(string.Concat(Enumerable.Repeat("The meeting is on Tuesday. ", 200))));
        if (app is null)
        {
            return;
        }
        app.Invoke(Start);
        Assert.True(app.Sees(Stop), "the button did not become a stop button");
        // More than the box can show, so the picture says whether the newest words are in view.
        WaitForComment(app, value => value.Length > 250);
        _output.WriteLine("the box ends: " + Comment(app)[^60..]);
        Save(app, "listening");

        SetComment(app, "My own words");
        Assert.True(app.Sees(Start), "an edit did not stop it");
        Thread.Sleep(3000);
        Assert.Equal("My own words", Comment(app));
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>A recording that is not there fails as a microphone that is not there does.</summary>
    [Fact]
    public void A_microphone_that_cannot_be_used_is_said_task_e9e417ef()
    {
        using var app = LaunchHearing(Path.Combine(Path.GetTempPath(), "astrid-no-such-recording.wav"));
        if (app is null)
        {
            return;
        }
        app.Invoke(Start);
        Assert.True(
            app.Sees("The microphone couldn't be used. Check that one is connected and that Windows lets apps use it.", 8000),
            $"not said; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees(Start), "the button still says it is listening");
        Save(app, "no-microphone");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>
    /// The app with a task open, or null where Windows has no English recogniser: there the right
    /// answer is no microphone, and that is what is checked.
    /// </summary>
    private AstridApp? LaunchHearing(string recording)
    {
        // The app inherits it. Tests in this collection run one at a time.
        Environment.SetEnvironmentVariable(FileVariable, recording);
        AstridApp app;
        try
        {
            app = AstridApp.Launch(signedIn: true, language: "en-US", seed: Seeds.ChatWithSomebodyToMention);
        }
        finally
        {
            Environment.SetEnvironmentVariable(FileVariable, null);
        }
        app.Select(Seeds.PriorityListName);
        Open(app, Seeds.PriorityTitles[0]);
        if (HasEnglishRecogniser())
        {
            Assert.True(app.Sees(Start), $"no microphone; saw: {string.Join(", ", app.Names())}");
            return app;
        }
        Assert.False(app.Sees(Start, 3000), "a microphone was offered with nothing to listen with");
        _output.WriteLine("no English recogniser on this machine: only the missing microphone was checked");
        app.Dispose();
        return null;
    }

    private static bool HasEnglishRecogniser()
    {
        using var tokens = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Speech\Recognizers\Tokens");
        return tokens?.GetSubKeyNames().Any(name => name.Contains("1033", StringComparison.Ordinal)) == true;
    }

    /// <summary>Windows' own voice, saying it into a file.</summary>
    private static string Recording(string words)
    {
        var path = Path.Combine(Path.GetTempPath(), $"astrid-speech-{Guid.NewGuid():n}.wav");
        dynamic stream = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream", throwOnError: true)!)!;
        dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice", throwOnError: true)!)!;
        const int createForWrite = 3;
        stream.Open(path, createForWrite, false);
        voice.AudioOutputStream = stream;
        voice.Speak(words, 0);
        stream.Close();
        return path;
    }

    private static AutomationElement Box(AstridApp app) =>
        app.Window.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "CommentBox"))
        ?? throw new InvalidOperationException("there is no comment box");

    private static ValuePattern Value(AstridApp app) =>
        (ValuePattern)Box(app).GetCurrentPattern(ValuePattern.Pattern);

    private static string Comment(AstridApp app) => Value(app).Current.Value;

    private static void SetComment(AstridApp app, string text) => Value(app).SetValue(text);

    private static string WaitForComment(AstridApp app, Func<string, bool> enough)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (Comment(app) is var text && enough(text))
            {
                return text;
            }
            Thread.Sleep(200);
        }
        throw new Xunit.Sdk.XunitException($"the comment box says \"{Comment(app)}\"");
    }

    private static void Open(AstridApp app, string title)
    {
        var row = app.Require(title);
        while (row is not null && row.Current.ControlType != ControlType.ListItem)
        {
            row = TreeWalker.ControlViewWalker.GetParent(row);
        }
        ((SelectionItemPattern)row!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(1200);
    }

    private void Save(AstridApp app, string state)
    {
        // The words reach UI Automation before the frame that draws them.
        Thread.Sleep(700);
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(
            Path.Combine(AppContext.BaseDirectory, $"dictation-{state}-e9e417ef.png")));
    }
}
