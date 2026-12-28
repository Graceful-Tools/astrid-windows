using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// A list's add-task box does what the core's <c>composer</c> rule answers for it (task 1c84c554,
/// astrid-core ADEV-943), not what the box used to decide for itself.
/// </summary>
/// <remarks>
/// The rule itself runs for real, through the stateless door; only the commands are faked, so
/// these tests hold the shell to asking the right question about the list it has open.
/// </remarks>
public sealed class ComposerTests
{
    private static object NoRows() => new { total = 0, offset = 0, rows = Array.Empty<object>() };

    private static object Members(string ownerId, string? currentUserId, params (string Id, string Role)[] members) => new
    {
        listId = "l1",
        name = "Garden",
        ownerId,
        privacy = "SHARED",
        currentUserId,
        members = members.Select(member => new { userId = member.Id, role = member.Role }).ToArray(),
    };

    private static async Task<TaskListViewModel> Open(FakeCore core, string listId = "l1", string name = "Garden")
    {
        var view = new TaskListViewModel(core);
        await view.OpenAsync(listId, name);
        return view;
    }

    [Fact]
    public async Task A_list_of_your_own_adds_says_the_lists_prompt_and_opens_the_new_task_task_1c84c554()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("me", "me"));

        var view = await Open(core);

        Assert.True(view.ComposerCanAdd);
        Assert.Equal("tasks.addTaskPlaceholder", view.Composer.Placeholder.Key);
        Assert.True(view.Composer.OpensCreatedTask);
        Assert.Equal(["who", "priority", "due"], view.Composer.Rows.Select(row => row.Id));
    }

    [Fact]
    public async Task A_viewer_seat_gets_no_box_task_1c84c554()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("sam", "me", ("me", "viewer")));

        var view = await Open(core);

        Assert.False(view.ComposerCanAdd);
    }

    [Fact]
    public async Task A_member_may_add_task_1c84c554()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("sam", "me", ("me", "member")));

        var view = await Open(core);

        Assert.True(view.ComposerCanAdd);
    }

    [Fact]
    public async Task With_the_task_pane_open_the_prompt_names_the_list_task_1c84c554()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("me", "me"));
        var view = await Open(core);

        view.SetComposerWidth(wide: true);

        Assert.Equal("tasks.addTaskToList", view.Composer.Placeholder.Key);
        Assert.Equal("Garden", view.Composer.Placeholder.ListName);

        view.SetComposerWidth(wide: false);

        Assert.Equal("tasks.addTaskPlaceholder", view.Composer.Placeholder.Key);
    }

    [Fact]
    public async Task With_nobody_known_to_ask_about_the_box_stays_task_1c84c554()
    {
        // No listMembers answer: the cache cannot say who is reading, so the shell does not guess.
        var core = new FakeCore().AnswerOk("rowsForList", NoRows());

        var view = await Open(core);

        Assert.True(view.ComposerCanAdd);
        Assert.Equal(new Composer(), view.Composer);
    }

    [Fact]
    public async Task My_tasks_asks_with_the_reader_the_last_list_named_task_1c84c554()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("sam", "me", ("me", "viewer")))
            .AnswerOk("rowsForList", NoRows());
        var view = await Open(core);
        Assert.False(view.ComposerCanAdd);

        await view.OpenAsync("virtual:my-tasks", "My Tasks");

        // Signed in is all My Tasks asks.
        Assert.True(view.ComposerCanAdd);
        Assert.True(view.Composer.OpensCreatedTask);
    }

    // ── The due row (task 20517fb3) ───────────────────────────────────────────────────────────

    private const string Today = "2026-12-21T00:00:00.000Z";
    private const string Tomorrow = "2026-12-22T00:00:00.000Z";

    private static object DuePicks(string? chosen = null) => new
    {
        isAllDay = true,
        dueDateTime = chosen,
        dates = new[]
        {
            new { titleKey = "tasks.today", dueDateTime = Today, isSelected = chosen == Today },
            new { titleKey = "tasks.tomorrow", dueDateTime = Tomorrow, isSelected = chosen == Tomorrow },
        },
        times = Array.Empty<object>(),
    };

    private static System.Text.Json.JsonElement LastSent(FakeCore core, string kind) =>
        System.Text.Json.JsonDocument.Parse(core.Sent.Last(json =>
            System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("kind").GetString() == kind))
            .RootElement;

    [Fact]
    public async Task The_options_are_drawn_in_the_rules_order_with_its_due_row_task_20517fb3()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("me", "me"));

        var view = await Open(core);

        Assert.Equal(["who", "priority", "due"], view.QuickAddRows);
    }

    [Fact]
    public async Task With_nobody_to_ask_about_the_options_keep_their_order_and_gain_due_task_20517fb3()
    {
        // Found by the UI smoke test: an offline session knows no reader, so the rule is never
        // asked, and a fallback without due drew no due row at all.
        var view = await Open(new FakeCore().AnswerOk("rowsForList", NoRows()));

        Assert.Equal(["priority", "who", "due"], view.QuickAddRows);
    }

    [Fact]
    public async Task The_due_row_offers_the_cores_picks_for_a_task_not_made_yet_task_20517fb3()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("me", "me"))
            .AnswerOk("dueDateOptions", DuePicks());
        var view = await Open(core);

        await view.LoadQuickAddDuePicksAsync();

        Assert.Equal(["tasks.today", "tasks.tomorrow"], view.QuickAddDuePicks.Select(pick => pick.TitleKey));
        // No task exists yet, so none is named; nothing is picked, so no draft either.
        var asked = LastSent(core, "dueDateOptions");
        Assert.False(asked.TryGetProperty("taskId", out _));
        Assert.False(asked.TryGetProperty("draft", out _));
    }

    [Fact]
    public async Task A_due_pick_goes_into_the_task_the_box_makes_and_then_clears_task_20517fb3()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("me", "me"))
            .AnswerOk("dueDateOptions", DuePicks())
            .AnswerOk("dueDateOptions", DuePicks(Tomorrow))
            .AnswerOk("createTask", new { id = "t9", title = "Water the beans" });
        var view = await Open(core);
        await view.LoadQuickAddDuePicksAsync();

        await view.PickQuickAddDueAsync(view.QuickAddDuePicks[1]);

        // The core is asked again with the draft, so the pick reads back as chosen.
        var asked = LastSent(core, "dueDateOptions").GetProperty("draft");
        Assert.Equal(Tomorrow, asked.GetProperty("dueDateTime").GetString());
        Assert.True(asked.GetProperty("isAllDay").GetBoolean());
        Assert.True(view.QuickAddDuePicks[1].IsSelected);
        Assert.True(view.QuickAddHasDue);

        Assert.True(await view.CreateTaskAsync("Water the beans"));

        var made = LastSent(core, "createTask");
        Assert.Equal(Tomorrow, made.GetProperty("dueDateTime").GetString());
        Assert.True(made.GetProperty("isAllDay").GetBoolean());
        // A date chosen for one task is not a mode the box stays in.
        Assert.False(view.QuickAddHasDue);
    }

    [Fact]
    public async Task Taking_the_chosen_pick_again_takes_the_date_off_task_20517fb3()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("me", "me"))
            .AnswerOk("dueDateOptions", DuePicks())
            .AnswerOk("dueDateOptions", DuePicks(Tomorrow))
            .AnswerOk("dueDateOptions", DuePicks())
            .AnswerOk("createTask", new { id = "t9", title = "Water the beans" });
        var view = await Open(core);
        await view.LoadQuickAddDuePicksAsync();
        await view.PickQuickAddDueAsync(view.QuickAddDuePicks[1]);

        await view.PickQuickAddDueAsync(view.QuickAddDuePicks[1]);

        Assert.False(view.QuickAddHasDue);
        Assert.False(LastSent(core, "dueDateOptions").TryGetProperty("draft", out _));
        Assert.True(await view.CreateTaskAsync("Water the beans"));
        Assert.False(LastSent(core, "createTask").TryGetProperty("dueDateTime", out var due)
                     && due.ValueKind == System.Text.Json.JsonValueKind.String);
    }

    [Fact]
    public async Task The_box_remembers_the_task_it_made_task_1c84c554()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("me", "me"))
            .AnswerOk("createTask", new { id = "t9", title = "Water the beans" });
        var view = await Open(core);

        Assert.True(await view.CreateTaskAsync("Water the beans"));

        Assert.Equal("t9", view.LastCreatedTaskId);
    }
}
