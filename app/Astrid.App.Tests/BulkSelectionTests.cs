using System.Text.Json;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// Bulk edit by extending the selection (task ea9b2075, astrid-core ADEV-696).
/// </summary>
/// <remarks>
/// The selection is the core's: each gesture is asked of the <c>selection</c> rule through the
/// stateless door (the real core, not the fake), and every action on several tasks is one
/// <c>applySelection</c> command, which expands into the single-task writes in the core. These
/// check the shell's half: that a gesture reaches the rule with the rows as displayed, that the
/// detail pane keeps the focused task, and that the existing surfaces act on the whole selection.
/// </remarks>
public sealed class BulkSelectionTests
{
    private static readonly Action<Func<Task>> RunInline = work => work().GetAwaiter().GetResult();

    private static object Window(params string[] titles) => new
    {
        total = titles.Length,
        offset = 0,
        rows = titles.Select((title, index) => new
        {
            id = $"t{index}",
            title,
            completed = false,
            priority = 0,
            due = new { key = "none" },
            leading = new { kind = "unassigned" },
            action = "complete",
            listChips = Array.Empty<object>(),
        }).ToArray(),
    };

    private static async Task<(FakeCore Core, ShellViewModel Shell, ShortcutDispatcher Keys)> Started(
        params string[] titles)
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", new object[] { new { id = "l1", name = "Home" } })
            .AnswerOk("rowsForList", Window(titles))
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false });
        var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        return (core, shell, new ShortcutDispatcher(core, shell));
    }

    private static JsonElement LastSent(FakeCore core, string kind) =>
        JsonDocument.Parse(core.Sent.Last(json => json.Contains($"\"kind\":\"{kind}\""))).RootElement;

    private static string[] Ids(JsonElement array) =>
        array.EnumerateArray().Select(id => id.GetString()!).ToArray();

    [Fact]
    public async Task Shift_click_extends_from_the_anchor_and_the_pane_keeps_the_last_task_ea9b2075()
    {
        var (_, shell, _) = await Started("one", "two", "three", "four");
        shell.Tasks.Selected = shell.Tasks.Rows[0];

        shell.Tasks.ExtendSelectionTo("t2");

        Assert.Equal(["t0", "t1", "t2"], shell.Tasks.SelectedIds);
        Assert.Equal("t2", shell.Tasks.Selected?.Id);
        Assert.True(shell.Tasks.IsSelected("t1"));
        Assert.False(shell.Tasks.IsSelected("t3"));
    }

    [Fact]
    public async Task Ctrl_click_toggles_one_task_in_and_out_ea9b2075()
    {
        var (_, shell, _) = await Started("one", "two", "three");
        shell.Tasks.Selected = shell.Tasks.Rows[0];

        shell.Tasks.ToggleSelection("t2");
        Assert.Equal(["t0", "t2"], shell.Tasks.SelectedIds);

        shell.Tasks.ToggleSelection("t0");
        Assert.Equal(["t2"], shell.Tasks.SelectedIds);
        Assert.Equal("t2", shell.Tasks.Selected?.Id);
    }

    [Fact]
    public async Task Shift_arrow_steps_the_range_and_escape_returns_to_one_ea9b2075()
    {
        var (_, shell, _) = await Started("one", "two", "three");
        shell.Tasks.Selected = shell.Tasks.Rows[0];

        shell.Tasks.StepSelection(down: true);
        shell.Tasks.StepSelection(down: true);
        Assert.Equal(["t0", "t1", "t2"], shell.Tasks.SelectedIds);

        Assert.True(shell.Tasks.ClearSelection());
        Assert.Equal(["t2"], shell.Tasks.SelectedIds);
        Assert.Equal("t2", shell.Tasks.Selected?.Id);
        // Nothing left to clear: escape is not used, so it can do what it did before.
        Assert.False(shell.Tasks.ClearSelection());
    }

    [Fact]
    public async Task A_plain_click_returns_to_one_task_ea9b2075()
    {
        var (_, shell, _) = await Started("one", "two", "three");
        shell.Tasks.Selected = shell.Tasks.Rows[0];
        shell.Tasks.ExtendSelectionTo("t2");

        shell.Tasks.Selected = shell.Tasks.Rows[1];

        Assert.Equal(["t1"], shell.Tasks.SelectedIds);
    }

    [Fact]
    public async Task A_priority_key_changes_every_selected_task_in_one_command_ea9b2075()
    {
        var (core, shell, keys) = await Started("one", "two", "three");
        shell.Tasks.Selected = shell.Tasks.Rows[0];
        shell.Tasks.ExtendSelectionTo("t1");
        core.AnswerOk("resolveShortcut", new { action = "priorityHigh" });
        core.AnswerOk("applySelection", new { applied = new[] { "t0", "t1" }, skipped = Array.Empty<object>(), failed = Array.Empty<object>() });

        Assert.True(await keys.HandleAsync("3", false, false));

        Assert.Equal(2, LastSent(core, "resolveShortcut").GetProperty("selectionCount").GetInt32());
        var sent = LastSent(core, "applySelection");
        Assert.Equal(["t0", "t1"], Ids(sent.GetProperty("taskIds")));
        Assert.Equal("setPriority", sent.GetProperty("action").GetProperty("kind").GetString());
        Assert.Equal(3, sent.GetProperty("action").GetProperty("priority").GetInt32());
        Assert.DoesNotContain(core.SentKinds(), kind => kind == "updateTask");
    }

    [Fact]
    public async Task Delete_asks_once_with_the_count_and_a_no_writes_nothing_ea9b2075()
    {
        var (core, shell, keys) = await Started("one", "two", "three");
        shell.Tasks.Selected = shell.Tasks.Rows[0];
        shell.Tasks.ExtendSelectionTo("t2");
        var asked = new List<int>();
        var answer = false;
        keys.ConfirmDeleteMany = count =>
        {
            asked.Add(count);
            return Task.FromResult(answer);
        };
        core.AnswerOk("resolveShortcut", new { action = "deleteTask" });

        await keys.HandleAsync("#", false, false);
        Assert.Equal([3], asked);
        Assert.DoesNotContain(core.SentKinds(), kind => kind is "applySelection" or "deleteTask");

        answer = true;
        core.AnswerOk("resolveShortcut", new { action = "deleteTask" });
        core.AnswerOk("applySelection", new { applied = new[] { "t0", "t1", "t2" }, skipped = Array.Empty<object>(), failed = Array.Empty<object>() });
        await keys.HandleAsync("#", false, false);

        Assert.Equal([3, 3], asked);
        Assert.Equal("delete", LastSent(core, "applySelection").GetProperty("action").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Skipped_tasks_leave_one_notice_ea9b2075()
    {
        var (core, shell, _) = await Started("one", "two", "three");
        shell.Tasks.Selected = shell.Tasks.Rows[0];
        shell.Tasks.ExtendSelectionTo("t2");
        core.AnswerOk("applySelection", new
        {
            applied = new[] { "t0" },
            skipped = new[] { new { id = "t1", reason = "cannotEdit" }, new { id = "t2", reason = "cannotEdit" } },
            failed = Array.Empty<object>(),
            notice = new { skipped = 2, reasons = new[] { new { reason = "cannotEdit", count = 2 } } },
        });

        await shell.Tasks.ApplyToSelectionAsync(SelectionAction.Complete());

        var notice = Assert.IsType<SelectionNotice>(shell.Tasks.SelectionNotice);
        Assert.Equal(2, notice.Skipped);
        var reason = Assert.Single(notice.Reasons);
        Assert.Equal("cannotEdit", reason.Reason);
        Assert.Equal(2, reason.Count);
    }

    [Fact]
    public async Task One_selected_task_keeps_the_single_task_path_ea9b2075()
    {
        var (core, shell, keys) = await Started("one", "two");
        shell.Tasks.Selected = shell.Tasks.Rows[1];
        core.AnswerOk("resolveShortcut", new { action = "priorityHigh" });
        core.AnswerOk("updateTask", new { id = "t1" });

        await keys.HandleAsync("3", false, false);

        Assert.Equal(1, LastSent(core, "resolveShortcut").GetProperty("selectionCount").GetInt32());
        Assert.DoesNotContain(core.SentKinds(), kind => kind == "applySelection");
    }
}
