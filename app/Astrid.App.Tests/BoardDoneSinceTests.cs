using System.Text.Json;
using Astrid.App.ViewModels;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The board's Done-since menu is the core's <c>viewOptions</c> rule (task c8be8a46, astrid-core
/// ADEV-1043): the periods, where the week starts and each period's first day are the core's, and
/// the shell's clock only says what day it is.
/// </summary>
public sealed class BoardDoneSinceTests
{
    /// <summary>Wednesday 23 December 2026, mid-afternoon local time.</summary>
    private static readonly Func<DateTimeOffset> Wednesday =
        () => new DateTimeOffset(new DateTime(2026, 12, 23, 15, 30, 0, DateTimeKind.Local));

    private static object Board() => new
    {
        projectId = "p1",
        columns = new object[]
        {
            new { id = "ready", name = "Ready", description = "", kind = "status", total = 0, cards = Array.Empty<object>() },
            new { id = "__virtual_done__", name = "Done", description = "", kind = "done", total = 0, cards = Array.Empty<object>() },
        },
    };

    /// <summary>A core that draws the same board however often it is asked.</summary>
    private static FakeCore Core() => new FakeCore().Fallback(
        JsonSerializer.Serialize(new { ok = true, value = Board() }, Astrid.Core.Bindings.CommandJson.Options));

    /// <summary>What the last <c>board</c> command asked Done to reach back to.</summary>
    private static string? SentDoneSince(FakeCore core)
    {
        var sent = core.Sent.Last(json => json.Contains("\"board\""));
        using var document = JsonDocument.Parse(sent);
        return document.RootElement.TryGetProperty("doneSince", out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static DateTime LocalInstant(string sent) => DateTimeOffset.Parse(sent).LocalDateTime;

    [Fact]
    public async Task A_board_opens_on_this_week_from_monday_task_c8be8a46()
    {
        var core = Core();
        var view = new BoardViewModel(core, Wednesday);

        await view.LoadAsync("l1");

        // The core's week starts on Monday whatever the locale: Wednesday reaches back to the 21st,
        // at the start of that local day.
        Assert.Equal(new DateTime(2026, 12, 21, 0, 0, 0), LocalInstant(SentDoneSince(core)!));
        var done = view.Columns.Single(column => column.Kind == "done");
        Assert.True(done.HasDoneSince);
        Assert.Equal("done_since.this_week", done.DoneSinceTitleKey);
        Assert.Equal(
            ["today", "this_week", "this_month", "this_year", "date", "all_time"],
            done.DoneSinceChoices.Select(pick => pick.Kind));
        Assert.False(view.Columns.Single(column => column.Kind == "status").HasDoneSince);
    }

    [Fact]
    public async Task Choosing_a_period_asks_the_board_again_from_its_start_task_c8be8a46()
    {
        var core = Core();
        var view = new BoardViewModel(core, Wednesday);
        await view.LoadAsync("l1");

        await view.ChooseDoneSinceAsync("this_month");
        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0), LocalInstant(SentDoneSince(core)!));
        Assert.Equal("done_since.this_month",
            view.Columns.Single(column => column.Kind == "done").DoneSinceTitleKey);

        await view.ChooseDoneSinceAsync("all_time");
        Assert.Equal("all", SentDoneSince(core));
    }

    [Fact]
    public async Task A_picked_date_counts_from_the_start_of_that_day_task_c8be8a46()
    {
        var core = Core();
        var view = new BoardViewModel(core, Wednesday);
        await view.LoadAsync("l1");

        await view.ChooseDoneSinceDateAsync(new DateOnly(2026, 12, 5));

        Assert.Equal(new DateTime(2026, 12, 5, 0, 0, 0), LocalInstant(SentDoneSince(core)!));
        var done = view.Columns.Single(column => column.Kind == "done");
        Assert.Equal(new DateOnly(2026, 12, 5), done.DoneSinceDate);
        Assert.Equal("date", done.DoneSinceChoices.Single(pick => pick.IsSelected).Kind);
    }

    /// <summary>Each list keeps its own period, as web keeps it per list.</summary>
    [Fact]
    public async Task The_period_is_kept_per_list_task_c8be8a46()
    {
        var core = Core();
        var view = new BoardViewModel(core, Wednesday);
        await view.LoadAsync("l1");
        await view.ChooseDoneSinceAsync("all_time");

        await view.LoadAsync("l2");
        Assert.Equal(new DateTime(2026, 12, 21, 0, 0, 0), LocalInstant(SentDoneSince(core)!));

        await view.LoadAsync("l1");
        Assert.Equal("all", SentDoneSince(core));
    }
}
