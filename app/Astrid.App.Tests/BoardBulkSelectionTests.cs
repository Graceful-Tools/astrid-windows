using System.Text.Json;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// Bulk edit on a board column (task be3cfde9, the board half of ADEV-696 after ea9b2075).
/// </summary>
/// <remarks>
/// The same selection the list has, asked of the same core rule: a Shift range stays in the card's
/// own column (<c>displayed</c>), while a Ctrl toggle may reach any card on the board
/// (<c>visible</c>). A move of several cards is one <c>applySelection</c> with
/// <c>moveToColumn</c>, never one <c>moveTaskToColumn</c> per card.
/// </remarks>
public sealed class BoardBulkSelectionTests
{
    private static readonly Action<Func<Task>> RunInline = work => work().GetAwaiter().GetResult();

    private static object Column(string id, string name, string kind, params string[] cards) => new
    {
        id,
        name,
        description = string.Empty,
        kind,
        total = cards.Length,
        emptyMessageKey = "board.empty",
        cards = cards.Select((title, index) => new
        {
            id = $"{id}-{index}",
            title,
            completed = false,
            priority = 0,
            due = new { key = "none" },
            leading = new { kind = "unassigned" },
            action = "openPicker",
            listChips = Array.Empty<object>(),
        }).ToArray(),
    };

    private static object TheBoard() => new
    {
        projectId = "p1",
        columns = new[]
        {
            Column("waiting", "Waiting", "status", "parked"),
            Column("ready", "Ready", "status", "one", "two", "three"),
            Column("doing", "Doing", "status", "busy"),
        },
    };

    private static object Applied(params string[] ids) => new
    {
        applied = ids,
        skipped = Array.Empty<object>(),
        failed = Array.Empty<object>(),
    };

    private static async Task<(FakeCore Core, BoardViewModel Board)> Loaded()
    {
        var core = new FakeCore().AnswerOk("board", TheBoard());
        var board = new BoardViewModel(core);
        await board.LoadAsync("l1");
        return (core, board);
    }

    private static JsonElement LastSent(FakeCore core, string kind) =>
        JsonDocument.Parse(core.Sent.Last(json => json.Contains($"\"kind\":\"{kind}\""))).RootElement;

    private static string[] Ids(JsonElement array) =>
        array.EnumerateArray().Select(id => id.GetString()!).ToArray();

    [Fact]
    public async Task Shift_click_extends_within_the_cards_column_be3cfde9()
    {
        var (_, board) = await Loaded();
        board.SelectCard("ready-0");

        board.ExtendSelectionTo("ready-2");

        Assert.Equal(["ready-0", "ready-1", "ready-2"], board.SelectedIds);
        Assert.Equal("ready-2", board.FocusedCardId);
        Assert.True(board.IsSelected("ready-1"));
        Assert.False(board.IsSelected("doing-0"));
    }

    [Fact]
    public async Task Ctrl_click_may_reach_a_card_in_another_column_be3cfde9()
    {
        var (_, board) = await Loaded();
        board.SelectCard("ready-0");

        board.ToggleSelection("doing-0");
        Assert.Equal(["ready-0", "doing-0"], board.SelectedIds);

        board.ToggleSelection("ready-0");
        Assert.Equal(["doing-0"], board.SelectedIds);
        Assert.Equal("doing-0", board.FocusedCardId);
    }

    [Fact]
    public async Task Escape_and_a_plain_click_return_to_one_card_be3cfde9()
    {
        var (_, board) = await Loaded();
        board.SelectCard("ready-0");
        board.ExtendSelectionTo("ready-2");

        Assert.True(board.ClearSelection());
        Assert.Equal(["ready-2"], board.SelectedIds);
        Assert.False(board.ClearSelection());

        board.ExtendSelectionTo("ready-0");
        board.SelectCard("doing-0");
        Assert.Equal(["doing-0"], board.SelectedIds);
    }

    [Fact]
    public async Task Moving_the_selection_is_one_command_for_every_card_be3cfde9()
    {
        var (core, board) = await Loaded();
        board.SelectCard("ready-0");
        board.ExtendSelectionTo("ready-1");
        core.AnswerOk("applySelection", Applied("ready-0", "ready-1"));
        var loadsBefore = core.SentKinds().Count(kind => kind == "board");

        await board.MoveSelectionAsync("doing");

        var sent = LastSent(core, "applySelection");
        Assert.Equal(["ready-0", "ready-1"], Ids(sent.GetProperty("taskIds")));
        var action = sent.GetProperty("action");
        Assert.Equal("moveToColumn", action.GetProperty("kind").GetString());
        Assert.Equal("doing", action.GetProperty("columnId").GetString());
        Assert.False(action.TryGetProperty("waiting", out _));
        Assert.DoesNotContain(core.SentKinds(), kind => kind == "moveTaskToColumn");
        // The board is re-read: only the core knows where each card landed.
        Assert.True(core.SentKinds().Count(kind => kind == "board") > loadsBefore);
    }

    [Fact]
    public async Task Moving_the_selection_into_Waiting_says_so_and_skips_leave_one_notice_be3cfde9()
    {
        var (core, board) = await Loaded();
        board.SelectCard("ready-0");
        board.ExtendSelectionTo("ready-1");
        core.AnswerOk("applySelection", new
        {
            applied = Array.Empty<string>(),
            skipped = new[]
            {
                new { id = "ready-0", reason = "needsWaitCondition" },
                new { id = "ready-1", reason = "needsWaitCondition" },
            },
            failed = Array.Empty<object>(),
            notice = new { skipped = 2, reasons = new[] { new { reason = "needsWaitCondition", count = 2 } } },
        });

        await board.MoveSelectionAsync("waiting");

        var action = LastSent(core, "applySelection").GetProperty("action");
        Assert.True(action.GetProperty("waiting").GetBoolean());
        var notice = Assert.IsType<SelectionNotice>(board.SelectionNotice);
        Assert.Equal(2, notice.Skipped);
        // Asked for nothing: a skipped task in a bulk move is a notice, not a dialog per card.
        Assert.Null(board.WaitPrompt);
    }

    [Fact]
    public async Task A_card_outside_the_selection_moves_alone_be3cfde9()
    {
        var (core, board) = await Loaded();
        board.SelectCard("ready-0");
        board.ExtendSelectionTo("ready-1");
        core.AnswerOk("moveTaskToColumn", new { id = "doing-0" });

        await board.MoveCardAsync("doing-0", "ready");

        Assert.DoesNotContain(core.SentKinds(), kind => kind == "applySelection");
        Assert.Equal("doing-0", LastSent(core, "moveTaskToColumn").GetProperty("taskId").GetString());
    }

    [Fact]
    public async Task A_card_inside_the_selection_takes_the_selection_with_it_be3cfde9()
    {
        var (core, board) = await Loaded();
        board.SelectCard("ready-0");
        board.ToggleSelection("doing-0");
        core.AnswerOk("applySelection", Applied("ready-0", "doing-0"));

        await board.MoveCardAsync("doing-0", "ready");

        Assert.Equal(["ready-0", "doing-0"], Ids(LastSent(core, "applySelection").GetProperty("taskIds")));
        Assert.DoesNotContain(core.SentKinds(), kind => kind == "moveTaskToColumn");
    }

    [Fact]
    public async Task A_priority_key_on_the_board_changes_every_selected_card_be3cfde9()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", new object[] { new { id = "l1", name = "Home" } })
            .AnswerOk("rowsForList", new { total = 0, offset = 0, rows = Array.Empty<object>() })
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false })
            .AnswerOk("board", TheBoard());
        var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowBoardAsync(true);
        var keys = new ShortcutDispatcher(core, shell);
        shell.Board.SelectCard("ready-0");
        shell.Board.ExtendSelectionTo("ready-2");
        core.AnswerOk("resolveShortcut", new { action = "priorityHigh" });
        core.AnswerOk("applySelection", Applied("ready-0", "ready-1", "ready-2"));

        Assert.True(await keys.HandleAsync("3", false, false));

        var asked = LastSent(core, "resolveShortcut");
        Assert.True(asked.GetProperty("hasSelection").GetBoolean());
        Assert.Equal(3, asked.GetProperty("selectionCount").GetInt32());
        var sent = LastSent(core, "applySelection");
        Assert.Equal(["ready-0", "ready-1", "ready-2"], Ids(sent.GetProperty("taskIds")));
        Assert.Equal("setPriority", sent.GetProperty("action").GetProperty("kind").GetString());
        Assert.Equal(3, sent.GetProperty("action").GetProperty("priority").GetInt32());
    }
}
