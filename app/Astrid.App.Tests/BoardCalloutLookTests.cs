using System.Globalization;
using System.Xml.Linq;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The board callout's DS32 look: the selection outline on the panel AND the card, and the
/// <c>motion.panel</c> reveal out of the arrow's edge (task <c>a069dc7f</c>).
/// </summary>
/// <remarks>
/// <para>
/// astrid-core's register, DS32: "Everything else is DS7's: the selection outline on the panel and
/// on the card, the <c>motion.panel</c> reveal, the arrow filled with the details surface and
/// overlapping the panel by a point. Docked on the leading side the arrow moves to the panel's
/// trailing edge, mirrored to point at the card, and the reveal grows out of that edge."
/// </para>
/// <para>
/// Task <c>914fe805</c> landed the placement and the arrow; these are the two parts it left, because
/// DS32 was still a draft then. Read off the XAML and the code rather than a running window — the
/// colours and widths are resources, and a resource the view does not reference is the bug.
/// </para>
/// </remarks>
public sealed class BoardCalloutLookTests
{
    private static readonly XNamespace Ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private const string Outline = "{ThemeResource AstridSelectionOutline}";
    private const string OutlineWidth = "{StaticResource AstridSelectionOutlineThickness}";

    private static XElement Board() =>
        XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", "BoardView.xaml")).Root!;

    private static string BoardCode() =>
        File.ReadAllText(Path.Combine(LocalisationTests.AppDirectory(), "Views", "BoardView.xaml.cs"));

    /// <summary>The reveal the callout shares with the list's docked pane (task 0a8efae4).</summary>
    private static string RevealCode() =>
        File.ReadAllText(Path.Combine(LocalisationTests.AppDirectory(), "PanelReveal.cs"));

    private static XElement Named(XElement root, string name) =>
        root.Descendants().Single(element => (string?)element.Attribute(Xaml + "Name") == name);

    [Fact]
    public void The_open_callout_wears_the_selection_outline_task_a069dc7f()
    {
        var frame = Named(Board(), "CardCalloutFrame");

        Assert.Equal(Outline, (string?)frame.Attribute("BorderBrush"));
        Assert.Equal(OutlineWidth, (string?)frame.Attribute("BorderThickness"));
    }

    /// <summary>
    /// The arrow's two drawn sides continue the panel's edge, so they are the same outline — a
    /// hairline arrow on an outlined panel reads as two shapes, not one callout.
    /// </summary>
    [Fact]
    public void The_arrow_continues_the_outline_task_a069dc7f()
    {
        var arrow = Named(Board(), "CardCalloutArrow");
        Assert.Equal(Outline, (string?)arrow.Attribute("BorderBrush"));

        // Which two sides are drawn is set in code from the core's side; their width must be the
        // outline's and not a typed 1, or the arrow is thinner than the edge it continues.
        var code = BoardCode();
        Assert.DoesNotContain("new Thickness(0, 1, 1, 0)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("new Thickness(1, 0, 0, 1)", code, StringComparison.Ordinal);
    }

    /// <summary>
    /// The card the callout belongs to wears the same outline while it is open, so the two read as
    /// a pair. An overlay rather than the card's own border: the card is a Button, and the Button
    /// template's PointerOver state rewrites its border — the card is under the pointer the moment
    /// it is clicked, so its own BorderBrush would lose the outline exactly when it is first shown.
    /// </summary>
    [Fact]
    public void The_open_card_wears_the_selection_outline_task_a069dc7f()
    {
        var template = Board().Descendants(Ui + "DataTemplate")
            .Single(element => (string?)element.Attribute(Xaml + "Key") == "BoardCardTemplate");
        var pair = Named(template, "PairOutline");

        Assert.Equal(Outline, (string?)pair.Attribute("BorderBrush"));
        Assert.Equal(OutlineWidth, (string?)pair.Attribute("BorderThickness"));
        Assert.Equal("False", (string?)pair.Attribute("IsHitTestVisible"));
        Assert.Equal("Collapsed", (string?)pair.Attribute("Visibility"));

        // Drawn on the card's own corners, or the outline cuts across them.
        var card = template.Descendants().Single(element => element.Name.LocalName == "BoardCard");
        Assert.Equal((string?)card.Attribute("CornerRadius"), (string?)pair.Attribute("CornerRadius"));

        // And the view turns it on: a named overlay nobody shows is a test that passes forever.
        Assert.Contains("PairOutline", BoardCode(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The reveal runs on <c>motion.panel</c> and grows from <c>scaleX(0.92)</c>, astrid-web's
    /// <c>calloutGrow</c> (<c>styles/components.css</c>) — the one client whose callout reveal is
    /// written down as numbers.
    /// </summary>
    [Fact]
    public void The_reveal_runs_on_the_panel_motion_task_a069dc7f()
    {
        var panel = DesignTokenTests.Tokens().GetProperty("motion").GetProperty("panel");
        Assert.Equal("ease-out", panel.GetProperty("ease").GetString());

        var vendored = XDocument.Load(DesignTokenTests.TokenDictionaryPath()).Root!.Elements()
            .Single(element => (string?)element.Attribute(Xaml + "Key") == "AstridPanelMs");
        Assert.Equal(panel.GetProperty("ms").GetDouble(), double.Parse(vendored.Value, CultureInfo.InvariantCulture));

        var scale = XDocument
            .Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", "ShellResources.xaml"))
            .Root!.Elements()
            .Single(element => (string?)element.Attribute(Xaml + "Key") == "AstridCalloutRevealScale");
        Assert.Equal(0.92, double.Parse(scale.Value, CultureInfo.InvariantCulture));

        var code = RevealCode();
        Assert.Contains("\"AstridPanelMs\"", code, StringComparison.Ordinal);
        Assert.Contains("\"AstridCalloutRevealScale\"", code, StringComparison.Ordinal);
        // The reader's "Animation effects" off is honoured, as the completion pop does (DS17).
        Assert.Contains("Motion.Allowed", code, StringComparison.Ordinal);
        // And the callout is what runs it, as is the list's docked pane (DS7, task 0a8efae4).
        Assert.Contains("PanelReveal.Grow(CardCalloutRoot", BoardCode(), StringComparison.Ordinal);
        Assert.Contains("PanelReveal.Grow(Detail", File.ReadAllText(
            Path.Combine(LocalisationTests.AppDirectory(), "ShellPage.xaml.cs")), StringComparison.Ordinal);
    }

    /// <summary>
    /// It grows out of the edge the arrow is on: the leading edge when the panel docks on the right
    /// of the card, the trailing edge when it docks on the left (DS32).
    /// </summary>
    [Fact]
    public void The_reveal_grows_from_the_arrows_edge_task_a069dc7f()
    {
        var code = BoardCode();
        var call = code[code.IndexOf("private void RevealCardCallout", StringComparison.Ordinal)..];
        Assert.Contains("placement.OpensLeft", call[..call.IndexOf(';')], StringComparison.Ordinal);

        var reveal = RevealCode();
        Assert.Contains("opensLeft ? (float)width", reveal, StringComparison.Ordinal);
        Assert.Contains("CenterPoint", reveal, StringComparison.Ordinal);
    }
}
