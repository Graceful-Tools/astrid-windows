using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// A board column's add field and the project view's composer do what the core's <c>composer</c>
/// rule answers for them (task 6f248704, astrid-core ADEV-943): the <c>boardColumn</c>,
/// <c>project</c> and <c>projectBoardColumn</c> surfaces.
/// </summary>
/// <remarks>
/// The rule runs for real, through the stateless door; only the commands are faked. With no reader
/// known (nothing answers <c>listMembers</c>) each field stays as it was, which is what keeps the
/// older board and project tests honest without a roster.
/// </remarks>
public sealed class BoardAndProjectComposerTests
{
    private static object Members(string listId, string name, string ownerId, string? currentUserId,
        params (string Id, string Role)[] members) => new
    {
        listId,
        name,
        ownerId,
        privacy = "SHARED",
        currentUserId,
        members = members.Select(member => new { userId = member.Id, role = member.Role }).ToArray(),
    };

    private static object Board() => new
    {
        projectId = "p1",
        columns = new[]
        {
            new { id = "doing", name = "Doing", description = string.Empty, kind = "status", total = 0, cards = Array.Empty<object>() },
        },
    };

    // ── The board column ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_board_column_of_your_own_list_adds_and_stays_task_6f248704()
    {
        var core = new FakeCore()
            .AnswerOk("board", Board())
            .AnswerOk("listMembers", Members("l1", "Garden", "me", "me"));
        var view = new BoardViewModel(core);

        await view.LoadAsync("l1");

        Assert.True(view.Columns[0].CanAdd);
        Assert.Equal("inline", view.Composer.Placement);
        Assert.False(view.Composer.OpensCreatedTask);
        Assert.Equal("l1", view.Composer.Defaults.ListId);
    }

    [Fact]
    public async Task A_viewer_seat_gets_no_add_field_on_any_column_task_6f248704()
    {
        var core = new FakeCore()
            .AnswerOk("board", Board())
            .AnswerOk("listMembers", Members("l1", "Garden", "sam", "me", ("me", "viewer")));
        var view = new BoardViewModel(core);

        await view.LoadAsync("l1");

        Assert.False(view.Columns[0].CanAdd);
    }

    [Fact]
    public async Task A_board_with_nobody_known_keeps_its_add_field_task_6f248704()
    {
        var core = new FakeCore().AnswerOk("board", Board());
        var view = new BoardViewModel(core);

        await view.LoadAsync("l1");

        Assert.True(view.Columns[0].CanAdd);
    }

    [Fact]
    public async Task A_refresh_does_not_ask_for_the_roster_again_task_6f248704()
    {
        var core = new FakeCore()
            .AnswerOk("board", Board())
            .AnswerOk("listMembers", Members("l1", "Garden", "sam", "me", ("me", "viewer")))
            .AnswerOk("board", Board());
        var view = new BoardViewModel(core);
        await view.LoadAsync("l1");

        await view.RefreshAsync();

        Assert.Single(core.SentKinds(), kind => kind == "listMembers");
        Assert.False(view.Columns[0].CanAdd);
    }

    // ── The project view's composer ────────────────────────────────────────────────────────────

    private static object Rows(params string[] rowListIds) => new
    {
        projectId = "p1",
        savedListIds = (string[]?)null,
        rowListIds,
        candidateListIds = Array.Empty<string>(),
        canAddRow = true,
        fromCache = false,
    };

    private static object ListView() => new
    {
        viewMode = "list",
        sortBy = "list",
        grouped = true,
        groups = Array.Empty<object>(),
        rows = Array.Empty<object>(),
        isFiltered = false,
    };

    private static FakeCore Project(string defaultListId, params string[] rowListIds) => new FakeCore()
        .AnswerOk("lists", new object[]
        {
            new { id = "web", name = "Web", projectId = "p1" },
            new { id = "ios", name = "iOS", projectId = "p1" },
        })
        .AnswerOk("projectBoardRows", Rows(rowListIds))
        .AnswerOk("projectView", ListView())
        .AnswerOk("projectViewNewTaskList", new { listId = defaultListId });

    [Fact]
    public async Task The_project_picker_offers_only_the_lists_you_may_add_to_task_6f248704()
    {
        var core = Project("web", "web", "ios")
            .AnswerOk("listMembers", Members("web", "Web", "sam", "me", ("me", "viewer")))
            .AnswerOk("listMembers", Members("ios", "iOS", "me", "me"));
        var view = new ProjectBoardViewModel(core);

        await view.LoadAsync("p1");

        Assert.True(view.CanAddTask);
        // One addable list is nothing to choose: no picker, and the task goes there, not to the
        // read-only list the saved view named.
        Assert.False(view.CanPickNewTaskList);
        Assert.Equal("ios", view.NewTaskListId);
    }

    [Fact]
    public async Task A_project_with_two_addable_lists_offers_both_task_6f248704()
    {
        var core = Project("ios", "web", "ios")
            .AnswerOk("listMembers", Members("web", "Web", "me", "me"))
            .AnswerOk("listMembers", Members("ios", "iOS", "me", "me"));
        var view = new ProjectBoardViewModel(core);

        await view.LoadAsync("p1");

        Assert.True(view.CanPickNewTaskList);
        Assert.Equal(["web", "ios"], view.NewTaskListChoices.Select(list => list.Id));
        // The saved view's default still stands when it is one of the choices.
        Assert.Equal("ios", view.NewTaskListId);
    }

    [Fact]
    public async Task A_project_of_read_only_lists_has_no_composer_task_6f248704()
    {
        var core = Project("web", "web", "ios")
            .AnswerOk("listMembers", Members("web", "Web", "sam", "me", ("me", "viewer")))
            .AnswerOk("listMembers", Members("ios", "iOS", "sam", "me", ("me", "viewer")));
        var view = new ProjectBoardViewModel(core);

        await view.LoadAsync("p1");

        Assert.False(view.CanAddTask);
    }
}
