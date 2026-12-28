using System.IO;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// An agent with no connection is drawn disabled in every assignee picker, and the connected agent
/// beside it can still be picked (task 576681f3). Its "Connect to use" opens the settings on the
/// agents page (task dc2985af).
/// </summary>
[Collection("ui")]
public sealed class UnconnectedAgentPickerTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public UnconnectedAgentPickerTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData("detail", "Assignee")]
    [InlineData("list-quick-add", "Task settings")]
    [InlineData("board-quick-add", "Card settings")]
    [InlineData("leading-mark", "Options for " + Seeds.TheirsCardTitle)]
    public void An_unconnected_agent_is_drawn_and_cannot_be_picked_task_576681f3(string surface, string opener)
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.BoardWithAnUnconnectedAgent);
        Thread.Sleep(1200);
        if (surface.StartsWith("board", StringComparison.Ordinal))
        {
            BoardCardMarkTests.OpenTheBoard(app);
        }
        else
        {
            SelectRow(app, Seeds.BoardListName);
        }
        if (surface == "detail")
        {
            SelectRow(app, Seeds.BoardCardTitle);
        }

        app.Invoke(opener);
        Assert.True(app.Sees("Connect to use"),
            $"{surface} does not say why; saw: {string.Join(", ", app.Names())}");

        using (var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle)))
        {
            _output.WriteLine("screenshot: " + shot.SavePng(Path.Combine(
                AppContext.BaseDirectory, $"unconnected-agent-{surface}-576681f3.png")));
        }

        Assert.False(RowOf(app, Seeds.UnconnectedAgentName).Current.IsEnabled,
            $"{surface}: an agent with no connection can be picked");
        Assert.True(RowOf(app, Seeds.ConnectedAgentName).Current.IsEnabled,
            $"{surface}: a connected agent cannot be picked");

        app.Invoke("Connect to use");
        Assert.True(app.Sees("Provider keys"),
            $"{surface}: the link did not open the agents page; saw: {string.Join(", ", app.Names())}");
        Assert.False(app.Sees("Connect to use", timeoutMilliseconds: 500),
            $"{surface}: the picker is still open over the settings");
        using (var page = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle)))
        {
            _output.WriteLine("screenshot: " + page.SavePng(Path.Combine(
                AppContext.BaseDirectory, $"unconnected-agent-{surface}-settings-dc2985af.png")));
        }
        Assert.False(File.Exists(app.CrashLogPath), "the app crashed");
    }

    /// <summary>The button a picker's row is, from the name drawn on it.</summary>
    private static AutomationElement RowOf(AstridApp app, string name) =>
        Climb(app.Require(name), ControlType.Button);

    private static void SelectRow(AstridApp app, string name)
    {
        var row = Climb(app.Require(name), ControlType.ListItem);
        ((SelectionItemPattern)row.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(900);
    }

    private static AutomationElement Climb(AutomationElement from, ControlType type)
    {
        var element = from;
        while (element is not null && element.Current.ControlType != type)
        {
            element = TreeWalker.ControlViewWalker.GetParent(element);
        }
        Assert.NotNull(element);
        return element!;
    }
}
