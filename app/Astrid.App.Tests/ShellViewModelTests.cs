using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

public sealed class ShellViewModelTests
{
    /// <summary>Runs posted work inline, standing in for the UI thread.</summary>
    private static readonly Action<Func<Task>> RunInline = work => work().GetAwaiter().GetResult();

    private static object Lists(params (string Id, string Name, bool Favorite)[] lists) =>
        lists.Select(list => new
        {
            id = list.Id,
            name = list.Name,
            isFavorite = list.Favorite,
        }).ToArray();

    /// <summary>
    /// The same lists, some of which belong to a project board (task a66f0a16).
    /// </summary>
    /// <remarks>
    /// <c>projectId</c> is the field the board is offered on, so a test about the board has to be
    /// able to say which of these lists has one. Favourites are beside the point here; everything
    /// this builds lands in the sidebar's ordinary lists.
    /// </remarks>
    private static object Lists(params (string Id, string Name, string? ProjectId)[] lists) =>
        lists.Select(list => new
        {
            id = list.Id,
            name = list.Name,
            isFavorite = false,
            projectId = list.ProjectId,
        }).ToArray();

    private static object EmptyWindow() => new { total = 0, offset = 0, rows = Array.Empty<object>() };

    /// <summary>
    /// A core that is signed in with these lists.
    /// </summary>
    /// <remarks>
    /// The session answer comes first because the window asks for it first: what to show depends
    /// on it, and loading a sidebar behind a sign-in screen would show the previous user's lists.
    /// </remarks>
    private static FakeCore StartedCore(params (string Id, string Name, bool Favorite)[] lists) =>
        StartedCoreWith(Lists(lists));

    /// <summary>The same, for a sidebar payload a caller has built itself.</summary>
    private static FakeCore StartedCoreWith(object lists) =>
        new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", lists)
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { pending = 0, running = 0, failed = 0, hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false });

    /// <summary>
    /// The same, but the first sync pass reached the server.
    /// </summary>
    /// <remarks>
    /// <c>StartedCore</c>'s pass answers <c>fetched: false</c>, which leaves the window saying it is
    /// offline — and offline outranks the stream being down, so a stream test built on it would be
    /// asserting the precedence rather than the thing it means to test (task ef92df55).
    /// </remarks>
    private static FakeCore OnlineCore(params (string Id, string Name, bool Favorite)[] lists) =>
        new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", Lists(lists))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { pending = 0, running = 0, failed = 0, hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = true })
            .AnswerOk("lists", Lists(lists))
            .AnswerOk("rowsForList", EmptyWindow());

    /// <summary>
    /// The same core, with two writes the server refused waiting in the Outbox (task 84e077ca).
    /// </summary>
    /// <remarks>
    /// <c>StartAsync</c> reads the outbox twice — once for the first paint and once after the sync
    /// pass — so this is the second of those reads, and the state the window is left in. Note
    /// <c>hasUnsentWork</c> is false: the core counts a dead-lettered write in <c>failed</c> and
    /// deliberately not in the "still to send" answer, which is the whole reason it was invisible.
    /// Both are <c>retryable</c> too — an ordinary edit and create, refused just now, which a retry
    /// does reach (task 22e9bc7b).
    /// </remarks>
    private static FakeCore Refusing(FakeCore core) =>
        core.Answer("outboxStats",
            "{\"ok\":true,\"value\":{\"pending\":0,\"running\":0,\"failed\":2,\"retryable\":2,"
            + "\"hasUnsentWork\":false,\"deadLetters\":["
            + "{\"kind\":\"updateTask\",\"error\":\"403 forbidden\"},"
            + "{\"kind\":\"createTask\",\"error\":\"403 forbidden\"}]}}");

    /// <summary>
    /// Once, and then never again on this machine. A tour that came back every launch would be
    /// the first thing anybody turned off.
    /// </summary>
    [Fact]
    public async Task The_tour_is_shown_once_and_remembered()
    {
        var core = StartedCore()
            .AnswerOk("hasSeenTour", new { seen = false })
            .AnswerOk("tourSeen");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.MaybeShowTourAsync();
        Assert.True(shell.IsTourOpen);

        await shell.DismissTourAsync();
        Assert.False(shell.IsTourOpen);
        Assert.Contains("tourSeen", core.SentKinds());
    }

    [Fact]
    public async Task A_machine_that_has_seen_the_tour_is_not_shown_it()
    {
        var core = StartedCore().AnswerOk("hasSeenTour", new { seen = true });
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.MaybeShowTourAsync();

        Assert.False(shell.IsTourOpen);
    }

    /// <summary>
    /// It landed on top of the sign-in card on a fresh machine — telling somebody about a hotkey
    /// for a window with nothing in it — and marks itself seen when dismissed, so the one moment it
    /// was written for was the one moment it was spent on.
    /// </summary>
    [Fact]
    public async Task The_tour_does_not_open_over_the_sign_in_screen()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = false, waitingForCallback = false })
            .AnswerOk("hasSeenTour", new { seen = false });
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.MaybeShowTourAsync();

        Assert.False(shell.IsTourOpen);
        Assert.DoesNotContain("hasSeenTour", core.SentKinds());
    }

    /// <summary>Which is when it is worth showing: there is finally something to use it on.</summary>
    [Fact]
    public async Task Signing_in_shows_the_tour_a_fresh_machine_has_not_seen()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("completeSignIn", new { signedIn = true })
            .AnswerOk("hasSeenTour", new { seen = false });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.HandleActivationAsync("astrid://auth/callback?token=t");

        Assert.True(shell.IsTourOpen);
    }

    // ── Copying a public list (task f6bc59e8) ─────────────────────────────────────────────────

    /// <summary>Copying a public list reloads the sidebar and opens the copy.</summary>
    [Fact]
    public async Task Copying_a_public_list_opens_the_copy_task_f6bc59e8()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("copyList", new { id = "l9", name = "Recipes" })
            .AnswerOk("lists", Lists(("l1", "Home", false), ("l9", "Recipes", false)))
            .AnswerOk("rowsForList", EmptyWindow());
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.True(await shell.CopyPublicListAsync("pub1"));

        Assert.Equal("l9", shell.Tasks.ListId);
        Assert.Equal("Recipes", shell.Tasks.ListName);
        Assert.Contains(shell.Sidebar.Lists, list => list.Id == "l9");
        Assert.Equal("l9", shell.Sidebar.Selected?.Id);
    }

    // ── The open list's picture (task 3a913e52) ───────────────────────────────────────────────

    /// <summary>
    /// Opening a list that has a picture asks the core where to draw it from; opening one without
    /// asks nothing, since the sidebar already says.
    /// </summary>
    [Fact]
    public async Task The_open_lists_picture_is_fetched_only_when_it_has_one_task_3a913e52()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", new object[]
            {
                new { id = "l1", name = "Garden", isFavorite = false, imageUrl = "/api/v1/secure-files/f1" },
                new { id = "l2", name = "Work", isFavorite = false },
            })
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("listImage", new { source = "https://astrid.cc/api/v1/secure-files/f1", isLocal = false })
            .AnswerOk("outboxStats", new { pending = 0, running = 0, failed = 0, hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false })
            .AnswerOk("rowsForList", EmptyWindow());
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.Equal("l1", shell.Tasks.ListId);
        Assert.True(shell.HasListImage);
        Assert.Equal("https://astrid.cc/api/v1/secure-files/f1", shell.ListImageSource);
        var asked = core.Sent.Count(json => json.Contains("\"kind\":\"listImage\""));

        await shell.OpenListAsync("l2", "Work");

        Assert.False(shell.HasListImage);
        Assert.Equal(asked, core.Sent.Count(json => json.Contains("\"kind\":\"listImage\"")));
    }

    // ── Dropping a row on a list (task 27cae198) ─────────────────────────────────────────────

    /// <summary>
    /// A plain drop makes the target the task's only list and redraws the rows and the sidebar;
    /// a Shift drop adds the list instead; a virtual list, or one that is not there, takes nothing.
    /// </summary>
    [Fact]
    public async Task Dropping_a_row_on_a_list_moves_it_and_shift_adds_it_task_27cae198()
    {
        var core = StartedCore(("l1", "Home", false), ("l2", "Work", false))
            .AnswerOk("setTaskLists")
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("lists", Lists(("l1", "Home", false), ("l2", "Work", false)))
            .AnswerOk("addTaskToList")
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("lists", Lists(("l1", "Home", false), ("l2", "Work", false)));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        var sentBefore = core.Sent.Count;

        Assert.True(await shell.DropTasksOnListAsync(["t1"], "l2", add: false));
        var moved = Assert.Single(core.Sent, json => json.Contains("\"kind\":\"setTaskLists\""));
        Assert.Contains("\"taskId\":\"t1\"", moved);
        Assert.Contains("\"listIds\":[\"l2\"]", moved);
        Assert.Equal(["setTaskLists", "rowsForList", "sidebar"], core.SentKinds().Skip(sentBefore).Take(3));

        Assert.True(await shell.DropTasksOnListAsync(["t1"], "l2", add: true));
        var added = Assert.Single(core.Sent, json => json.Contains("\"kind\":\"addTaskToList\""));
        Assert.Contains("\"listId\":\"l2\"", added);

        var sentSoFar = core.Sent.Count;
        Assert.False(await shell.DropTasksOnListAsync(["t1"], "no-such-list", add: false));
        Assert.Equal(sentSoFar, core.Sent.Count);
    }

    /// <summary>My Tasks and the other views are filters, not places: a drop on one writes nothing.</summary>
    [Fact]
    public async Task A_virtual_list_takes_no_drop_task_27cae198()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", new[]
            {
                new { id = "today", name = "Today", isFavorite = false, isVirtual = true },
                new { id = "l1", name = "Home", isFavorite = false, isVirtual = false },
            })
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { pending = 0, running = 0, failed = 0, hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false });
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        var sent = core.Sent.Count;

        Assert.False(await shell.DropTasksOnListAsync(["t1"], "today", add: false));

        Assert.Equal(sent, core.Sent.Count);
        Assert.Contains(shell.Sidebar.Lists, list => list.Id == "today" && !list.IsDropTarget);
        Assert.Contains(shell.Sidebar.Lists, list => list.Id == "l1" && list.IsDropTarget);
    }

    /// <summary>
    /// A refused drop says why, and the reason stands until the next drop (task 24e7a268). A sync
    /// pass used to clear it, and a pass runs by itself every minute.
    /// </summary>
    [Fact]
    public async Task A_refused_drop_says_why_and_a_sync_does_not_take_it_away_task_24e7a268()
    {
        var core = OnlineCore(("l1", "Home", false), ("l2", "Work", false))
            .AnswerFailure("setTaskLists", AstridFailureKind.Cache, "database is locked", "failure.cache");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.False(await shell.DropTasksOnListAsync(["t1"], "l2", add: false));
        Assert.Equal("failure.cache", shell.StatusMessage);

        core.AnswerOk("sync", new { fetched = false });
        await shell.SyncAsync();
        Assert.Equal("failure.cache", shell.StatusMessage);

        core.AnswerOk("setTaskLists")
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("lists", Lists(("l1", "Home", false), ("l2", "Work", false)));
        Assert.True(await shell.DropTasksOnListAsync(["t1"], "l2", add: false));
        Assert.Null(shell.StatusMessage);
    }

    /// <summary>
    /// Several rows dropped together are one drop: the row that went through does not hide why the
    /// one before it was refused (task 24e7a268).
    /// </summary>
    [Fact]
    public async Task A_drop_that_half_worked_still_says_why_the_rest_did_not_task_24e7a268()
    {
        var core = OnlineCore(("l1", "Home", false), ("l2", "Work", false))
            .AnswerFailure("setTaskLists", AstridFailureKind.NotFound, "no task", "failure.not_found")
            .AnswerOk("setTaskLists")
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("lists", Lists(("l1", "Home", false), ("l2", "Work", false)));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.True(await shell.DropTasksOnListAsync(["t1", "t2"], "l2", add: false));

        Assert.Equal(2, core.SentKinds().Count(kind => kind == "setTaskLists"));
        Assert.Equal("failure.not_found", shell.StatusMessage);
    }

    /// <summary>
    /// Opening a different list takes the message away; opening the same one again, which a sidebar
    /// refresh does by itself, leaves it (task 24e7a268). A project board and signing out clear it.
    /// </summary>
    [Fact]
    public async Task The_message_goes_when_somebody_moves_on_task_24e7a268()
    {
        var core = StartedCore(("l1", "Home", false), ("l2", "Work", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        async Task Refuse()
        {
            core.AnswerFailure("setTaskLists", AstridFailureKind.Cache, "no", "failure.cache");
            await shell.DropTasksOnListAsync(["t1"], "l2", add: false);
            Assert.Equal("failure.cache", shell.StatusMessage);
        }

        await Refuse();
        core.AnswerOk("rowsForList", EmptyWindow());
        await shell.OpenSelectedAsync();
        Assert.Equal("failure.cache", shell.StatusMessage);

        core.AnswerOk("rowsForList", EmptyWindow());
        shell.Sidebar.Selected = shell.Sidebar.Lists.Single(list => list.Id == "l2");
        await shell.OpenSelectedAsync();
        Assert.Null(shell.StatusMessage);

        await Refuse();
        core.AnswerOk("rowsForList", EmptyWindow());
        await shell.OpenListAsync("l1", "Home");
        Assert.Null(shell.StatusMessage);

        await Refuse();
        await shell.OpenProjectBoardAsync("p1");
        Assert.Null(shell.StatusMessage);

        await Refuse();
        await shell.SignOutAsync();
        Assert.Null(shell.StatusMessage);
    }

    // ── Tapping a row ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Tapping the row whose task is already open closes the pane (task 8ac00791).
    /// </summary>
    /// <remarks>
    /// Selection alone cannot express this: tapping the selected row raises no selection change,
    /// so the pane sat open with no way to dismiss it from the list it came from.
    /// </remarks>
    [Fact]
    public async Task Tapping_the_open_task_closes_it()
    {
        var core = StartedCore(("l1", "Home", false)).AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.OpenOrCloseTaskAsync("t1");
        Assert.True(shell.Detail.IsOpen);

        await shell.OpenOrCloseTaskAsync("t1");

        Assert.False(shell.Detail.IsOpen);
    }

    /// <summary>Tapping a DIFFERENT row opens that one rather than closing the pane.</summary>
    [Fact]
    public async Task Tapping_another_task_opens_it_instead_of_closing()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.OpenOrCloseTaskAsync("t1");

        await shell.OpenOrCloseTaskAsync("t2");

        Assert.True(shell.Detail.IsOpen, "a second task is a different question, not a dismissal");
    }

    /// <summary>With nothing open, a tap opens — there is nothing to toggle off.</summary>
    [Fact]
    public async Task Tapping_with_nothing_open_opens()
    {
        var core = StartedCore(("l1", "Home", false)).AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.OpenOrCloseTaskAsync("t1");

        Assert.True(shell.Detail.IsOpen);
    }

    /// <summary>
    /// A refresh hands the list new row objects and re-selects the same task by id. That is not a
    /// new selection, and it must not reopen a pane somebody just tapped closed (task 8ac00791).
    /// </summary>
    [Fact]
    public async Task Reselecting_the_same_row_after_a_refresh_does_not_reopen_a_closed_task_task_8ac00791()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("taskDetail", TaskDetail("t1"))
            .AnswerOk("taskDetail", TaskDetail("t2"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.OpenOrCloseTaskAsync("t1");
        await shell.OpenOrCloseTaskAsync("t1");
        Assert.False(shell.Detail.IsOpen);

        await shell.SelectRowAsync("t1");
        Assert.False(shell.Detail.IsOpen, "the same task re-selected is a refresh, not a choice");

        await shell.SelectRowAsync("t2");
        Assert.True(shell.Detail.IsOpen, "a different task is a choice");
        Assert.Equal("t2", shell.Detail.TaskId);
    }

    /// <summary>
    /// The board is offered only on a list that has one (task a66f0a16).
    /// </summary>
    /// <remarks>
    /// The toggle used to be drawn for every list, and switching to it on a list belonging to no
    /// project board showed a notice saying so — a control whose only outcome is an apology.
    /// astrid-web has never offered it: <c>ListHeaderActions</c> draws nothing when the selected
    /// list has no <c>projectId</c>, which the sidebar already knows for every list.
    /// </remarks>
    [Fact]
    public async Task The_board_is_not_offered_on_a_list_with_no_board_task_a66f0a16()
    {
        var core = StartedCoreWith(Lists(("l1", "Home", null)));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.True(shell.ProjectModeEnabled, "the feature is on; it is this list that has no board");
        Assert.False(shell.OpenListHasBoard);
        Assert.False(shell.ShowsBoardToggle);
    }

    /// <summary>And offered on one that does, which is the whole point of hiding it elsewhere.</summary>
    [Fact]
    public async Task The_board_is_offered_on_a_list_that_belongs_to_one_task_a66f0a16()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1")));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.True(shell.OpenListHasBoard);
        Assert.True(shell.ShowsBoardToggle);
    }

    /// <summary>
    /// My Tasks is a filter rather than a list, so it has no board and is never offered one
    /// (task a66f0a16). It is also the view the app opens on, which made it the first thing
    /// anybody met the empty board pane from.
    /// </summary>
    [Fact]
    public async Task My_Tasks_is_never_offered_a_board_task_a66f0a16()
    {
        var core = StartedCoreWith(Lists(("l1", "Home", null)))
            .AnswerOk("myTasksList", new { id = "virtual:my-tasks", name = "My Tasks", isVirtual = true });
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.Equal("virtual:my-tasks", shell.Tasks.ListId);
        Assert.False(shell.ShowsBoardToggle);
    }

    /// <summary>
    /// Opening a list with no board while the board is on screen goes back to the list
    /// (task a66f0a16) — the effect astrid-web has in <c>TaskManagerView</c>.
    /// </summary>
    /// <remarks>
    /// Without it the board stays on screen with its notice, and the toggle that would have
    /// dismissed it is now hidden: no way out but to open the board list again.
    /// </remarks>
    [Fact]
    public async Task Opening_a_list_with_no_board_leaves_the_board_task_a66f0a16()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1"), ("l1", "Home", null)))
            .AnswerOk("board", BoardWith("t1"))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("rowsForList", EmptyWindow());
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        // The sidebar is in name order, so the app opened Home: go to the board's own list first.
        await shell.OpenListAsync("p1", "Launch");
        await shell.ShowBoardAsync(true);
        Assert.True(shell.IsBoardView);

        await shell.OpenListAsync("l1", "Home");

        Assert.False(shell.IsBoardView, "the list it moved to has no board");
        Assert.False(shell.ShowsBoardToggle);
        Assert.False(shell.ShowsNoBoardNotice, "and nothing is left apologising for it");
    }

    /// <summary>
    /// The notice that a list has no board goes when its board is drawn, not when everything read
    /// after it has answered (task feec1551). The goals are read over the network, so with no
    /// connection the notice stayed behind the columns until that read gave up.
    /// </summary>
    [Fact]
    public async Task The_no_board_notice_goes_as_soon_as_the_board_is_drawn_task_feec1551()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("board", BoardWith("t1"))
            .AnswerOk("getListGoals", new { })
            .Hold("getListGoals");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        var drawn = new List<bool>();
        shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ShellViewModel.ShowsNoBoardNotice))
            {
                drawn.Add(shell.ShowsNoBoardNotice);
            }
        };

        var opening = shell.ShowBoardAsync(true);

        Assert.False(opening.IsCompleted, "the goals are still being read");
        Assert.False(drawn.Last(), "the notice is still drawn behind the board");
        core.Release("getListGoals");
        await opening;
    }

    /// <summary>
    /// Opening another list that HAS a board draws that list's cards (task 7e802a6e).
    /// </summary>
    /// <remarks>
    /// The other half of the rule above. Leaving a board the new list does not have was handled;
    /// loading the board it does have was not, so the previous list's cards stayed on screen — and
    /// the list id the board writes through stayed the old one, which would have filed a card added
    /// from the board into a list nobody had open.
    /// </remarks>
    [Fact]
    public async Task Opening_another_board_list_reloads_the_board_task_7e802a6e()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1"), ("p2", "Ship", "proj-2")))
            .AnswerOk("board", BoardWith("t1"))
            .AnswerOk("board", BoardWith("t2"))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("rowsForList", EmptyWindow());
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        // The sidebar is in name order, so the app opened Launch.
        await shell.ShowBoardAsync(true);
        Assert.True(shell.Board.Has("t1"), "the board it started on");

        await shell.OpenListAsync("p2", "Ship");

        Assert.True(shell.IsBoardView, "the list it moved to has a board of its own");
        Assert.True(shell.Board.Has("t2"), "which is the one now on screen");
        Assert.False(shell.Board.Has("t1"), "not the one it came from");
    }

    private static object ViewOptions(bool filtered) => new
    {
        listId = "p1",
        isFiltered = filtered,
        groups = Array.Empty<object>(),
        canSetDefaultView = false,
        followsDefaultView = !filtered,
    };

    /// <summary>
    /// The board follows the list's sort and filters (task c237e69d, ADEV-704): a filter chosen
    /// while the board is on screen redraws the board, not only the list hidden behind it.
    /// </summary>
    /// <remarks>
    /// The core's <c>board</c> answers with the list's view applied (D76). Choosing a filter writes
    /// the list and raises no change notification on this device, so without this the board kept
    /// every card it had until something else touched the list.
    /// </remarks>
    [Fact]
    public async Task Choosing_a_filter_on_the_board_redraws_the_board_task_c237e69d()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("board", BoardWith("t1", "t2"))
            .AnswerOk("setFilter")
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("filterOptions", ViewOptions(filtered: true))
            .AnswerOk("board", BoardWith("t2"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowBoardAsync(true);
        Assert.True(shell.Board.Has("t1"));

        Assert.True(await shell.Tasks.SetFilterAsync("filterPriority", "3"));

        Assert.False(shell.Board.Has("t1"), "the card the filter hides leaves the board");
        Assert.True(shell.Board.Has("t2"));
        Assert.True(shell.Tasks.IsFiltered, "and the shared Filters button says filters are on");
    }

    /// <summary>
    /// A list opened on its board with a filter already saved says so on the shared Filters button
    /// before the flyout is ever opened (task 9d154e8d, core ADEV-738).
    /// </summary>
    /// <remarks>
    /// The board hides the same cards the list does (D76), and the button sits in the list header
    /// over both. The core now answers <c>isFiltered</c> on the list window and on the board, so no
    /// <c>filterOptions</c> is scripted: asking it would be the flyout-only path this replaces.
    /// </remarks>
    [Fact]
    public async Task A_board_opened_with_a_saved_filter_says_so_before_the_flyout_opens_task_9d154e8d()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("rowsForList", new { total = 0, offset = 0, sortBy = "auto", isFiltered = true, rows = Array.Empty<object>() })
            .AnswerOk("board", new { projectId = "p1", columns = Array.Empty<object>(), isFiltered = true });
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.OpenListAsync("p1", "Launch");
        await shell.ShowBoardAsync(true);

        Assert.True(shell.Board.IsFiltered, "the board said its view narrows the list");
        Assert.True(shell.Tasks.IsFiltered, "and the shared Filters button says filters are on");
        Assert.DoesNotContain("filterOptions", core.SentKinds());
    }

    /// <summary>
    /// Returning to the list's default view redraws the board too (task c237e69d): it is a change
    /// of view like any filter.
    /// </summary>
    [Fact]
    public async Task Returning_to_the_default_view_redraws_the_board_task_c237e69d()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("board", BoardWith("t2"))
            .AnswerOk("returnToListDefaultView")
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("filterOptions", ViewOptions(filtered: false))
            .AnswerOk("board", BoardWith("t1", "t2"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowBoardAsync(true);

        Assert.True(await shell.Tasks.ReturnToDefaultViewAsync());

        Assert.True(shell.Board.Has("t1"), "the card the old view hid is back");
    }

    /// <summary>
    /// The board is the list's view, so a list change from elsewhere redraws it (task c237e69d):
    /// a colleague setting the default view, or this person's own view changed on another client.
    /// </summary>
    [Fact]
    public async Task A_change_to_the_boards_list_redraws_the_board_task_c237e69d()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("board", BoardWith("t1", "t2"))
            .AnswerOk("lists", Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("board", BoardWith("t2"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowBoardAsync(true);

        core.Notify("list", "p1");

        Assert.False(shell.Board.Has("t1"));
        Assert.True(shell.Board.Has("t2"));
    }

    /// <summary>A change to some other list leaves the board alone (task c237e69d).</summary>
    [Fact]
    public async Task A_change_to_another_list_leaves_the_board_alone_task_c237e69d()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("board", BoardWith("t1"))
            .AnswerOk("lists", Lists(("p1", "Launch", "proj-1")));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowBoardAsync(true);

        core.Notify("list", "elsewhere");

        Assert.Single(core.SentKinds(), kind => kind == "board");
        Assert.True(shell.Board.Has("t1"));
    }

    /// <summary>
    /// The feature flag still outranks the list: <c>project_mode</c> off hides the toggle on a
    /// list that does have a board (task a66f0a16).
    /// </summary>
    [Fact]
    public async Task The_project_mode_flag_still_hides_the_board_on_a_board_list_task_a66f0a16()
    {
        var core = StartedCoreWith(Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("features", new { projectMode = false });
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.True(shell.OpenListHasBoard, "the list has one");
        Assert.False(shell.ShowsBoardToggle, "the account is not offered boards at all");
    }

    /// <summary>
    /// On the board, a tapped card opens its task IN PLACE, and tapping it again closes it
    /// (task 91a25b8a). astrid-web's board expands the card inside its column rather than opening
    /// the side panel, and a person moving between the two should find the same gesture.
    /// </summary>
    [Fact]
    public async Task Tapping_a_card_on_the_board_expands_it_inline_task_91a25b8a()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("board", BoardWith("t1", "t2"))
            .AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowBoardAsync(true);

        await shell.ToggleCardAsync("t1");

        Assert.True(shell.Detail.IsOpen);
        Assert.Equal("t1", shell.Detail.TaskId);
        Assert.Equal("t1", shell.Board.ExpandedTaskId);
        Assert.True(shell.ShowsDetailInline);
        Assert.False(shell.ShowsDetailPane, "the side pane stays shut while the card holds the detail");
    }

    [Fact]
    public async Task Tapping_the_expanded_card_collapses_it()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("board", BoardWith("t1", "t2"))
            .AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowBoardAsync(true);
        await shell.ToggleCardAsync("t1");

        await shell.ToggleCardAsync("t1");

        Assert.False(shell.Detail.IsOpen);
        Assert.Null(shell.Board.ExpandedTaskId);
    }

    [Fact]
    public async Task Tapping_another_card_moves_the_expansion_to_it()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("board", BoardWith("t1", "t2"))
            .AnswerOk("taskDetail", TaskDetail("t1"))
            .AnswerOk("taskDetail", TaskDetail("t2"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowBoardAsync(true);
        await shell.ToggleCardAsync("t1");

        await shell.ToggleCardAsync("t2");

        Assert.True(shell.Detail.IsOpen);
        Assert.Equal("t2", shell.Detail.TaskId);
        Assert.Equal("t2", shell.Board.ExpandedTaskId);
    }

    /// <summary>Closing the detail from its own menu collapses the card it was drawn in.</summary>
    [Fact]
    public async Task Closing_the_detail_collapses_the_card()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("board", BoardWith("t1"))
            .AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowBoardAsync(true);
        await shell.ToggleCardAsync("t1");

        shell.Detail.Close();

        Assert.Null(shell.Board.ExpandedTaskId);
        Assert.False(shell.ShowsDetailInline);
    }

    /// <summary>
    /// Full screen (task 1927c2e7, PRODUCT_CONTRACT §3) is taken from the side pane and never
    /// offered on a board card, which is deliberately a peek. A card that takes the detail ends
    /// it, so the card never inherits it and the pane does not spring back to it afterwards.
    /// </summary>
    [Fact]
    public async Task Full_screen_is_offered_from_the_side_pane_and_never_on_a_board_card_task_1927c2e7()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("taskDetail", TaskDetail("t1"))
            .AnswerOk("board", BoardWith("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.OpenOrCloseTaskAsync("t1");

        Assert.False(shell.Detail.IsFullScreen, "off by default");
        Assert.True(shell.CanEnterFullScreen);
        Assert.False(shell.ShowsDetailFullScreen);

        shell.Detail.ToggleFullScreen();

        Assert.True(shell.ShowsDetailFullScreen);
        Assert.True(shell.CanExitFullScreen);
        Assert.False(shell.CanEnterFullScreen);

        // The open task's card expands and takes the detail.
        await shell.ShowBoardAsync(true);

        Assert.True(shell.ShowsDetailInline);
        Assert.False(shell.CanEnterFullScreen, "never offered on a board card");
        Assert.False(shell.CanExitFullScreen);
        Assert.False(shell.ShowsDetailFullScreen);
        Assert.False(shell.Detail.IsFullScreen, "ended when the card took the detail");
    }

    /// <summary>
    /// The settings cover the window (task 3f5834ed): one flag, opened by the account button and
    /// shut by its own arrow; opening shuts the palette, and a sign-in taking the window ends it.
    /// </summary>
    [Fact]
    public async Task Settings_cover_the_window_one_thing_at_a_time_task_3f5834ed()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowPaletteAsync(true);
        Assert.True(shell.IsPaletteOpen);

        shell.ShowSettings(true);

        Assert.True(shell.IsSettingsOpen);
        Assert.False(shell.IsPaletteOpen, "one thing over the window at a time");

        shell.ShowSettings(false);
        Assert.False(shell.IsSettingsOpen);
    }

    /// <summary>
    /// "Connect to use" lands on the agents page, and the next ordinary open is back on the first
    /// page (task dc2985af). The page is already named when the flag goes up, because the view
    /// reads it then.
    /// </summary>
    [Fact]
    public async Task Connecting_an_agent_opens_the_settings_on_agents_task_dc2985af()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        var openedOn = new List<string>();
        shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ShellViewModel.IsSettingsOpen) && shell.IsSettingsOpen)
            {
                openedOn.Add(shell.SettingsPage);
            }
        };

        shell.ShowAgentSettings();
        Assert.True(shell.IsSettingsOpen);
        shell.ShowSettings(false);
        shell.ShowSettings(true);

        Assert.Equal(["Agents", "Account"], openedOn);
    }

    /// <summary>
    /// Startup reads the account, so the sidebar's footer entry can say whose it is before
    /// anybody opens Settings (task ffcc6abf).
    /// </summary>
    /// <remarks>
    /// The account used to arrive only on <c>Settings.LoadAsync</c>, which runs when the screen
    /// opens — so web's pattern, a footer carrying the signed-in user's name, would have been
    /// nameless until the one screen it leads to had already been visited. This is the cache read
    /// alone (<c>settings</c>, not <c>refreshSettings</c>): no network before the first paint.
    /// </remarks>
    [Fact]
    public async Task Startup_reads_the_account_for_the_sidebars_footer_task_ffcc6abf()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("settings", SettingsFixtures.AccountOf(
                new { id = "me", name = "Jon Paris", email = "jon@example.test" }));
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Equal("Jon Paris", shell.Settings.Account.DisplayName);
        Assert.Contains("settings", core.SentKinds());
        Assert.DoesNotContain("refreshSettings", core.SentKinds());
    }

    /// <summary>
    /// The empty state is the list's, not the board's: it shows when the list has nothing and
    /// goes away on the board, which draws its own.
    /// </summary>
    [Fact]
    public async Task The_empty_state_shows_off_the_board_only()
    {
        var core = StartedCore(("l1", "Home", false)).AnswerOk("board", BoardWith());
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.True(shell.Tasks.IsEmpty);
        Assert.True(shell.ShowsEmptyList);

        await shell.ShowBoardAsync(true);
        Assert.False(shell.ShowsEmptyList, "the board has its own empty state");

        await shell.ShowBoardAsync(false);
        Assert.True(shell.ShowsEmptyList);
    }

    /// <summary>Off the board, the detail is the side pane it always was.</summary>
    [Fact]
    public async Task In_list_view_the_detail_is_the_side_pane()
    {
        var core = StartedCore(("l1", "Home", false)).AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.OpenOrCloseTaskAsync("t1");

        Assert.True(shell.ShowsDetailPane);
        Assert.False(shell.ShowsDetailInline);
    }

    /// <summary>
    /// The side pane takes the conversation's place rather than standing beyond it (task 1ffc12af).
    /// </summary>
    /// <remarks>
    /// The detail used to be the column after the chat's, so an open task left the conversation
    /// wedged between the list and the detail: the pane's arrow pointed at the chat pane instead of
    /// at the row it had measured, and the message panel's own hide control sat beside the open
    /// task. A card holding the detail is not the side pane, so the board keeps its conversation.
    /// </remarks>
    [Fact]
    public async Task The_side_pane_takes_the_conversations_place_task_1ffc12af()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("taskDetail", TaskDetail("t1"))
            .AnswerOk("board", BoardWith("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.True(shell.ShowsConversation, "nothing open, so the conversation has its column");

        await shell.OpenOrCloseTaskAsync("t1");
        Assert.True(shell.ShowsDetailPane);
        Assert.False(shell.ShowsConversation, "the pane is where the conversation was");

        await shell.OpenOrCloseTaskAsync("t1");
        Assert.False(shell.ShowsDetailPane);
        Assert.True(shell.ShowsConversation, "and it comes back when the task is shut");

        // A board card taking the detail is not the side pane, so nothing moves out of its way.
        await shell.ShowBoardAsync(true);
        await shell.ToggleCardAsync("t1");
        Assert.True(shell.ShowsDetailInline);
        Assert.True(shell.ShowsConversation);
    }

    private static object BoardWith(params string[] cards) => new
    {
        projectId = "p1",
        columns = new object[]
        {
            new
            {
                id = "ready",
                name = "Ready",
                description = string.Empty,
                kind = "status",
                total = cards.Length,
                cards = cards.Select(id => new
                {
                    id,
                    title = id,
                    completed = false,
                    priority = 0,
                    due = new { key = "none" },
                    leading = new { kind = "unassigned" },
                    action = "openPicker",
                }).ToArray(),
            },
        },
    };

    private static object TaskDetail(string id) => new
    {
        task = new { id, title = "Buy milk", description = "", completed = false, priority = 0 },
        comments = Array.Empty<object>(),
        subtasks = Array.Empty<object>(),
    };

    private static object PaletteRows() => new
    {
        rows = new object[]
        {
            new { kind = "command", id = "newTask", title = "New task", keys = "n" },
            new { kind = "list", id = "l1", title = "Home" },
            new { kind = "task", id = "t1", title = "Buy milk", subtitle = "Home" },
        },
    };

    /// <summary>
    /// Opening the palette fills it, because a blank box teaches nobody what it can do.
    /// </summary>
    [Fact]
    public async Task Opening_the_palette_shows_something_before_anything_is_typed()
    {
        var core = StartedCore(("l1", "Home", false)).AnswerOk("palette", PaletteRows());
        using var shell = new ShellViewModel(core, RunInline);

        await shell.ShowPaletteAsync(true);

        Assert.True(shell.IsPaletteOpen);
        Assert.Equal(3, shell.PaletteRows.Count);
        Assert.Contains("\"query\":\"\"", core.Sent.First(sent => sent.Contains("palette")));
    }

    /// <summary>
    /// A command row is handed to whoever carries out the keyboard's actions rather than run here:
    /// two implementations of "new task" is how they come to differ.
    /// </summary>
    [Fact]
    public async Task Choosing_a_command_is_handed_to_the_shortcut_dispatcher()
    {
        var core = StartedCore().AnswerOk("palette", PaletteRows());
        using var shell = new ShellViewModel(core, RunInline);
        await shell.ShowPaletteAsync(true);
        string? requested = null;
        shell.PaletteCommandRequested += action => requested = action;

        await shell.RunPaletteRowAsync(shell.PaletteRows[0]);

        Assert.Equal("newTask", requested);
        Assert.False(shell.IsPaletteOpen);
    }

    [Fact]
    public async Task Choosing_a_list_opens_it_and_the_sidebar_follows()
    {
        var core = StartedCore(("l1", "Home", false), ("l2", "Work", false))
            .AnswerOk("palette", new
            {
                rows = new object[] { new { kind = "list", id = "l2", title = "Work" } },
            })
            .AnswerOk("rowsForList", EmptyWindow());
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowPaletteAsync(true);

        await shell.RunPaletteRowAsync(shell.PaletteRows[0]);

        Assert.Equal("l2", shell.Tasks.ListId);
        Assert.Equal("l2", shell.Sidebar.Selected?.Id);
    }

    /// <summary>
    /// A reminder reaches whoever draws banners, and nothing marks itself shown on the way — a
    /// banner that failed to appear is still owed.
    /// </summary>
    [Fact]
    public async Task A_reminder_coming_due_is_handed_to_the_shell()
    {
        var core = StartedCore().AnswerOk("remindersDue", new
        {
            reminders = new[]
            {
                new { taskId = "t1", title = "Call the vet", reminderTime = "2026-09-07T11:59:00Z" },
            },
        });
        using var shell = new ShellViewModel(core, RunInline);
        var heard = new List<Reminder>();
        shell.RemindersDue += reminders => heard.AddRange(reminders);

        await shell.RaiseRemindersAsync();

        Assert.Single(heard);
        Assert.Equal("Call the vet", heard[0].Title);
        Assert.DoesNotContain("reminderShown", core.SentKinds());
    }

    /// <summary>Nothing due, nothing raised. An empty banner is worse than none.</summary>
    [Fact]
    public async Task Nothing_due_raises_nothing()
    {
        var core = StartedCore().AnswerOk("remindersDue", new { reminders = Array.Empty<object>() });
        using var shell = new ShellViewModel(core, RunInline);
        var heard = 0;
        shell.RemindersDue += _ => heard++;

        await shell.RaiseRemindersAsync();

        Assert.Equal(0, heard);
    }

    /// <summary>
    /// Completing from a banner goes through the completion command like everywhere else, so a
    /// repeating task rolls forward instead of finishing. A banner is not a special case.
    /// </summary>
    [Fact]
    public async Task Completing_from_a_reminder_rolls_repeating_tasks_over()
    {
        var core = StartedCore()
            .AnswerOk("completeTask", new { id = "t1" })
            .AnswerOk("rowsForList", EmptyWindow());
        using var shell = new ShellViewModel(core, RunInline);

        await shell.CompleteFromReminderAsync("t1");

        Assert.Contains("completeTask", core.SentKinds());
        Assert.DoesNotContain("updateTask", core.SentKinds());
    }

    /// <summary>
    /// The first paint comes from the cache and owes nothing to the network — which is the whole
    /// feel of the app, and is why the order of these four calls is a test rather than a comment.
    /// </summary>
    [Fact]
    public async Task Starting_draws_from_the_cache_before_it_syncs()
    {
        var core = StartedCore(("l1", "Home", true));
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        var kinds = core.SentKinds().ToList();
        Assert.Equal("isSignedIn", kinds[0]);
        // One call for the whole sidebar — My Tasks, the favourites, the lists and the number
        // beside each, all counted from the cache (task e22621e2, replacing `lists` +
        // `myTasksList` + `listBadges`). Still before anything reaches the network.
        Assert.Equal("sidebar", kinds[1]);
        Assert.Equal("rowsForList", kinds[2]);
        Assert.Contains("sync", kinds);
        Assert.True(kinds.IndexOf("rowsForList") < kinds.IndexOf("sync"));
    }

    /// <summary>
    /// My Tasks is what the app opens on. Falling through to the first list would open somebody's
    /// alphabetically-first list instead of the thing they are actually holding.
    /// </summary>
    [Fact]
    public async Task My_tasks_is_what_the_app_opens_on()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("myTasksList", new { id = "virtual:my-tasks", name = "My Tasks", isVirtual = true });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Equal("virtual:my-tasks", shell.Sidebar.Selected?.Id);
        Assert.Single(shell.Sidebar.MyTasks);
    }

    /// <summary>
    /// A deployment whose core does not answer for My Tasks still has a sidebar, and still opens
    /// something. An empty screen with nothing to explain it is the failure worth avoiding.
    /// </summary>
    [Fact]
    public async Task A_sidebar_without_my_tasks_still_opens_a_list()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Empty(shell.Sidebar.MyTasks);
        Assert.Equal("l1", shell.Sidebar.Selected?.Id);
    }

    [Fact]
    public async Task The_first_list_is_opened_without_being_asked()
    {
        var core = StartedCore(("l1", "Home", false), ("l2", "Work", false));
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Equal("Home", shell.Tasks.ListName);
    }

    /// <summary>Favourites first, in their order.</summary>
    [Fact]
    public async Task The_sidebar_puts_favourites_above_the_rest()
    {
        var core = StartedCore(("l1", "Work", false), ("l2", "Home", true));
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Single(shell.Sidebar.Favorites);
        Assert.Equal("Home", shell.Sidebar.Favorites[0].Name);
        Assert.Single(shell.Sidebar.Lists);
        Assert.Equal("Work", shell.Sidebar.Lists[0].Name);
    }

    /// <summary>
    /// A board column is a state, not a place to file a task; a label, a milestone and an
    /// iteration are tags, drawn on the tasks that carry them and never offered as somewhere to
    /// go. Which is which is the core's answer now — the <c>sidebar</c> command sends the places
    /// only (task e22621e2, and `rows::sidebar`'s own tests) — so what this asserts is that the
    /// shell draws what it was sent and nothing else.
    /// </summary>
    [Fact]
    public async Task The_sidebar_draws_the_places_the_core_sent_and_adds_none()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("sidebar", new
            {
                myTasks = (object?)null,
                favorites = Array.Empty<object>(),
                lists = new object[] { new { id = "l1", name = "Home" } },
            })
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Single(shell.Sidebar.Lists);
        Assert.Equal("Home", shell.Sidebar.Lists[0].Name);
        Assert.DoesNotContain("lists", core.SentKinds());
    }

    /// <summary>
    /// A sync that could not reach the server is a state, not a failure. The app carries on with
    /// what it has and says so quietly.
    /// </summary>
    [Fact]
    public async Task A_sync_that_could_not_reach_the_server_says_offline_and_carries_on()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.True(shell.ShowsOffline);
        Assert.False(shell.NeedsSignIn);
    }

    /// <summary>
    /// The stream going down says so, and coming back takes it away (task ef92df55).
    /// </summary>
    /// <remarks>
    /// The core says each edge once. Before this the window looked identical whether events were
    /// flowing or the stream had died twenty minutes ago: <c>ShellViewModel</c>'s change switch
    /// absorbed <c>stream</c> in its default arm.
    /// </remarks>
    [Fact]
    public async Task The_stream_going_down_says_so_and_coming_back_clears_it()
    {
        var core = OnlineCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        // Nothing is said until the core says it. The stream starts down and announces itself when
        // it connects, so a window that opened claiming "live updates are off" would be wrong for
        // the second before the first connection, every launch.
        Assert.False(shell.ShowsLiveUpdatesDown);

        core.NotifyStream(live: false);
        Assert.True(shell.ShowsLiveUpdatesDown);

        core.AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        core.NotifyStream(live: true);
        Assert.False(shell.ShowsLiveUpdatesDown);
    }

    /// <summary>
    /// A stream that never connects says so (task 1e4c959e).
    /// </summary>
    /// <remarks>
    /// The hole <c>ef92df55</c> left. <c>RealtimeSink</c> holds <c>live: AtomicBool::new(false)</c>
    /// and publishes only when the value changes, so a stream that connects goes
    /// <c>false → true</c> and says so, while one that never connects goes <c>false → false</c> and
    /// says nothing at all — leaving the window's optimistic opening value in place forever.
    /// Usually the offline message covers it, but a device that reaches the server perfectly well
    /// while the stream cannot — an SSE-hostile proxy, a corporate filter — is online, syncing, and
    /// silently without live updates. Hence <c>OnlineCore</c>: on the offline fixture this would be
    /// asserting the precedence instead.
    /// </remarks>
    [Fact]
    public async Task A_stream_that_never_connects_says_so_on_open_task_1e4c959e()
    {
        var core = OnlineCore(("l1", "Home", false)).AnswerOk("streamState", new { live = false });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        // No edge ever arrives — that is the whole case.
        Assert.DoesNotContain("stream", core.SentKinds());
        Assert.True(shell.ShowsLiveUpdatesDown);
    }

    /// <summary>
    /// A stream that is up on open leaves the window saying nothing (task 1e4c959e) — the answer
    /// settles it either way, and the common case must not gain a message it never had.
    /// </summary>
    [Fact]
    public async Task A_stream_that_is_already_up_on_open_says_nothing_task_1e4c959e()
    {
        var core = OnlineCore(("l1", "Home", false)).AnswerOk("streamState", new { live = true });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Contains("streamState", core.SentKinds());
        Assert.False(shell.ShowsLiveUpdatesDown);
    }

    /// <summary>
    /// The seed is an opening value, not a second source of truth (task 1e4c959e): an edge after it
    /// still wins, which is what makes the stream connecting a second later take the message away.
    /// </summary>
    [Fact]
    public async Task An_edge_after_the_seed_still_wins_task_1e4c959e()
    {
        var core = OnlineCore(("l1", "Home", false)).AnswerOk("streamState", new { live = false });
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        Assert.True(shell.ShowsLiveUpdatesDown);

        core.AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        core.NotifyStream(live: true);

        Assert.False(shell.ShowsLiveUpdatesDown);
    }

    /// <summary>
    /// A core that cannot answer leaves the window making no claim (task 1e4c959e). An
    /// unanswerable <c>streamState</c> is not evidence the stream is off, and the optimism the
    /// opening value exists for applies exactly here.
    /// </summary>
    [Fact]
    public async Task A_stream_state_the_core_cannot_answer_accuses_nothing_task_1e4c959e()
    {
        var core = OnlineCore(("l1", "Home", false))
            .AnswerFailure("streamState", AstridFailureKind.BadRequest, "no");
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.False(shell.ShowsLiveUpdatesDown);
    }

    /// <summary>
    /// Offline still wins the slot when the seed says the stream is down (task 1e4c959e). The
    /// precedence <c>ef92df55</c> set is untouched by where the flag's first value comes from.
    /// </summary>
    [Fact]
    public async Task A_seeded_stream_down_still_loses_to_offline_task_1e4c959e()
    {
        // This fixture's sync pass could not reach the server.
        var core = StartedCore(("l1", "Home", false)).AnswerOk("streamState", new { live = false });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.True(shell.ShowsOffline);
        Assert.False(shell.ShowsLiveUpdatesDown);
    }

    /// <summary>
    /// Reconnecting catches up at once rather than waiting out the sixty-second timer (task
    /// ef92df55). Events missed while the stream was down are not replayed — the core's own comment
    /// calls that timer "a floor for the screen" — so the up edge does the refresh <c>synced</c>
    /// does.
    /// </summary>
    [Fact]
    public async Task The_stream_coming_back_catches_up_without_waiting_for_the_timer()
    {
        var core = OnlineCore(("l1", "Home", false)).AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.OpenTaskAsync("t1");
        core.NotifyStream(live: false);
        var listsBefore = core.SentKinds().Count(kind => kind == "sidebar");
        var rowsBefore = core.SentKinds().Count(kind => kind == "rowsForList");
        var detailBefore = core.SentKinds().Count(kind => kind == "taskDetail");

        core.AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("taskDetail", TaskDetail("t1"))
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        core.NotifyStream(live: true);

        Assert.Equal(listsBefore + 1, core.SentKinds().Count(kind => kind == "sidebar"));
        Assert.Equal(rowsBefore + 1, core.SentKinds().Count(kind => kind == "rowsForList"));
        // The stream names nothing it missed, so "could not say" applies and the open task reloads.
        Assert.Equal(detailBefore + 1, core.SentKinds().Count(kind => kind == "taskDetail"));
    }

    /// <summary>
    /// Offline and the stream being down are different facts sharing one slot, and offline wins
    /// (task ef92df55). When nothing at all is getting through, "live updates are off" is a second
    /// line saying less than the first.
    /// </summary>
    [Fact]
    public async Task Being_offline_outranks_the_stream_being_down()
    {
        // This fixture's sync pass could not reach the server.
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        core.NotifyStream(live: false);

        Assert.True(shell.ShowsOffline);
        Assert.False(shell.ShowsLiveUpdatesDown);
    }

    /// <summary>
    /// If the window says the stream is down, it can try again (task ef92df55) — a resume from
    /// sleep is exactly when the core's backoff was chosen for a world that no longer exists.
    /// </summary>
    [Fact]
    public async Task Reconnecting_asks_the_core_to_start_the_stream_over()
    {
        var core = OnlineCore(("l1", "Home", false)).AnswerOk("reconnectStream");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        core.NotifyStream(live: false);

        await shell.ReconnectStreamAsync();

        Assert.Contains("reconnectStream", core.SentKinds());
    }

    [Fact]
    public async Task An_expired_session_during_sync_asks_for_a_sign_in()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerFailure("sync", AstridFailureKind.Unauthorized)
            // The session has gone, so the window asks again and goes back to the sign-in screen.
            .AnswerOk("isSignedIn", new { signedIn = false, waitingForCallback = false });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.True(shell.NeedsSignIn);
    }

    [Fact]
    public async Task Unsent_work_is_visible_to_the_window()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { pending = 3, hasUnsentWork = true })
            .AnswerOk("sync", new { fetched = false })
            .AnswerOk("outboxStats", new { pending = 3, hasUnsentWork = true });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.True(shell.HasUnsentWork);
    }

    /// <summary>
    /// A write the server refused is visible (task 84e077ca).
    /// </summary>
    /// <remarks>
    /// The window drew one outbox fact — "not synced yet" — and the core's <c>hasUnsentWork</c> is
    /// <c>pending &gt; 0 || running &gt; 0</c>, which stops being true the moment a write is
    /// dead-lettered. So the one state that needs a person was the one state that said nothing.
    /// </remarks>
    [Fact]
    public async Task Writes_the_server_refused_are_visible_to_the_window_task_84e077ca()
    {
        var core = Refusing(OnlineCore(("l1", "Home", false)));
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Equal(2, shell.RetryableRefusedWrites);
        // Not the same fact: nothing is queued, so there is nothing to wait for — only to retry.
        Assert.False(shell.HasUnsentWork);
    }

    /// <summary>
    /// A refused write a retry cannot reach draws no row at all (task 22e9bc7b).
    /// </summary>
    /// <remarks>
    /// The core never replays a refused delete, nor anything refused more than a week ago, so its
    /// <c>failed</c> count outlives every chance of clearing it. Drawn beside "Try again" that was
    /// a row reading "1 refused" over a link that answered "nothing to retry", for ever. The window
    /// draws <c>retryable</c> instead: the count the link can actually act on.
    /// </remarks>
    [Fact]
    public async Task A_refused_write_no_retry_can_reach_is_not_offered_one_task_22e9bc7b()
    {
        var core = OnlineCore(("l1", "Home", false))
            .Answer("outboxStats",
                "{\"ok\":true,\"value\":{\"pending\":0,\"running\":0,\"failed\":1,\"retryable\":0,"
                + "\"hasUnsentWork\":false,\"deadLetters\":["
                + "{\"kind\":\"deleteTask\",\"error\":\"403 forbidden\"}]}}");
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Equal(0, shell.RetryableRefusedWrites);
    }

    /// <summary>
    /// Trying them again sends the command and re-reads the outbox (task 84e077ca).
    /// </summary>
    [Fact]
    public async Task Retrying_refused_writes_sends_them_again_and_re_reads_the_outbox_task_84e077ca()
    {
        var core = Refusing(OnlineCore(("l1", "Home", false)));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        var readsBefore = core.SentKinds().Count(kind => kind == "outboxStats");

        core.AnswerOk("retryDeadLetters", new { revived = 2 })
            // Both went through this time.
            .AnswerOk("outboxStats", new { pending = 0, failed = 0, retryable = 0, hasUnsentWork = false });
        await shell.RetryRefusedWritesAsync();

        Assert.Contains("retryDeadLetters", core.SentKinds());
        Assert.Equal(readsBefore + 1, core.SentKinds().Count(kind => kind == "outboxStats"));
        Assert.Equal(2, shell.LastRetryRevived);
        Assert.True(shell.ShowsRetryOutcome);
        Assert.Equal(0, shell.RetryableRefusedWrites);
    }

    /// <summary>
    /// A refusal refused again is not a success (task 84e077ca).
    /// </summary>
    /// <remarks>
    /// <c>revived</c> is how many were given another go, not how many got through — the core's own
    /// comment says so. So the outcome is read from the fresh <c>outboxStats</c> beside it, and the
    /// row goes on saying two writes were refused rather than reporting two writes sent.
    /// </remarks>
    [Fact]
    public async Task A_retry_that_is_refused_again_still_says_the_writes_were_refused_task_84e077ca()
    {
        var core = Refusing(OnlineCore(("l1", "Home", false)));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        core.AnswerOk("retryDeadLetters", new { revived = 2 })
            // Revived, drained, and refused a second time: back where they started.
            .AnswerOk("outboxStats", new { pending = 0, failed = 2, retryable = 2, hasUnsentWork = false });
        await shell.RetryRefusedWritesAsync();

        Assert.Equal(2, shell.RetryableRefusedWrites);
        Assert.Equal(2, shell.LastRetryRevived);
    }

    /// <summary>
    /// Nothing to retry says so (task 84e077ca). A button that answers with silence is the thing
    /// this task exists to avoid, and it is reachable: a drain can empty the dead letters between
    /// the row being drawn and the link being pressed.
    /// </summary>
    [Fact]
    public async Task Retrying_with_nothing_refused_says_so_task_84e077ca()
    {
        var core = OnlineCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        core.AnswerOk("retryDeadLetters", new { revived = 0 })
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        await shell.RetryRefusedWritesAsync();

        Assert.True(shell.ShowsRetryOutcome);
        Assert.Equal(0, shell.LastRetryRevived);
    }

    /// <summary>
    /// A core that cannot answer leaves no claim about what happened (task 84e077ca) — the failure
    /// is what the status line is for, and "0 revived" would read as "nothing to retry".
    /// </summary>
    [Fact]
    public async Task A_retry_the_core_refuses_says_nothing_about_what_was_sent_task_84e077ca()
    {
        var core = OnlineCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        // What `revive_dead` failing looks like: the core could not write the journal.
        core.AnswerFailure("retryDeadLetters", AstridFailureKind.Cache, "database is locked");
        await shell.RetryRefusedWritesAsync();

        Assert.False(shell.ShowsRetryOutcome);
        Assert.Equal("database is locked", shell.StatusMessage);

        // The next try has the last word: it worked, so the old reason goes (task 24e7a268).
        core.AnswerOk("retryDeadLetters", new { revived = 1 })
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        await shell.RetryRefusedWritesAsync();
        Assert.Null(shell.StatusMessage);
    }

    /// <summary>
    /// A notification refreshes what it names and nothing else. The stream can deliver several a
    /// second while a colleague works in the same list.
    /// </summary>
    [Fact]
    public async Task A_task_notification_refreshes_the_list_and_not_the_sidebar()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        core.AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        var before = core.SentKinds().Count(kind => kind == "sidebar");

        core.Notify("task", "t1");

        Assert.Equal(before, core.SentKinds().Count(kind => kind == "sidebar"));
        Assert.Contains("rowsForList", core.SentKinds());
    }

    /// <summary>
    /// A colleague working in a list nobody has open costs nothing (task 05c95986).
    /// </summary>
    /// <remarks>
    /// Task 303f20c2 coalesced a burst of changes into one redraw and could not do this, because
    /// the change did not name a list. Now it does, so the read is not merely cheap but skipped.
    /// </remarks>
    [Fact]
    public async Task A_task_change_in_a_list_that_is_not_open_reloads_nothing_task_05c95986()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        Assert.Equal("l1", shell.Tasks.ListId);

        core.AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        var rowsBefore = core.SentKinds().Count(kind => kind == "rowsForList");

        core.NotifyTask("t9", "l2");

        Assert.Equal(rowsBefore, core.SentKinds().Count(kind => kind == "rowsForList"));
    }

    /// <summary>The same change, in the list that <i>is</i> open, still reloads it.</summary>
    [Fact]
    public async Task A_task_change_in_the_open_list_still_reloads_it_task_05c95986()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        core.AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        var rowsBefore = core.SentKinds().Count(kind => kind == "rowsForList");

        core.NotifyTask("t1", "l1");

        Assert.Equal(rowsBefore + 1, core.SentKinds().Count(kind => kind == "rowsForList"));
    }

    /// <summary>
    /// A change that names no list is "could not say", which is "refresh anyway" — the rule the
    /// open task already follows for a change that names no task (task 05c95986).
    /// </summary>
    [Fact]
    public async Task A_task_change_that_names_no_list_still_reloads_task_05c95986()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        core.AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        var rowsBefore = core.SentKinds().Count(kind => kind == "rowsForList");

        core.NotifyTask("t9");

        Assert.Equal(rowsBefore + 1, core.SentKinds().Count(kind => kind == "rowsForList"));
    }

    /// <summary>
    /// My Tasks is synthesised from across the account, so it is in no task's <c>listIds</c>.
    /// Deciding by membership would freeze the view the app opens on (task 05c95986).
    /// </summary>
    [Fact]
    public async Task A_task_change_elsewhere_still_reloads_a_virtual_list_task_05c95986()
    {
        var core = StartedCoreWith(Lists(("l1", "Home", null)))
            .AnswerOk("myTasksList", new { id = "virtual:my-tasks", name = "My Tasks", isVirtual = true });
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        Assert.Equal("virtual:my-tasks", shell.Tasks.ListId);

        core.AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        var rowsBefore = core.SentKinds().Count(kind => kind == "rowsForList");

        core.NotifyTask("t9", "l2");

        Assert.Equal(rowsBefore + 1, core.SentKinds().Count(kind => kind == "rowsForList"));
    }

    [Fact]
    public async Task A_list_notification_refreshes_the_sidebar()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        core.AnswerOk("lists", Lists(("l1", "Home", false), ("l2", "Work", false)));
        core.Notify("list", "l2");

        Assert.Equal(2, shell.Sidebar.Lists.Count + shell.Sidebar.Favorites.Count);
    }

    /// <summary>
    /// A background pass that brought something in redraws what is on screen — the list, the
    /// sidebar, and the open task when it is one of the tasks that moved. Before this, a change
    /// that arrived while the live stream was down sat in the cache until the next click.
    /// </summary>
    [Fact]
    public async Task A_synced_notification_refreshes_the_list_the_sidebar_and_the_open_task()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.OpenTaskAsync("t1");
        var listsBefore = core.SentKinds().Count(kind => kind == "sidebar");
        var rowsBefore = core.SentKinds().Count(kind => kind == "rowsForList");
        var detailBefore = core.SentKinds().Count(kind => kind == "taskDetail");

        core.AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("taskDetail", TaskDetail("t1"))
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        core.NotifySynced("t1", "t7");

        Assert.Equal(listsBefore + 1, core.SentKinds().Count(kind => kind == "sidebar"));
        Assert.Equal(rowsBefore + 1, core.SentKinds().Count(kind => kind == "rowsForList"));
        Assert.Equal(detailBefore + 1, core.SentKinds().Count(kind => kind == "taskDetail"));
    }

    /// <summary>
    /// An Outbox delivery redraws the screen, as the empty <c>synced</c> it replaced did.
    /// </summary>
    /// <remarks>
    /// The core announced each delivery as a <c>synced</c> naming nothing until AITD-454 gave it
    /// its own word, <c>delivered</c>, carrying what it wrote and the journal's counts. An unknown
    /// change falls through to the silent default here — so without this arm, an offline edit
    /// reaching the server left the list showing the old row and the badge still saying "not synced
    /// yet" until something else happened to refresh (task 6ee938cc).
    /// </remarks>
    [Fact]
    public async Task A_delivered_notification_redraws_and_re_reads_the_outbox_task_6ee938cc()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.OpenTaskAsync("t1");
        var rowsBefore = core.SentKinds().Count(kind => kind == "rowsForList");
        var detailBefore = core.SentKinds().Count(kind => kind == "taskDetail");
        var outboxBefore = core.SentKinds().Count(kind => kind == "outboxStats");

        core.AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("taskDetail", TaskDetail("t1"))
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        core.NotifyDelivered("t1");

        Assert.Equal(rowsBefore + 1, core.SentKinds().Count(kind => kind == "rowsForList"));
        Assert.Equal(detailBefore + 1, core.SentKinds().Count(kind => kind == "taskDetail"));
        Assert.True(core.SentKinds().Count(kind => kind == "outboxStats") > outboxBefore,
            "the delivery changed the journal's counts, so the badge has to be re-read");
    }

    /// <summary>
    /// The open task is reloaded only when the pass names it. Reloading it for every pass that
    /// moved some other task would make it flicker once a minute while a colleague works.
    /// </summary>
    [Fact]
    public async Task A_synced_notification_leaves_an_open_task_it_did_not_touch_alone()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.OpenTaskAsync("t1");
        var detailBefore = core.SentKinds().Count(kind => kind == "taskDetail");

        core.AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        core.NotifySynced("t7");

        Assert.Equal(detailBefore, core.SentKinds().Count(kind => kind == "taskDetail"));
    }

    /// <summary>
    /// A pass that could not say what moved — the external mirroring reports counts, not ids —
    /// reloads the open task too. "Could not say" is not "did not".
    /// </summary>
    [Fact]
    public async Task A_synced_notification_naming_nothing_reloads_the_open_task()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("taskDetail", TaskDetail("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.OpenTaskAsync("t1");
        var detailBefore = core.SentKinds().Count(kind => kind == "taskDetail");

        core.AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("taskDetail", TaskDetail("t1"))
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        core.NotifySynced();

        Assert.Equal(detailBefore + 1, core.SentKinds().Count(kind => kind == "taskDetail"));
    }

    /// <summary>
    /// A sync asked for while one is running is still sent. The core decides what to do with
    /// it — a person's pass waits for the slot — and an early return here was the bug that
    /// decision exists to prevent (task 3173727d): a refresh that landed during the background
    /// pass finished having fetched nothing.
    /// </summary>
    [Fact]
    public async Task A_sync_asked_for_during_another_is_still_sent_to_the_core()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        var before = core.SentKinds().Count(kind => kind == "sync");

        core.AnswerOk("sync", new { fetched = false })
            .AnswerOk("sync", new { fetched = false })
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .Hold("sync");
        var first = shell.SyncAsync();
        var second = shell.SyncAsync();
        Assert.True(shell.IsSyncing);
        core.Release("sync");
        await Task.WhenAll(first, second);

        Assert.Equal(before + 2, core.SentKinds().Count(kind => kind == "sync"));
        Assert.False(shell.IsSyncing);
    }

    /// <summary>
    /// The bell is read from the cache at start, refreshed after a sync that fetched, and redrawn
    /// when the timer's pass says the inbox moved.
    /// </summary>
    [Fact]
    public async Task The_bell_loads_at_start_refreshes_after_a_sync_and_follows_the_inbox()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("notifications", new { unreadCount = 1, notifications = Array.Empty<object>() })
            .AnswerOk("sync", new { fetched = true })
            .AnswerOk("lists", Lists(("l1", "Home", false)))
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("refreshNotifications", new { unreadCount = 3, notifications = Array.Empty<object>() })
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.Contains("notifications", core.SentKinds());
        Assert.Contains("refreshNotifications", core.SentKinds());
        Assert.Equal(3, shell.Notifications.UnreadCount);

        core.AnswerOk("notifications", new { unreadCount = 4, notifications = Array.Empty<object>() });
        core.Notify("notifications");

        Assert.Equal(4, shell.Notifications.UnreadCount);
    }

    /// <summary>A chat mention opens the messages it was said in, closed pane or not, and clears that chat.</summary>
    [Theory]
    [InlineData("l2", "l2")]
    // A person's own chat belongs to no list: it is the one My Tasks shows.
    [InlineData(null, "virtual:my-tasks")]
    public async Task Opening_a_chat_mention_opens_its_messages_task_3fb8c8ac(string? chatListId, string opened)
    {
        var core = MentionCore();
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowChatAsync(false);

        await shell.OpenNotificationAsync(new NotificationItem { Id = "n1", ChatChannelId = "c1", ChatListId = chatListId });

        Assert.Equal(opened, shell.Tasks.ListId);
        Assert.Equal(opened, shell.Sidebar.Selected?.Id);
        Assert.True(shell.IsChatOpen);
        Assert.Contains(core.Sent, sent => sent.Contains("\"kind\":\"refreshChat\"", StringComparison.Ordinal)
            && sent.Contains($"\"{opened}\"", StringComparison.Ordinal));
        Assert.Contains("markChatNotificationsRead", core.SentKinds());
        Assert.DoesNotContain("task", core.SentKinds());
    }

    /// <summary>A list this account can no longer open leaves the window alone, and the row still clears.</summary>
    [Fact]
    public async Task A_mention_in_a_list_that_has_gone_only_clears_task_3fb8c8ac()
    {
        var core = MentionCore();
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        var before = shell.Tasks.ListId;

        await shell.OpenNotificationAsync(new NotificationItem { Id = "n1", ChatChannelId = "c1", ChatListId = "gone" });

        Assert.Equal(before, shell.Tasks.ListId);
        Assert.Contains("markChatNotificationsRead", core.SentKinds());
    }

    [Fact]
    public async Task Opening_a_tasks_row_opens_the_task_and_clears_it_task_3fb8c8ac()
    {
        var core = MentionCore();
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.OpenNotificationAsync(new NotificationItem { Id = "n1", TaskId = "t1" });

        Assert.Equal("t1", shell.Detail.TaskId);
        Assert.Contains("markTaskNotificationsRead", core.SentKinds());
    }

    /// <summary>A reminder is not in the inbox, so opening one clears nothing there.</summary>
    [Fact]
    public async Task Opening_a_reminder_clears_no_notification_task_3fb8c8ac()
    {
        var core = MentionCore();
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.OpenTaskAsync("t1");

        Assert.DoesNotContain("markTaskNotificationsRead", core.SentKinds());
    }

    private static FakeCore MentionCore()
    {
        var empty = new { unreadCount = 0, notifications = Array.Empty<object>() };
        return StartedCore(("l1", "Home", false), ("l2", "Work", false))
            .AnswerOk("myTasksList", new { id = "virtual:my-tasks", name = "My Tasks" })
            .AnswerOk("markTaskNotificationsRead", empty)
            .AnswerOk("markChatNotificationsRead", empty);
    }

    /// <summary>
    /// A notification of a kind this build draws nothing for costs nothing. The next sync carries
    /// whatever it was about.
    /// </summary>
    [Fact]
    public async Task A_notification_this_build_does_not_know_is_ignored()
    {
        var core = StartedCore(("l1", "Home", false));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        var before = core.Sent.Count;

        core.Notify("somethingLater", "x");

        Assert.Equal(before, core.Sent.Count);
    }

    /// <summary>
    /// The core outlives a window being closed. A handler left on a disposed view model keeps it
    /// alive and then touches a UI that is gone.
    /// </summary>
    [Fact]
    public async Task Disposing_stops_listening()
    {
        var core = StartedCore(("l1", "Home", false));
        var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        shell.Dispose();

        var before = core.Sent.Count;
        core.Notify("task", "t1");

        Assert.Equal(before, core.Sent.Count);
    }

    /// <summary>
    /// A burst of notifications costs one refresh, not one each (task 303f20c2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The stream can deliver dozens of notifications in a moment — a bulk edit, or a colleague
    /// working down a list — and every one of them used to run a full <c>rowsForList</c>, plus the
    /// board and the Outbox badge. Fifty changes meant fifty reloads of the same rows, so the
    /// window got slower the more there was to hear about.
    /// </para>
    /// <para>
    /// This one cannot use <see cref="RunInline"/>. Running posted work the instant it is posted
    /// means each notification has finished redrawing before the next arrives, so nothing could
    /// ever coalesce and the test would be asserting the stand-in rather than the shell. A real
    /// <c>DispatcherQueue.TryEnqueue</c> returns at once and runs the work on a later turn, which
    /// is what <see cref="QueueingPost"/> stands in for.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task A_burst_of_notifications_refreshes_the_list_once()
    {
        var core = StartedCore(("l1", "Home", false));
        var post = new QueueingPost();
        using var shell = new ShellViewModel(core, post.Post);
        await shell.StartAsync();
        post.Tick();
        // Scripted generously: the point of the test is how many are asked for, and an
        // unscripted answer would let a regression read as a refusal rather than as a count.
        for (var i = 0; i < 60; i++)
        {
            core.AnswerOk("rowsForList", EmptyWindow())
                .AnswerOk("outboxStats", new { hasUnsentWork = false });
        }
        var before = core.SentKinds().Count(kind => kind == "rowsForList");

        for (var i = 0; i < 50; i++)
        {
            core.Notify("task", $"t{i}");
        }
        post.Tick();

        Assert.InRange(core.SentKinds().Count(kind => kind == "rowsForList") - before, 1, 2);
    }

    /// <summary>
    /// Coalescing a burst does not lose what the burst said: the open task is still reloaded when
    /// one of the changes named it, and only once (task 303f20c2).
    /// </summary>
    [Fact]
    public async Task A_burst_reloads_the_open_task_once_when_a_change_named_it()
    {
        var core = StartedCore(("l1", "Home", false))
            .AnswerOk("taskDetail", TaskDetail("t1"));
        var post = new QueueingPost();
        using var shell = new ShellViewModel(core, post.Post);
        await shell.StartAsync();
        await shell.OpenTaskAsync("t1");
        post.Tick();
        for (var i = 0; i < 60; i++)
        {
            core.AnswerOk("rowsForList", EmptyWindow())
                .AnswerOk("taskDetail", TaskDetail("t1"))
                .AnswerOk("outboxStats", new { hasUnsentWork = false });
        }
        var before = core.SentKinds().Count(kind => kind == "taskDetail");

        for (var i = 0; i < 50; i++)
        {
            core.Notify("task", i == 7 ? "t1" : $"other{i}");
        }
        post.Tick();

        Assert.Equal(before + 1, core.SentKinds().Count(kind => kind == "taskDetail"));
    }

    // ── The project board (task f8b844dd) ───────────────────────────────────────────────────────

    /// <summary>What the core answers for a project board with one row.</summary>
    private static object BoardRows(params string[] rows) => new
    {
        projectId = "proj-1",
        savedListIds = rows,
        rowListIds = rows,
        candidateListIds = Array.Empty<string>(),
        canAddRow = true,
        fromCache = false,
    };

    /// <summary>
    /// A core with a project board ready to be opened: the lists the board names its rows from,
    /// the rows themselves, and one answer per row.
    /// </summary>
    private static FakeCore WithProjectBoard(FakeCore core, params string[] rows)
    {
        // A second `lists` answer: the sidebar consumed the first, and the project board reads
        // the lists itself rather than the sidebar's sections — a row or a candidate can be a
        // list the sidebar does not draw.
        core.AnswerOk("lists", Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("projectBoardRows", BoardRows(rows));
        foreach (var _ in rows)
        {
            core.AnswerOk("projectBoardRow", BoardWith("t1"));
        }
        return core;
    }

    /// <summary>
    /// The project board is opened with the PROJECT's id, not the list's — it is several lists'
    /// cards under one project's columns, and the open list is only how the reader got there.
    /// </summary>
    [Fact]
    public async Task The_project_board_opens_on_the_project_not_the_list_task_f8b844dd()
    {
        var core = WithProjectBoard(
            StartedCoreWith(Lists(("p1", "Launch", "proj-1"))), "p1");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.Equal("proj-1", shell.OpenListProjectId);
        Assert.True(shell.ShowsProjectBoardToggle);

        await shell.ShowProjectBoardAsync(true);

        Assert.True(shell.IsProjectBoardView);
        Assert.Equal("proj-1", shell.ProjectBoard.ProjectId);
        Assert.Single(shell.ProjectBoard.Rows);
        var asked = core.Sent.Last(json => json.Contains("\"projectBoardRows\""));
        Assert.Contains("\"projectId\":\"proj-1\"", asked);
    }

    /// <summary>
    /// The project board reads its goals with it, and a <c>projectGoals</c> change re-reads them —
    /// for the board on screen only (task ec11e539).
    /// </summary>
    [Fact]
    public async Task A_goals_change_rereads_the_open_boards_goals_only_task_ec11e539()
    {
        var core = WithProjectBoard(
            StartedCoreWith(Lists(("p1", "Launch", "proj-1"))), "p1");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowProjectBoardAsync(true);
        Assert.Contains(core.Sent, json => json.Contains("\"kind\":\"getProjectGoals\"")
                                           && json.Contains("\"projectId\":\"proj-1\""));
        Assert.False(shell.ProjectBoard.Goals.HasAny);

        var asked = core.Sent.Count(json => json.Contains("\"kind\":\"getProjectGoals\""));
        core.Notify("projectGoals", "some-other-board");
        Assert.Equal(asked, core.Sent.Count(json => json.Contains("\"kind\":\"getProjectGoals\"")));

        core.AnswerOk("getProjectGoals", new
        {
            projectId = "proj-1",
            projectName = "Launch",
            goals = new[] { new { id = "g1", statement = "Ship by spring" } },
            guardrails = Array.Empty<object>(),
            canEdit = false,
        });
        core.Notify("projectGoals", "proj-1");

        Assert.Equal("g1", Assert.Single(shell.ProjectBoard.Goals.Goals).Id);
    }

    /// <summary>
    /// A list with no project has no project board, so the toggle that would reach one is not
    /// drawn — the trade task a66f0a16 made for the single-list board, for the same reason.
    /// </summary>
    [Fact]
    public async Task A_list_with_no_project_is_never_offered_a_project_board_task_f8b844dd()
    {
        var core = StartedCoreWith(Lists(("l1", "Home", null)));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.Null(shell.OpenListProjectId);
        Assert.False(shell.ShowsProjectBoardToggle);
    }

    /// <summary>
    /// The list, its own board and its project's board are three views of one thing, and exactly
    /// one is drawn: asking for either board puts the other away.
    /// </summary>
    [Fact]
    public async Task The_two_boards_are_exclusive_task_f8b844dd()
    {
        var core = WithProjectBoard(
            StartedCoreWith(Lists(("p1", "Launch", "proj-1"))).AnswerOk("board", BoardWith("t1")),
            "p1");
        core.AnswerOk("board", BoardWith("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        await shell.ShowBoardAsync(true);
        Assert.True(shell.IsBoardView);
        Assert.False(shell.ShowsListRows);

        await shell.ShowProjectBoardAsync(true);
        Assert.True(shell.IsProjectBoardView);
        Assert.False(shell.IsBoardView, "the list's own board went away when the project's opened");
        Assert.False(shell.ShowsListRows);

        await shell.ShowBoardAsync(true);
        Assert.True(shell.IsBoardView);
        Assert.False(shell.IsProjectBoardView, "and back the other way");

        await shell.ShowBoardAsync(false);
        Assert.True(shell.ShowsListRows, "with neither on, the list's own rows are what is drawn");
    }

    /// <summary>
    /// The header's Sort &amp; Filters is the project view's own while it is open, and the list's
    /// otherwise (task 4519f4a6, ADEV-713).
    /// </summary>
    [Fact]
    public async Task The_filter_sheet_follows_the_view_on_screen_task_4519f4a6()
    {
        var core = WithProjectBoard(StartedCoreWith(Lists(("p1", "Launch", "proj-1"))), "p1");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        var raised = new List<string?>();
        shell.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        Assert.Same(shell.Tasks, shell.Filters);

        await shell.ShowProjectBoardAsync(true);
        Assert.Same(shell.ProjectBoard, shell.Filters);
        Assert.Contains(nameof(ShellViewModel.Filters), raised);

        await shell.ShowProjectBoardAsync(false);
        Assert.Same(shell.Tasks, shell.Filters);
    }

    /// <summary>
    /// Opening a list that belongs to no project while a project board is on screen goes back to
    /// the list, as it does for the single-list board (task a66f0a16).
    /// </summary>
    [Fact]
    public async Task Opening_a_list_with_no_project_leaves_the_project_board_task_f8b844dd()
    {
        var core = WithProjectBoard(
            StartedCoreWith(Lists(("p1", "Launch", "proj-1"), ("l1", "Home", null)))
                .AnswerOk("rowsForList", EmptyWindow())
                .AnswerOk("rowsForList", EmptyWindow()),
            "p1");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        // The sidebar is in name order, so the app opened Home: go to the board's list first.
        await shell.OpenListAsync("p1", "Launch");
        await shell.ShowProjectBoardAsync(true);
        Assert.True(shell.IsProjectBoardView);

        await shell.OpenListAsync("l1", "Home");

        Assert.False(shell.IsProjectBoardView, "the list it moved to belongs to no project");
        Assert.True(shell.ShowsListRows);
        Assert.False(shell.ShowsProjectBoardToggle);
    }

    /// <summary>
    /// A project board is behind the same <c>project_mode</c> flag as the list's own board, so a
    /// server that takes the flag away closes it.
    /// </summary>
    [Fact]
    public async Task A_project_board_closes_when_the_flag_goes_task_f8b844dd()
    {
        var core = WithProjectBoard(
            StartedCoreWith(Lists(("p1", "Launch", "proj-1"))), "p1");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowProjectBoardAsync(true);
        Assert.True(shell.IsProjectBoardView);
        Assert.True(shell.ProjectModeEnabled, "the flag was on when the board was opened");

        // Queued after the start, which has a LoadFeaturesAsync of its own: the board has to be
        // open BEFORE the flag goes, or this would only be testing that it never opened.
        core.AnswerOk("features", new { projectMode = false });
        await shell.LoadFeaturesAsync();

        Assert.False(shell.ProjectModeEnabled);
        Assert.False(shell.IsProjectBoardView);
        Assert.False(shell.ShowsProjectBoardToggle);
        Assert.True(shell.ShowsListRows, "and the list is still there");
    }

    /// <summary>
    /// A change in ANY of a project board's row lists redraws it — the board has several lists on
    /// screen at once, where the single-list board has one.
    /// </summary>
    /// <remarks>
    /// The narrowing task 05c95986 made for the single-list board still applies: a change in a
    /// list no row draws costs nothing. What this guards is the other half, which a single-list
    /// test cannot — a change in the SECOND row is a change on screen.
    /// </remarks>
    [Fact]
    public async Task A_change_in_any_row_list_redraws_the_project_board_task_f8b844dd()
    {
        var core = WithProjectBoard(
            StartedCoreWith(Lists(("p1", "Launch", "proj-1"))), "p1", "p2");
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.ShowProjectBoardAsync(true);
        Assert.Equal(2, shell.ProjectBoard.Rows.Count);

        for (var i = 0; i < 8; i++)
        {
            core.AnswerOk("projectBoardRows", BoardRows("p1", "p2"))
                .AnswerOk("projectBoardRow", BoardWith("t1"))
                .AnswerOk("projectBoardRow", BoardWith("t1"))
                .AnswerOk("outboxStats", new { hasUnsentWork = false });
        }
        var before = core.SentKinds().Count(kind => kind == "projectBoardRows");

        // The second row's list, which is not the one the shell has open.
        core.NotifyTask("t9", "p2");

        Assert.Equal(before + 1, core.SentKinds().Count(kind => kind == "projectBoardRows"));

        // And a list no row draws is still free.
        var after = core.SentKinds().Count(kind => kind == "projectBoardRows");
        core.NotifyTask("t9", "somewhere-else");
        Assert.Equal(after, core.SentKinds().Count(kind => kind == "projectBoardRows"));
    }

    // ── The sidebar's Projects section (task f8b844dd; core AWTD-1681) ──────────────────────────

    /// <summary>
    /// A sidebar answer carrying a Projects section, which is what the core sends once Project
    /// Mode is on and there is a project to see.
    /// </summary>
    private static object SidebarWithProjects() => new
    {
        myTasks = (object?)null,
        favorites = Array.Empty<object>(),
        // A list in a project is in BOTH sections. That is the core's decision, and a shell that
        // took it out of Lists would be making a different one.
        lists = new object[]
        {
            new { id = "p1", name = "Launch", projectId = "proj-1" },
            new { id = "l1", name = "Home" },
        },
        projects = new object[]
        {
            new
            {
                id = "proj-1",
                name = "Launch",
                color = "#3b82f6",
                lists = new object[] { new { id = "p1", name = "Launch", projectId = "proj-1" } },
            },
            new { id = "proj-2", name = "Empty", color = "#ef4444", lists = Array.Empty<object>() },
        },
    };

    [Fact]
    public async Task The_sidebar_draws_the_projects_section_the_core_sent_task_f8b844dd()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("sidebar", SidebarWithProjects())
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false });
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.True(shell.Sidebar.ShowsProjects);
        Assert.Equal(["Launch", "Empty"], shell.Sidebar.Projects.Select(project => project.Name));
        // Collapsed to begin with, so a project costs one row until it is opened.
        Assert.All(shell.Sidebar.Projects, project => Assert.Empty(project.Lists));
        // A project with no lists keeps its row but offers no chevron.
        Assert.True(shell.Sidebar.Projects[0].CanExpand);
        Assert.False(shell.Sidebar.Projects[1].CanExpand);
    }

    /// <summary>
    /// A project expands to its lists, and stays expanded across the reloads the sidebar does
    /// several times a minute.
    /// </summary>
    /// <remarks>
    /// The expansion is held on the sidebar rather than on the row object, which is rebuilt every
    /// load — the same reason the board's column drafts are held on the board. Kept on the row it
    /// would collapse under the reader whenever anything refreshed.
    /// </remarks>
    [Fact]
    public async Task An_expanded_project_stays_expanded_across_a_reload_task_f8b844dd()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("sidebar", SidebarWithProjects())
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false })
            .AnswerOk("sidebar", SidebarWithProjects());
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        shell.Sidebar.Projects[0].ToggleExpanded();
        Assert.Equal(["Launch"], shell.Sidebar.Projects[0].Lists.Select(list => list.Name));
        Assert.True(shell.Sidebar.Projects[0].IsExpanded);

        await shell.Sidebar.LoadAsync();

        Assert.True(shell.Sidebar.Projects[0].IsExpanded, "and it survived the reload");
        Assert.Single(shell.Sidebar.Projects[0].Lists);
    }

    /// <summary>
    /// No section when the core sent none — which is Project Mode off, or no project this reader
    /// can see. The core answers with no section rather than an empty one, so there is no heading
    /// to draw.
    /// </summary>
    [Fact]
    public async Task No_projects_section_when_the_core_sent_none_task_f8b844dd()
    {
        var core = StartedCoreWith(Lists(("l1", "Home", null)));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();

        Assert.False(shell.Sidebar.ShowsProjects);
        Assert.Empty(shell.Sidebar.Projects);
    }

    /// <summary>
    /// A project opened from the sidebar opens ITS board, whichever list happens to be open — and
    /// leaves a toggle that can dismiss it.
    /// </summary>
    /// <remarks>
    /// The second half is the trap task a66f0a16 closed for the single-list board: the toggle used
    /// to be gated on the open list alone, so opening a project board while a list with no project
    /// was open would hide the only control that dismisses it.
    /// </remarks>
    [Fact]
    public async Task A_project_opened_from_the_sidebar_opens_its_own_board_task_f8b844dd()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("sidebar", SidebarWithProjects())
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false })
            .AnswerOk("lists", Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("projectBoardRows", BoardRows("p1"))
            .AnswerOk("projectBoardRow", BoardWith("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        // Home is open — it belongs to no project, so the header offers nothing to begin with.
        await shell.OpenListAsync("l1", "Home");
        Assert.False(shell.ShowsProjectBoardToggle);

        await shell.OpenProjectBoardAsync("proj-1");

        Assert.True(shell.IsProjectBoardView);
        Assert.Equal("proj-1", shell.ProjectBoard.ProjectId);
        Assert.Single(shell.ProjectBoard.Rows);
        Assert.True(shell.ShowsProjectBoardToggle, "there is a way back out of it");

        await shell.ShowProjectBoardAsync(false);

        Assert.False(shell.IsProjectBoardView);
        Assert.True(shell.ShowsListRows);
        Assert.False(shell.ShowsProjectBoardToggle, "and it is not offered on this list again");
    }

    /// <summary>
    /// The header names the project while the project view is open, and the list again once it is
    /// closed (task dd6b054f, ADEV-713 part 2).
    /// </summary>
    [Fact]
    public async Task The_header_names_the_project_while_its_view_is_open_task_dd6b054f()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("sidebar", SidebarWithProjects())
            .AnswerOk("rowsForList", EmptyWindow())
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false })
            .AnswerOk("lists", Lists(("p1", "Launch", "proj-1")))
            .AnswerOk("projectBoardRows", BoardRows("p1"))
            .AnswerOk("projectBoardRow", BoardWith("t1"));
        using var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.OpenListAsync("l1", "Home");
        Assert.Equal("Home", shell.HeaderTitle);
        var raised = new List<string?>();
        shell.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        await shell.OpenProjectBoardAsync("proj-2");

        Assert.Equal("Empty", shell.HeaderTitle);
        Assert.Contains(nameof(ShellViewModel.HeaderTitle), raised);

        await shell.ShowProjectBoardAsync(false);

        Assert.Equal("Home", shell.HeaderTitle);
    }

    /// <summary>
    /// A post that queues work for a later turn, as a real dispatcher does (task 303f20c2).
    /// </summary>
    /// <remarks>
    /// <see cref="Tick"/> runs only the work queued when it was called, not whatever that work
    /// queues in turn — so a test can tell "coalesced into one turn" from "drained in a loop".
    /// </remarks>
    private sealed class QueueingPost
    {
        private readonly List<Func<Task>> _queued = [];

        public void Post(Func<Task> work) => _queued.Add(work);

        public void Tick()
        {
            var turn = _queued.ToArray();
            _queued.Clear();
            foreach (var work in turn)
            {
                work().GetAwaiter().GetResult();
            }
        }
    }
}
