using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// Somebody who may add to a list only through its project is offered it, on all three surfaces
/// that ask the core's <c>composer</c> rule (task d93e8509, astrid-core ADEV-1514).
/// </summary>
/// <remarks>
/// The rule runs for real, through the stateless door. It answers from the projects it is sent, so
/// what these hold is that the shell sends them, and says which project each list is in.
/// </remarks>
public sealed class ProjectMemberComposerTests
{
    private static object Members(string listId, string? projectId, params (string Id, string Role)[] members) => new
    {
        listId,
        name = listId,
        ownerId = "sam",
        projectId,
        privacy = "SHARED",
        currentUserId = "me",
        members = members.Select(member => new { userId = member.Id, role = member.Role }).ToArray(),
    };

    /// <summary>The cached projects: p1 with the reader in it as told, and one that is nothing to do with it.</summary>
    private static object Projects(string ownerId = "sam", params (string Id, string Role)[] members) => new object[]
    {
        new { id = "other", name = "Other", ownerId = "me" },
        new
        {
            id = "p1",
            name = "Launch",
            ownerId,
            members = members.Select(member => new { userId = member.Id, role = member.Role }).ToArray(),
        },
    };

    private static object NoRows() => new { total = 0, offset = 0, rows = Array.Empty<object>() };

    private static async Task<TaskListViewModel> OpenList(FakeCore core)
    {
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Garden");
        return view;
    }

    // ── The list's box ─────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("sam", "member")]
    [InlineData("me", null)]
    public async Task A_projects_people_get_the_box_on_a_list_they_have_no_seat_on_task_d93e8509(
        string projectOwner, string? role)
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("l1", "p1"))
            .AnswerOk("projects", role is null ? Projects(projectOwner) : Projects(projectOwner, ("me", role)));

        var view = await OpenList(core);

        Assert.True(view.ComposerCanAdd);
        // Asked again as the task pane opens: the projects have to be kept, not just sent once.
        view.SetComposerWidth(wide: true);
        Assert.True(view.ComposerCanAdd);
        Assert.Single(core.SentKinds(), kind => kind == "projects");
    }

    [Fact]
    public async Task A_read_only_seat_with_no_project_role_still_gets_no_box_task_d93e8509()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("l1", "p1", ("me", "viewer")))
            .AnswerOk("projects", Projects("sam", ("dana", "member")));

        var view = await OpenList(core);

        Assert.False(view.ComposerCanAdd);
    }

    [Fact]
    public async Task A_list_in_no_project_asks_for_no_projects_task_d93e8509()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("l1", null, ("me", "member")));

        var view = await OpenList(core);

        Assert.True(view.ComposerCanAdd);
        Assert.DoesNotContain("projects", core.SentKinds());
    }

    // ── The board column ───────────────────────────────────────────────────────────────────────

    private static async Task<BoardViewModel> OpenBoard(object members, object projects)
    {
        var view = new BoardViewModel(new FakeCore()
            .AnswerOk("board", new
            {
                projectId = "p1",
                columns = new[]
                {
                    new { id = "doing", name = "Doing", description = string.Empty, kind = "status", total = 0, cards = Array.Empty<object>() },
                },
            })
            .AnswerOk("listMembers", members)
            .AnswerOk("projects", projects));
        await view.LoadAsync("l1");
        return view;
    }

    [Fact]
    public async Task A_project_member_gets_the_board_columns_add_field_task_d93e8509()
    {
        var view = await OpenBoard(Members("l1", "p1"), Projects("sam", ("me", "member")));

        Assert.True(view.Columns[0].CanAdd);
    }

    [Fact]
    public async Task A_read_only_seat_with_no_project_role_gets_no_add_field_task_d93e8509()
    {
        var view = await OpenBoard(Members("l1", "p1", ("me", "viewer")), Projects("sam", ("dana", "member")));

        Assert.False(view.Columns[0].CanAdd);
    }

    // ── The project view ───────────────────────────────────────────────────────────────────────

    private static async Task<(ProjectBoardViewModel View, FakeCore Core)> OpenProject(object projects)
    {
        var core = new FakeCore()
            .AnswerOk("lists", new object[]
            {
                new { id = "web", name = "Web", projectId = "p1" },
                new { id = "ios", name = "iOS", projectId = "p1" },
            })
            .AnswerOk("projectBoardRows", new
            {
                projectId = "p1",
                savedListIds = (string[]?)null,
                rowListIds = new[] { "web", "ios" },
                candidateListIds = Array.Empty<string>(),
                canAddRow = true,
                fromCache = false,
            })
            .AnswerOk("projectView", new
            {
                viewMode = "list",
                sortBy = "list",
                grouped = true,
                groups = Array.Empty<object>(),
                rows = Array.Empty<object>(),
                isFiltered = false,
            })
            .AnswerOk("projectViewNewTaskList", new { listId = "web" })
            .AnswerOk("listMembers", Members("web", "p1", ("me", "viewer")))
            .AnswerOk("listMembers", Members("ios", "p1"))
            .AnswerOk("projects", projects);
        var view = new ProjectBoardViewModel(core);
        await view.LoadAsync("p1");
        return (view, core);
    }

    [Fact]
    public async Task A_project_member_may_add_to_each_of_its_lists_task_d93e8509()
    {
        var (view, core) = await OpenProject(Projects("sam", ("me", "member")));

        Assert.True(view.CanAddTask);
        Assert.Equal(["web", "ios"], view.NewTaskListChoices.Select(list => list.Id));
        // Read once for the whole project, not once per list.
        Assert.Single(core.SentKinds(), kind => kind == "projects");
    }

    [Fact]
    public async Task Somebody_outside_the_project_gets_no_composer_task_d93e8509()
    {
        var (view, _) = await OpenProject(Projects("sam", ("dana", "member")));

        Assert.False(view.CanAddTask);
    }
}
