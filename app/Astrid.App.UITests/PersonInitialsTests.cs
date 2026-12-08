using System.IO;
using System.Threading;
using Xunit;
using Xunit.Abstractions;

namespace Astrid.App.UITests;

/// <summary>
/// DS38 (task 5375ed43): a person with no photo is their initials on the accent, not a blank
/// circle or a person glyph — and the initials are the core's <c>User::initials</c>, which reach
/// this shell through <c>settings.initials</c> and <c>leading.initials</c> since astrid-core #206.
/// </summary>
/// <remarks>
/// The parity comparison that found this (task 82c1849b) saw an empty grey circle beside
/// "Smoke Tester" in the sidebar footer. This drives the built app over the same seed and reads
/// the footer's and the board card's marks off the accessibility tree, and writes the picture so
/// the accent fill can be checked by eye.
/// </remarks>
[Collection("ui")]
public sealed class PersonInitialsTests
{
    private readonly ITestOutputHelper _output;

    public PersonInitialsTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void The_footer_and_somebody_elses_card_draw_the_cores_initials_task_5375ed43()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.BoardWithEveryMark);
        Thread.Sleep(1200);
        BoardCardMarkTests.OpenTheBoard(app);

        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        Assert.False(
            shot.IsBlank(),
            "the window captured as one flat colour, so nothing was rendered — a locked or "
            + "non-rendering session. See docs/TESTING.md.");
        var png = shot.SavePng(Path.Combine(AppContext.BaseDirectory, "person-initials-5375ed43.png"));
        _output.WriteLine("screenshot: " + png);

        // "Smoke Tester", the signed-in account with no photo: the footer's mark.
        Assert.True(
            app.Sees("ST"),
            $"the account footer shows no initials; saw: {string.Join(", ", app.Names())}");
        // "Dana", who holds two of the cards: the core's initials for a one-word name.
        Assert.True(
            app.Sees("D") || app.Sees("DA"),
            $"somebody else's card shows no initials; saw: {string.Join(", ", app.Names())}");
    }
}
