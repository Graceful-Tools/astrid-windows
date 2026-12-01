using System.Text.Json;
using System.Xml.Linq;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The line an escalated Inbox card draws under its title (task <c>5d117b30</c>; astrid-web
/// <c>docs/specs/STUCK_TASK_ESCALATION.md</c>).
/// </summary>
/// <remarks>
/// WHICH cards have attention and where they stand in the column are the core's answers
/// (<c>TaskRow.attention</c>, <c>board_cards::column_cards</c>). These hold what the shell owes:
/// reading the field, the words, and the age.
/// </remarks>
public sealed class AttentionLineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static TaskRow Row(string attention) =>
        JsonSerializer.Deserialize<TaskRow>($$"""{"id":"t1","title":"t","attention":{{attention}}}""")!;

    [Theory]
    [InlineData("agent_stalled", "board.card.attention_agent_stalled")]
    [InlineData("agent_wake_capped", "board.card.attention_agent_wake_capped")]
    public void Task5d117b30_an_escalated_row_names_its_words(string reason, string key)
    {
        var row = Row($$"""{"reason":"{{reason}}","at":"2026-11-30T12:00:00Z"}""");

        Assert.True(row.ShowsAttention);
        Assert.Equal(key, row.Attention!.WordsKey);
        Assert.Equal("2026-11-30T12:00:00Z", row.Attention.At);
    }

    [Fact]
    public void Task5d117b30_a_row_nobody_escalated_draws_no_line()
    {
        Assert.False(Row("null").ShowsAttention);
        Assert.False(new TaskRow().ShowsAttention);
    }

    /// <summary>A core that learns a reason before this shell has words for it draws no line,
    /// rather than a resource key.</summary>
    [Fact]
    public void Task5d117b30_a_reason_without_words_draws_no_line() =>
        Assert.False(Row("""{"reason":"agent_question","at":null}""").ShowsAttention);

    /// <summary>The cases web's <c>ageLabel</c> and the core's <c>attention::age_label</c> pin.</summary>
    [Theory]
    [InlineData(3 * 86_400 + 5, "3d")]
    [InlineData(86_400, "1d")]
    [InlineData(86_399, "23h")]
    [InlineData(5 * 3_600 + 59, "5h")]
    [InlineData(3_599, "59m")]
    [InlineData(7 * 60, "7m")]
    [InlineData(3, "1m")]
    [InlineData(-500, "1m")]
    public void Task5d117b30_the_age_is_the_coarsest_whole_unit(int secondsAgo, string age) =>
        Assert.Equal(age, AttentionLine.Age(Now.AddSeconds(-secondsAgo).ToString("O"), Now));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a time")]
    public void Task5d117b30_no_time_is_no_age_and_no_separator(string? at)
    {
        Assert.Equal(string.Empty, AttentionLine.Age(at, Now));
        Assert.Equal("Stopped", AttentionLine.Say("Stopped · {0}", at, Now));
    }

    [Fact]
    public void Task5d117b30_the_line_says_the_reason_and_the_age() =>
        Assert.Equal("Stopped · 5h",
            AttentionLine.Say("Stopped · {0}", Now.AddHours(-5).ToString("O"), Now));

    [Fact]
    public void Task5d117b30_a_screen_reader_hears_the_label_first() =>
        Assert.Equal("Needs: Stopped", AttentionLine.Spoken("Needs", "Stopped"));

    /// <summary>The words are web's, in every language the app ships.</summary>
    [Theory]
    [InlineData("en-US", "board_card_attention_label", "Needs you")]
    [InlineData("en-US", "board_card_attention_agent_stalled", "Agent stopped without finishing · {0}")]
    [InlineData("en-US", "board_card_attention_agent_wake_capped", "Agents kept waking each other · {0}")]
    [InlineData("de-DE", "board_card_attention_label", "Braucht dich")]
    [InlineData("de-DE", "board_card_attention_agent_stalled", "Agent hat ohne Abschluss aufgehört · {0}")]
    [InlineData("de-DE", "board_card_attention_agent_wake_capped", "Agenten haben sich gegenseitig geweckt · {0}")]
    public void Task5d117b30_the_words_are_webs(string language, string name, string words)
    {
        var value = XDocument
            .Load(Path.Combine(LocalisationTests.AppDirectory(), "Strings", language, "Resources.resw"))
            .Root!.Elements("data")
            .SingleOrDefault(data => data.Attribute("name")!.Value == name)?
            .Element("value")!.Value;
        Assert.Equal(words, value);
    }

    /// <summary>Both boards draw it, in the warning ink, and say "Needs you" to a screen reader.</summary>
    [Theory]
    [InlineData("BoardView.xaml", "AttentionLineStyle")]
    [InlineData("ProjectBoardView.xaml", "SwimlaneAttentionLineStyle")]
    public void Task5d117b30_both_boards_draw_the_line(string view, string style)
    {
        var line = XDocument.Load(BoardBadgeStyleTests.AppPath("Views", view))
            .Descendants()
            .SingleOrDefault(element => (string?)element.Attribute("Style") == $"{{StaticResource {style}}}");

        Assert.True(line is not null, $"{view} draws no attention line");
        Assert.Contains("ShowsAttention", (string?)line!.Attribute("Visibility"));
        Assert.Contains(line.Descendants().Attributes("AutomationProperties.Name"),
            name => name.Value.Contains("AttentionName", StringComparison.Ordinal));
        Assert.Equal("{ThemeResource AstridWarningInk}",
            BoardBadgeStyleTests.Setters("AttentionTextStyle")["Foreground"]);
        Assert.Equal("{ThemeResource AstridWarningInk}",
            BoardBadgeStyleTests.Setters("AttentionIconStyle")["Foreground"]);
    }
}
