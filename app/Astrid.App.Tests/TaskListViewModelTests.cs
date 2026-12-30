using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// What the list view does, and — more usefully — what it declines to decide.
/// </summary>
public sealed class TaskListViewModelTests
{
    /// <summary>
    /// Just the row requests. Opening a list also asks what quick-add would make (task 8aa5732c),
    /// so a test about paging has to say which of the two it means.
    /// </summary>
    private static IReadOnlyList<string> Windows(FakeCore core) => core.Sent
        .Where(json => json.Contains("\"kind\":\"rowsForList\""))
        .ToList();

    private static object Window(int total, params string[] titles) => Window("auto", total, titles);

    private static object Window(string sortBy, int total, params string[] titles) => new
    {
        total,
        offset = 0,
        sortBy,
        rows = titles.Select((title, index) => new
        {
            id = $"t{index}",
            title,
            completed = false,
            priority = 0,
            due = new { key = "none" },
            isOverdue = false,
            leading = new { kind = "unassigned" },
            action = "complete",
            depth = 0,
            isPending = false,
            isPrivate = false,
            isRepeating = false,
            hasDescription = false,
            commentCount = 0,
            attachmentCount = 0,
            subtaskCount = 0,
            listChips = Array.Empty<object>(),
            statusRole = (string?)null,
        }).ToArray(),
    };

    /// <summary>
    /// A list row does not draw the task id, and still offers to copy it (task 99da12e0).
    /// </summary>
    /// <remarks>
    /// Windows drew the id whenever the task had one, so every personal list printed a key naming a
    /// board the reader has never seen. Which surfaces draw it is
    /// <c>astrid_core::rows::identifier</c>; the row carries the answer and the markup binds it. The
    /// id itself still arrives, because "Copy task id" needs it on the rows that hide it.
    /// </remarks>
    [Fact]
    public async Task A_list_row_carries_the_id_without_drawing_it_task_99da12e0()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", new
            {
                total = 1,
                offset = 0,
                rows = new[]
                {
                    new
                    {
                        id = "t0", title = "Bake bread", identifier = "AWTD-1007",
                        showsIdentifier = false, offersCopyIdentifier = true,
                        completed = false, priority = 0,
                        due = new { key = "none" }, isOverdue = false,
                        leading = new { kind = "checkbox" }, action = "complete", depth = 0,
                        isPending = false, isPrivate = false, isRepeating = false,
                        hasDescription = false, commentCount = 0, attachmentCount = 0,
                        subtaskCount = 0, listChips = Array.Empty<object>(),
                        statusRole = (string?)null,
                    },
                },
            });
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        var row = Assert.Single(view.Rows);
        Assert.Equal("AWTD-1007", row.Identifier);
        Assert.False(row.ShowsIdentifier);
        Assert.True(row.OffersCopyIdentifier);
    }

    /// <summary>
    /// A task in a public list the reader cannot edit draws the copy control and copies on the
    /// tap, rather than completing (task f6bc59e8). The core decided; the row only carries it.
    /// </summary>
    [Fact]
    public async Task A_row_the_reader_can_only_copy_copies_rather_than_completes_task_f6bc59e8()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", new
            {
                total = 1,
                offset = 0,
                rows = new[]
                {
                    new
                    {
                        id = "t0", title = "Bake bread", completed = false, priority = 0,
                        due = new { key = "none" }, isOverdue = false,
                        leading = new { kind = "copy" }, action = "copy", depth = 0,
                        isPending = false, isPrivate = false, isRepeating = false,
                        hasDescription = false, commentCount = 0, attachmentCount = 0,
                        subtaskCount = 0, listChips = Array.Empty<object>(),
                        statusRole = (string?)null,
                    },
                },
            })
            .AnswerOk("copyTask", new { id = "t9", title = "Bake bread" });
        var view = new TaskListViewModel(core);
        await view.OpenAsync("pub", "Recipes");

        var row = Assert.Single(view.Rows);
        Assert.True(row.IsCopyOnly);
        Assert.True(row.LeadingIsCopy);
        Assert.False(row.LeadingIsSquare);
        Assert.Equal("action_name.copy", row.LeadingActionKey);

        Assert.True(await view.CopyAsync("t0"));

        var copy = Assert.Single(core.Sent, json => json.Contains("\"kind\":\"copyTask\""));
        Assert.Contains("\"taskId\":\"t0\"", copy);
        Assert.DoesNotContain("targetListId", copy);
        Assert.Contains("\"includeComments\":false", copy);
        Assert.DoesNotContain("completeTask", core.SentKinds());
    }

    [Fact]
    public async Task Opening_a_list_shows_the_rows_the_core_returned()
    {
        var core = new FakeCore().AnswerOk("rowsForList", Window(2, "Buy milk", "Water plants"));
        var view = new TaskListViewModel(core);

        await view.OpenAsync("l1", "Home");

        Assert.Equal(2, view.Rows.Count);
        Assert.Equal("Buy milk", view.Rows[0].Title);
        Assert.Equal("Home", view.ListName);
        Assert.False(view.IsEmpty);
    }

    /// <summary>
    /// The window, not the account. A list of ten thousand has to cross the boundary as the rows on
    /// screen.
    /// </summary>
    [Fact]
    public async Task It_asks_for_a_window_rather_than_everything()
    {
        var core = new FakeCore().AnswerOk("rowsForList", Window(10_000, "Buy milk"));
        var view = new TaskListViewModel(core);

        await view.OpenAsync("l1", "Home");

        var asked = Assert.Single(Windows(core));
        Assert.Contains($"\"limit\":{TaskListViewModel.PageSize}", asked);
        Assert.Contains("\"offset\":0", asked);
        Assert.Equal(10_000, view.Total);
    }

    [Fact]
    public async Task Scrolling_on_asks_for_the_next_window()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(3, "one"))
            .AnswerOk("rowsForList", Window(3, "two"));
        var view = new TaskListViewModel(core);

        await view.OpenAsync("l1", "Home");
        await view.LoadMoreAsync();

        Assert.Equal(2, Windows(core).Count);
        Assert.Contains("\"offset\":1", Windows(core)[1]);
    }

    /// <summary>Nothing left to fetch means no request at all.</summary>
    [Fact]
    public async Task It_stops_asking_once_every_row_is_loaded()
    {
        var core = new FakeCore().AnswerOk("rowsForList", Window(1, "only one"));
        var view = new TaskListViewModel(core);

        await view.OpenAsync("l1", "Home");
        await view.LoadMoreAsync();

        Assert.Single(Windows(core));
    }

    /// <summary>
    /// Completing goes through <c>completeTask</c> and never through an update. A repeating task
    /// rolls forward instead of finishing, and only that command does it.
    /// </summary>
    [Fact]
    public async Task Completing_a_row_uses_the_command_that_rolls_repeating_tasks_over()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Water plants"))
            .AnswerOk("completeTask", new { id = "t0" })
            .AnswerOk("rowsForList", Window(1, "Water plants"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        await view.SetCompletedAsync("t0", true);

        Assert.Contains("completeTask", core.SentKinds());
        Assert.DoesNotContain("updateTask", core.SentKinds());
    }

    /// <summary>
    /// The checkbox fills on the click, before the core has answered. The re-read that follows
    /// is what makes that honest — a repeating task rolls forward rather than finishing.
    /// </summary>
    [Fact]
    public async Task Completing_a_row_flips_it_before_the_core_answers()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Water plants"))
            .AnswerOk("completeTask", new { id = "t0" })
            .AnswerOk("rowsForList", Window(1, "Water plants"))
            .Hold("completeTask");
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        var completing = view.SetCompletedAsync("t0", true);
        Assert.True(view.Rows[0].Completed, "flipped on the click, not on the answer");

        core.Release("completeTask");
        Assert.True(await completing);
    }

    /// <summary>A refusal puts the row back the way it was, so the screen never claims a change the core declined.</summary>
    [Fact]
    public async Task A_refused_completion_flips_the_row_back()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Water plants"))
            .AnswerFailure("completeTask", AstridFailureKind.Refused, "not yours");
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        Assert.False(await view.SetCompletedAsync("t0", true));

        Assert.False(view.Rows[0].Completed);
        Assert.NotNull(view.ErrorMessage);
    }

    /// <summary>The same for priority: the square recolours on the click.</summary>
    [Fact]
    public async Task Changing_priority_flips_the_row_before_the_core_answers()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Water plants"))
            .AnswerOk("updateTask", new { id = "t0" })
            .AnswerOk("rowsForList", Window(1, "Water plants"))
            .Hold("updateTask");
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        var changing = view.SetPriorityAsync("t0", 3);
        Assert.Equal(3, view.Rows[0].Priority);

        core.Release("updateTask");
        Assert.True(await changing);
    }

    /// <summary>
    /// Offline is not an error. The write is in the Outbox and will go; showing a red message is
    /// how a working offline app comes to look broken.
    /// </summary>
    [Fact]
    public async Task A_write_that_has_not_reached_the_server_is_not_reported_as_a_failure()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerFailure("createTask", AstridFailureKind.Offline, "no network");
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        await view.CreateTaskAsync("Buy milk");

        Assert.Null(view.ErrorMessage);
        Assert.False(view.NeedsSignIn);
    }

    /// <summary>
    /// The add box says where its title came from, so the core can read <c>#list</c> tags out of
    /// it when the account has smart parsing on — the shell sends the title as typed and decides
    /// nothing about it (task 6ac2639a).
    /// </summary>
    [Fact]
    public async Task The_add_box_marks_its_title_as_quick_add_task_6ac2639a()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerOk("createTask", new { id = "t1", title = "Pushups" })
            .AnswerOk("rowsForList", Window(1, "Pushups"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        Assert.True(await view.CreateTaskAsync("Pushups #health"));

        Assert.Contains(core.Sent, json =>
            json.Contains("\"kind\":\"createTask\"")
            && json.Contains("\"title\":\"Pushups #health\"")
            && json.Contains("\"quickAdd\":true"));
    }

    /// <summary>
    /// Adding a task says so, with the title the core made of it — the one that ends up on the
    /// row — and the notice can be taken down again (task 79d4604c). A failed add says nothing
    /// of the kind.
    /// </summary>
    [Fact]
    public async Task Adding_a_task_says_so_with_the_title_the_core_made_task_79d4604c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerOk("createTask", new { id = "t1", title = "Pushups" })
            .AnswerOk("rowsForList", Window(1, "Pushups"))
            .AnswerFailure("createTask", AstridFailureKind.Refused, "not yours");
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        Assert.False(view.HasCreatedNotice);

        Assert.True(await view.CreateTaskAsync("Pushups #health"));
        Assert.Equal("Pushups", view.LastCreatedTitle);
        Assert.True(view.HasCreatedNotice);

        view.ClearCreatedNotice();
        Assert.False(view.HasCreatedNotice);

        Assert.False(await view.CreateTaskAsync("Nope"));
        Assert.False(view.HasCreatedNotice);
    }

    [Fact]
    public async Task A_refusal_is_reported()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerFailure("createTask", AstridFailureKind.Refused, "not yours");
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        await view.CreateTaskAsync("Buy milk");

        Assert.Equal("not yours", view.ErrorMessage);
    }

    [Fact]
    public async Task An_expired_session_asks_for_a_sign_in_rather_than_showing_an_error()
    {
        var core = new FakeCore().AnswerFailure("rowsForList", AstridFailureKind.Unauthorized);
        var view = new TaskListViewModel(core);

        await view.OpenAsync("l1", "Home");

        Assert.True(view.NeedsSignIn);
    }

    /// <summary>A stray Enter is not a task nobody wanted.</summary>
    [Fact]
    public async Task An_empty_title_creates_nothing()
    {
        var core = new FakeCore();
        var view = new TaskListViewModel(core);

        Assert.False(await view.CreateTaskAsync("   "));
        Assert.Empty(core.Sent);
    }

    [Fact]
    public async Task Deleting_takes_the_row_off_screen_without_another_round_trip()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Water plants"))
            .AnswerOk("deleteTask");
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        await view.DeleteTaskAsync("t0");

        Assert.Single(view.Rows);
        Assert.Equal(1, view.Total);
        // The delete and the rows it followed — no re-read. (Opening the list also asks what
        // quick-add would make, task 8aa5732c, and reads the roster once for the composer's gate and
        // the empty list's words, tasks 1c84c554 and 414a5c4c. None is a round trip for the delete.)
        Assert.Equal(["rowsForList", "quickAddDefaults", "listMembers", "deleteTask"], core.SentKinds());
    }

    /// <summary>
    /// Search replaces what the list shows. The results are rows like any other, so they complete
    /// and open exactly the same way.
    /// </summary>
    [Fact]
    public async Task Searching_replaces_the_list_with_its_results()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Book flights"))
            .AnswerOk("searchTasks", Window(1, "Book flights"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        await view.SearchAsync("book");

        Assert.True(view.IsShowingSearchResults);
        Assert.Single(view.Rows);
        Assert.Equal("Book flights", view.Rows[0].Title);
    }

    /// <summary>Emptying the box goes back to the list rather than leaving the results up.</summary>
    [Fact]
    public async Task Clearing_the_search_returns_to_the_list()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Book flights"))
            .AnswerOk("searchTasks", Window(1, "Book flights"))
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Book flights"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        await view.SearchAsync("book");

        await view.SearchAsync("");

        Assert.False(view.IsShowingSearchResults);
        Assert.Equal(2, view.Rows.Count);
    }

    /// <summary>
    /// A refresh while results are on screen re-runs the search. Reloading the list underneath
    /// would replace what somebody is reading every time a colleague touched anything.
    /// </summary>
    [Fact]
    public async Task A_refresh_during_a_search_keeps_the_results()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Book flights"))
            .AnswerOk("searchTasks", Window(1, "Book flights"))
            .AnswerOk("searchTasks", Window(1, "Book flights"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        await view.SearchAsync("book");

        await view.RefreshAsync();

        Assert.True(view.IsShowingSearchResults);
        Assert.Single(view.Rows);
        Assert.Equal(2, core.SentKinds().Count(kind => kind == "searchTasks"));
    }

    /// <summary>Choosing a list is a way out of a search, and the box has to agree.</summary>
    [Fact]
    public async Task Opening_a_list_ends_the_search()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Buy milk"))
            .AnswerOk("searchTasks", Window(1, "Book flights"))
            .AnswerOk("rowsForList", Window(1, "Buy milk"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        await view.SearchAsync("book");

        await view.OpenAsync("l2", "Work");

        Assert.False(view.IsShowingSearchResults);
        Assert.Equal(string.Empty, view.SearchQuery);
    }

    /// <summary>
    /// Rows can be dragged into an order only when the list is sorted by hand. Whether it is comes
    /// with every window of rows the core draws — the view does not keep a sort of its own, and
    /// it is right from the moment the list opens, not from the moment the filter sheet does.
    /// </summary>
    [Fact]
    public async Task Rows_reorder_only_when_the_sort_is_manual_task_7883f710()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window("auto", 2, "Buy milk", "Book flights"))
            .AnswerOk("setFilter")
            .AnswerOk("rowsForList", Window("manual", 2, "Buy milk", "Book flights"))
            .AnswerOk("filterOptions", FilterOptions(false, "all"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        Assert.False(view.IsManualSort);

        Assert.True(await view.SetFilterAsync("sortBy", "manual"));
        Assert.True(view.IsManualSort);
    }

    /// <summary>
    /// A drag that changed the order sends the rows' ids as they now stand and redraws from the
    /// core, whose order is the truth (task 7883f710). Only the top-level rows: a subtask sits
    /// under its parent and travels with it.
    /// </summary>
    [Fact]
    public async Task A_reordered_list_sends_the_rows_new_order_task_7883f710()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Book flights"))
            .AnswerOk("setManualOrder")
            .AnswerOk("rowsForList", Window(2, "Book flights", "Buy milk"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        view.BeginReorder();
        view.Rows.Move(1, 0);
        Assert.True(await view.EndReorderAsync());

        var sent = core.Sent.First(item => item.Contains("setManualOrder"));
        Assert.Contains("\"order\":[\"t1\",\"t0\"]", sent);
        // Opening the list also asks what quick-add would make (task 8aa5732c) and reads the roster
        // for the composer (task 1c84c554); the point here is the write and the re-read around it.
        Assert.Equal(
            ["rowsForList", "quickAddDefaults", "listMembers", "setManualOrder", "rowsForList"],
            core.SentKinds());
    }

    /// <summary>A drag that put the rows back where they were writes nothing.</summary>
    [Fact]
    public async Task A_drag_that_changed_nothing_sends_nothing_task_7883f710()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Book flights"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        view.BeginReorder();
        Assert.False(await view.EndReorderAsync());
        Assert.Equal(["rowsForList", "quickAddDefaults", "listMembers"], core.SentKinds());
    }

    private static object FilterOptions(bool filtered, string dueValue) => new
    {
        listId = "l1",
        isFiltered = filtered,
        groups = new[]
        {
            new
            {
                field = "filterDueDate",
                titleKey = "filter.due",
                picks = new[]
                {
                    new { field = "filterDueDate", value = "all", titleKey = "filter.any", isSelected = dueValue == "all" },
                    new { field = "filterDueDate", value = "today", titleKey = "filter.due.today", isSelected = dueValue == "today" },
                },
            },
        },
    };

    /// <summary>
    /// The choices come from the core, marked. A shell that decided which one was on would be the
    /// fourth place that knows what "today" means.
    /// </summary>
    [Fact]
    public async Task The_filter_sheet_shows_what_the_list_is_set_to()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Buy milk"))
            .AnswerOk("filterOptions", FilterOptions(false, "all"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        await view.LoadFiltersAsync();

        Assert.Single(view.FilterGroups);
        Assert.True(view.FilterGroups[0].Picks[0].IsSelected);
        Assert.False(view.IsFiltered);
    }

    /// <summary>
    /// Two tiers, one source (task fdd8ef7f, Option 3): sort, show tasks and assignee lead the
    /// popover; everything rarer is behind "All filters". Both are the core's own groups in the
    /// core's order, so the tiers cannot offer a pick the core did not send.
    /// </summary>
    [Fact]
    public async Task The_frequent_filters_lead_and_the_rest_are_behind_all_filters_task_fdd8ef7f()
    {
        static object Group(string field) => new
        {
            field,
            titleKey = field,
            picks = new[] { new { field, value = "all", titleKey = "filter.any", isSelected = true } },
        };
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Buy milk"))
            .AnswerOk("filterOptions", new
            {
                isFiltered = false,
                groups = new[]
                {
                    Group("filterCompletion"), Group("filterPriority"), Group("filterDueDate"),
                    Group("filterAssignee"), Group("filterRepeating"), Group("filterAssignedBy"),
                    Group("filterInLists"), Group("sortBy"),
                },
            });
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        await view.LoadFiltersAsync();

        Assert.Equal(["sortBy", "filterCompletion", "filterAssignee"],
            view.FrequentFilterGroups.Select(group => group.Field));
        Assert.Equal(["filterPriority", "filterDueDate", "filterRepeating", "filterAssignedBy", "filterInLists"],
            view.OtherFilterGroups.Select(group => group.Field));
        Assert.Equal(8, view.FilterGroups.Count);
    }

    /// <summary>
    /// Choosing one writes the field the core named, then redraws — the list is what changed, and
    /// the sheet has to agree with it afterwards.
    /// </summary>
    [Fact]
    public async Task Choosing_a_filter_writes_it_and_redraws_the_list()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Book flights"))
            .AnswerOk("filterOptions", FilterOptions(false, "all"))
            .AnswerOk("setFilter")
            .AnswerOk("rowsForList", Window(1, "Book flights"))
            .AnswerOk("filterOptions", FilterOptions(true, "today"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        await view.LoadFiltersAsync();

        Assert.True(await view.SetFilterAsync("filterDueDate", "today"));

        // Through setFilter rather than updateList: where a filter is written depends on what is
        // being filtered, and that decision belongs in the core.
        var sent = core.Sent.First(item => item.Contains("setFilter"));
        Assert.Contains("\"field\":\"filterDueDate\"", sent);
        Assert.Contains("\"value\":\"today\"", sent);
        Assert.Single(view.Rows);
        Assert.True(view.IsFiltered);
    }

    /// <summary>
    /// A list opened with a filter already saved on it says so before the flyout is opened (task
    /// 9d154e8d, core ADEV-738).
    /// </summary>
    /// <remarks>
    /// The flag was set only by <c>filterOptions</c>, which is asked when the Filters flyout opens.
    /// A filter set last week, on another client, or by the list's default view hid tasks behind an
    /// untinted button. The core now answers <c>isFiltered</c> on the window itself, so no second
    /// call is made: nothing but <c>rowsForList</c> is scripted here.
    /// </remarks>
    [Fact]
    public async Task A_list_opened_with_a_saved_filter_says_so_before_the_flyout_opens_task_9d154e8d()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", new { total = 0, offset = 0, sortBy = "auto", isFiltered = true, rows = Array.Empty<object>() })
            // Empty and filtered, so the list asks what the filter is hiding (task e0bf2e65).
            .AnswerOk("rowsForList", new { total = 0, offset = 0, ids = Array.Empty<string>() })
            .AnswerOk("rowsForList", new { total = 0, offset = 0, sortBy = "auto", isFiltered = false, rows = Array.Empty<object>() });
        var view = new TaskListViewModel(core);

        await view.OpenAsync("l1", "Home");
        Assert.True(view.IsFiltered, "the window said its view narrows the list");
        Assert.DoesNotContain("filterOptions", core.SentKinds());

        await view.RefreshAsync();
        Assert.False(view.IsFiltered, "and a refresh after the filter is cleared elsewhere says so too");
    }

    private static object ViewOptions(bool filtered, bool canSetDefault, bool followsDefault) => new
    {
        listId = "l1",
        isFiltered = filtered,
        groups = Array.Empty<object>(),
        canSetDefaultView = canSetDefault,
        followsDefaultView = followsDefault,
    };

    /// <summary>
    /// Whether to offer "make this the default for everyone" is the core's answer, not a role check
    /// in the shell (task a10dcdfb, ADEV-694). A member is never offered it.
    /// </summary>
    [Fact]
    public async Task Only_who_the_core_says_may_is_offered_the_default_view_task_a10dcdfb()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Buy milk"))
            .AnswerOk("filterOptions", ViewOptions(false, canSetDefault: true, followsDefault: true))
            .AnswerOk("filterOptions", ViewOptions(false, canSetDefault: false, followsDefault: true));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        await view.LoadFiltersAsync();
        Assert.True(view.CanSetDefaultView);

        await view.LoadFiltersAsync();
        Assert.False(view.CanSetDefaultView);
    }

    /// <summary>
    /// The one new control sends the core's command and redraws (task a10dcdfb): the core decides
    /// what is copied, and its Outbox carries it when the machine is offline.
    /// </summary>
    [Fact]
    public async Task Making_my_view_the_default_sends_it_through_the_core_task_a10dcdfb()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Buy milk"))
            .AnswerOk("filterOptions", ViewOptions(true, canSetDefault: true, followsDefault: false))
            .AnswerOk("setListDefaultView")
            .AnswerOk("rowsForList", Window(1, "Buy milk"))
            .AnswerOk("filterOptions", ViewOptions(true, canSetDefault: true, followsDefault: true));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        await view.LoadFiltersAsync();

        Assert.True(await view.SetAsDefaultViewAsync());

        var sent = core.Sent.First(item => item.Contains("setListDefaultView"));
        Assert.Contains("\"listId\":\"l1\"", sent);
        Assert.Equal("filterOptions", core.SentKinds()[^1]);
        // The admin now follows what they just set, so there is nothing of their own to return from.
        Assert.False(view.CanReturnToDefaultView);
    }

    /// <summary>
    /// A member who follows the default has nothing to return to; changing a filter makes the view
    /// theirs alone, and from then on the reset is offered and sends the core's command
    /// (task a10dcdfb, ADEV-694).
    /// </summary>
    [Fact]
    public async Task Changing_a_filter_makes_it_mine_and_the_reset_returns_to_the_default_task_a10dcdfb()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Book flights"))
            .AnswerOk("filterOptions", ViewOptions(true, canSetDefault: false, followsDefault: true))
            .AnswerOk("setFilter")
            .AnswerOk("rowsForList", Window(1, "Book flights"))
            .AnswerOk("filterOptions", ViewOptions(true, canSetDefault: false, followsDefault: false))
            .AnswerOk("returnToListDefaultView")
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Book flights"))
            .AnswerOk("filterOptions", ViewOptions(true, canSetDefault: false, followsDefault: true));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        await view.LoadFiltersAsync();
        Assert.False(view.CanReturnToDefaultView);

        Assert.True(await view.SetFilterAsync("filterDueDate", "today"));
        Assert.True(view.CanReturnToDefaultView);

        Assert.True(await view.ReturnToDefaultViewAsync());
        var sent = core.Sent.First(item => item.Contains("returnToListDefaultView"));
        Assert.Contains("\"listId\":\"l1\"", sent);
        Assert.Equal(2, view.Rows.Count);
        Assert.False(view.CanReturnToDefaultView);
    }

    /// <summary>
    /// An unfiltered view of one's own offers no reset (task a10dcdfb): there is nothing on screen
    /// for it to take away, and the flyout stays as it was.
    /// </summary>
    [Fact]
    public async Task An_unfiltered_view_offers_no_reset_task_a10dcdfb()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "Buy milk"))
            .AnswerOk("filterOptions", ViewOptions(false, canSetDefault: false, followsDefault: false));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");

        await view.LoadFiltersAsync();

        Assert.False(view.CanReturnToDefaultView);
    }

    /// <summary>
    /// A refresh keeps as many rows as were on screen, so it does not scroll the list back to the
    /// top under somebody's cursor.
    /// </summary>
    [Fact]
    public async Task A_refresh_asks_for_what_is_already_shown()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(500, "one"))
            .AnswerOk("rowsForList", Window(500, "one"))
            .AnswerOk("rowsForList", Window(500, "one"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        await view.LoadMoreAsync();

        await view.RefreshAsync();

        Assert.Contains("\"offset\":0", core.Sent[^1]);
        Assert.Contains($"\"limit\":{TaskListViewModel.PageSize}", core.Sent[^1]);
    }

    /// <summary>
    /// Choosing a second list while the first is still loading shows the second.
    /// </summary>
    /// <remarks>
    /// Reported as "it isn't filtering to lists". The load guarded itself with a single IsLoading
    /// flag, so a second choice made while the first was in flight returned immediately and fetched
    /// nothing — and then the first list's answer arrived and filled the rows that had just been
    /// cleared for the second. The header said one list and the rows were another's, which is
    /// indistinguishable from filtering being broken.
    /// </remarks>
    [Fact]
    public async Task Choosing_a_second_list_while_the_first_is_loading_shows_the_second()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(1, "a task from the first list"))
            .AnswerOk("rowsForList", Window(1, "a task from the second list"));
        var view = new TaskListViewModel(core);

        core.Hold("rowsForList");
        var first = view.OpenAsync("l1", "First");
        var second = view.OpenAsync("l2", "Second");
        core.Release("rowsForList");
        await first;
        await second;

        Assert.Equal("l2", view.ListId);
        Assert.Equal("a task from the second list", Assert.Single(view.Rows).Title);
    }

    /// <summary>An answer for a list nobody is looking at any more is not drawn.</summary>
    [Fact]
    public async Task An_answer_for_the_previous_list_is_dropped_rather_than_appended()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(2, "first list one", "first list two"))
            .AnswerOk("rowsForList", Window(1, "second list only"));
        var view = new TaskListViewModel(core);

        core.Hold("rowsForList");
        var first = view.OpenAsync("l1", "First");
        var second = view.OpenAsync("l2", "Second");
        core.Release("rowsForList");
        await first;
        await second;

        Assert.Single(view.Rows);
        Assert.DoesNotContain(view.Rows, row => row.Title.StartsWith("first list"));
    }

    // ── Quick add's leading control (task 8aa5732c) ──────────────────────────────────────────

    // The board column's add field asks the same question of the same command, so the fixture is
    // shared rather than copied (task 71ad20a0). See QuickAdd in FakeCore.cs.
    private static object Defaults(string leading, int priority = 0, string? assigneeId = null) =>
        QuickAdd.Defaults(leading, priority, assigneeId);

    /// <summary>
    /// Opening a list asks what quick-add would make, and draws that (task 8aa5732c).
    /// </summary>
    /// <remarks>
    /// A list with no default assignee makes a task that is the reader's, so the control is a
    /// CHECKBOX before anything is typed — the same answer the row it creates will give
    /// (task e2505d10). The view model reads it; it does not work it out.
    /// </remarks>
    [Fact]
    public async Task Quick_add_previews_the_task_it_would_make_task_8aa5732c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerOk("quickAddDefaults", Defaults("checkbox", priority: 2, assigneeId: "me"));
        var view = new TaskListViewModel(core);

        await view.OpenAsync("l1", "Work");

        Assert.True(view.QuickAddIsCheckbox);
        Assert.False(view.QuickAddIsSquare);
        Assert.Equal(2, view.QuickAddPriority);
        Assert.Equal(3, view.QuickAddAssignees.Count);
    }

    /// <summary>
    /// Somebody else's list previews THEIR mark — the third of the three states, in a
    /// priority-coloured square rather than a checkbox (task 8aa5732c).
    /// </summary>
    [Fact]
    public async Task Quick_add_in_somebody_elses_list_previews_their_mark_task_8aa5732c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerOk("quickAddDefaults", Defaults("avatar", priority: 1, assigneeId: "dana"));
        var view = new TaskListViewModel(core);

        await view.OpenAsync("l1", "Dana's list");

        Assert.True(view.QuickAddIsSquare);
        Assert.False(view.QuickAddIsCheckbox);
        Assert.Equal("D", view.QuickAddMark);
    }

    /// <summary>
    /// A pick is re-asked of the core rather than applied here (task 8aa5732c).
    /// </summary>
    /// <remarks>
    /// Which of the three states a pick produces is the same rule that produced the first answer —
    /// docs/ASTRID.md rule 4. Choosing a priority in a list that would have assigned the task to
    /// somebody else must not silently turn the square into a checkbox because the shell guessed.
    /// </remarks>
    [Fact]
    public async Task A_quick_add_pick_is_re_asked_rather_than_worked_out_task_8aa5732c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerOk("quickAddDefaults", Defaults("checkbox", assigneeId: "me"))
            .AnswerOk("quickAddDefaults", Defaults("checkbox", priority: 3, assigneeId: "me"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Work");

        await view.PickQuickAddPriorityAsync(3);

        var asked = core.Sent.Last(json => json.Contains("\"kind\":\"quickAddDefaults\""));
        Assert.Contains("\"priority\":3", asked);
        Assert.Contains("\"listId\":\"l1\"", asked);
        Assert.Equal(3, view.QuickAddPriority);
    }

    /// <summary>
    /// Choosing nobody is sent as the sentinel, never as a null (task 8aa5732c).
    /// </summary>
    /// <remarks>
    /// A null means "nothing chosen", and the list's own default fills that in — so a null here
    /// would make choosing nobody do nothing at all in exactly the lists where it matters. The
    /// core reads <c>"unassigned"</c> as the choice it is, at both doors.
    /// </remarks>
    [Fact]
    public async Task Choosing_nobody_in_quick_add_sends_the_sentinel_task_8aa5732c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerOk("quickAddDefaults", Defaults("checkbox", assigneeId: "me"))
            .AnswerOk("quickAddDefaults", Defaults("unassigned"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Work");

        await view.PickQuickAddAssigneeAsync(null);

        var asked = core.Sent.Last(json => json.Contains("\"kind\":\"quickAddDefaults\""));
        Assert.Contains("\"assigneeId\":\"unassigned\"", asked);
        Assert.True(view.QuickAddIsSquare);
        Assert.Equal("—", view.QuickAddMark);
    }

    /// <summary>
    /// The picks reach the created task, which is the whole point of the picker (task 8aa5732c).
    /// </summary>
    [Fact]
    public async Task A_task_added_from_quick_add_carries_what_was_picked_task_8aa5732c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerOk("quickAddDefaults", Defaults("checkbox", assigneeId: "me"))
            .AnswerOk("quickAddDefaults", Defaults("avatar", priority: 3, assigneeId: "dana"))
            .AnswerOk("createTask", new { id = "t1", title = "Buy milk" })
            .AnswerOk("quickAddDefaults", Defaults("checkbox", assigneeId: "me"))
            .AnswerOk("rowsForList", Window(1, "Buy milk"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Work");
        await view.PickQuickAddPriorityAsync(3);
        await view.PickQuickAddAssigneeAsync("dana");

        Assert.True(await view.CreateTaskAsync("Buy milk"));

        var made = Assert.Single(core.Sent, json => json.Contains("\"kind\":\"createTask\""));
        Assert.Contains("\"priority\":3", made);
        Assert.Contains("\"assigneeId\":\"dana\"", made);
    }

    /// <summary>
    /// Nothing picked sends nothing, so the core applies the list's defaults itself
    /// (task 8aa5732c).
    /// </summary>
    /// <remarks>
    /// The preview is shown, not asserted. Sending it back would be the shell claiming a default
    /// it was merely told about — and a list whose default changed between the box opening and the
    /// person hitting + would then be overruled by a stale copy of it.
    /// </remarks>
    [Fact]
    public async Task Quick_add_with_nothing_picked_leaves_the_defaults_to_the_core_task_8aa5732c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerOk("quickAddDefaults", Defaults("checkbox", priority: 2, assigneeId: "me"))
            .AnswerOk("createTask", new { id = "t1", title = "Buy milk" })
            .AnswerOk("quickAddDefaults", Defaults("checkbox", priority: 2, assigneeId: "me"))
            .AnswerOk("rowsForList", Window(1, "Buy milk"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Work");

        Assert.True(await view.CreateTaskAsync("Buy milk"));

        var made = Assert.Single(core.Sent, json => json.Contains("\"kind\":\"createTask\""));
        Assert.DoesNotContain("\"priority\"", made);
        Assert.DoesNotContain("\"assigneeId\"", made);
    }

    /// <summary>
    /// A pick lasts for one task, not for the session (task 8aa5732c) — the web's box resets the
    /// same way, and a box that quietly stayed on "urgent" would file a week of urgent tasks.
    /// </summary>
    [Fact]
    public async Task A_quick_add_pick_does_not_outlive_the_task_it_was_made_for_task_8aa5732c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerOk("quickAddDefaults", Defaults("checkbox", assigneeId: "me"))
            .AnswerOk("quickAddDefaults", Defaults("checkbox", priority: 3, assigneeId: "me"))
            .AnswerOk("createTask", new { id = "t1", title = "Buy milk" })
            .AnswerOk("quickAddDefaults", Defaults("checkbox", assigneeId: "me"))
            .AnswerOk("rowsForList", Window(1, "Buy milk"))
            .AnswerOk("createTask", new { id = "t2", title = "Water plants" })
            .AnswerOk("quickAddDefaults", Defaults("checkbox", assigneeId: "me"))
            .AnswerOk("rowsForList", Window(2, "Buy milk", "Water plants"));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Work");
        await view.PickQuickAddPriorityAsync(3);
        await view.CreateTaskAsync("Buy milk");

        await view.CreateTaskAsync("Water plants");

        var second = core.Sent.Last(json => json.Contains("\"kind\":\"createTask\""));
        Assert.Contains("Water plants", second);
        Assert.DoesNotContain("\"priority\"", second);
        Assert.Equal(0, view.QuickAddPriority);
    }

    /// <summary>
    /// A preview the core could not answer leaves the last one standing and raises no error: the
    /// box still adds tasks, and a banner over a decoration would be worse than the decoration
    /// (task 8aa5732c).
    /// </summary>
    [Fact]
    public async Task A_quick_add_preview_that_fails_is_not_an_error_on_screen_task_8aa5732c()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", Window(0))
            .AnswerFailure("quickAddDefaults", AstridFailureKind.Offline);
        var view = new TaskListViewModel(core);

        await view.OpenAsync("l1", "Work");

        Assert.Null(view.ErrorMessage);
        Assert.False(view.NeedsSignIn);
    }
}
