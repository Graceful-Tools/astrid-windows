using System.Xml.Linq;
using Astrid.App.ViewModels;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// A project with no tasks says what the core's <c>emptyState</c> rule answers for it, instead of
/// drawing empty sections (task 2a34590c, ADEV-1538; astrid-core ADEV-945).
/// </summary>
/// <remarks>
/// The rules run for real, through the stateless door; only the commands are faked, so these hold
/// the shell to asking the right question about the project it has open.
/// </remarks>
public sealed class EmptyProjectTests
{
    private static object Row(string id) => new
    {
        id,
        title = id,
        due = new { key = "none" },
        leading = new { kind = "unassigned" },
        action = "openPicker",
        listChips = Array.Empty<object>(),
    };

    private static object Project(bool filtered = false, string viewMode = "list", params string[] taskIds) => new
    {
        viewMode,
        sortBy = "list",
        grouped = viewMode == "list",
        groups = new[] { new { listId = viewMode == "list" ? "web" : null, taskIds, columns = Array.Empty<object>() } },
        rows = taskIds.Select(Row).ToArray(),
        isFiltered = filtered,
    };

    private static object Rows(params string[] listIds) => new
    {
        projectId = "p1",
        savedListIds = (string[]?)null,
        rowListIds = listIds,
        candidateListIds = Array.Empty<string>(),
        canAddRow = true,
        fromCache = false,
    };

    private static object Seat(string listId, string role) => new
    {
        listId,
        name = listId,
        ownerId = "sam",
        privacy = "SHARED",
        currentUserId = "me",
        members = new[] { new { userId = "me", role } },
    };

    private static object Held(int total) => new { total, offset = 0, ids = Array.Empty<string>() };

    /// <summary>A project of two lists, both of which the reader has the given seat on.</summary>
    private static FakeCore Core(object view, string role = "member") => new FakeCore()
        .AnswerOk("lists", new object[]
        {
            new { id = "web", name = "Web", projectId = "p1" },
            new { id = "ios", name = "iOS", projectId = "p1" },
        })
        .AnswerOk("projectBoardRows", Rows("web", "ios"))
        .AnswerOk("projectView", view)
        .AnswerOk("projectViewNewTaskList", new { listId = "web" })
        .AnswerOk("listMembers", Seat("web", role))
        .AnswerOk("listMembers", Seat("ios", role));

    private static async Task<ProjectBoardViewModel> Open(FakeCore core)
    {
        var view = new ProjectBoardViewModel(core);
        await view.LoadAsync("p1");
        return view;
    }

    [Theory]
    [InlineData("member", "empty.project")]
    [InlineData("viewer", "empty.read_only")]
    public async Task An_empty_project_asks_for_a_task_only_from_someone_who_may_add_one_task_2a34590c(
        string role, string words)
    {
        var view = await Open(Core(Project(), role));

        Assert.True(view.ShowsEmptyState);
        Assert.False(view.ShowsSections, "the empty sections are not drawn behind the words");
        Assert.Equal(words, view.EmptyState.MessageKey);
        // One answer decides both: the words never ask for a task without a box to add it in.
        Assert.Equal(role == "member", view.CanAddTask);
    }

    /// <summary>Who may add is known before anything is said, so the wrong words never flash.</summary>
    [Fact]
    public async Task A_read_only_person_is_never_asked_first_task_2a34590c()
    {
        var view = new ProjectBoardViewModel(Core(Project(), "viewer"));
        var said = new List<string>();
        view.PropertyChanged += (_, _) =>
        {
            if (view.ShowsEmptyState)
            {
                said.Add(view.EmptyState.MessageKey);
            }
        };

        await view.LoadAsync("p1");

        Assert.NotEmpty(said);
        Assert.All(said, words => Assert.Equal("empty.read_only", words));
    }

    [Fact]
    public async Task A_project_with_no_lists_says_so_task_2a34590c()
    {
        var view = await Open(new FakeCore()
            .AnswerOk("lists", Array.Empty<object>())
            .AnswerOk("projectBoardRows", Rows())
            .AnswerOk("projectView", Project()));

        Assert.True(view.ShowsEmptyState);
        Assert.Equal("empty.no_lists", view.EmptyState.MessageKey);
    }

    /// <summary>A board emptied on purpose has no row lists, and its project still has its lists.</summary>
    [Fact]
    public async Task A_project_with_no_rows_chosen_is_not_told_it_has_no_lists_task_2a34590c()
    {
        var view = await Open(new FakeCore()
            .AnswerOk("lists", new object[] { new { id = "web", name = "Web", projectId = "p1" } })
            .AnswerOk("projectBoardRows", Rows())
            .AnswerOk("projectView", Project()));

        Assert.Equal("empty.project", view.EmptyState.MessageKey);
    }

    [Theory]
    [InlineData("member")]
    [InlineData("viewer")]
    public async Task A_filter_that_hides_every_task_says_no_matching_tasks_task_2a34590c(string role)
    {
        var core = Core(Project(filtered: true), role)
            .AnswerOk("rowsForList", Held(0))
            .AnswerOk("rowsForList", Held(2));

        var view = await Open(core);

        Assert.True(view.ShowsEmptyState);
        Assert.Equal("empty.filtered", view.EmptyState.MessageKey);
        // Each list is asked how many it has with nothing narrowing it, until one has some.
        var asked = core.Sent.Where(json => json.Contains("\"kind\":\"rowsForList\"")).ToList();
        Assert.Equal(2, asked.Count);
        Assert.Contains("\"list\":{\"id\":\"web\"}", asked[0]);
        Assert.Contains("\"list\":{\"id\":\"ios\"}", asked[1]);
    }

    [Fact]
    public async Task An_empty_project_with_a_filter_on_keeps_its_own_words_task_2a34590c()
    {
        var view = await Open(Core(Project(filtered: true))
            .AnswerOk("rowsForList", Held(0))
            .AnswerOk("rowsForList", Held(0)));

        Assert.Equal("empty.project", view.EmptyState.MessageKey);
    }

    [Fact]
    public async Task An_empty_project_with_no_filter_asks_nothing_more_task_2a34590c()
    {
        var core = Core(Project());

        await Open(core);

        Assert.DoesNotContain("rowsForList", core.SentKinds());
    }

    [Fact]
    public async Task The_words_go_when_a_task_arrives_and_come_back_when_it_leaves_task_2a34590c()
    {
        var core = Core(Project())
            .AnswerOk("projectBoardRows", Rows("web", "ios"))
            .AnswerOk("projectView", Project(taskIds: "a"))
            .AnswerOk("projectBoardRows", Rows("web", "ios"))
            .AnswerOk("projectView", Project());
        var view = await Open(core);
        var raised = new List<string?>();
        view.PropertyChanged += (_, change) => raised.Add(change.PropertyName);

        await view.RefreshAsync();
        Assert.False(view.ShowsEmptyState);
        Assert.True(view.ShowsSections);
        Assert.Contains(nameof(ProjectBoardViewModel.ShowsEmptyState), raised);
        Assert.Contains(nameof(ProjectBoardViewModel.ShowsSections), raised);

        await view.RefreshAsync();
        Assert.True(view.ShowsEmptyState);
        Assert.Equal("empty.project", view.EmptyState.MessageKey);
    }

    /// <summary>The board has its own two notices, and they stay as they are.</summary>
    [Fact]
    public async Task The_board_view_does_not_take_the_list_views_words_task_2a34590c()
    {
        var view = await Open(Core(Project(viewMode: "board")));

        Assert.True(view.IsBoardMode);
        Assert.False(view.ShowsEmptyState);
        Assert.False(view.ShowsSections);
    }

    /// <summary>The character and the bubble are drawn in one file, which both views use.</summary>
    [Fact]
    public void A_list_and_a_project_share_one_empty_state_task_2a34590c()
    {
        static List<XElement> Elements(string view) =>
            XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", view)).Descendants().ToList();

        foreach (var view in new[] { "TaskRowsView.xaml", "ProjectBoardView.xaml" })
        {
            Assert.Single(Elements(view), element => element.Name.LocalName == "EmptyStateView");
            Assert.DoesNotContain(Elements(view), element => element.Name.LocalName == "Polygon");
        }
        Assert.Contains(Elements("EmptyStateView.xaml"), element => element.Name.LocalName == "Polygon");
    }
}
