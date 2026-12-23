using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The leading control is one size on Windows, stated once (task fd2cb71f, ADEV-1086).
/// </summary>
/// <remarks>
/// <para>
/// The size is 32, and not the shared <c>leading-control</c> token (34 comfortable, 17 compact):
/// 32 is the click target a pointer gets around a mark of about 20 to 24, and Jon agreed on
/// 2026-12-23 that Windows keeps it. astrid-core's <c>design/EXCEPTIONS.md</c> records it (X24,
/// WN5).
/// </para>
/// <para>
/// It used to be typed as two resources, one for the rows and one for the task detail, and as a
/// literal everywhere else. The text columns of all of them are this number plus a gap, so a copy
/// that moved alone would break the line DS39 and DS40 ask for.
/// </para>
/// </remarks>
public sealed class LeadingControlSizeTests
{
    private const string Key = "LeadingControlSize";
    private const string Reference = "{StaticResource " + Key + "}";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string ViewPath(string file) =>
        Path.Combine(LocalisationTests.AppDirectory(), "Views", file);

    private static XElement Shell() => XDocument.Load(ViewPath("ShellResources.xaml")).Root!;

    [Fact]
    public void The_size_is_stated_once_and_is_the_recorded_exception_task_fd2cb71f()
    {
        var keys = Shell().Elements()
            .Where(element => element.Name.LocalName == "Double")
            .ToLookup(element => (string?)element.Attribute(Xaml + "Key"), element => element.Value.Trim());

        Assert.Equal("32", Assert.Single(keys[Key]));
        Assert.Empty(keys["RowLeadingColumn"]);
        Assert.Empty(keys["DetailFieldIconColumn"]);
    }

    /// <summary>
    /// Every 32 in these two views is a leading control's: the row's, the card's, quick add's and
    /// the marks inside them.
    /// </summary>
    [Theory]
    [InlineData("TaskRowsView.xaml")]
    [InlineData("BoardView.xaml")]
    public void Rows_and_cards_do_not_type_the_size_task_fd2cb71f(string file)
    {
        var text = File.ReadAllText(ViewPath(file));

        Assert.Contains($"Width=\"{Reference}\" Height=\"{Reference}\"", text, StringComparison.Ordinal);
        Assert.Empty(Regex.Matches(text, "(Width|Height)=\"32\""));
    }

    [Theory]
    [InlineData("BoardColumnSymbolSlotStyle", "Width")]
    [InlineData("BoardAddControlStyle", "Width")]
    [InlineData("BoardAddControlStyle", "Height")]
    public void The_board_column_slots_take_the_size_task_fd2cb71f(string style, string property)
    {
        var setter = Shell().Elements()
            .Single(element => (string?)element.Attribute(Xaml + "Key") == style)
            .Elements()
            .Single(element => (string?)element.Attribute("Property") == property);

        Assert.Equal(Reference, (string?)setter.Attribute("Value"));
    }
}
