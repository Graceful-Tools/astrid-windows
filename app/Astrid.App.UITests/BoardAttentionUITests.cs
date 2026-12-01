using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// An escalated Inbox card stands first and draws its reason line (task <c>5d117b30</c>): the
/// core's float and <c>TaskRow.attention</c>, seen through the rendered board.
/// </summary>
[Collection("ui")]
public sealed class BoardAttentionUITests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public BoardAttentionUITests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void An_escalated_card_is_first_and_says_why_task_5d117b30()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.BoardWithAnEscalatedCard);
        Thread.Sleep(1200);
        BoardCardMarkTests.OpenTheBoard(app);
        Thread.Sleep(700);

        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        var saved = shot.SavePng(Path.Combine(Path.GetTempPath(), "astrid-uitests", "board-attention-5d117b30.png"));
        _output.WriteLine($"capture: {saved}");

        AutomationElement[] Said(string name) => app.Window.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, name))
            .Cast<AutomationElement>()
            .Where(element => !element.Current.BoundingRectangle.IsEmpty)
            .ToArray();

        var line = Said("Needs you: Agent stopped without finishing · 5h");
        Assert.Single(line);

        double Top(string title) => Said(title).Min(element => element.Current.BoundingRectangle.Top);
        var stalled = Top(Seeds.StalledCardTitle);
        foreach (var other in new[]
            { Seeds.BoardCardTitle, Seeds.TheirsCardTitle, Seeds.RepeatingCardTitle, Seeds.MineCardTitle })
        {
            Assert.True(stalled < Top(other), $"'{other}' stands above the escalated card");
        }
        // Under its own title and above the next card, with a size on screen.
        var bounds = line[0].Current.BoundingRectangle;
        Assert.True(bounds.Height > 0 && bounds.Top > stalled, $"the line is at {bounds}");
    }
}
