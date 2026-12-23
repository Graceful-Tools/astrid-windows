using System.IO;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// A task typed offline looks like any other row, as on the Mac (task 0e8dd472, ADEV-1114).
/// </summary>
/// <remarks>
/// That the window says Offline is asked first: no pass has reached a server, so the task really is
/// unsent, without which a row that says nothing proves nothing. The header is where it is said, and
/// a pass is a minute away, so seeing it there means the write itself was noticed (task 684feb8a).
/// </remarks>
[Collection("ui")]
public sealed class UnsentRowUITests
{
    private const string Unsent = "Not synced yet";
    private const string Title = "Buy oat milk";

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public UnsentRowUITests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void A_task_typed_offline_carries_no_unsent_mark_on_its_row_task_0e8dd472()
    {
        using var app = AstridApp.Launch(signedIn: true);
        app.Type("New list", "Shopping");
        app.InvokeById("AddListButton");
        Assert.True(app.Sees("Shopping"), $"the new list never appeared; saw: {string.Join(", ", app.Names())}");
        app.TypeById("QuickAddBox", Title);
        app.InvokeById("AddTaskButton");

        Assert.True(app.Sees(Title), $"the new task never appeared; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees("Offline"), $"the window is not offline; saw: {string.Join(", ", app.Names())}");

        Assert.True(app.Sees(Unsent),
            $"the header never said there is something to send (task 684feb8a); saw: {string.Join(", ", app.Names())}");

        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        var png = shot.IsBlank()
            ? "(not captured: the window drew nothing)"
            : shot.SavePng(Path.Combine(AppContext.BaseDirectory, "unsent-row-0e8dd472.png"));
        _output.WriteLine($"picture: {png}");

        var rows = app.Window.FindAll(
                TreeScope.Descendants,
                new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                    new PropertyCondition(AutomationElement.NameProperty, Title)))
            .Cast<AutomationElement>()
            .ToList();
        var row = Assert.Single(rows);
        Assert.Null(row.FindFirst(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.NameProperty, Unsent)));

        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }
}
