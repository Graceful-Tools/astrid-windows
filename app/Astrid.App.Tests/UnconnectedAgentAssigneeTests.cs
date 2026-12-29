using System.Text.Json;
using System.Xml.Linq;
using Astrid.Core.Bindings;
using Xunit;
using static Astrid.App.Tests.BoardBadgeStyleTests;

namespace Astrid.App.Tests;

/// <summary>
/// An agent with no connection is drawn in the assignee pickers and cannot be picked
/// (task <c>576681f3</c>, core ADEV-1123). Under it, "Connect to use" opens the agents page (task
/// <c>dc2985af</c>).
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
    public void Task576681f3_the_picker_row_is_disabled_by_the_flag(string view, string click)
    {
        var row = Template(view).Elements().Single(element => element.Name.LocalName == "Button");

        Assert.Equal(click, (string?)row.Attribute("Click"));
        Assert.Equal("{x:Bind IsAssignable}", (string?)row.Attribute("IsEnabled"));
    }

    /// <summary>
    /// The link is the row's neighbour, never its child: nothing inside a disabled button can be
    /// pressed, so a link in there would be drawn and dead.
    /// </summary>
    [Theory]
    [InlineData("TaskDetailPane.xaml")]
    [InlineData("TaskRowsView.xaml")]
    [InlineData("BoardView.xaml")]
    public void Taskdc2985af_the_connect_link_stands_outside_the_disabled_row(string view)
    {
        var link = Template(view).Elements().Single(element => element.Name.LocalName == "HyperlinkButton");

        Assert.Equal("{x:Bind UnassignableKey, Converter={StaticResource PickTitle}}",
            (string?)link.Attribute("Content"));
        // Not simply "cannot be picked": a personal agent's owner may have said no (task 72241d08).
        Assert.Equal("{x:Bind NeedsConnection, Converter={StaticResource Visible}}",
            (string?)link.Attribute("Visibility"));
        Assert.Equal("OnConnectAgent", (string?)link.Attribute("Click"));

        var code = File.ReadAllText(AppPath("Views", view + ".cs"));
        Assert.Contains("Shell.ShowAgentSettings()", code);
    }

    /// <summary>What a picker draws for one option: the panel its template holds.</summary>
    private static XElement Template(string view) =>
        XDocument.Load(AppPath("Views", view))
            .Descendants()
            .Single(element => element.Name.LocalName == "DataTemplate"
                && (string?)element.Attribute(Xaml + "DataType") == "bindings:AssigneeOption")
            .Elements()
            .Single();

    [Fact]
    public void Task576681f3_the_leading_marks_popover_honours_the_flag_too()
    {
        var flyout = File.ReadAllText(AppPath("Views", "LeadingPickerFlyout.cs"));

        Assert.Contains("IsEnabled = option.IsAssignable", flyout);
        Assert.Contains("Strings.Get(option.UnassignableKey)", flyout);
        Assert.Contains("connectAgent()", flyout);
        foreach (var view in new[] { "TaskRowsView.xaml.cs", "BoardView.xaml.cs" })
        {
            Assert.Contains("LeadingPicker, Shell.ShowAgentSettings)", File.ReadAllText(AppPath("Views", view)));
        }
    }

    /// <summary>Web's wording, by the core's key, so it is translated wherever the app is.</summary>
    [Fact]
    public void Task576681f3_the_reason_is_a_word_the_app_has()
    {
        var key = new AssigneeOption().UnassignableKey;
        Assert.Equal("tasks.agent_connect_to_use", key);

        foreach (var language in Directory.GetDirectories(AppPath("Strings")))
        {
            Assert.Contains(XDocument.Load(Path.Combine(language, "Resources.resw")).Descendants("data"),
                data => (string?)data.Attribute("name") == key.Replace('.', '_'));
        }
    }
}
