using System.IO;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// Somebody in a list's project, with no seat on the list, can add a task to it (task d93e8509).
/// </summary>
[Collection("ui")]
public sealed class ProjectMemberAddUITests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public ProjectMemberAddUITests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void A_project_member_adds_to_its_list_and_a_read_only_seat_is_not_offered_it_task_d93e8509()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ListsThroughAProject);

        Open(app, Seeds.ReadOnlySeatListName);
        Assert.Null(app.FindById("QuickAddBox"));
        Picture(app, "project-member-read-only-d93e8509.png");

        Open(app, Seeds.ProjectMemberListName);
        Assert.True(app.FindById("QuickAddBox") is not null,
            $"a project member was offered no box. Saw: {string.Join(", ", app.Names())}");
        app.TypeById("QuickAddBox", "Book the venue");
        app.InvokeById("AddTaskButton");
        Assert.True(app.Sees("Book the venue"),
            $"the new task never appeared. Saw: {string.Join(", ", app.Names())}");

        // Away and back: the row comes from the cache, not from what the box just drew.
        Open(app, Seeds.ReadOnlySeatListName);
        Open(app, Seeds.ProjectMemberListName);
        Assert.True(app.Sees("Book the venue"), "the new task did not survive leaving the list");
        Picture(app, "project-member-adds-d93e8509.png");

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
