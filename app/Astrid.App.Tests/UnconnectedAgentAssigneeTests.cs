using System.Text.Json;
using System.Xml.Linq;
using Astrid.Core.Bindings;
using Xunit;
using static Astrid.App.Tests.BoardBadgeStyleTests;

namespace Astrid.App.Tests;

/// <summary>
/// An agent with no connection is drawn in the assignee pickers and cannot be picked
/// (task <c>576681f3</c>, core ADEV-1123).
/// </summary>
/// <remarks>
/// The core answers <c>isAssignable</c> on every option; the shell only reads it. Four places draw
/// these options, and a row left live in any one of them hands a task to an agent that will never
/// take it, so each is asserted by name.
/// </remarks>
public sealed class UnconnectedAgentAssigneeTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Theory]
    [InlineData("""{"userId":"a","name":"Claude","initials":"C","isAgent":true,"isAssignable":false}""", false)]
    [InlineData("""{"userId":"a","name":"Claude","initials":"C","isAgent":true,"isAssignable":true}""", true)]
    // An answer from before the field existed.
    [InlineData("""{"userId":"a","name":"Claude","initials":"C","isAgent":true}""", true)]
    public void Task576681f3_only_a_false_flag_makes_an_option_unassignable(string json, bool expected)
    {
        var option = JsonSerializer.Deserialize<AssigneeOption>(json)!;

        Assert.Equal(expected, option.IsAssignable);
    }

    [Theory]
    [InlineData("TaskDetailPane.xaml", "OnAssigneeChosen")]
    [InlineData("TaskRowsView.xaml", "OnQuickAddAssigneeChosen")]
    [InlineData("BoardView.xaml", "OnColumnAssigneeChosen")]
    public void Task576681f3_the_picker_row_is_disabled_by_the_flag_and_says_why(string view, string click)
    {
        var row = XDocument.Load(AppPath("Views", view))
            .Descendants()
            .Single(element => element.Name.LocalName == "DataTemplate"
                && (string?)element.Attribute(Xaml + "DataType") == "bindings:AssigneeOption")
            .Elements()
            .Single();

        Assert.Equal(click, (string?)row.Attribute("Click"));
        Assert.Equal("{x:Bind IsAssignable}", (string?)row.Attribute("IsEnabled"));

        var reason = row.Descendants().Single(element =>
            (string?)element.Attribute("Text") == "{x:Bind UnassignableKey, Converter={StaticResource PickTitle}}");
        Assert.Equal("{x:Bind IsAssignable, Converter={StaticResource NotVisible}}",
            (string?)reason.Attribute("Visibility"));
    }

    [Fact]
    public void Task576681f3_the_leading_marks_popover_honours_the_flag_too()
    {
        var flyout = File.ReadAllText(AppPath("Views", "LeadingPickerFlyout.cs"));

        Assert.Contains("IsEnabled = option.IsAssignable", flyout);
        Assert.Contains("Heading(option.UnassignableKey)", flyout);
    }

    /// <summary>Web's wording, by the core's key, so it is translated wherever the app is.</summary>
    [Fact]
    public void Task576681f3_the_reason_is_a_word_the_app_has()
    {
        var key = new AssigneeOption().UnassignableKey;
        Assert.Equal("agents.status.not_connected", key);

        foreach (var language in Directory.GetDirectories(AppPath("Strings")))
        {
            Assert.Contains(XDocument.Load(Path.Combine(language, "Resources.resw")).Descendants("data"),
                data => (string?)data.Attribute("name") == key.Replace('.', '_'));
        }
    }
}
