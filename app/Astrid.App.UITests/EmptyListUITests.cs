using System.IO;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// A list whose tasks a filter hides says so on screen, and a list with no tasks keeps its own
/// words under the same filter (task e0bf2e65, ADEV-1522).
/// </summary>
/// <remarks>
/// <c>EmptyStateTests</c> holds the question the shell asks; this is the check that the answer
/// reaches the bubble in the built app, My Tasks' account-wide priority filter included.
/// </remarks>
[Collection("ui")]
public sealed class EmptyListUITests
{
    private const string NoMatches = "No matching tasks! Try changing your filters or search.";
    private const string Personal = "Ready to capture your thoughts? Tap add a task to create your first task!";

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public EmptyListUITests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void Hidden_tasks_say_no_matching_tasks_and_an_empty_list_keeps_its_words_task_e0bf2e65()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.FiltersThatMatchNothing);

        // The app opens on My Tasks.
        Assert.True(app.Find(NoMatches) is not null,
            $"My Tasks did not say its tasks are hidden. Saw: {string.Join(", ", app.Names())}");
        Picture(app, "empty-my-tasks-e0bf2e65.png");

        Open(app, Seeds.EmptyFilteredListName);
        Assert.True(app.Find(Personal) is not null,
            $"the empty list lost its own words. Saw: {string.Join(", ", app.Names())}");
        Assert.Null(app.Find(NoMatches, 500));

        Open(app, Seeds.PriorityListName);
        Assert.True(app.Find(NoMatches) is not null,
            $"the filtered list did not say its tasks are hidden. Saw: {string.Join(", ", app.Names())}");
        Picture(app, "empty-filtered-list-e0bf2e65.png");

        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    private void Picture(AstridApp app, string name)
    {
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine(shot.IsBlank()
            ? $"{name}: not captured, the window drew nothing"
            : $"picture: {shot.SavePng(Path.Combine(AppContext.BaseDirectory, name))}");
    }

    private static void Open(AstridApp app, string name)
    {
        var walker = TreeWalker.ControlViewWalker;
        var element = app.Require(name);
        while (element is not null && element.Current.ControlType != ControlType.ListItem)
        {
            element = walker.GetParent(element);
        }
        ((SelectionItemPattern)element!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(800);
    }
}
