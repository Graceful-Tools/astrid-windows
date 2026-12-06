using System.Xml.Linq;
using Xunit;
using static Astrid.App.Tests.BoardBadgeStyleTests;

namespace Astrid.App.Tests;

/// <summary>
/// The list rows and the sidebar against the Mac (task <c>43ab450c</c>, from the design comparison
/// in <c>82c1849b</c>). Two of its five differences are changed here, and both follow a token
/// rather than the Mac's drawing: the row title's weight, and the sidebar count's capsule. The
/// other three are recorded in docs/PARITY.md, and the list's own chip is the core's (filed on the
/// web board as <c>e3b3b275</c>).
/// </summary>
public sealed class ListRowSidebarParityTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XElement Named(string view, string name) =>
        XDocument.Load(AppPath("Views", view))
            .Descendants()
            .Single(element => (string?)element.Attribute(Xaml + "Name") == name);

    private static System.Text.Json.JsonElement RowTitleToken() =>
        DesignTokenTests.Tokens().GetProperty("type").GetProperty("compact").GetProperty("row-title");

    /// <summary>
    /// A row's title is <c>type.compact.row-title</c>: 14 at 500. Not the Mac's semibold, and not
    /// the regular weight WinUI's body text gave it.
    /// </summary>
    [Fact]
    public void Task43ab450c_a_row_title_is_the_compact_row_title_token()
    {
        Assert.Equal(500, RowTitleToken().GetProperty("weight").GetInt32());
        var title = Named("TaskRowsView.xaml", "RowTitle");
        Assert.Equal("{StaticResource AstridTypeCompactRowTitleSize}", (string?)title.Attribute("FontSize"));
        // 500 is WinUI's Medium.
        Assert.Equal("Medium", (string?)title.Attribute("FontWeight"));
    }

    /// <summary>
    /// The sidebar's count is web's <c>ListItem.tsx</c> badge: a capsule on <c>count-bg</c> (DS9
    /// names it as the count badge's surface), secondary text, 8 across and 4 down. It used to sit
    /// on <c>surface-hover</c> in the primary text, at the small radius.
    /// </summary>
    [Fact]
    public void Task43ab450c_the_sidebar_count_is_a_capsule_on_count_bg_in_secondary_text()
    {
        var badge = Setters("SidebarCountBadgeStyle");
        Assert.Equal("{ThemeResource AstridCountBg}", badge["Background"]);
        Assert.Equal("{StaticResource AstridRadiusXLarge}", badge["CornerRadius"]);
        Assert.Equal("8,4", badge["Padding"]);

        var text = Setters("SidebarCountTextStyle");
        Assert.Equal("{ThemeResource AstridTextSecondary}", text["Foreground"]);
        Assert.Equal("{StaticResource AstridTypeCompactLabelSize}", text["FontSize"]);

        var sidebar = File.ReadAllText(AppPath("Views", "SidebarView.xaml"));
        Assert.Contains("Style=\"{StaticResource SidebarCountBadgeStyle}\"", sidebar);
        Assert.Contains("Style=\"{StaticResource SidebarCountTextStyle}\"", sidebar);
    }

    /// <summary>The three kept on purpose are written down, so the next comparison does not file them again.</summary>
    [Fact]
    public void Task43ab450c_the_kept_differences_are_recorded_in_parity()
    {
        var parity = File.ReadAllText(Path.Combine(DesignTokenTests.RepoRoot(), "docs", "PARITY.md"));
        Assert.Contains("task 43ab450c", parity);
        Assert.Contains("sidebar list icons", parity, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("add-a-task field", parity, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("page title", parity, StringComparison.OrdinalIgnoreCase);
    }
}
