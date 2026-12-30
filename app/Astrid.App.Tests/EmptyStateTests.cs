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

    // ── A reader who may not add a task (task 17b42e24, ADEV-1536; core ADEV-1533) ──────────────

    /// <summary>Sam's shared list, read by "me" in the given seat.</summary>
    private static object Seat(string role, string privacy = "SHARED") => new
    {
        listId = "l1",
        name = "Garden",
        ownerId = "sam",
        privacy,
        currentUserId = "me",
        members = new[] { new { userId = "me", role } },
    };

    [Theory]
    [InlineData("SHARED", "viewer", "empty.read_only")]
    [InlineData("SHARED", "member", "empty.shared")]
    [InlineData("PUBLIC", "viewer", "empty.read_only")]
    [InlineData("PUBLIC", "member", "empty.public")]
    public async Task Only_someone_who_may_add_a_task_is_asked_for_one_task_17b42e24(
        string privacy, string role, string words)
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Seat(role, privacy));

        var view = await Open(core, "l1", "Garden");

        Assert.Equal(words, view.EmptyState.MessageKey);
        // One answer decides both: the words never ask for a task without a box to add it in.
        Assert.Equal(words != "empty.read_only", view.ComposerCanAdd);
    }

    [Fact]
    public async Task A_read_only_list_keeps_its_words_when_it_is_read_again_task_17b42e24()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Seat("viewer"))
            .AnswerOk("rowsForList", NoRows());
        var view = await Open(core, "l1", "Garden");

        await view.RefreshAsync();

        Assert.Equal("empty.read_only", view.EmptyState.MessageKey);
    }

    /// <summary>The last list's answer about who may add is not this list's.</summary>
    [Fact]
    public async Task Leaving_a_read_only_list_does_not_take_its_words_along_task_17b42e24()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Seat("viewer"))
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Seat("member"));
        var view = await Open(core, "l1", "Garden");
        var said = new List<string>();
        view.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(TaskListViewModel.EmptyState))
            {
                said.Add(view.EmptyState.MessageKey);
            }
        };

        await view.OpenAsync("l2", "Shed");

        Assert.Equal("empty.shared", view.EmptyState.MessageKey);
        Assert.DoesNotContain("empty.read_only", said);
    }

    // ── Tasks a filter or a search hides (task e0bf2e65, ADEV-1522; core ADEV-1518) ─────────────

    private static object Filtered(int total = 0) =>
        new { total, offset = 0, isFiltered = true, rows = Array.Empty<object>() };

    /// <summary>What the core answers when asked for the ids alone.</summary>
    private static object Held(int total) => new { total, offset = 0, ids = Array.Empty<string>() };

    private static IEnumerable<string> RowQuestions(FakeCore core) =>
        core.Sent.Where(json => json.Contains("\"kind\":\"rowsForList\""));

    [Fact]
    public async Task A_filter_that_hides_every_task_says_no_matching_tasks_task_e0bf2e65()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Filtered())
            .AnswerOk("rowsForList", Held(3))
            .AnswerOk("listMembers", Members("PRIVATE", "me", "me"));

        var view = await Open(core, "l1", "Garden");

        Assert.True(view.IsEmpty);
        Assert.Equal("empty.filtered", view.EmptyState.MessageKey);
        // Asked as the same list with nothing narrowing it, and for no rows: only how many.
        var asked = RowQuestions(core).Last();
        Assert.Contains("\"list\":{\"id\":\"l1\"}", asked);
        Assert.Contains("\"idsOnly\":true", asked);
    }

    [Fact]
    public async Task An_empty_list_with_a_filter_on_keeps_its_own_words_task_e0bf2e65()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Filtered())
            .AnswerOk("rowsForList", Held(0))
            .AnswerOk("listMembers", Members("PRIVATE", "me", "me"));

        var view = await Open(core, "l1", "Garden");

        Assert.Equal("empty.personal", view.EmptyState.MessageKey);
    }

    [Fact]
    public async Task An_empty_list_with_no_filter_asks_nothing_more_task_e0bf2e65()
    {
        var core = new FakeCore().AnswerOk("rowsForList", NoRows());

        await Open(core, "l1", "Garden");

        Assert.Single(RowQuestions(core));
    }

    [Fact]
    public async Task A_filter_that_hides_all_of_my_tasks_says_no_matching_tasks_task_e0bf2e65()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Filtered())
            .AnswerOk("rowsForList", Held(2));

        var view = await Open(core, "virtual:my-tasks", "My Tasks");

        Assert.Equal("empty.filtered", view.EmptyState.MessageKey);
        Assert.Contains("\"myTasks\":{}", RowQuestions(core).Last());
    }

    /// <summary>
    /// My Tasks' window counts its priority filter since core ADEV-1523, so an unfiltered one is
    /// taken at its word like any list, and is not asked about a second time.
    /// </summary>
    [Fact]
    public async Task An_empty_my_tasks_with_no_filter_asks_nothing_more_task_6facfcbf()
    {
        var core = new FakeCore().AnswerOk("rowsForList", NoRows());

        await Open(core, "virtual:my-tasks", "My Tasks");

        Assert.Single(RowQuestions(core));
    }

    /// <summary>
    /// Over the real core: with only a priority filter on, My Tasks' rows say they are filtered,
    /// which is what tints the Filters button before its sheet is ever opened (core ADEV-1523).
    /// </summary>
    [Fact]
    public async Task The_real_core_says_my_tasks_is_filtered_by_priority_alone_task_6facfcbf()
    {
        using var client = AstridClient.Start(":memory:", "https://nowhere.invalid");
        var view = new TaskListViewModel(client);
        await view.OpenAsync("virtual:my-tasks", "My Tasks");
        Assert.False(view.IsFiltered);

        // The account is not reachable here; the choice is kept on this machine either way.
        await view.SetFilterAsync("filterPriority", "3");

        // A second view reads the rows alone, as a fresh launch does: no filter sheet is loaded.
        var opened = new TaskListViewModel(client);
        await opened.OpenAsync("virtual:my-tasks", "My Tasks");
        Assert.True(opened.IsFiltered);
    }

    [Fact]
    public async Task A_search_that_finds_nothing_says_so_and_clearing_it_gives_the_list_back_task_e0bf2e65()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("listMembers", Members("PRIVATE", "me", "me"))
            .AnswerOk("searchTasks", NoRows())
            .AnswerOk("rowsForList", NoRows());
        var view = await Open(core, "l1", "Garden");

        await view.SearchAsync("zebra");
        Assert.Equal("empty.filtered", view.EmptyState.MessageKey);

        await view.SearchAsync(string.Empty);
        Assert.Equal("empty.personal", view.EmptyState.MessageKey);
    }

    /// <summary>The words are right before the list says it is empty, so the wrong ones never flash.</summary>
    [Fact]
    public async Task The_words_change_before_the_list_shows_as_empty_task_e0bf2e65()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", new { total = 0, offset = 0, rows = Array.Empty<object>() })
            .AnswerOk("listMembers", Members("PRIVATE", "me", "me"))
            .AnswerOk("rowsForList", Filtered())
            .AnswerOk("rowsForList", Held(1));
        var view = await Open(core, "l1", "Garden");
        var said = new List<string>();
        view.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(TaskListViewModel.IsEmpty))
            {
                said.Add(view.EmptyState.MessageKey);
            }
        };

        await view.RefreshAsync();

        Assert.Equal(["empty.filtered"], said);
    }

    /// <summary>
    /// The same story over the real core, offline: a filter that matches nothing, the same filter on
    /// a list with no tasks, a finished task the filter is not what hides, and the filter taken off.
    /// </summary>
    [Fact]
    public async Task The_real_core_tells_hidden_tasks_from_none_task_e0bf2e65()
    {
        using var client = AstridClient.Start(":memory:", "https://nowhere.invalid");
        async Task<string> NewList(string name) =>
            (await client.CallAsync(Commands.CreateList(name))).Value.GetProperty("id").GetString()!;
        var garden = await NewList("Garden");
        var shed = await NewList("Shed");
        Assert.True((await client.CallAsync(Commands.CreateTask("Buy milk", [garden]))).Ok);
        var view = new TaskListViewModel(client);

        await view.OpenAsync(shed, "Shed");
        Assert.True(await view.SetFilterAsync("filterDueDate", "today"));
        Assert.True(view.IsEmpty);
        Assert.NotEqual("empty.filtered", view.EmptyState.MessageKey);

        await view.OpenAsync(garden, "Garden");
        Assert.Single(view.Rows);
        Assert.True(await view.SetFilterAsync("filterDueDate", "today"));
        Assert.True(view.IsEmpty);
        Assert.Equal("empty.filtered", view.EmptyState.MessageKey);

        await view.OpenAsync(shed, "Shed");
        Assert.NotEqual("empty.filtered", view.EmptyState.MessageKey);

        await view.SearchAsync("zebra");
        Assert.True(view.IsEmpty);
        Assert.Equal("empty.filtered", view.EmptyState.MessageKey);
    }
}
