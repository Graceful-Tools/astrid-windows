using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// An empty list says what the core's <c>emptyState</c> rule answers for it (task 414a5c4c,
/// astrid-core ADEV-945), not the one line this shell used to say everywhere.
/// </summary>
/// <remarks>
/// The rule itself runs for real, through the stateless door; only the commands are faked, so
/// these tests hold the shell to asking the right question about the list it has open.
/// </remarks>
public sealed class EmptyStateTests
{
    private static object NoRows() => new { total = 0, offset = 0, rows = Array.Empty<object>() };

    private static object Members(string privacy, string ownerId, params string[] memberIds) => new
    {
        listId = "l1",
        name = "Garden",
        ownerId,
        privacy,
        members = memberIds.Select(id => new { userId = id, role = "member" }).ToArray(),
    };

    private static async Task<TaskListViewModel> Open(FakeCore core, string listId, string name)
    {
        var view = new TaskListViewModel(core);
        await view.OpenAsync(listId, name);
        return view;
    }

    [Fact]
    public async Task My_tasks_says_you_are_all_caught_up_task_414a5c4c()
    {
        var core = new FakeCore().AnswerOk("rowsForList", NoRows());

        var view = await Open(core, "virtual:my-tasks", "My Tasks");

        Assert.Equal("empty.my_tasks", view.EmptyState.MessageKey);
        // A synthesised view has no roster to read.
        Assert.DoesNotContain(core.Sent, json => json.Contains("\"kind\":\"listMembers\""));
    }

    [Fact]
    public async Task A_list_of_one_is_personal_and_the_owner_is_counted_once_task_414a5c4c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("PRIVATE", "me", "me"));

        var view = await Open(core, "l1", "Garden");

        Assert.Equal("empty.personal", view.EmptyState.MessageKey);
    }

    [Fact]
    public async Task A_list_with_someone_else_on_it_is_shared_task_414a5c4c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("SHARED", "me", "sam"));

        var view = await Open(core, "l1", "Garden");

        Assert.Equal("empty.shared", view.EmptyState.MessageKey);
    }

    [Fact]
    public async Task A_public_list_says_so_whoever_is_on_it_task_414a5c4c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("PUBLIC", "me", "sam", "ali"));

        var view = await Open(core, "l1", "Garden");

        Assert.Equal("empty.public", view.EmptyState.MessageKey);
    }

    [Fact]
    public async Task A_list_the_cache_cannot_describe_is_named_task_414a5c4c()
    {
        var core = new FakeCore().AnswerOk("rowsForList", NoRows());

        var view = await Open(core, "l1", "Garden");

        Assert.Equal("empty.default", view.EmptyState.MessageKey);
        Assert.Equal("Garden", view.EmptyState.ListName);
    }
}
