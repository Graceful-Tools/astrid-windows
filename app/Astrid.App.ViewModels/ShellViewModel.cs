using System.Collections.ObjectModel;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// The window: a sidebar, a list, and the state that spans both.
/// </summary>
/// <remarks>
/// <para>
/// It owns the two smaller view models and the wiring between them — selecting a list opens it,
/// a change notification refreshes what is on screen, a sync updates the "not synced yet"
/// indicator.
/// </para>
/// <para>
/// <b>Notifications arrive on a pool thread.</b> The shell hands in a <see cref="Post"/> that
/// marshals to the UI thread; without one, everything still works in tests and crashes in the app.
/// Making it a required constructor argument rather than an optional property is deliberate: a
/// default that silently does the wrong thing on one of the two callers is worse than a compile
/// error.
/// </para>
/// </remarks>
public sealed class ShellViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// How long after the last command the Outbox is re-read (task 684feb8a): long enough for a
    /// write that is delivered at once to be gone, so "not synced yet" does not blink while online.
    /// </summary>
    public static readonly TimeSpan OutboxSettle = TimeSpan.FromSeconds(1);

    /// <summary>The core, watched: each answer asks for the Outbox to be re-read.</summary>
    private readonly IAstridCore _core;
    /// <summary>The same core unwatched, for the re-read itself, which must not ask for another.</summary>
    private readonly IAstridCore _unwatchedCore;
    private readonly Func<Task> _outboxSettle;
    /// <summary>Counts answered commands, so only the pause after the last one ends in a read.</summary>
    private int _commandsAnswered;
    /// <summary>The task whose row was last chosen, by tap or by moving the selection.</summary>
    private string? _lastSelectedRowId;
    private readonly Action<Func<Task>> _post;
    /// <summary>What this screen remembers about its own furniture (task ab4cb9ee).</summary>
    private readonly IDevicePreferences _device;
    private bool _hasUnsentWork;
    private int _refusedWrites;
    /// <summary>
    /// How many refused writes the last retry was able to send again, or null before one was
    /// asked for — and after one the core could not answer, which is a failure and not "none"
    /// (task 84e077ca).
    /// </summary>
    private int? _lastRetryRevived;
    /// <summary>
    /// How many sync passes have been asked for and not yet answered. A count rather than a
    /// flag, because a second request is not refused — the core queues it behind the first
    /// (task 3173727d) — and a flag would read "done" the moment the first came back.
    /// </summary>
    private int _syncsInFlight;
    private bool _needsSignIn;
    private bool _projectModeEnabled = true;
    private bool _googleTasksEnabled = true;
    private bool _publicListsEnabled = true;
    private string? _statusMessage;
    private bool _isOffline;
    /// <summary>
    /// Optimistic on purpose: the core's sink starts down and announces itself only when it
    /// connects, so a window that began by claiming live updates were off would be wrong for the
    /// second before the first connection, at every launch. A launch with no network at all is
    /// covered by the sync pass, which sets <see cref="ShowsOffline"/> and outranks this anyway.
    /// </summary>
    private bool _isStreamDown;
    private bool _disposed;
    private bool _isBoardView;
    private bool _isProjectBoardView;
    private string? _listImageSource;
    private bool _isChatOpen;
    private bool _isSidebarOpen;
    private bool _isPaletteOpen;
    private bool _isSettingsOpen;
    private bool _isTourOpen;

    /// <param name="post">
    /// Runs work on the UI thread. Given by the shell; a test passes something that runs it inline.
    /// </param>
    /// <param name="device">
    /// Which panes this screen was left with. Optional, and a store that remembers nothing by
    /// default: a window that opens with both panes beside the work is the right answer when there
    /// is nowhere to read an answer from, and a test gets a predictable window without a file.
    /// </param>
    /// <param name="passkeys">
    /// Windows Hello, passed through to the Account page (task e61a3e60). Optional, and nothing
    /// else in the window reads it.
    /// </param>
    /// <param name="outboxSettle">
    /// The pause between the last command and re-reading the Outbox (task 684feb8a). Given by a test
    /// that wants to say when it ends; otherwise <see cref="OutboxSettle"/>.
    /// </param>
    public ShellViewModel(
        IAstridCore core,
        Action<Func<Task>> post,
        IDevicePreferences? device = null,
        IPasskeyCeremony? passkeys = null,
        Func<Task>? outboxSettle = null)
    {
        _unwatchedCore = core;
        _outboxSettle = outboxSettle ?? (() => Task.Delay(OutboxSettle));
        core = new WatchedCore(core, () => _ = RereadOutboxOnceSettledAsync());
        _core = core;
        _post = post;
        _device = device ?? NoDevicePreferences.Instance;
        // Read before anything can write: both default to open, which is how the three-column
        // layout is meant to read and what astrid-web's two hooks default to.
        _isSidebarOpen = _device.Flag(DevicePreferences.SidebarOpen, true);
        _isChatOpen = _device.Flag(DevicePreferences.ChatOpen, true);
        Sidebar = new SidebarViewModel(core, _device);
        Tasks = new TaskListViewModel(core);
        SignIn = new SignInViewModel(core);
        Detail = new TaskDetailViewModel(core);
        Board = new BoardViewModel(core);
        ProjectBoard = new ProjectBoardViewModel(core);
        ListSettings = new ListSettingsViewModel(core);
        Insights = new ListInsightsViewModel(core);
        Chat = new ChatViewModel(core, isOffline: () => ShowsOffline);
        Settings = new SettingsViewModel(core, passkeys);
        Notifications = new NotificationsViewModel(core);
        PublicLists = new PublicListsViewModel(core);
        PublicList = new PublicListViewModel(core);
        _core.Changed += OnChanged;

        // The subtask layout decides where a subtask sits on every row and in the open task
        // (task 6ac2639a). A change has to be seen at once, not after the next sync.
        Settings.Tasks.DisplayModeChanged += () => _post(async () =>
        {
            await Tasks.RefreshAsync();
            if (IsBoardView)
            {
                await Board.RefreshAsync();
            }
            if (IsProjectBoardView)
            {
                await ProjectBoard.RefreshAsync();
            }
            if (Detail.IsOpen)
            {
                await Detail.ReloadAsync();
            }
        });

        // The board follows the list's sort and filters (task c237e69d, ADEV-704): the core applies
        // the list's view to the board's columns, so a view chosen on the board redraws it.
        Tasks.ViewChanged += () => _post(async () =>
        {
            if (IsBoardView)
            {
                await Board.RefreshAsync();
            }
        });

        // The board's expanded card and the open detail are one fact seen from two sides
        // (task 91a25b8a). Closing the detail — from its own menu, or by opening a different
        // list — collapses the card; a card the board no longer has closes the detail it was
        // drawn under. Neither side loops: each only acts when the other has actually moved.
        Detail.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TaskDetailViewModel.IsOpen) && !Detail.IsOpen)
            {
                Board.Collapse();
            }
            if (args.PropertyName is nameof(TaskDetailViewModel.IsOpen) or nameof(TaskDetailViewModel.IsFullScreen))
            {
                RaiseDetailPlacement();
            }
        };
        // The sign-in screen taking the window ends the settings (task 3f5834ed): a settings screen
        // under a sign-in screen is one nobody asked for, and one that would still be there after
        // signing back in. Keyed on the screen itself — the shell's own NeedsSignIn flag is set by
        // any answer that says the session is stale, including one the settings screen just got,
        // and closing on that shut the settings the moment they opened.
        SignIn.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SignInViewModel.NeedsSignIn) && SignIn.NeedsSignIn)
            {
                IsSettingsOpen = false;
            }
        };
        Tasks.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TaskListViewModel.IsEmpty))
            {
                Raise(nameof(ShowsEmptyList));
            }
            if (args.PropertyName == nameof(TaskListViewModel.ListId))
            {
                OnOpenListChanged();
            }
            if (args.PropertyName == nameof(TaskListViewModel.Access))
            {
                RaiseHeader();
            }
            if (args.PropertyName == nameof(TaskListViewModel.ListName))
            {
                Raise(nameof(HeaderTitle));
            }
        };
        // A list whose board was created or taken away elsewhere: the sidebar's next load carries
        // the new answer, so the header follows it without being told. The raise only — leaving a
        // board somebody is looking at is for a list CHANGE, since these collections are rebuilt
        // several times a minute and a momentary gap is not somebody moving.
        Sidebar.Favorites.CollectionChanged += (_, _) => RaiseBoardAvailability();
        Sidebar.Lists.CollectionChanged += (_, _) => RaiseBoardAvailability();
        // A project renamed elsewhere arrives with the sidebar's next load; the header follows.
        Sidebar.Projects.CollectionChanged += (_, _) => Raise(nameof(HeaderTitle));
        Board.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(BoardViewModel.HasBoard))
            {
                // Now, not when the load ends: it goes on to read the goals over the network.
                Raise(nameof(ShowsNoBoardNotice));
            }
            if (args.PropertyName != nameof(BoardViewModel.ExpandedTaskId))
            {
                return;
            }
            if (Board.ExpandedTaskId is null && IsBoardView && Detail.IsOpen)
            {
                _ = Detail.CloseAsync();
            }
            RaiseDetailPlacement();
        };
    }

    /// <summary>
    /// Reminders that have come due and want a banner.
    /// </summary>
    /// <remarks>
    /// An event rather than a collection: a reminder is a moment, not a state, and what the shell
    /// does with it — a toast, a window, a sound — is a platform decision this layer must not
    /// make. Nothing marks itself shown here either: the shell says so once a banner is actually
    /// on screen, because one that failed to appear is still owed.
    /// </remarks>
    public event Action<IReadOnlyList<Reminder>>? RemindersDue;

    /// <summary>
    /// The core as this window asks it. Anything that sends commands for the window sends them
    /// here, so a write made anywhere is one the header hears about (task 684feb8a).
    /// </summary>
    public IAstridCore Core => _core;

    public SidebarViewModel Sidebar { get; }

    public TaskListViewModel Tasks { get; }

    public SignInViewModel SignIn { get; }

    /// <summary>The open task, when there is one.</summary>
    public TaskDetailViewModel Detail { get; }

    /// <summary>The board the open list belongs to, when it belongs to one.</summary>
    public BoardViewModel Board { get; }

    /// <summary>
    /// The project's whole board: every chosen list a row, the project's statuses the columns
    /// (task f8b844dd).
    /// </summary>
    public ProjectBoardViewModel ProjectBoard { get; }

    /// <summary>The open list's settings and members, loaded when they are asked for.</summary>
    public ListSettingsViewModel ListSettings { get; }

    /// <summary>
    /// Tasks matching <paramref name="query"/>, for a picker that needs to name one — the "waiting
    /// on…" picker is the first (task 7462618e).
    /// </summary>
    /// <remarks>
    /// What counts as a match is <c>searchTasks</c>'s, as it is for the search box; a picker with
    /// its own idea of matching would be a second search. An empty query matches nothing, and a
    /// failure is an empty result rather than an error line — the dialog has nowhere to put one,
    /// and a picker that finds nothing reads the same either way.
    /// </remarks>
    public async Task<IReadOnlyList<TaskRow>> SearchTasksAsync(string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }
        var response = await _core.CallAsync(
            Commands.SearchTasks(query, limit: 20), cancellationToken);
        return response.Ok ? response.Read<RowWindow>()?.Rows ?? [] : [];
    }

    /// <summary>What the open list has been doing lately (task 48c624ad).</summary>
    public ListInsightsViewModel Insights { get; }

    /// <summary>The open list's conversation.</summary>
    public ChatViewModel Chat { get; }

    /// <summary>The account, and how it wants to be reminded.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>The bell: the inbox and its unread count.</summary>
    public NotificationsViewModel Notifications { get; }

    /// <summary>
    /// Whether the board is offered. The web gates it on the <c>project_mode</c> flag; a flag the
    /// server has not been asked about yet counts as on, because the web only hides what it has
    /// been told to hide.
    /// </summary>
    public bool ProjectModeEnabled
    {
        get => _projectModeEnabled;
        private set
        {
            if (Set(ref _projectModeEnabled, value))
            {
                RaiseHeader();
            }
        }
    }

    /// <summary>
    /// The project the open list belongs to, or null when it belongs to none (task f8b844dd).
    /// </summary>
    /// <remarks>
    /// Read off the sidebar's own summary of the open list, for the reason
    /// <see cref="OpenListHasBoard"/> is — it is the same fact, and asking the core for the board
    /// would be a round trip to learn something already on screen. It is what the project board is
    /// opened with: that board is a project's, not a list's.
    /// </remarks>
    public string? OpenListProjectId => Sidebar.Favorites.Concat(Sidebar.Lists)
        .FirstOrDefault(list => list.Id == Tasks.ListId)?.ProjectId;

    /// <summary>
    /// What the header's title says: the project's name while the project view is open, else the
    /// open list's (task dd6b054f, ADEV-713 part 2).
    /// </summary>
    /// <remarks>
    /// The project view is a project's, not the list that happened to be open when it was reached,
    /// so naming that list would title the screen after something it is not showing. A project the
    /// sidebar has not caught up with keeps the list's name rather than a blank.
    /// </remarks>
    public string HeaderTitle =>
        IsProjectBoardView && Sidebar.ProjectName(ProjectBoard.ProjectId) is { } project
            ? project
            : Tasks.ListName;

    /// <summary>
    /// Whether the open list belongs to a project board at all — astrid-web's
    /// <c>hasProjectBoard</c> (task a66f0a16).
    /// </summary>
    /// <remarks>
    /// Read from the sidebar's own summary of the open list, which carries <c>projectId</c> for
    /// every real list, rather than by asking the core for the board: the question has to be
    /// answered before the header is drawn, and one more round trip per list opened would be a
    /// toggle that appears a moment late. A list the sidebar has not loaded yet, and My Tasks —
    /// a filter, not a list — have no board, which is the right answer for both.
    /// </remarks>
    public bool OpenListHasBoard =>
        !string.IsNullOrEmpty(Sidebar.Favorites.Concat(Sidebar.Lists)
            .FirstOrDefault(list => list.Id == Tasks.ListId)?.ProjectId);

    /// <summary>
    /// Whether the list header offers the board at all (task a66f0a16).
    /// </summary>
    /// <remarks>
    /// Both gates: the account has to be offered boards, and this list has to have one.
    /// astrid-web's header draws nothing at all in either case — a control whose only outcome is
    /// a notice saying there is nothing to show is worse than no control.
    /// </remarks>
    // And in the project view, whose list/board switch it is too (task d354ed6c): a project opens
    // like a list, so it takes the list's switch rather than a control of its own.
    public bool ShowsBoardToggle => HasControl("viewSwitch") && HasBoardToTurnTo;

    /// <summary>
    /// Whether the list/board switch reads "board": the open list's board, or in the project view
    /// the core's mode for the project (task d354ed6c).
    /// </summary>
    public bool IsBoardSwitchOn => IsProjectBoardView ? ProjectBoard.IsBoardMode : IsBoardView;

    /// <summary>
    /// The list/board switch: the open list's board, or in the project view its mode, saved as this
    /// person's view of the project (task d354ed6c).
    /// </summary>
    public async Task SwitchBoardAsync(bool board, CancellationToken cancellationToken = default)
    {
        if (IsProjectBoardView)
        {
            await ProjectBoard.SetViewModeAsync(board ? "board" : "list", cancellationToken);
            Raise(nameof(IsBoardSwitchOn));
            RaiseHeader();
            return;
        }
        await ShowBoardAsync(board, cancellationToken);
    }

    /// <summary>
    /// Whether the header offers the project's whole board — every chosen list as a row
    /// (task f8b844dd).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The same two gates as <see cref="ShowsBoardToggle"/>, because it is the same project: a
    /// list that has a board has a project, and a project board is that project seen whole rather
    /// than through one of its lists.
    /// </para>
    /// <para>
    /// Plus one more case: a board opened from the sidebar's Projects section, where the open list
    /// may belong to no project at all. Without it the toggle that dismisses the board would be
    /// hidden by the very act of opening it — the trap task a66f0a16 closed for the single-list
    /// board, where the only way back was to open the board's own list again.
    /// </remarks>
    public bool ShowsProjectBoardToggle => HasControl("viewSwitch") && HasBoardToTurnTo;

    // ── The header's controls (task 4bb4201f, astrid-core ADEV-945/997) ─────────────────────────
    //
    // Which controls the header shows, and in what order, is the core's `surfaceHeader`. This says
    // what is on screen and maps each id onto the buttons this shell draws for it:
    //
    // - `sidebarToggle` is the sidebar's own rail, which stands in its place while it is hidden.
    // - `viewSwitch` is one button per view it can turn to: the messages, the board, the project.
    // - `funnel` and `gear` are themselves, with the two differences noted on each.

    private bool HasBoardToTurnTo =>
        ProjectModeEnabled && (OpenListHasBoard || IsProjectBoardView);

    /// <summary>The core's answer for what is on screen now.</summary>
    /// <remarks>
    /// Asked each time rather than kept: it is a pure function of facts that change in a dozen
    /// places, and a kept answer would be stale after whichever one forgot to ask again.
    /// </remarks>
    private IReadOnlyList<HeaderControl> HeaderControls => AstridClient.SurfaceHeader(new SurfaceHeaderInput
    {
        Surface = IsProjectBoardView ? "project" : Tasks.IsSynthesisedView ? "systemList" : "list",
        View = IsBoardSwitchOn ? "board" : "list",
        CanManage = Tasks.Access.CanManage,
        Member = Tasks.Access.IsMember,
        Public = !IsProjectBoardView && Tasks.Access.IsPublic,
        SidebarCollapsed = !IsSidebarOpen,
        ChatPaneHidden = !IsChatOpen,
        HasBoard = ProjectModeEnabled && OpenListHasBoard,
        ProjectModeOffered = ProjectModeEnabled,
    });

    private bool HasControl(string id) => HeaderControls.Any(control => control.Id == id);

    private bool HasListGear => HeaderControls.Any(control => control.Opens == "listSettings");

    /// <summary>
    /// Whether the switch offers the messages: only while they are not already beside the list. The
    /// pane has its own button to close it. A project has no messages of its own.
    /// </summary>
    public bool ShowsMessagesSwitch =>
        HasControl("viewSwitch") && !IsProjectBoardView && !IsChatOpen;

    /// <summary>Whether the header offers Sort &amp; Filters.</summary>
    /// <remarks>
    /// The rule puts a named list's behind its gear, in List Settings › Filters. This shell's list
    /// settings have no such section, so the funnel stays wherever that gear is.
    /// </remarks>
    public bool ShowsFilters => HasControl("funnel") || HasListGear;

    /// <summary>
    /// Whether the header offers the open list's settings. Not on My Tasks, which has no list to
    /// configure, nor on a project: this shell has no project settings, and the button would open
    /// those of whichever list was open before it.
    /// </summary>
    public bool ShowsListSettings => HasListGear;

    /// <summary>Something the header's rule asks about moved: redraw its controls.</summary>
    private void RaiseHeader()
    {
        Raise(nameof(ShowsBoardToggle));
        Raise(nameof(ShowsProjectBoardToggle));
        Raise(nameof(ShowsMessagesSwitch));
        Raise(nameof(ShowsFilters));
        Raise(nameof(ShowsListSettings));
    }

    /// <summary>Whether Google Tasks linking is offered (the <c>google_tasks</c> flag).</summary>
    public bool GoogleTasksEnabled
    {
        get => _googleTasksEnabled;
        private set => Set(ref _googleTasksEnabled, value);
    }

    /// <summary>
    /// Whether the public list browser is offered (the server's <c>public_lists</c> flag, web
    /// ADEV-884; task 01666956). Off, the server already answers the catalogue empty and refuses
    /// a copy, so this only takes away a door that opens onto nothing.
    /// </summary>
    public bool PublicListsEnabled
    {
        get => _publicListsEnabled;
        private set => Set(ref _publicListsEnabled, value);
    }

    /// <summary>Read the flags from the cache and gate the surfaces.</summary>
    public async Task LoadFeaturesAsync(CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.Features(), cancellationToken);
        if (!response.Ok || response.Read<Features>() is not { } features)
        {
            return;
        }
        ProjectModeEnabled = features.ProjectMode ?? true;
        GoogleTasksEnabled = features.GoogleTasks ?? true;
        PublicListsEnabled = features.PublicLists ?? true;
        Sidebar.PublicSectionsAllowed = PublicListsEnabled;
        // A board somebody is looking at that the server has just taken away closes; the list
        // is still there.
        if (!ProjectModeEnabled && IsBoardView)
        {
            await ShowBoardAsync(false, cancellationToken);
        }
        // The project board is behind the same flag, so it leaves the same way (task f8b844dd).
        if (!ProjectModeEnabled && IsProjectBoardView)
        {
            await ShowProjectBoardAsync(false, cancellationToken);
        }
    }

    /// <summary>
    /// Whether to show the first-run tour.
    /// </summary>
    /// <remarks>
    /// Three things somebody cannot discover by looking: the global hotkey, the palette, and that
    /// the bare keys do anything at all. Everything else in this app is on screen.
    /// </remarks>
    public bool IsTourOpen
    {
        get => _isTourOpen;
        private set => Set(ref _isTourOpen, value);
    }

    /// <summary>
    /// Show the tour if this machine has not seen it.
    /// </summary>
    /// <remarks>
    /// Not while signed out. It landed on top of the sign-in card on a fresh machine, telling
    /// somebody about a hotkey for a window with nothing in it and a palette that can find nothing
    /// — and it marks itself seen when dismissed, so the one moment it was written for was the one
    /// moment it was spent on.
    /// </remarks>
    public async Task MaybeShowTourAsync(CancellationToken cancellationToken = default)
    {
        if (SignIn.NeedsSignIn)
        {
            return;
        }
        var response = await _core.CallAsync(Commands.HasSeenTour(), cancellationToken);
        if (response.Ok
            && response.Value.TryGetProperty("seen", out var seen)
            && !seen.GetBoolean())
        {
            IsTourOpen = true;
        }
    }

    /// <summary>Close the tour, and do not show it again on this machine.</summary>
    public async Task DismissTourAsync(CancellationToken cancellationToken = default)
    {
        IsTourOpen = false;
        await _core.CallAsync(Commands.TourSeen(), cancellationToken);
    }

    /// <summary>
    /// What the palette found.
    /// </summary>
    /// <remarks>
    /// Ranked in the core with the Mac's matcher. This class asks and shows; it does not decide
    /// which row is the best answer, because that ranking is the difference between a palette and
    /// a list of everything.
    /// </remarks>
    public ObservableCollection<PaletteRow> PaletteRows { get; } = [];

    public bool IsPaletteOpen
    {
        get => _isPaletteOpen;
        private set => Set(ref _isPaletteOpen, value);
    }

    /// <summary>
    /// Whether the settings cover the window (task 3f5834ed).
    /// </summary>
    /// <remarks>
    /// The web takes settings over its main surface — a hub of categories with the chosen page
    /// beside it — rather than fitting them into a flyout, and so does this. One flag, read by
    /// the page that draws it and by the tests; the sign-in screen taking the window ends it.
    /// </remarks>
    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        private set => Set(ref _isSettingsOpen, value);
    }

    /// <summary>The page the settings open on: the first, unless something asked for another.</summary>
    public string SettingsPage { get; private set; } = FirstSettingsPage;

    private const string FirstSettingsPage = "Account";

    /// <summary>Open or close the settings. Opening shuts the palette: one thing over the window at a time.</summary>
    public void ShowSettings(bool open) => ShowSettings(open, FirstSettingsPage);

    /// <summary>Open the settings on Agents &amp; Connections, where an agent gets a connection (task dc2985af).</summary>
    public void ShowAgentSettings() => ShowSettings(true, "Agents");

    private void ShowSettings(bool open, string page)
    {
        if (open)
        {
            IsPaletteOpen = false;
        }
        // Before the flag: the view reads the page when the flag goes up.
        SettingsPage = page;
        IsSettingsOpen = open;
    }

    /// <summary>Open or close the palette. Opening fills it, so it teaches what it can do.</summary>
    public async Task ShowPaletteAsync(bool open, CancellationToken cancellationToken = default)
    {
        IsPaletteOpen = open;
        if (open)
        {
            await SearchPaletteAsync(string.Empty, cancellationToken);
        }
        else
        {
            PaletteRows.Clear();
        }
    }

    public async Task SearchPaletteAsync(string query, CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.Palette(query), cancellationToken);
        if (!response.Ok)
        {
            return;
        }
        var palette = response.Read<Palette>();
        PaletteRows.Clear();
        foreach (var row in palette?.Rows ?? [])
        {
            PaletteRows.Add(row);
        }
    }

    /// <summary>
    /// Do what a palette row says.
    /// </summary>
    /// <remarks>
    /// A list opens it, a task opens it, and a command is dispatched by the action name the shared
    /// keyboard table carries — the same names web uses, so one action is not described two ways.
    /// </remarks>
    public async Task RunPaletteRowAsync(PaletteRow row, CancellationToken cancellationToken = default)
    {
        IsPaletteOpen = false;
        switch (row.Kind)
        {
            case "list":
                await OpenListAsync(row.Id, row.Title, cancellationToken);
                break;
            case "task":
                await OpenTaskAsync(row.Id, cancellationToken);
                break;
            default:
                PaletteCommandRequested?.Invoke(row.Id);
                break;
        }
    }

    /// <summary>
    /// A command was chosen in the palette.
    /// </summary>
    /// <remarks>
    /// Raised rather than run here: the actions are the keyboard scheme's, and the shell already
    /// has one place that carries them out. Two implementations of "new task" is how they come to
    /// differ.
    /// </remarks>
    public event Action<string>? PaletteCommandRequested;

    /// <summary>Load the account screen.</summary>
    public async Task LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        await Settings.LoadAsync(cancellationToken);
        // This screen asks the server for the account, so it is often the first to notice an
        // expired session — which belongs on the sign-in screen rather than beside somebody's name.
        NeedsSignIn |= Settings.NeedsSignIn;
    }

    /// <summary>
    /// Whether the list sidebar is beside the work (task ab4cb9ee).
    /// </summary>
    /// <remarks>
    /// Hidden, the column becomes a 48px rail holding only the button that brings it back, which
    /// is what astrid-web's <c>sidebar-rail</c> is — the alternative, a column that vanishes
    /// entirely, leaves the way back somewhere else on the screen from the way out.
    /// </remarks>
    public bool IsSidebarOpen
    {
        get => _isSidebarOpen;
        private set => Set(ref _isSidebarOpen, value);
    }

    /// <summary>Show or hide the list sidebar, and remember which on this device.</summary>
    public void ShowSidebar(bool open)
    {
        IsSidebarOpen = open;
        _device.SetFlag(DevicePreferences.SidebarOpen, open);
    }

    /// <summary>Whether the conversation is on screen.</summary>
    public bool IsChatOpen
    {
        get => _isChatOpen;
        private set
        {
            if (Set(ref _isChatOpen, value))
            {
                RaiseHeader();
            }
        }
    }

    /// <summary>Show or hide the conversation for the open list.</summary>
    /// <remarks>
    /// Remembered per device since task ab4cb9ee. It used to default to shut at every launch, so
    /// the messages pane was something you re-opened each time rather than part of the layout.
    /// </remarks>
    public async Task ShowChatAsync(bool open, CancellationToken cancellationToken = default)
    {
        IsChatOpen = open;
        _device.SetFlag(DevicePreferences.ChatOpen, open);
        if (open)
        {
            await Chat.OpenAsync(Tasks.ListId, cancellationToken);
        }
        else
        {
            Chat.Closed();
        }
    }

    /// <summary>Load the open list's settings.</summary>
    public async Task LoadListSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(Tasks.ListId))
        {
            return;
        }
        ListSettings.IsOpen = true;
        await ListSettings.LoadAsync(Tasks.ListId, cancellationToken);
        // Membership is the one screen that reaches the network on its own, so it is usually the
        // first to notice an expired session. That belongs on the sign-in screen, not in a red line
        // beside an empty member list.
        NeedsSignIn |= ListSettings.NeedsSignIn;
    }

    /// <summary>
    /// Ask for the open list's insights (task 48c624ad).
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="LoadListSettingsAsync"/> because it is a server-computed read over
    /// history this device does not hold: the rest of the flyout draws from the cache first and
    /// catches up, and this has nothing to draw until the round trip answers. Asked here rather
    /// than in the flyout's code-behind so that which list is open stays the shell's fact.
    /// </remarks>
    public async Task LoadListInsightsAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrEmpty(Tasks.ListId))
        {
            await Insights.LoadAsync(Tasks.ListId, cancellationToken);
        }
    }

    /// <summary>
    /// Delete the open list.
    /// </summary>
    /// <remarks>
    /// Through the Outbox like every other write, so it works offline — and it takes the list from
    /// everybody it is shared with, which is why the button that calls this asks first.
    /// </remarks>
    public async Task DeleteListAsync(CancellationToken cancellationToken = default)
    {
        var listId = Tasks.ListId;
        if (string.IsNullOrEmpty(listId))
        {
            return;
        }
        var response = await _core.CallAsync(Commands.DeleteList(listId), cancellationToken);
        if (response.Ok || response.IsStillPending)
        {
            await Sidebar.LoadAsync(cancellationToken);
        }
    }

    /// <summary>Leave the open list, and stop showing it.</summary>
    public async Task LeaveListAsync(CancellationToken cancellationToken = default)
    {
        if (await ListSettings.LeaveAsync(cancellationToken))
        {
            await Sidebar.LoadAsync(cancellationToken);
        }
    }

    /// <summary>Leave the open list's project, and stop showing the lists it gave (task 4842c482).</summary>
    public async Task LeaveProjectAsync(CancellationToken cancellationToken = default)
    {
        if (await ListSettings.LeaveProjectAsync(cancellationToken))
        {
            await Sidebar.LoadAsync(cancellationToken);
        }
    }

    /// <summary>Hand the open list to another member and leave it — one call, then the sidebar redraws without it.</summary>
    public async Task TransferListOwnershipAsync(string newOwnerId, CancellationToken cancellationToken = default)
    {
        if (await ListSettings.TransferOwnershipAsync(newOwnerId, cancellationToken))
        {
            await Sidebar.LoadAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Whether the board is on screen instead of the list.
    /// </summary>
    /// <remarks>
    /// A view of the same tasks, not a different set: the board and the list show one list's work
    /// two ways, which is why this is a flag here rather than a separate screen with its own
    /// loading and its own idea of what is selected.
    /// </remarks>
    public bool IsBoardView
    {
        get => _isBoardView;
        private set
        {
            if (Set(ref _isBoardView, value))
            {
                Raise(nameof(ShowsNoBoardNotice));
                Raise(nameof(ShowsEmptyList));
                Raise(nameof(ShowsListRows));
                Raise(nameof(IsBoardSwitchOn));
                RaiseHeader();
                RaiseDetailPlacement();
            }
        }
    }

    /// <summary>
    /// Whether the project's whole board is on screen instead of the list (task f8b844dd).
    /// </summary>
    /// <remarks>
    /// A third state of one view rather than a second flag that can agree with
    /// <see cref="IsBoardView"/>: a list, its own board, and its project's board are three ways of
    /// looking at the same work, and exactly one of them is drawn. <see cref="ShowProjectBoardAsync"/>
    /// is what keeps them exclusive.
    /// </remarks>
    public bool IsProjectBoardView
    {
        get => _isProjectBoardView;
        private set
        {
            if (Set(ref _isProjectBoardView, value))
            {
                Raise(nameof(ShowsEmptyList));
                Raise(nameof(ShowsListRows));
                // The toggle is offered while this is open even on a list with no project, so
                // there is always a way back; so its visibility moves with this.
                RaiseHeader();
                Raise(nameof(IsBoardSwitchOn));
                Raise(nameof(HeaderTitle));
                Raise(nameof(Filters));
                RaiseDetailPlacement();
            }
        }
    }

    /// <summary>
    /// What the header's Sort &amp; Filters draws and saves: the project view's own while it is open,
    /// else the open list's (task 4519f4a6, ADEV-713 part 3).
    /// </summary>
    /// <remarks>
    /// The project view is a project's, so filtering it through the list that happened to be open
    /// would narrow a list nobody is looking at. The single-list board draws the list's own view
    /// (the core's D76), so it keeps the list's sheet.
    /// </remarks>
    public IFilterSheet Filters => IsProjectBoardView ? ProjectBoard : Tasks;

    /// <summary>
    /// Whether the list's own rows are what is drawn — neither board is.
    /// </summary>
    /// <remarks>
    /// One property rather than a negation of two in the markup, because there are two of them
    /// now and a third view added later would otherwise have to be remembered at every binding
    /// site. The quick-add field and the rows both hang off this.
    /// </remarks>
    public bool ShowsListRows => !IsBoardView && !IsProjectBoardView;

    /// <summary>
    /// Whether to say that this list has no board.
    /// </summary>
    /// <remarks>
    /// A backstop rather than the ordinary case since task a66f0a16: the toggle is now offered
    /// only on a list the sidebar says has a board, so the way to reach this is for the board to
    /// have gone between that answer and the <c>board</c> one. It is still worth drawing — a blank
    /// white pane reads as a board that failed to load rather than one that was never there.
    /// </remarks>
    public bool ShowsNoBoardNotice => IsBoardView && !Board.HasBoard;

    /// <summary>The header's board toggle may have come or gone: redraw it.</summary>
    private void RaiseBoardAvailability()
    {
        Raise(nameof(OpenListHasBoard));
        Raise(nameof(OpenListProjectId));
        RaiseHeader();
    }

    /// <summary>
    /// A different list is open: the toggle follows it, a board it does not have is left
    /// (task a66f0a16), and a board it does have is loaded (task 7e802a6e).
    /// </summary>
    /// <remarks>
    /// <para>
    /// astrid-web does the same in <c>TaskManagerView</c>. Without the first half the board would
    /// stay on screen showing its no-board notice, and the toggle that would have dismissed it is
    /// now hidden — no way back to the list but to open the board's own list again.
    /// </para>
    /// <para>
    /// Without the second half the board was only ever loaded by the toggle, so moving between two
    /// board lists left the first one's cards on screen. Worse than stale: the board writes through
    /// the list id it was loaded with, so a card added or moved there would have been filed into a
    /// list nobody had open.
    /// </para>
    /// </remarks>
    private void OnOpenListChanged()
    {
        RaiseBoardAvailability();
        if (IsProjectBoardView)
        {
            // The project board follows the open list for the reason the board does, and for one
            // more: a list in ANOTHER project is another board entirely, so leaving it on screen
            // would be a board whose rows belong to a project nobody has open. A list with no
            // project leaves it (task f8b844dd).
            if (OpenListProjectId is { Length: > 0 })
            {
                _post(() => ShowProjectBoardAsync(true));
            }
            else
            {
                _ = ShowProjectBoardAsync(false);
            }
            return;
        }
        if (!IsBoardView)
        {
            return;
        }
        if (OpenListHasBoard)
        {
            // Posted, because loading the new board is a round trip; the same path the toggle takes,
            // so the open task is reconciled against the new board rather than left on a card that
            // belongs to the list just closed.
            _post(() => ShowBoardAsync(true));
        }
        else
        {
            // Synchronous in this direction: leaving the board loads nothing.
            _ = ShowBoardAsync(false);
        }
    }

    /// <summary>Swap between the list and its board.</summary>
    /// <remarks>
    /// An open task comes along when it can. Switching to the board with a task open expands its
    /// card, so the thing being read is still on screen; switching back to the list collapses
    /// the card and the pane takes over. A task open in the side pane that is on no card — the
    /// board is still loading, or the list has no board — is closed rather than left floating
    /// beside a view it has no place in.
    /// </remarks>
    public async Task ShowBoardAsync(bool board, CancellationToken cancellationToken = default)
    {
        if (board && IsProjectBoardView)
        {
            // The three views are exclusive, and this one wins because it was just asked for.
            IsProjectBoardView = false;
        }
        IsBoardView = board;
        if (board)
        {
            await Board.LoadAsync(Tasks.ListId, cancellationToken);
            if (Detail.IsOpen && Detail.TaskId is { } open && Board.Has(open))
            {
                Board.Expand(open);
            }
            else if (Detail.IsOpen)
            {
                await Detail.CloseAsync(cancellationToken);
            }
        }
        else
        {
            Board.Collapse();
        }
        Raise(nameof(ShowsNoBoardNotice));
        RaiseDetailPlacement();
    }

    /// <summary>
    /// Whether the open task is drawn inside its card on the board, as astrid-web's board draws
    /// it (task 91a25b8a).
    /// </summary>
    /// <summary>
    /// Swap between the list and its project's whole board (task f8b844dd).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Opened with the PROJECT's id, not the list's: a project board is several lists' cards under
    /// one project's columns, so the list that happens to be open is only how the reader got here.
    /// A list with no project has no project board, and the toggle that would reach it is not
    /// drawn.
    /// </para>
    /// <para>
    /// An open task stays in the side pane rather than being drawn inside its card. The single-list
    /// board opens a card in place because astrid-web's does; a swimlane is the wrong shape for it
    /// — the detail would be as tall as the row and push every other row off the screen — so the
    /// pane keeps the task on screen without moving the board.
    /// </para>
    /// </remarks>
    public Task ShowProjectBoardAsync(bool board,
        CancellationToken cancellationToken = default) =>
        board
            ? OpenProjectBoardAsync(OpenListProjectId, cancellationToken)
            : OpenProjectBoardAsync(null, cancellationToken);

    /// <summary>
    /// Open a named project's board, or close the board with <c>null</c> (task f8b844dd).
    /// </summary>
    /// <remarks>
    /// This is what the sidebar's Projects section calls: a project there is not the open list's,
    /// and the reader has not chosen a list at all. The header's toggle goes through
    /// <see cref="ShowProjectBoardAsync"/>, which is this with the open list's project — one path,
    /// so a board opened either way is the same board.
    /// </remarks>
    public async Task OpenProjectBoardAsync(string? projectId,
        CancellationToken cancellationToken = default)
    {
        var opening = !string.IsNullOrEmpty(projectId);
        if (opening && IsBoardView)
        {
            // Exclusive, as in ShowBoardAsync, and the card opened in place goes with the view.
            Board.Collapse();
            IsBoardView = false;
        }
        IsProjectBoardView = opening;
        if (opening)
        {
            StatusMessage = null;
            await ProjectBoard.LoadAsync(projectId!, cancellationToken);
        }
        // The toggle's visibility depends on this view being open as well as on the open list, so
        // that a board reached from the sidebar still has a control that dismisses it.
        RaiseBoardAvailability();
        // The header names the project only once the board knows which one it is.
        Raise(nameof(HeaderTitle));
        // The project's mode is known only once the core has answered.
        Raise(nameof(IsBoardSwitchOn));
        RaiseHeader();
        RaiseDetailPlacement();
    }

    public bool ShowsDetailInline => IsBoardView && Detail.IsOpen && Board.ExpandedTaskId is not null;

    /// <summary>Whether the open task is drawn in the side pane beside the list.</summary>
    public bool ShowsDetailPane => Detail.IsOpen && !ShowsDetailInline;

    /// <summary>
    /// Whether the conversation has its column, or the side pane has taken its place
    /// (task 1ffc12af).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The detail was the column <i>after</i> the chat's, so an open task left the conversation
    /// wedged between the list and the detail — with the pane's arrow hanging off the chat pane's
    /// edge rather than reaching the row it had measured, and the message panel's hide control
    /// still on screen beside the open task.
    /// </para>
    /// <para>
    /// Yielded rather than drawn behind: the layout comes to the same 360 either way, since an Auto
    /// column the chat holds at 320 with the pane spanning both columns totals exactly what a
    /// collapsed column and the pane alone do. So this is the reading of "cover" that does not
    /// leave a composer and a hide button tab-reachable under an opaque pane — the rule
    /// <see cref="ShowsDetailPane"/>'s own pane already follows.
    /// </para>
    /// <para>
    /// The side pane only: a board card holding the detail is drawn in the list's column, so the
    /// conversation beside it is not in anybody's way.
    /// </para>
    /// </remarks>
    public bool ShowsConversation => !ShowsDetailPane;

    /// <summary>
    /// Whether the list has nothing in it to show — the web's empty state, with the character
    /// and a word of encouragement. Off the board only: the board has its own.
    /// </summary>
    public bool ShowsEmptyList => ShowsListRows && Tasks.IsEmpty;

    // ── Full screen (task 1927c2e7) ──────────────────────────────────────────────────────────
    //
    // PRODUCT_CONTRACT §3: an escape hatch for a long description, off by default and never
    // offered on the inline/board panel, which is deliberately a peek and would fight the board
    // it is embedded in. So it is a third place for the side pane, and only the side pane.

    /// <summary>Whether the open task fills the window: the side pane, expanded.</summary>
    public bool ShowsDetailFullScreen => ShowsDetailPane && Detail.IsFullScreen;

    /// <summary>Whether to offer the expand control: on the side pane, while it is a pane.</summary>
    public bool CanEnterFullScreen => ShowsDetailPane && !Detail.IsFullScreen;

    /// <summary>Whether to offer the way back.</summary>
    public bool CanExitFullScreen => ShowsDetailFullScreen;

    /// <summary>
    /// Where the detail is drawn has changed. Said once, from every place that changes it — and
    /// a card that takes the detail also ends full screen, so the card never inherits it and the
    /// pane does not spring back to it when the card collapses.
    /// </summary>
    private void RaiseDetailPlacement()
    {
        if (ShowsDetailInline)
        {
            Detail.LeaveFullScreen();
        }
        Raise(nameof(ShowsDetailInline));
        Raise(nameof(ShowsDetailPane));
        Raise(nameof(ShowsConversation));
        Raise(nameof(ShowsDetailFullScreen));
        Raise(nameof(CanEnterFullScreen));
        Raise(nameof(CanExitFullScreen));
        // Three columns with the pane open, two without: the composer's prompt follows (task 1c84c554).
        Tasks.SetComposerWidth(ShowsDetailPane);
    }

    /// <summary>
    /// A card was tapped: open its task in place, or close it if that task is the open one.
    /// </summary>
    /// <remarks>
    /// The board's version of <see cref="OpenOrCloseTaskAsync"/>, with the same shape: a second
    /// tap on the open card is a dismissal, and a tap on a different card is a different question.
    /// The card is expanded before the detail loads so the column makes room straight away rather
    /// than after the round trip.
    /// </remarks>
    public async Task ToggleCardAsync(string taskId, CancellationToken cancellationToken = default)
    {
        // A plain click is also the core's `click`: back to this card alone (task be3cfde9).
        Board.SelectCard(taskId);
        if (Board.ExpandedTaskId == taskId)
        {
            await Detail.CloseAsync(cancellationToken);
            return;
        }
        await OpenCardAsync(taskId, cancellationToken);
    }

    /// <summary>
    /// Open a card in place without touching the selection — the focused card after a Shift or
    /// Ctrl click (task be3cfde9), which the detail follows as the list's pane does.
    /// </summary>
    public async Task OpenCardAsync(string taskId, CancellationToken cancellationToken = default)
    {
        Board.Expand(taskId);
        await OpenTaskAsync(taskId, cancellationToken);
    }

    /// <summary>True while anything is waiting in the Outbox.</summary>
    public bool HasUnsentWork
    {
        get => _hasUnsentWork;
        private set => Set(ref _hasUnsentWork, value);
    }

    /// <summary>
    /// How many refused writes the Outbox is holding that a retry could still send
    /// (task 84e077ca).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A separate fact from <see cref="HasUnsentWork"/>, not a worse version of it. The core's
    /// "still to send" answer counts what is pending or running, so a refused write leaves that
    /// set at the moment it stops being able to send itself — and before this the window drew
    /// only that answer, so the one Outbox state needing a person was the one it never mentioned.
    /// <see cref="RetryRefusedWritesAsync"/> is the way out.
    /// </para>
    /// <para>
    /// <b>The core's <c>retryable</c>, not its <c>failed</c> (task 22e9bc7b).</b> A refused delete
    /// is never replayed, and nor is anything refused more than a week ago, so <c>failed</c>
    /// counts writes no retry can reach. Drawn beside the retry link that was a row reading
    /// "1 refused" over a link that answered "nothing to retry" and never cleared. The number next
    /// to a button has to be a number the button can act on, so a refused write this window cannot
    /// offer a way out of is not announced as though it could.
    /// </para>
    /// </remarks>
    public int RetryableRefusedWrites
    {
        get => _refusedWrites;
        private set => Set(ref _refusedWrites, value);
    }

    /// <summary>
    /// How many refused writes the last retry sent again — the words come from <c>.resw</c>, so
    /// this is the number and not a sentence.
    /// </summary>
    public int LastRetryRevived => _lastRetryRevived ?? 0;

    /// <summary>
    /// Whether there is an outcome to report at all: false until a retry has been asked for, and
    /// false again after one the core could not answer.
    /// </summary>
    /// <remarks>
    /// Two properties rather than a nullable one on screen, because "none" and "we do not know"
    /// have to look different. A failed retry drawn as "nothing to retry" would be the silent
    /// button this task exists to remove, wearing a label.
    /// </remarks>
    public bool ShowsRetryOutcome => _lastRetryRevived is not null;

    /// <summary>
    /// Send every write the server refused again (task 84e077ca).
    /// </summary>
    /// <remarks>
    /// <para>
    /// What the "Try again" link beside the refused count calls. The core revives the dead-lettered
    /// entries, drains, and answers with how many were <em>given another go</em> — not how many got
    /// through. So this does not treat the answer as success: it re-reads the Outbox straight
    /// afterwards, and a write refused a second time leaves <see cref="RetryableRefusedWrites"/> where it
    /// was, with the row still saying so rather than reporting a send that did not happen.
    /// </para>
    /// <para>
    /// A core that could not answer leaves no outcome and says why in
    /// <see cref="StatusMessage"/>, the way every other refused call here does.
    /// </para>
    /// </remarks>
    public async Task RetryRefusedWritesAsync(CancellationToken cancellationToken = default)
    {
        StatusMessage = null;
        var response = await _core.CallAsync(Commands.RetryDeadLetters(), cancellationToken);
        if (!response.Ok)
        {
            _lastRetryRevived = null;
            Raise(nameof(LastRetryRevived));
            Raise(nameof(ShowsRetryOutcome));
            StatusMessage = response.Error?.Words;
            return;
        }
        _lastRetryRevived = response.Read<DeadLettersRevived>()?.Revived ?? 0;
        Raise(nameof(LastRetryRevived));
        Raise(nameof(ShowsRetryOutcome));
        await RefreshOutboxAsync(cancellationToken);
    }

    public bool IsSyncing => _syncsInFlight > 0;

    /// <summary>Set when the session has gone and the user has to sign in again.</summary>
    public bool NeedsSignIn
    {
        get => _needsSignIn;
        private set => Set(ref _needsSignIn, value);
    }

    /// <summary>
    /// Why the last thing asked of the shell itself did not happen: a drop on a sidebar list, or a
    /// retry of the refused writes. Null when there is nothing to say (task 24e7a268).
    /// </summary>
    /// <remarks>
    /// It goes when the person moves on: the next drop or retry, a different list or a project
    /// board opened, or signing out. A sync pass leaves it alone. Passes run by themselves, so one
    /// landing a moment after a refusal would take the reason away before anybody had read it.
    /// </remarks>
    public string? StatusMessage
    {
        get => _statusMessage;
        private set => Set(ref _statusMessage, value);
    }

    /// <summary>
    /// Whether the header says the app cannot reach the server, and whether it says live updates
    /// have stopped (task ef92df55).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Deliberately two facts, deliberately one slot.</b> A sync pass that could not reach the
    /// server and the live stream dropping are different things: offline means nothing at all is
    /// getting through, stream-down means writes still work and only the live half stopped. One
    /// message for both would be wrong in whichever case it was not written for, so they have
    /// separate words.
    /// </para>
    /// <para>
    /// They share the one place in the header, with offline winning, because when the server is
    /// unreachable "live updates are off" is a redundant second line saying less than the first.
    /// That precedence lives here and not in the XAML: the shell renders and dispatches, it does
    /// not decide (ASTRID.md §0 rule 4). The words themselves come from <c>.resw</c> — which is why
    /// these are flags and not a string the way <see cref="StatusMessage"/> is.
    /// </para>
    /// </remarks>
    public bool ShowsOffline
    {
        get => _isOffline;
        private set
        {
            if (Set(ref _isOffline, value))
            {
                Raise(nameof(ShowsLiveUpdatesDown));
            }
        }
    }

    /// <inheritdoc cref="ShowsOffline"/>
    public bool ShowsLiveUpdatesDown => _isStreamDown && !_isOffline;

    /// <summary>
    /// Start the live stream over now rather than waiting out the core's backoff (task ef92df55).
    /// </summary>
    /// <remarks>
    /// What the Reconnect button beside the stream-down message calls. The core clears its failure
    /// count and connects again; the <c>stream</c> change that follows is what takes the message
    /// away, so nothing is assumed here about whether it worked.
    /// </remarks>
    public async Task ReconnectStreamAsync(CancellationToken cancellationToken = default)
    {
        await _core.CallAsync(Commands.ReconnectStream(), cancellationToken);
    }

    /// <summary>
    /// Ask once, when the window opens, whether the stream is live (task 1e4c959e).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The stream that never connects.</b> The core's sink holds the flag as an
    /// <c>AtomicBool</c> starting false and publishes a <c>stream</c> change only when the value
    /// moves, so a stream that connects says so and a stream that never connects says nothing —
    /// and <see cref="_isStreamDown"/>'s deliberate opening optimism then stands forever. Usually
    /// the offline message covers that, because a machine with no network also fails its sync
    /// pass; but they are not the same condition. A device that reaches the server perfectly well
    /// while the stream cannot — an SSE-hostile proxy, a filter, a server without the stream — is
    /// online, syncing, and silently without live updates.
    /// </para>
    /// <para>
    /// Here rather than before the first paint, and it is the same reason the flag starts false:
    /// the answer arriving is what settles it, so nothing accuses the stream before anybody has
    /// asked. A core that cannot answer leaves the flag alone — an unanswerable
    /// <c>streamState</c> is not evidence the stream is off.
    /// </para>
    /// <para>
    /// An opening value and not a second source of truth: every later change is still the
    /// <c>stream</c> arm's, and it overwrites this. Nor does this catch up the way the up edge
    /// does — the up edge refreshes because something was missed while the stream was down, and at
    /// open there is nothing to have missed. <see cref="StartAsync"/> syncs a few lines later.
    /// </para>
    /// </remarks>
    private async Task SeedStreamStateAsync(CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.StreamState(), cancellationToken);
        if (response.Read<StreamState>() is not { } state)
        {
            return;
        }
        _isStreamDown = !state.Live;
        Raise(nameof(ShowsLiveUpdatesDown));
    }

    /// <summary>
    /// Draw what is already cached, then go and look for more.
    /// </summary>
    /// <remarks>
    /// In that order, and it is the whole feel of the app: the first paint comes from disk and owes
    /// nothing to the network, and the sync that follows updates what is already on screen. An app
    /// that waited for the network to draw its first list would be unusable on a train and
    /// noticeably slower everywhere else.
    /// </remarks>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        // Whether we are signed in decides what the window shows, so it is asked first. It is a
        // cache read — no network — so it costs nothing to put ahead of the first paint.
        await SignIn.RefreshAsync(cancellationToken);
        if (SignIn.NeedsSignIn)
        {
            // Nothing to draw and nothing to sync until there is a session. Loading the sidebar
            // anyway would show the previous user's lists behind a sign-in screen.
            return;
        }

        await Sidebar.LoadAsync(cancellationToken);
        await OpenSelectedAsync(cancellationToken);
        // Who is signed in, from the cache: the sidebar's own footer entry carries their name and
        // photo, and it is on screen before anybody opens Settings (task ffcc6abf). After the
        // rows, because the rows are what somebody opened the window to read.
        await Settings.LoadAccountAsync(cancellationToken);
        // The sidebar's public sections are drawn for a named reader (task cba2b772), so once the
        // account says who that is the sidebar is read again: a cache read, no network, and the
        // sections the core kept from the last catalogue appear before any sync.
        if (Settings.Account.AccountId is { Length: > 0 } accountId && Sidebar.ViewerId != accountId)
        {
            Sidebar.ViewerId = accountId;
            await Sidebar.LoadAsync(cancellationToken);
        }
        await RefreshOutboxAsync(cancellationToken);
        await SeedStreamStateAsync(cancellationToken);
        // The badge from the cache, before the network: it is right the moment the window opens.
        await Notifications.LoadAsync(cancellationToken);
        await LoadFeaturesAsync(cancellationToken);
        await SyncAsync(cancellationToken);
    }

    /// <summary>Open a task in the detail pane.</summary>
    public Task OpenTaskAsync(string taskId, CancellationToken cancellationToken = default)
        => Detail.OpenAsync(taskId, cancellationToken);

    /// <summary>
    /// A row of the bell: open what it is about, and clear everything about that (task 3fb8c8ac).
    /// </summary>
    /// <remarks>
    /// Together, because clearing waits for the server and the window should not. A due reminder is
    /// not in the bell: it goes through <see cref="OpenTaskAsync"/>, which clears nothing here.
    /// </remarks>
    public Task OpenNotificationAsync(NotificationItem item, CancellationToken cancellationToken = default)
    {
        var opening = item.ChatChannelId is not null ? OpenMessagesAsync(item.ChatListId, cancellationToken)
            : item.TaskId is { } taskId ? OpenTaskAsync(taskId, cancellationToken)
            : Task.CompletedTask;
        return Task.WhenAll(opening, Notifications.ClearAsync(item, cancellationToken));
    }

    /// <summary>
    /// Open a list with its messages showing. With no list it is the person's own chat, which is
    /// the one beside My Tasks. A list that is not in the sidebar can no longer be opened.
    /// </summary>
    private async Task OpenMessagesAsync(string? listId, CancellationToken cancellationToken)
    {
        var list = listId is null
            ? Sidebar.MyTasks.FirstOrDefault()
            : Sidebar.Favorites.Concat(Sidebar.Lists).FirstOrDefault(row => row.Id == listId);
        if (list is null)
        {
            return;
        }
        if (IsProjectBoardView)
        {
            await ShowProjectBoardAsync(false, cancellationToken);
        }
        Sidebar.Selected = list;
        // Closes the open task too: its pane would be drawn where the messages go.
        await OpenSelectedAsync(cancellationToken);
        if (!IsChatOpen)
        {
            await ShowChatAsync(true, cancellationToken);
        }
    }

    /// <summary>
    /// Rows were dropped on a sidebar list (task 27cae198): file each task there.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The web's rule, from <c>useTaskDragDrop.ts</c>: a plain drop makes the target the task's
    /// only list, and a Shift drop adds it to the lists it already has. A virtual list — My Tasks,
    /// Today — is a filter, not a place, and takes nothing. The writes are the core's existing
    /// ones; this only chooses which, then redraws what the move changed: the rows, the counts in
    /// the sidebar, and the open task if it was one of those moved.
    /// </para>
    /// <para>
    /// One call for the whole drop, because several selected rows travel together (task ea9b2075)
    /// and the outcome is the drop's: taken a row at a time, a row that went through would clear
    /// the reason the row before it was refused (task 24e7a268).
    /// </para>
    /// </remarks>
    /// <returns>Whether anything was written.</returns>
    public async Task<bool> DropTasksOnListAsync(IReadOnlyList<string> taskIds, string listId, bool add,
        CancellationToken cancellationToken = default)
    {
        var target = Sidebar.Favorites.Concat(Sidebar.Lists).FirstOrDefault(list => list.Id == listId);
        if (target is null || !target.IsDropTarget || taskIds.Count == 0)
        {
            return false;
        }
        StatusMessage = null;
        var moved = new List<string>();
        foreach (var taskId in taskIds)
        {
            var response = await _core.CallAsync(
                add ? Commands.AddTaskToList(taskId, listId) : Commands.SetTaskLists(taskId, [listId]),
                cancellationToken);
            if (response.Ok || response.IsStillPending)
            {
                moved.Add(taskId);
            }
            else
            {
                StatusMessage = response.Error?.Words;
            }
        }
        if (moved.Count == 0)
        {
            return false;
        }
        await Tasks.RefreshAsync(cancellationToken);
        await Sidebar.LoadAsync(cancellationToken);
        if (Detail.IsOpen && Detail.TaskId is { } open && moved.Contains(open))
        {
            await Detail.ReloadAsync(cancellationToken);
        }
        return true;
    }

    /// <summary>The public lists anybody may browse and copy (task f6bc59e8).</summary>
    public PublicListsViewModel PublicLists { get; }

    /// <summary>One public list, opened by its id and read (task 6fc92134).</summary>
    public PublicListViewModel PublicList { get; }

    private bool _publicCatalogueFetched;

    /// <summary>
    /// Ask for the public catalogue once a session, after a sync that reached the server, so the
    /// sidebar's public sections have something to be drawn from (task cba2b772, core ADEV-1076).
    /// </summary>
    /// <remarks>
    /// The core keeps the last <c>publicLists</c> answer and the sidebar reads that, never the
    /// network (D80). Opening the browser fetches it again, which is the refresh. A fetch that
    /// failed is tried on the next pass. With the flag off there is nothing to ask for.
    /// </remarks>
    private async Task FetchPublicCatalogueOnceAsync(CancellationToken cancellationToken)
    {
        if (_publicCatalogueFetched || !PublicListsEnabled)
        {
            return;
        }
        await PublicLists.LoadAsync(cancellationToken);
        if (PublicLists.ErrorMessage is null)
        {
            _publicCatalogueFetched = true;
            await Sidebar.LoadAsync(cancellationToken);
        }
    }

    /// <summary>
    /// A row of a public section was clicked: read the list over the window (task cba2b772), as
    /// web opens it. Copying is the browser's, behind "See all".
    /// </summary>
    public Task<bool> OpenSidebarPublicListAsync(string listId, CancellationToken cancellationToken = default) =>
        ShowPublicListAsync(listId, cancellationToken);

    /// <summary>
    /// Whether an opened public list covers the window — Report an Issue's in-app destination.
    /// </summary>
    /// <remarks>
    /// Over the window rather than in the list column, the way the settings are: it is not one of
    /// this account's lists and the core has deliberately not cached it, so there is nothing in
    /// the sidebar for it to be selected as. Leaving the screen is the only way out of it.
    /// </remarks>
    public bool IsPublicListOpen => PublicList.IsOpen;

    /// <summary>
    /// Open a public list over the window. False when it could not be read, which leaves the
    /// screen as it was so the caller can fall back to the browser.
    /// </summary>
    public async Task<bool> ShowPublicListAsync(
        string listId, CancellationToken cancellationToken = default)
    {
        IsPaletteOpen = false;
        var opened = await PublicList.OpenAsync(listId, cancellationToken);
        Raise(nameof(IsPublicListOpen));
        return opened;
    }

    /// <summary>Put the opened public list away.</summary>
    public void ClosePublicList()
    {
        PublicList.Close();
        Raise(nameof(IsPublicListOpen));
    }

    /// <summary>
    /// Copy a public list into this account and open the copy (task f6bc59e8). The sidebar
    /// reloads first so the new list is there to select.
    /// </summary>
    public async Task<bool> CopyPublicListAsync(string listId, CancellationToken cancellationToken = default)
    {
        if (!PublicListsEnabled)
        {
            return false;
        }
        var copied = await PublicLists.CopyAsync(listId, cancellationToken);
        if (copied is null)
        {
            return false;
        }
        await Sidebar.LoadAsync(cancellationToken);
        await OpenListAsync(copied.Id, copied.Name, cancellationToken);
        return true;
    }

    /// <summary>
    /// The open list's picture, where the header can draw it from (task 3a913e52); null for none.
    /// </summary>
    public string? ListImageSource
    {
        get => _listImageSource;
        private set
        {
            if (Set(ref _listImageSource, value))
            {
                Raise(nameof(HasListImage));
            }
        }
    }

    public bool HasListImage => !string.IsNullOrEmpty(ListImageSource);

    /// <summary>
    /// Ask the core where the open list's picture is, when the sidebar says it has one.
    /// </summary>
    /// <remarks>
    /// Only then: a list without a picture is the common case, and asking the core about every
    /// list opened would be a round trip per click for an answer the sidebar already gives.
    /// </remarks>
    public async Task RefreshListImageAsync(CancellationToken cancellationToken = default)
    {
        var open = Sidebar.Favorites.Concat(Sidebar.Lists)
            .FirstOrDefault(list => list.Id == Tasks.ListId);
        if (open is null || !open.HasImage)
        {
            ListImageSource = null;
            return;
        }
        var response = await _core.CallAsync(Commands.ListImage(open.Id), cancellationToken);
        ListImageSource = response.Ok ? response.Read<ListImage>()?.Source : null;
    }

    /// <summary>Open a list by id — from the palette, or from a <c>#list</c> pill in a description.</summary>
    public async Task OpenListAsync(string listId, string name, CancellationToken cancellationToken = default)
    {
        LeaveMessageBehind(listId);
        await Tasks.OpenAsync(listId, name, cancellationToken);
        // And the sidebar follows, so the app is not showing one list with another highlighted.
        Sidebar.Selected = Sidebar.Favorites.Concat(Sidebar.Lists)
            .FirstOrDefault(list => list.Id == listId) ?? Sidebar.Selected;
        await RefreshListImageAsync(cancellationToken);
        await FollowListIntoChatAsync(cancellationToken);
    }

    /// <summary>
    /// Clear <see cref="StatusMessage"/> on the way to a different list. The same list is not
    /// moving on: the sidebar selects it again whenever its rows are rebuilt, a sync included.
    /// </summary>
    private void LeaveMessageBehind(string listId)
    {
        if (listId != Tasks.ListId)
        {
            StatusMessage = null;
        }
    }

    /// <summary>
    /// A messages pane that is already on screen follows the list into it (task ab4cb9ee).
    /// </summary>
    /// <remarks>
    /// The pane is remembered open now, so a launch — and every list change after it — has to load
    /// the conversation the pane is already showing. While the pane always started shut, the toggle
    /// was the only thing that ever needed to fetch a channel; left as it was, a remembered-open
    /// pane would draw an empty panel until somebody closed and re-opened it.
    /// </remarks>
    private async Task FollowListIntoChatAsync(CancellationToken cancellationToken)
    {
        if (IsChatOpen && !string.IsNullOrEmpty(Tasks.ListId))
        {
            await Chat.OpenAsync(Tasks.ListId, cancellationToken);
        }
    }

    /// <summary>
    /// A row was tapped: open its task, or close the pane if that task is already the open one.
    /// </summary>
    /// <remarks>
    /// Selection alone cannot express this. Tapping the row that is already selected raises no
    /// selection change, so the pane sat open with no way to dismiss it from the list it came from
    /// — the close was in the header's overflow menu and nowhere a hand would look (task 8ac00791).
    ///
    /// Tapping a DIFFERENT row opens that one. A second task is a different question, not a
    /// dismissal, which is the case a plain "toggle" would get wrong.
    /// </remarks>
    public Task OpenOrCloseTaskAsync(string taskId, CancellationToken cancellationToken = default)
    {
        _lastSelectedRowId = taskId;
        if (Detail.IsOpen && Detail.TaskId == taskId)
        {
            return Detail.CloseAsync(cancellationToken);
        }
        return OpenTaskAsync(taskId, cancellationToken);
    }

    /// <summary>
    /// The list's selection moved to a row — from the keyboard, or because a refresh handed the
    /// list a new row object for the same task (task 8ac00791).
    /// </summary>
    /// <remarks>
    /// Opens only when the selection has moved to a DIFFERENT task. The rows are rebuilt on every
    /// refresh and the list re-selects the same task by id; treating that as a new selection
    /// reopened a pane somebody had just tapped closed — the tap worked, and a moment later, when
    /// the next sync or edit refreshed the rows, the pane was back.
    /// </remarks>
    public Task SelectRowAsync(string taskId, CancellationToken cancellationToken = default)
    {
        if (taskId == _lastSelectedRowId)
        {
            return Task.CompletedTask;
        }
        _lastSelectedRowId = taskId;
        return OpenTaskAsync(taskId, cancellationToken);
    }

    /// <summary>Open whatever the sidebar has selected.</summary>
    public async Task OpenSelectedAsync(CancellationToken cancellationToken = default)
    {
        var selected = Sidebar.Selected;
        if (selected is null)
        {
            return;
        }
        LeaveMessageBehind(selected.Id);
        // A different list means the open task probably is not in it. Closing is more honest than
        // leaving a detail pane showing something the list beside it no longer contains.
        await Detail.CloseAsync(cancellationToken);
        await Tasks.OpenAsync(selected.Id, selected.Name, cancellationToken);
        NeedsSignIn |= Tasks.NeedsSignIn;
        await RefreshListImageAsync(cancellationToken);
        await FollowListIntoChatAsync(cancellationToken);
    }

    /// <summary>One sync pass: push what is queued, fetch what is new.</summary>
    /// <remarks>
    /// Always sent, even while another pass is running. The core decides what to do with a
    /// second request — a person's pass waits for the slot rather than being dropped — and an
    /// early return here was exactly the bug that decision exists to prevent: a refresh that
    /// landed during the sixty-second pass finished having fetched nothing (task 3173727d).
    /// </remarks>
    public async Task SyncAsync(CancellationToken cancellationToken = default)
    {
        // Counted atomically: the two passes of an overlapping sync resume on whatever thread
        // answers them, and a plain increment there is how the count once stuck at one and the
        // spinner never stopped.
        if (Interlocked.Increment(ref _syncsInFlight) == 1)
        {
            Raise(nameof(IsSyncing));
        }
        try
        {
            var response = await _core.CallAsync(Commands.Sync(), cancellationToken);
            if (response.NeedsSignIn)
            {
                NeedsSignIn = true;
                // The session has gone, so the window has to go back to the sign-in screen rather
                // than sit on a list it can no longer refresh.
                await SignIn.RefreshAsync(cancellationToken);
                return;
            }

            // A pass that could not reach the server is not an error. It says so, and the app
            // carries on with what it has.
            var fetched = response.Ok
                && response.Value.TryGetProperty("fetched", out var element)
                && element.GetBoolean();
            ShowsOffline = !fetched;

            if (fetched)
            {
                await Sidebar.LoadAsync(cancellationToken);
                await Tasks.RefreshAsync(cancellationToken);
                // The inbox rides on a person's sync the way it rides on the timer's. The web
                // sends no live event for it, so a pass is the only time it moves. The flags
                // too: the core refreshed them with the pass.
                await Notifications.RefreshAsync(cancellationToken);
                await LoadFeaturesAsync(cancellationToken);
                await ListSettings.RereadPeopleAsync(cancellationToken);
                await FetchPublicCatalogueOnceAsync(cancellationToken);
            }
            await RefreshOutboxAsync(cancellationToken);
        }
        finally
        {
            if (Interlocked.Decrement(ref _syncsInFlight) == 0)
            {
                Raise(nameof(IsSyncing));
            }
        }
    }

    public async Task RefreshOutboxAsync(CancellationToken cancellationToken = default)
    {
        var response = await _unwatchedCore.CallAsync(Commands.OutboxStats(), cancellationToken);
        var stats = response.Read<OutboxStats>();
        HasUnsentWork = stats?.HasUnsentWork ?? false;
        RetryableRefusedWrites = stats?.Retryable ?? 0;
    }

    /// <summary>
    /// Re-read the Outbox a moment after the last of a run of commands (task 684feb8a).
    /// </summary>
    /// <remarks>
    /// The core says when it has delivered something, and nothing when a write is only journalled:
    /// offline, the header kept quiet about a task just typed until the next pass. The pause is for
    /// the other case, a write delivered at once, which should never be drawn as unsent.
    /// </remarks>
    private async Task RereadOutboxOnceSettledAsync()
    {
        var mine = Interlocked.Increment(ref _commandsAnswered);
        await _outboxSettle().ConfigureAwait(false);
        // Signed out, the journal is not this window's to speak of; signing in reads it again.
        if (mine == Volatile.Read(ref _commandsAnswered) && !SignIn.NeedsSignIn)
        {
            Want(Pending.Outbox);
        }
    }

    /// <summary>
    /// Windows activated the app with a URL.
    /// </summary>
    /// <remarks>
    /// Every protocol activation comes here, not only sign-in callbacks — the core decides which
    /// is which. A completed sign-in is followed by a full start, because until now there was
    /// nothing to draw.
    /// </remarks>
    public async Task HandleActivationAsync(string url, CancellationToken cancellationToken = default)
    {
        if (await SignIn.CompleteAsync(url, cancellationToken))
        {
            NeedsSignIn = false;
            await StartAsync(cancellationToken);
            // Here rather than at launch on a fresh machine: the tour is about a hotkey, a palette
            // and the bare keys, none of which do anything until there is a list to use them on.
            await MaybeShowTourAsync(cancellationToken);
        }
    }

    /// <summary>Sign out, and put the window back to the sign-in screen.</summary>
    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await SignIn.SignOutAsync(cancellationToken);
        Sidebar.Favorites.Clear();
        Sidebar.Lists.Clear();
        Sidebar.Selected = null;
        Tasks.Rows.Clear();
        HasUnsentWork = false;
        // Whatever the previous session's Outbox was holding is not this window's business any
        // more, and a count left on screen behind a sign-in card belongs to somebody else.
        RetryableRefusedWrites = 0;
        _lastRetryRevived = null;
        Raise(nameof(LastRetryRevived));
        Raise(nameof(ShowsRetryOutcome));
        StatusMessage = null;
        NeedsSignIn = false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        // Unsubscribing matters: the core outlives a window that is being closed, and a handler on
        // a disposed view model would keep it alive and then touch a UI that is gone.
        _core.Changed -= OnChanged;
    }

    /// <summary>Ask what is outstanding and hand it to whoever draws banners.</summary>
    public async Task RaiseRemindersAsync(CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.RemindersDue(), cancellationToken);
        if (!response.Ok)
        {
            return;
        }
        var due = response.Read<RemindersDue>();
        if (due is { Reminders.Count: > 0 })
        {
            RemindersDue?.Invoke(due.Reminders);
        }
    }

    /// <summary>Remember that a reminder reached the screen.</summary>
    public Task ReminderShownAsync(string taskId, CancellationToken cancellationToken = default) =>
        _core.CallAsync(Commands.ReminderShown(taskId), cancellationToken);

    /// <summary>Move a reminder forward and let it ask again.</summary>
    public async Task SnoozeReminderAsync(string taskId, int minutes,
        CancellationToken cancellationToken = default)
    {
        await _core.CallAsync(Commands.SnoozeReminder(taskId, minutes), cancellationToken);
        await Tasks.RefreshAsync(cancellationToken);
    }

    /// <summary>
    /// Finish a task from its reminder.
    /// </summary>
    /// <remarks>
    /// Through the same completion path as everywhere else, so a repeating task rolls forward to
    /// its next occurrence instead of finishing — a banner is not a special case.
    /// </remarks>
    public async Task CompleteFromReminderAsync(string taskId,
        CancellationToken cancellationToken = default)
    {
        await _core.CallAsync(Commands.CompleteTask(taskId, true), cancellationToken);
        await Tasks.RefreshAsync(cancellationToken);
    }

    /// <summary>
    /// What a run of notifications has left to redraw (task 303f20c2).
    /// </summary>
    /// <remarks>
    /// One bit per piece of the window rather than a queue of notifications: fifty changes to the
    /// same list are one <c>rowsForList</c>, and the only thing worth remembering about them is
    /// that the rows are stale.
    /// </remarks>
    [Flags]
    private enum Pending
    {
        None = 0,
        Sidebar = 1 << 0,
        Tasks = 1 << 1,
        Board = 1 << 2,
        Detail = 1 << 3,
        Chat = 1 << 4,
        Notifications = 1 << 5,
        Outbox = 1 << 6,
        Reminders = 1 << 7,
        Sync = 1 << 8,
        /// <summary>The live stream changed edge, so <see cref="ShowsLiveUpdatesDown"/> has moved.</summary>
        StreamEdge = 1 << 9,

        /// <summary>
        /// The project board's swimlanes (task f8b844dd).
        /// </summary>
        /// <remarks>
        /// Its own flag rather than <see cref="Board"/>'s, which was the first thing tried and is
        /// wrong: <c>TouchesList</c> answers true for an EMPTY list id — "could not say" is not
        /// "did not" — and <c>Board.ListId</c> is empty until the single-list board has been
        /// opened. Sharing the flag therefore made every task change anywhere redraw the project
        /// board, on exactly the machines that had never opened the other one.
        /// </remarks>
        ProjectBoard = 1 << 10,
        /// <summary>A board's goals and guardrails moved in the cache (task ec11e539).</summary>
        Goals = 1 << 11,
        /// <summary>The person's own computer took, answered or let go of a message (task b3ac35c9).</summary>
        ChatComputer = 1 << 12,
        /// <summary>The people in List settings, while it is open (task e46be642).</summary>
        People = 1 << 13,

        /// <summary>
        /// Everything on screen, for a change that brought work in without saying — or without
        /// being able to say — exactly what moved.
        /// </summary>
        CatchUp = Sidebar | Tasks | Board | ProjectBoard | Detail | Outbox | People,
    }

    /// <summary>
    /// Guards <see cref="_pending"/> and <see cref="_drainScheduled"/>: notifications arrive on
    /// whichever thread the core answers on, and the drain runs on the UI thread.
    /// </summary>
    private readonly object _pendingGate = new();
    private Pending _pending;
    private bool _drainScheduled;

    /// <summary>
    /// Something changed underneath us. Note what that makes stale, and redraw it once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not everything, and not once per notification. The live stream can deliver several a second
    /// while a colleague works in the same list, and this used to run a full refresh for each — so
    /// a fifty-task bulk edit cost fifty reloads of the same rows and the window got slower the
    /// more there was to hear about (task 303f20c2).
    /// </para>
    /// <para>
    /// So each notification only marks bits dirty, and one drain is posted for the run of them.
    /// The part that depends on which task a change named is decided here, on arrival, while the
    /// notification is still in hand; what depends on what is on screen stays in the drain, which
    /// runs on the UI thread.
    /// </para>
    /// </remarks>
    private void OnChanged(ChangeNotification notification)
    {
        if (_disposed)
        {
            return;
        }

        if (notification.Change == "agentTyping")
        {
            // Its content is the whole of it, so there is nothing to coalesce or read again.
            _post(() =>
            {
                if (_disposed)
                {
                    return Task.CompletedTask;
                }
                Detail.AgentTyping(notification.TaskId, notification.AgentName, notification.Active);
                if (IsChatOpen)
                {
                    Chat.AgentTyping(notification.ChannelId, notification.AgentName, notification.Active);
                }
                return Task.CompletedTask;
            });
            return;
        }

        Pending wanted;
        lock (_pendingGate)
        {
            // None is a change this build does not draw anything for. The next sync carries it.
            wanted = WantedBy(notification);
        }
        Want(wanted);
    }

    /// <summary>Mark part of the window stale, and post the drain that redraws it.</summary>
    private void Want(Pending wanted)
    {
        if (_disposed || wanted == Pending.None)
        {
            return;
        }

        bool schedule;
        lock (_pendingGate)
        {
            _pending |= wanted;
            // Only one drain in flight: the rest of the run joins the one already posted.
            schedule = !_drainScheduled;
            _drainScheduled = true;
        }

        if (schedule)
        {
            _post(DrainAsync);
        }
    }

    /// <summary>What one notification makes stale.</summary>
    /// <remarks>
    /// Called under <see cref="_pendingGate"/>. <c>stream</c> records the edge itself, because the
    /// flag is the notification's whole content; saying so is <see cref="Pending.StreamEdge"/>'s
    /// job, on the UI thread.
    /// </remarks>
    private Pending WantedBy(ChangeNotification notification)
    {
        switch (notification.Change)
        {
            case "task":
                // The list and the board only when the change is in a list one of them is drawing
                // (task 05c95986). A colleague working in a list nobody has open used to cost a
                // full `rowsForList` of the list that is open, once per dispatcher turn; task
                // 303f20c2 made that cheap by coalescing, and this makes it free. A change that
                // names no list still refreshes both — "could not say" is not "did not".
                //
                // The detail pane only when it is the task on screen. Reloading it for every task
                // somebody else touches would make the open task flicker while a colleague works
                // elsewhere in the same list.
                //
                // The Outbox badge is unconditional: it counts this device's unsent work, which
                // has nothing to do with which list the change landed in.
                return Pending.Outbox
                    | (notification.TouchesList(Tasks.ListId) ? Pending.Tasks : Pending.None)
                    | (notification.TouchesList(Board.ListId) ? Pending.Board : Pending.None)
                    // The project board has several lists on screen rather than one, so a change
                    // in any of its rows is a change on screen — and a board with no rows drawn
                    // asks for nothing (task f8b844dd).
                    | (ProjectBoard.DrawnListIds.Any(notification.TouchesList)
                        ? Pending.ProjectBoard
                        : Pending.None)
                    | (notification.Touches(Detail.TaskId) ? Pending.Detail : Pending.None);
            case "comments":
                // Stricter than `task` on purpose: a comment change that names no task says
                // nothing about the one that is open.
                return notification.Id == Detail.TaskId ? Pending.Detail : Pending.None;
            case "list":
                // The board's own list changing redraws the board too (task c237e69d): its sort
                // and filters are the board's view since D76, and another client or a colleague
                // setting the default view is a change on screen.
                return Pending.Sidebar
                    | (notification.Id is null || notification.Id == Board.ListId
                        ? Pending.Board
                        : Pending.None)
                    // Somebody who is only on this list hears of its project's people this way.
                    | (notification.Id is null || notification.Id == ListSettings.ListId
                        ? Pending.People
                        : Pending.None);
            case "chat":
                return Pending.Chat;
            case "chatComputer":
                return Pending.ChatComputer;
            case "projectGoals":
                // Only the board on screen, and only when it is the board these goals belong to.
                return notification.Id is { } project
                       && (project == Board.Goals.ProjectId || project == ProjectBoard.ProjectId)
                    ? Pending.Goals
                    : Pending.None;
            case "remindersDue":
                return Pending.Reminders;
            case "needsSync":
                return Pending.Sync;
            case "notifications":
                // The timer's pass found the inbox moved and cached it; draw what it cached.
                return Pending.Notifications;
            case "synced":
                // A pass nobody asked for brought something in. The same refresh a sync asked for
                // here does afterwards — the cache moved, so the screen has to.
                return Pending.CatchUp & DetailUnless(notification);
            case "delivered":
                // The Outbox settled some writes (AITD-454). It used to say so as a `synced`
                // naming nothing; now it names what it wrote and carries the journal's counts.
                // This shell ignores the counts and re-reads them, because the badge is drawn from
                // `outboxStats` everywhere else and two sources for one number is how they come to
                // disagree.
                return (Pending.CatchUp & DetailUnless(notification)) | Pending.Outbox;
            case "stream" when notification.Live is { } live:
                // The live stream went up or down, said once per edge (task ef92df55).
                _isStreamDown = !live;
                // Nothing missed while the stream was down is replayed — the core leaves that to
                // the next sync pass, and its sixty-second timer is a floor for the screen, not a
                // promise. So catch up now rather than up to a minute late. The change names
                // nothing, which is "could not say": everything open is refreshed.
                return Pending.StreamEdge | (live ? Pending.CatchUp | Pending.ChatComputer : Pending.None);
            default:
                return Pending.None;
        }
    }

    /// <summary>
    /// <see cref="Pending.CatchUp"/> without <see cref="Pending.Detail"/> when this change does not
    /// touch the open task — as a mask, so it can be anded into the set.
    /// </summary>
    private Pending DetailUnless(ChangeNotification notification) =>
        notification.Touches(Detail.TaskId) ? ~Pending.None : ~Pending.Detail;

    /// <summary>
    /// Redraw whatever the run of notifications marked stale, once.
    /// </summary>
    /// <remarks>
    /// The set and the scheduled flag are taken and cleared first, so a notification that arrives
    /// while this is awaiting the core posts the next drain rather than being swallowed by this
    /// one. That is why a burst costs at most two refreshes and never one too few.
    /// </remarks>
    private async Task DrainAsync()
    {
        Pending pending;
        lock (_pendingGate)
        {
            pending = _pending;
            _pending = Pending.None;
            _drainScheduled = false;
        }

        if (_disposed || pending == Pending.None)
        {
            return;
        }

        if (pending.HasFlag(Pending.StreamEdge))
        {
            Raise(nameof(ShowsLiveUpdatesDown));
        }
        if (pending.HasFlag(Pending.Sidebar))
        {
            await Sidebar.LoadAsync();
        }
        if (pending.HasFlag(Pending.Tasks))
        {
            await Tasks.RefreshAsync();
        }
        if (pending.HasFlag(Pending.Board) && IsBoardView)
        {
            await Board.RefreshAsync();
        }
        if (pending.HasFlag(Pending.ProjectBoard) && IsProjectBoardView)
        {
            await ProjectBoard.RefreshAsync();
        }
        if (pending.HasFlag(Pending.Goals))
        {
            if (IsBoardView && !string.IsNullOrEmpty(Board.ListId))
            {
                await Board.Goals.LoadForListAsync(Board.ListId);
            }
            if (IsProjectBoardView && !string.IsNullOrEmpty(ProjectBoard.ProjectId))
            {
                await ProjectBoard.Goals.LoadForProjectAsync(ProjectBoard.ProjectId);
            }
        }
        if (pending.HasFlag(Pending.Detail) && Detail.IsOpen)
        {
            await Detail.ReloadAsync();
        }
        if (pending.HasFlag(Pending.People))
        {
            await ListSettings.RereadPeopleAsync();
        }
        if (pending.HasFlag(Pending.Chat) && IsChatOpen)
        {
            await Chat.RefreshAsync();
        }
        if (pending.HasFlag(Pending.ChatComputer) && IsChatOpen)
        {
            await Chat.ReadComputerAsync();
        }
        if (pending.HasFlag(Pending.Notifications))
        {
            await Notifications.LoadAsync();
        }
        if (pending.HasFlag(Pending.Outbox))
        {
            await RefreshOutboxAsync();
        }
        if (pending.HasFlag(Pending.Reminders))
        {
            await RaiseRemindersAsync();
        }
        if (pending.HasFlag(Pending.Sync))
        {
            await SyncAsync();
        }
    }
}
