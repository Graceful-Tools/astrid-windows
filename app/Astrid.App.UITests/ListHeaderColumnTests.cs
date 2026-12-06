using System.IO;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The list header's title starts in the rows' text column, on screen (DS39, task 6e0bf660).
/// </summary>
/// <remarks>
/// <c>ListHeaderAlignmentTests</c> sums the XAML on every gate; this measures what the window
/// actually lays out, because a style that does not apply, or a column that collapses, passes a
/// XAML-reading test and still draws the name in the wrong place. Both themes, and a picture of
/// each, so the before and after can be compared by eye.
/// </remarks>
[Collection("ui")]
public sealed class ListHeaderColumnTests
{
    /// <summary>How far apart the two left edges may be, in physical pixels — rounding at 150%.</summary>
    private const double Tolerance = 2;

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public ListHeaderColumnTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void The_header_title_starts_where_the_row_titles_do_task_6e0bf660(string theme)
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ListWithEveryPriority(theme));
        app.Select(Seeds.PriorityListName);
        Thread.Sleep(800);

        var rowTitle = Texts(app, Seeds.PriorityTitles[0]).Single();
        // The list's name is in three places: the sidebar, each row's list chip and the header.
        // The header's is the topmost of those inside the task pane, which starts where the rows do.
        var pane = Row(rowTitle).Current.BoundingRectangle.Left;
        var headerTitle = Texts(app, Seeds.PriorityListName)
            .Where(e => e.Current.BoundingRectangle.Left >= pane)
            .OrderBy(e => e.Current.BoundingRectangle.Top)
            .First();

        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        var png = shot.IsBlank()
            ? "(not captured: the window drew nothing)"
            : shot.SavePng(Path.Combine(AppContext.BaseDirectory, $"list-header-column-{theme}.png"));

        var header = headerTitle.Current.BoundingRectangle.Left;
        var row = rowTitle.Current.BoundingRectangle.Left;
        _output.WriteLine($"{theme}: header title at x={header}, row title at x={row} (picture: {png})");
        Assert.True(
            Math.Abs(header - row) <= Tolerance,
            $"the list name starts at x={header} and the row titles at x={row}; DS39 puts them in one "
            + $"column. The picture is at {png}.");

        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    private static AutomationElement Row(AutomationElement element)
    {
        var walker = TreeWalker.ControlViewWalker;
        var current = element;
        while (current is not null && current.Current.ControlType != ControlType.ListItem)
        {
            current = walker.GetParent(current);
        }
        return current ?? throw new InvalidOperationException("the row title is not in a row");
    }

    private static IReadOnlyList<AutomationElement> Texts(AstridApp app, string name)
    {
        app.Require(name);
        var found = app.Window.FindAll(
            TreeScope.Descendants,
            new AndCondition(
                new PropertyCondition(AutomationElement.NameProperty, name),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)));
        Assert.True(found.Count > 0, $"no text named '{name}' is on screen");
        return found.Cast<AutomationElement>().ToList();
    }
}
