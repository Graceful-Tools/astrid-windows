using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The board's add field starts at the cards' control column (DS40, task 1769ce91).
/// </summary>
/// <remarks>
/// <para>
/// Register DS40: <i>"The add field's control starts where the cards' controls start, and is the
/// same width."</i> The Mac does it with <c>MacQuickAddBar</c>. Before this, the add field's
/// button was 28 wide and started at the footer's 10 padding, which put it 9 left of the cards'
/// 32-wide control and its text box 15 left of the cards' text.
/// </para>
/// <para>
/// <b>Measured element against element, never against a number.</b> UI Automation reports these
/// rectangles at the display scale, so "32" would only hold at 100%. The card's own control and
/// title are the reference. A padding change that moves both together still passes, and one
/// that moves only the footer does not.
/// </para>
/// </remarks>
[Collection("ui")]
public sealed class BoardAddFieldTests
{
    private const double Tolerance = 1.5;

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public BoardAddFieldTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void The_add_field_starts_at_the_cards_control_column_task_1769ce91()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.BoardWithEveryMark);
        Thread.Sleep(1200);
        BoardCardMarkTests.OpenTheBoard(app);

        var all = app.Window.FindAll(TreeScope.Descendants, Condition.TrueCondition)
            .Cast<AutomationElement>()
            .ToList();

        var title = Seeds.BoardCardTitle;
        var mark = all.First(e => e.Current.Name == $"Options for {title}"
                                  || e.Current.Name == $"Complete {title}"
                                  || e.Current.Name == $"Copy {title}")
            .Current.BoundingRectangle;
        var words = all.First(e => e.Current.ControlType == ControlType.Text
                                   && e.Current.Name == title)
            .Current.BoundingRectangle;

        // The add field of the card's own column: the one whose control is nearest the card's.
        var control = all.Where(e => e.Current.Name == "Card settings")
            .Select(e => e.Current.BoundingRectangle)
            .OrderBy(r => System.Math.Abs(r.Left - mark.Left))
            .First();
        var box = all.Where(e => e.Current.ControlType == ControlType.Edit
                                 && e.Current.Name == "Add task")
            .Select(e => e.Current.BoundingRectangle)
            .Where(r => r.Left >= control.Right)
            .OrderBy(r => r.Left - control.Right)
            .First();

        _output.WriteLine($"card mark {mark}, card title {words}");
        _output.WriteLine($"add control {control}, add box {box}");

        Assert.True(System.Math.Abs(control.Left - mark.Left) <= Tolerance,
            $"the add field's control starts at {control.Left}, the cards' at {mark.Left}");
        Assert.True(System.Math.Abs(control.Width - mark.Width) <= Tolerance,
            $"the add field's control is {control.Width} wide, the cards' {mark.Width}");
        var cardGap = words.Left - mark.Right;
        var addGap = box.Left - control.Right;
        Assert.True(System.Math.Abs(addGap - cardGap) <= Tolerance,
            $"the add box starts {addGap} after its control, a card's title {cardGap} after its");
    }
}
