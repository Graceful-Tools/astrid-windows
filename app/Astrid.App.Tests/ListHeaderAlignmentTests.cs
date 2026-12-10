using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The list header's title starts in the rows' text column (DS39, task <c>6e0bf660</c>).
/// </summary>
/// <remarks>
/// <para>
/// DS39 (Jon, 2026-11-29, astrid-ios ADEV-454): a row's title, its metadata and the list header's
/// title start in one column, which is the row's horizontal padding plus the leading control plus
/// the row gap, measured from the card's leading edge. The header shares the rows' outer margin,
/// and the header's leading glyph is centred in the leading control's column.
/// </para>
/// <para>
/// Windows drew the header on a margin of its own (<c>Margin="20,16,20,8"</c>) with the list's
/// picture in an <c>Auto</c> column, so the name sat left of the titles under it on a list with no
/// picture and right of them on a list with one. Nothing compared the two sums.
/// </para>
/// <para>
/// Read off the XAML, as <see cref="TaskRowsAlignmentTests"/> does: each side is a sum of an outer
/// margin, a border, a padding, a leading column and a gap, and the test states the sums rather
/// than the numbers, so a later change that moves both stays green.
/// </para>
/// </remarks>
public sealed class ListHeaderAlignmentTests
{
    private static readonly XNamespace Ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XElement View(string name) =>
        XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", name)).Root!;

    /// <summary>A resource's text: the generated tokens first, then the shell's own resources.</summary>
    private static string Resolve(string value)
    {
        var reference = Regex.Match(value, @"^\{StaticResource (?<key>\w+)\}$");
        if (!reference.Success)
        {
            return value;
        }
        var key = reference.Groups["key"].Value;
        var declared = XDocument.Load(DesignTokenTests.TokenDictionaryPath()).Root!.Elements()
            .Concat(View("ShellResources.xaml").Elements())
            .Where(element => (string?)element.Attribute(Xaml + "Key") == key)
            .ToList();
        Assert.True(declared.Count == 1, $"{key} should be declared exactly once, found {declared.Count}");
        return declared[0].Value;
    }

    private static double Number(string? value)
    {
        Assert.False(string.IsNullOrWhiteSpace(value));
        return double.Parse(Resolve(value!), CultureInfo.InvariantCulture);
    }

    /// <summary>The left component of a Thickness, in its 1, 2 and 4 value forms; absent is 0.</summary>
    private static double Left(string? thickness) =>
        thickness is null
            ? 0
            : double.Parse(Resolve(thickness).Split(',', StringSplitOptions.TrimEntries)[0], CultureInfo.InvariantCulture);

    /// <summary>A property set on the element, or by the style it names in ShellResources.</summary>
    private static string? Property(XElement element, string property)
    {
        var direct = (string?)element.Attribute(property);
        if (direct is not null)
        {
            return direct;
        }
        var style = Regex.Match((string?)element.Attribute("Style") ?? string.Empty, @"^\{StaticResource (?<key>\w+)\}$");
        if (!style.Success)
        {
            return null;
        }
        return View("ShellResources.xaml").Elements(Ui + "Style")
            .Single(s => (string?)s.Attribute(Xaml + "Key") == style.Groups["key"].Value)
            .Elements(Ui + "Setter")
            .Where(setter => (string?)setter.Attribute("Property") == property)
            .Select(setter => (string?)setter.Attribute("Value"))
            .SingleOrDefault();
    }

    private static XElement TaskList() => View("TaskRowsView.xaml").Descendants(Ui + "ListView").Single();

    private static string? RowSetter(XElement list, string property) =>
        (string?)list.Element(Ui + "ListView.ItemContainerStyle")!
            .Element(Ui + "Style")!
            .Elements(Ui + "Setter")
            .Single(setter => (string?)setter.Attribute("Property") == property)
            .Attribute("Value");

    private static XElement RowGrid(XElement list) =>
        list.Element(Ui + "ListView.ItemTemplate")!.Element(Ui + "DataTemplate")!.Element(Ui + "Grid")!;

    /// <summary>The header's outermost element: the first child of the UserControl that is not its resources.</summary>
    private static XElement HeaderFrame() =>
        View("ListHeaderView.xaml").Elements().Single(element => !element.Name.LocalName.Contains('.'));

    /// <summary>The grid that holds the picture, the title and the tools.</summary>
    /// <remarks>
    /// The title binds <c>HeaderTitle</c> since task dd6b054f: the list's name, or the project's
    /// while the project view is open.
    /// </remarks>
    private static XElement TitleGrid() =>
        View("ListHeaderView.xaml").Descendants(Ui + "Grid").Single(grid =>
            grid.Elements(Ui + "TextBlock").Any(text => ((string?)text.Attribute("Text"))?.Contains("HeaderTitle", StringComparison.Ordinal) == true));

    [Fact]
    public void The_header_title_starts_in_the_rows_text_column_task_6e0bf660()
    {
        // A row: the list's margin, the card's border and padding, the leading control, the gap.
        var list = TaskList();
        var rowGrid = RowGrid(list);
        var rowMark = rowGrid.Elements(Ui + "Button").Single(button => (string?)button.Attribute("Grid.Column") == "0");
        var rowCard = Left((string?)list.Attribute("Margin")) + Left(RowSetter(list, "BorderThickness"));
        var rowText = rowCard + Left(RowSetter(list, "Padding"))
            + Number((string?)rowMark.Attribute("Width"))
            + Number((string?)rowGrid.Attribute("ColumnSpacing"));

        // The header, summed the same way through whatever frame wraps it.
        var frame = HeaderFrame();
        var titleGrid = TitleGrid();
        var leadingWidth = LeadingWidth(titleGrid);

        var headerCard = Left(Property(frame, "Margin")) + Left(Property(frame, "BorderThickness"));
        var headerText = headerCard + Left(Property(frame, "Padding"))
            + Number(leadingWidth)
            + Number((string?)titleGrid.Attribute("ColumnSpacing"));

        // The header shares the rows' outer margin, and its title lands on theirs.
        Assert.Equal(rowCard, headerCard);
        Assert.Equal(rowText, headerText);

        // Stated once: the leading column and the row's mark are the same resource.
        Assert.Equal((string?)rowMark.Attribute("Width"), leadingWidth);
        Assert.Equal((string?)list.Attribute("Margin"), Property(frame, "Margin"));
    }

    /// <summary>
    /// The header's first column is at least the leading control's width, so the title does not
    /// move with the picture. A <c>GridLength</c> cannot take an <c>x:Double</c> resource — that
    /// throws at page load — so it is <c>Auto</c> with a <c>MinWidth</c>, as the detail pane's
    /// icon column is.
    /// </summary>
    private static string LeadingWidth(XElement titleGrid)
    {
        var column = titleGrid.Element(Ui + "Grid.ColumnDefinitions")!.Elements(Ui + "ColumnDefinition").First();
        Assert.Equal("Auto", (string?)column.Attribute("Width"));
        var minimum = (string?)column.Attribute("MinWidth");
        Assert.True(minimum is not null,
            "the header's leading column has no MinWidth, so it collapses on a list with no picture and the title moves");
        return minimum!;
    }

    /// <summary>
    /// A row's title starts where its metadata line does (DS39). The title shares a grid with the
    /// key (AST-142), which is collapsed on most rows, and a Grid pays ColumnSpacing beside a
    /// collapsed column, so a spacing there put every title 8px right of the chips under it.
    /// </summary>
    [Fact]
    public void A_row_title_starts_where_its_metadata_does_task_6e0bf660()
    {
        var text = RowGrid(TaskList()).Elements(Ui + "StackPanel")
            .Single(panel => (string?)panel.Attribute("Grid.Column") == "1");
        var titleLine = text.Elements(Ui + "Grid").First();
        Assert.Null((string?)titleLine.Attribute("ColumnSpacing"));
        var key = titleLine.Elements(Ui + "TextBlock").Single(t => (string?)t.Attribute("Grid.Column") == "0");
        Assert.Contains("ShowsIdentifier", (string?)key.Attribute("Visibility") ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(0d, Left(Property(key, "Margin") ?? "0"));
    }

    [Fact]
    public void The_list_picture_is_centred_in_the_leading_column_task_6e0bf660()
    {
        var titleGrid = TitleGrid();
        var leadingWidth = LeadingWidth(titleGrid);
        var picture = titleGrid.Elements(Ui + "Border")
            .Single(border => border.Descendants(Ui + "Image").Any());

        Assert.Equal("0", (string?)picture.Attribute("Grid.Column"));
        Assert.Equal("Center", (string?)picture.Attribute("HorizontalAlignment"));
        Assert.True(Number((string?)picture.Attribute("Width")) <= Number(leadingWidth),
            "the picture must fit inside the leading column, or it pushes the title off the text column");
    }
}
