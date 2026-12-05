using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The list's docked task-details pane opens out of the selected row over <c>motion.panel</c>
/// (DS7, task 0a8efae4).
/// </summary>
/// <remarks>
/// <para>
/// The board's callout has grown out of its arrow edge since task a069dc7f. The list's pane
/// simply appeared, which is the last part of DS7 the register still listed as open on Windows.
/// </para>
/// <para>
/// <b>Measured through UIA, as <see cref="CompletionPopTests"/> measures the pop.</b> UIA reports
/// the Composition scale in a descendant's bounding rectangle. The pane grows from its leading
/// edge, the one beside the row, so its far-side "Task actions" button starts left of where it
/// settles and travels right. A pane that just appears reports the settled X at every sample.
/// </para>
/// </remarks>
[Collection("ui")]
public sealed class DetailPaneRevealTests
{
    /// <summary><c>motion.panel</c> is 300 ms; watch a little longer so the last sample is at rest.</summary>
    private const int WatchMs = 700;

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public DetailPaneRevealTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void The_docked_pane_grows_out_of_the_row_task_0a8efae4()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ListWithEveryPriority("light"));
        Pick(app, Seeds.PriorityListName);

        var xs = new List<double>();
        Pick(app, Seeds.PriorityTitles[0], settle: false);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < WatchMs)
        {
            var actions = app.Find("Task actions", 50);
            if (actions is not null)
            {
                var bounds = actions.Current.BoundingRectangle;
                if (bounds.Width > 0)
                {
                    xs.Add(bounds.X);
                }
            }
            Thread.Sleep(10);
        }
        _output.WriteLine($"Task actions X: {string.Join(", ", xs)}");

        Assert.True(xs.Count >= 3, $"the pane's actions button was seen {xs.Count} time(s)");
        var settled = xs[^1];
        Assert.True(xs.Min() < settled - 1,
            $"the pane never stood narrower than at rest ({settled}): it appeared rather than "
            + $"growing out of the row. The readings were: {string.Join(", ", xs)}.");
        Assert.Equal(settled, xs[^2], 0);

        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    private static void Pick(AstridApp app, string name, bool settle = true)
    {
        var walker = TreeWalker.ControlViewWalker;
        var element = app.Require(name);
        while (element is not null && element.Current.ControlType != ControlType.ListItem)
        {
            element = walker.GetParent(element);
        }
        ((SelectionItemPattern)element!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        if (settle)
        {
            Thread.Sleep(800);
        }
    }
}
