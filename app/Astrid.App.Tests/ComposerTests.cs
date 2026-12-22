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
    public async Task A_list_of_your_own_adds_says_the_short_prompt_and_opens_the_new_task_task_1c84c554()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("me", "me"));

        var view = await Open(core);

        Assert.True(view.ComposerCanAdd);
        Assert.Equal("tasks.addTaskShort", view.Composer.Placeholder.Key);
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

        Assert.Equal("tasks.addTaskShort", view.Composer.Placeholder.Key);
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
