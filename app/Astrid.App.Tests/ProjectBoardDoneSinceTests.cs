using System.Text.Json;
using Astrid.App.ViewModels;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The project board's Done column names its period and asks every lane for it (task e68cd584): the
/// same <c>viewOptions</c> menu as the list board's, one period for the whole project board.
/// </summary>
public sealed class ProjectBoardDoneSinceTests
{
    /// <summary>Wednesday 23 December 2026, mid-afternoon local time.</summary>
    private static readonly Func<DateTimeOffset> Wednesday =
        () => new DateTimeOffset(new DateTime(2026, 12, 23, 15, 30, 0, DateTimeKind.Local));

    private static object Lane() => new
    {
        projectId = "p1",
        columns = new object[]
        {
            new { id = "ready", name = "Ready", description = "", kind = "status", total = 0, cards = Array.Empty<object>() },
            new { id = "__virtual_done__", name = "Done", description = "", kind = "done", total = 0, cards = Array.Empty<object>() },
        },
    };

    /// <summary>A two-lane project board, answered however often it is asked for.</summary>
    private static FakeCore Core()
    {
        var core = new FakeCore().Fallback(JsonSerializer.Serialize(
            new { ok = true, value = Lane() }, Astrid.Core.Bindings.CommandJson.Options));
        for (var read = 0; read < 4; read++)
        {
            core.AnswerOk("projectBoardRows", new
            {
                projectId = "p1",
                rowListIds = new[] { "web", "ios" },
                candidateListIds = Array.Empty<string>(),
                canAddRow = false,
                fromCache = false,
            });
            core.AnswerOk("projectView", new { viewMode = "board", grouped = true, groups = Array.Empty<object>() });
        }
        return core;
    }

    /// <summary>What the last draw asked each lane's Done to reach back to.</summary>
    private static string?[] SentDoneSince(FakeCore core) => core.Sent
        .Select(json => JsonDocument.Parse(json).RootElement)
        .Where(command => command.GetProperty("kind").GetString() == "projectBoardRow")
        .TakeLast(2)
        .Select(command => command.TryGetProperty("doneSince", out var value) ? value.GetString() : null)
        .ToArray();

    private static ProjectBoardColumnHead Done(ProjectBoardViewModel view) =>
        view.Heads.Single(head => head.Name == "Done");

    [Fact]
    public async Task Done_opens_on_this_week_in_every_lane_task_e68cd584()
    {
        var core = Core();
        var view = new ProjectBoardViewModel(core, Wednesday);

        await view.LoadAsync("p1");

        Assert.All(SentDoneSince(core), sent => Assert.Equal(
            new DateTime(2026, 12, 21), DateTimeOffset.Parse(sent!).LocalDateTime));
        Assert.True(Done(view).HasDoneSince);
        Assert.Equal("done_since.this_week", Done(view).DoneSinceTitleKey);
        Assert.Equal(6, Done(view).DoneSinceChoices.Count);
        Assert.False(view.Heads.Single(head => head.Name == "Ready").HasDoneSince);
    }

    [Fact]
    public async Task Choosing_a_period_redraws_every_lane_from_it_task_e68cd584()
    {
        var core = Core();
        var view = new ProjectBoardViewModel(core, Wednesday);
        await view.LoadAsync("p1");

        await Done(view).ChooseDoneSinceAsync("all_time");

        Assert.All(SentDoneSince(core), sent => Assert.Equal("all", sent));
        Assert.Equal("done_since.all_time", Done(view).DoneSinceTitleKey);

        await Done(view).ChooseDoneSinceDateAsync(new DateOnly(2026, 12, 5));

        Assert.All(SentDoneSince(core), sent => Assert.Equal(
            new DateTime(2026, 12, 5), DateTimeOffset.Parse(sent!).LocalDateTime));
        Assert.Equal(new DateOnly(2026, 12, 5), Done(view).DoneSinceDate);
    }

    /// <summary>One period per project board, not one for all of them.</summary>
    [Fact]
    public async Task The_period_is_kept_per_project_task_e68cd584()
    {
        var core = Core();
        var view = new ProjectBoardViewModel(core, Wednesday);
        await view.LoadAsync("p1");
        await Done(view).ChooseDoneSinceAsync("all_time");

        await view.LoadAsync("p2");

        Assert.Equal("done_since.this_week", Done(view).DoneSinceTitleKey);
    }

    /// <summary>A project drawn as one flat board, answered however often it is asked for.</summary>
    private static FakeCore FlatCore()
    {
        var core = new FakeCore();
        for (var read = 0; read < 3; read++)
        {
            core.AnswerOk("projectBoardRows", new { projectId = "p1", rowListIds = new[] { "web" }, candidateListIds = Array.Empty<string>() });
            core.AnswerOk("projectView", new
            {
                viewMode = "board",
                grouped = false,
                groups = new[]
                {
                    new
                    {
                        columns = new[]
                        {
                            new { id = "ready", name = "Ready", kind = "status", taskIds = Array.Empty<string>() },
                            new { id = "__virtual_done__", name = "Done", kind = "done", taskIds = Array.Empty<string>() },
                        },
                    },
                },
            });
        }
        return core;
    }

    /// <summary>What the last draw asked the flat board's Done to reach back to.</summary>
    private static string? SentToProjectView(FakeCore core) => core.Sent
        .Select(json => JsonDocument.Parse(json).RootElement)
        .Where(command => command.GetProperty("kind").GetString() == "projectView")
        .Select(command => command.TryGetProperty("doneSince", out var value) ? value.GetString() : null)
        .Last();

    /// <summary>
    /// The flat board is the core's <c>projectView</c>, which takes the period since core ADEV-1097:
    /// its Done names one and asks for it, as the lanes' does.
    /// </summary>
    [Fact]
    public async Task The_flat_board_asks_for_its_period_task_53f29b58()
    {
        var core = FlatCore();
        var view = new ProjectBoardViewModel(core, Wednesday);

        await view.LoadAsync("p1");

        Assert.Equal(new DateTime(2026, 12, 21),
            DateTimeOffset.Parse(SentToProjectView(core)!).LocalDateTime);
        Assert.True(Done(view).HasDoneSince);
        Assert.Equal("done_since.this_week", Done(view).DoneSinceTitleKey);
        Assert.False(view.Heads.Single(head => head.Name == "Ready").HasDoneSince);

        await Done(view).ChooseDoneSinceAsync("all_time");

        Assert.Equal("all", SentToProjectView(core));
        Assert.Equal("done_since.all_time", Done(view).DoneSinceTitleKey);

        await Done(view).ChooseDoneSinceDateAsync(new DateOnly(2026, 12, 5));

        Assert.Equal(new DateTime(2026, 12, 5),
            DateTimeOffset.Parse(SentToProjectView(core)!).LocalDateTime);
        Assert.Equal(new DateOnly(2026, 12, 5), Done(view).DoneSinceDate);
    }
}
