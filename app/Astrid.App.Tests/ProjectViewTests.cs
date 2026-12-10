using System.Text.Json;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The project view: a project opens like a list whose tasks are the tasks of its lists (task
/// d354ed6c; core ADEV-782, astrid-web spec PROJECT_VIEW.md).
/// </summary>
/// <remarks>
/// The arrangement is the core's <c>projectView</c> — list or board, grouped by list or flat, which
/// task is in which section and column, which chips it draws — locked there by
/// <c>project-view.json</c>. What is tested here is that the shell asks for it, draws what it was
/// told, and writes through the commands the core gave it.
/// </remarks>
public sealed class ProjectViewTests
{
    private static object Chip(string id, string name) => new { id, name, color = "#3b82f6", isLabel = false };

    private static object Row(string id, string title, params object[] chips) => new
    {
        id,
        title,
        completed = false,
        priority = 0,
        due = new { key = "none" },
        isOverdue = false,
        leading = new { kind = "unassigned" },
        action = "openPicker",
        depth = 0,
        isPending = false,
        isPrivate = false,
        isRepeating = false,
        hasDescription = false,
        commentCount = 0,
        attachmentCount = 0,
        subtaskCount = 0,
        listChips = chips,
        statusRole = (string?)null,
    };

    private static object Column(string id, string name, string kind, params string[] taskIds) =>
        new { id, name, description = string.Empty, kind, taskIds };

    private static object Group(string? listId, string[] taskIds, object[] columns,
        Dictionary<string, string[]> chips) => new { listId, taskIds, columns, chips };

    private static object Rows() => new
    {
        projectId = "p1",
        savedListIds = (string[]?)null,
        rowListIds = new[] { "web", "ios" },
        candidateListIds = Array.Empty<string>(),
        canAddRow = true,
        fromCache = false,
    };

    private static object[] Lists() =>
    [
        new { id = "web", name = "Web", projectId = "p1" },
        new { id = "ios", name = "iOS", projectId = "p1" },
    ];

    /// <summary>Every row the core drew, each carrying both chips; the groups say which to show.</summary>
    private static object[] AllRows() =>
    [
        Row("a", "Ship it", Chip("web", "Web")),
        Row("b", "Both", Chip("web", "Web"), Chip("ios", "iOS")),
        Row("c", "Phone", Chip("ios", "iOS")),
    ];

    private static object GroupedList() => new
    {
        viewMode = "list",
        sortBy = "list",
        grouped = true,
        groups = new[]
        {
            Group("web", ["a", "b"], [], new() { ["a"] = [], ["b"] = ["ios"] }),
            Group("ios", ["b", "c"], [], new() { ["b"] = ["web"], ["c"] = [] }),
        },
        defaultListId = "web",
        rows = AllRows(),
        isFiltered = false,
    };

    private static object FlatBoard() => new
    {
        viewMode = "board",
        sortBy = (string?)null,
        grouped = false,
        groups = new[]
        {
            Group(null, ["a", "b", "c"],
                [Column("inbox", "Inbox", "inbox", "a"), Column("ready", "Ready", "status", "b", "c")],
                new() { ["a"] = ["web"], ["b"] = ["web", "ios"], ["c"] = ["ios"] }),
        },
        defaultListId = "web",
        rows = AllRows(),
        isFiltered = false,
    };

    private static FakeCore Core(object view) => new FakeCore()
        .AnswerOk("lists", Lists())
        .AnswerOk("projectBoardRows", Rows())
        .AnswerOk("projectView", view);

    private static JsonElement LastSent(FakeCore core, string kind) => core.Sent
        .Select(json => JsonDocument.Parse(json).RootElement)
        .Last(element => element.GetProperty("kind").GetString() == kind);

    [Fact]
    public async Task Opening_a_project_asks_the_core_for_its_view_task_d354ed6c()
    {
        var core = Core(GroupedList());
        var view = new ProjectBoardViewModel(core);

        await view.LoadAsync("p1");

        var sent = LastSent(core, "projectView");
        Assert.Equal("p1", sent.GetProperty("projectId").GetString());
        // This is a wide screen: the core's defaults for one are board, sorted by List.
        Assert.True(sent.GetProperty("wide").GetBoolean());
    }

    [Fact]
    public async Task List_view_sorted_by_list_draws_a_section_per_list_task_d354ed6c()
    {
        var view = new ProjectBoardViewModel(Core(GroupedList()));

        await view.LoadAsync("p1");

        Assert.True(view.IsListMode);
        Assert.False(view.IsBoardMode);
        Assert.Equal(["Web", "iOS"], view.Sections.Select(section => section.Name));
        Assert.All(view.Sections, section => Assert.True(section.ShowsHead));
        // A task in two lists is in both sections, in the core's order.
        Assert.Equal(["a", "b"], view.Sections[0].Rows.Select(row => row.Id));
        Assert.Equal(["b", "c"], view.Sections[1].Rows.Select(row => row.Id));
        // The swimlanes are not drawn in list view.
        Assert.Empty(view.Rows);
    }

    [Fact]
    public async Task A_row_draws_only_the_chips_its_group_names_task_d354ed6c()
    {
        var view = new ProjectBoardViewModel(Core(GroupedList()));

        await view.LoadAsync("p1");

        // Under Web, "Both" names iOS and not Web: a section drops its own list's chip.
        var both = view.Sections[0].Rows.Single(row => row.Id == "b");
        Assert.Equal(["ios"], both.ListChips.Select(chip => chip.Id));
        Assert.Empty(view.Sections[0].Rows.Single(row => row.Id == "a").ListChips);
        Assert.Equal(["web"], view.Sections[1].Rows.Single(row => row.Id == "b").ListChips.Select(chip => chip.Id));
    }

    [Fact]
    public async Task The_flat_board_is_one_lane_with_no_head_task_d354ed6c()
    {
        var view = new ProjectBoardViewModel(Core(FlatBoard()));

        await view.LoadAsync("p1");

        Assert.True(view.IsBoardMode);
        var lane = Assert.Single(view.Rows);
        Assert.False(lane.ShowsHead);
        Assert.Equal(["inbox", "ready"], view.Columns.Select(column => column.Id));
        Assert.Equal(["a"], lane.Columns[0].Cards.Select(card => card.Id));
        Assert.Equal(["b", "c"], lane.Columns[1].Cards.Select(card => card.Id));
        Assert.Equal(2, lane.Columns[1].Total);
        // The flat board shows every list a card is in.
        Assert.Equal(["web", "ios"], lane.Columns[1].Cards[0].ListChips.Select(chip => chip.Id));
        Assert.Empty(view.Sections);
    }

    [Fact]
    public async Task A_drop_on_the_flat_board_goes_through_moveProjectViewCard_task_d354ed6c()
    {
        var core = Core(FlatBoard())
            .AnswerOk("moveProjectViewCard", new { task = new { id = "a" }, list = (object?)null })
            .AnswerOk("projectBoardRows", Rows())
            .AnswerOk("projectView", FlatBoard());
        var view = new ProjectBoardViewModel(core);
        await view.LoadAsync("p1");

        await view.MoveAsync("a", "ready", view.Rows[0].ListId);

        var sent = LastSent(core, "moveProjectViewCard");
        Assert.Equal("p1", sent.GetProperty("projectId").GetString());
        Assert.Equal("a", sent.GetProperty("taskId").GetString());
        Assert.Equal("ready", sent.GetProperty("column").GetString());
        // The flat board has no list to reorder: no group is named.
        Assert.False(sent.TryGetProperty("groupListId", out _));
        Assert.DoesNotContain("moveTaskToColumn", core.SentKinds());
    }

    [Fact]
    public async Task The_switch_asks_for_the_other_mode_and_saves_it_task_d354ed6c()
    {
        var core = Core(FlatBoard())
            .AnswerOk("projectBoardRows", Rows())
            .AnswerOk("projectView", GroupedList())
            .AnswerOk("saveProjectBoardRows", Rows());
        var view = new ProjectBoardViewModel(core);
        await view.LoadAsync("p1");

        await view.SetViewModeAsync("list");

        Assert.Equal("list", LastSent(core, "projectView").GetProperty("viewMode").GetString());
        var saved = LastSent(core, "saveProjectBoardRows");
        Assert.Equal("list", saved.GetProperty("view").GetProperty("viewMode").GetString());
        // A patch: the mode alone, so the sort and filters stay as saved.
        Assert.False(saved.GetProperty("view").TryGetProperty("sortBy", out _));
        Assert.False(saved.TryGetProperty("listIds", out _));
        Assert.True(view.IsListMode);
    }

    [Fact]
    public async Task Sorted_by_list_the_board_is_still_the_lane_board_task_d354ed6c()
    {
        var grouped = new
        {
            viewMode = "board",
            sortBy = "list",
            grouped = true,
            groups = Array.Empty<object>(),
            defaultListId = "web",
            rows = Array.Empty<object>(),
            isFiltered = false,
        };
        var board = new { projectId = "p1", columns = new[] { new { id = "ready", name = "Ready", description = "", kind = "status", total = 0, cards = Array.Empty<object>() } } };
        var core = Core(grouped)
            .AnswerOk("projectBoardRow", board)
            .AnswerOk("projectBoardRow", board);
        var view = new ProjectBoardViewModel(core);

        await view.LoadAsync("p1");

        // The core proves board-sorted-by-List equals the lane board, so the lanes are drawn as
        // they were, each with its head.
        Assert.Equal(["web", "ios"], view.Rows.Select(row => row.ListId));
        Assert.All(view.Rows, row => Assert.True(row.ShowsHead));
        Assert.True(view.IsBoardMode);
    }

    private static object LaneView() => new
    {
        viewMode = "board",
        sortBy = "list",
        grouped = true,
        groups = Array.Empty<object>(),
        defaultListId = "web",
        rows = Array.Empty<object>(),
        isFiltered = false,
    };

    private static object LaneBoard() => new
    {
        projectId = "p1",
        columns = new[] { new { id = "ready", name = "Ready", description = "", kind = "status", total = 0, cards = Array.Empty<object>() } },
    };

    private static FakeCore LaneCore() => Core(LaneView())
        .AnswerOk("projectBoardRow", LaneBoard())
        .AnswerOk("projectBoardRow", LaneBoard());

    [Fact]
    public async Task A_drag_inside_a_lane_reorders_that_list_through_moveProjectViewCard_task_dd6b054f()
    {
        var core = LaneCore()
            .AnswerOk("moveProjectViewCard", new { task = new { id = "a" }, list = new { id = "ios" } });
        var view = new ProjectBoardViewModel(core);
        await view.LoadAsync("p1");

        // Dropped second in iOS's Ready cell: the slot the board showed, which the core turns into
        // iOS's manual order (spec rule 6).
        await view.MoveAsync("a", "ready", "ios", index: 1);

        var sent = LastSent(core, "moveProjectViewCard");
        Assert.Equal("p1", sent.GetProperty("projectId").GetString());
        Assert.Equal("ready", sent.GetProperty("column").GetString());
        Assert.Equal("ios", sent.GetProperty("groupListId").GetString());
        Assert.Equal(1, sent.GetProperty("index").GetInt32());
        Assert.DoesNotContain("moveTaskToColumn", core.SentKinds());
    }

    [Fact]
    public async Task A_lane_move_with_no_slot_stays_a_column_move_task_dd6b054f()
    {
        // The keyboard's Move-to menu names a column and no place in it, so it must not rewrite
        // the list's manual order — which a reorder would, and would turn the list's sort manual.
        var core = LaneCore()
            .AnswerOk("moveTaskToColumn", new { task = new { id = "a" } });
        var view = new ProjectBoardViewModel(core);
        await view.LoadAsync("p1");

        await view.MoveAsync("a", "ready", "ios");

        Assert.Contains("moveTaskToColumn", core.SentKinds());
        Assert.DoesNotContain("moveProjectViewCard", core.SentKinds());
    }

    [Fact]
    public void The_drop_slot_counts_the_other_cards_above_the_pointer_task_dd6b054f()
    {
        var cards = new[]
        {
            new DropSlot.Card("x", 0, 40),
            new DropSlot.Card("a", 48, 40),
            new DropSlot.Card("y", 96, 40),
        };

        // Above every card's middle: the top.
        Assert.Equal(0, DropSlot.Among(cards, 10, "a"));
        // Past x's middle but above y's: second, once the dragged card itself is left out.
        Assert.Equal(1, DropSlot.Among(cards, 100, "a"));
        // Below everything: the end, which is the column's length without the dragged card.
        Assert.Equal(2, DropSlot.Among(cards, 500, "a"));
        // A card arriving from another cell is not among these, so all three count.
        Assert.Equal(3, DropSlot.Among(cards, 500, "elsewhere"));
    }
}
