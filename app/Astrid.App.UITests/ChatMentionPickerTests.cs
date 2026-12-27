using System.IO;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The chat box and the comment box offer people and agents for <c>@</c>. Return picks the lit one
/// while the picker is open, and sends once it is closed (task dd6a4d23).
/// </summary>
/// <remarks>
/// Keys, because which of the two things Return does is decided by the open popup and the caret.
/// They are posted to the app's own window, so nothing has to be in front.
/// </remarks>
[Collection("ui")]
public sealed class ChatMentionPickerTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public ChatMentionPickerTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData("ChatBox")]
    [InlineData("CommentBox")]
    public void Return_picks_a_mention_and_then_sends_task_dd6a4d23(string boxId)
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ChatWithSomebodyToMention);
        Thread.Sleep(1200);
        app.Select(Seeds.PriorityListName);
        if (boxId == "CommentBox")
        {
            SelectRow(app, Seeds.PriorityTitles[0]);
        }

        var box = app.FindById(boxId)
            ?? throw new InvalidOperationException($"no {boxId}; saw: {string.Join(", ", app.Names())}");
        var window = new IntPtr(app.Window.Current.NativeWindowHandle);
        box.SetFocus();
        Thread.Sleep(300);

        Native.TypeKeys(window, "@a");
        Assert.True(app.Sees("Astrid"), $"nothing was offered; saw: {string.Join(", ", app.Names())}");
        Thread.Sleep(500); // the popup fades in, and a picture taken during it is nearly black
        Save(Native.Popup(window), $"{boxId}-popup");

        // Astrid is first and lit; Ada is under her.
        Native.Press(window, Native.Down);
        Native.Press(window, Native.Return);
        Assert.Equal("@[Ada](u-other) ", Text(box, "@[Ada](u-other) "));

        Native.TypeKeys(window, "hello");
        Assert.Equal("@[Ada](u-other) hello", Text(box, "@[Ada](u-other) hello"));
        Native.Press(window, Native.Return);
        Assert.Equal(string.Empty, Text(box, string.Empty));
        Save(window, $"{boxId}-sent");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>What the box says, once it says <paramref name="wanted"/> or time is up.</summary>
    private static string Text(AutomationElement box, string wanted)
    {
        var pattern = (ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern);
        for (var attempt = 0; attempt < 20 && pattern.Current.Value != wanted; attempt++)
        {
            Thread.Sleep(200);
        }
        return pattern.Current.Value;
    }

    private static void SelectRow(AstridApp app, string title)
    {
        var row = app.Require(title);
        while (row is not null && row.Current.ControlType != ControlType.ListItem)
        {
            row = TreeWalker.ControlViewWalker.GetParent(row);
        }
        ((SelectionItemPattern)row!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(900);
    }

    private void Save(IntPtr window, string state)
    {
        using var shot = Capture.Window(window);
        _output.WriteLine("screenshot: " + shot.SavePng(
            Path.Combine(AppContext.BaseDirectory, $"mention-{state}-dd6a4d23.png")));
    }
}
