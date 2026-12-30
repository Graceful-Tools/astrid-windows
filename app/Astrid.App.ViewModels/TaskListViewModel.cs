using System.Collections.ObjectModel;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// One list on screen: the rows in it, and what the user can do to them.
/// </summary>
/// <remarks>
/// <para>
/// It holds no rules. Which tasks belong in this list, in what order, with subtasks spliced in and
/// each row projected — all of that is one <c>rowsForList</c> command, decided in
/// <c>astrid_core::filters</c> and <c>astrid_core::rows</c>. This class asks, and puts the answer
/// somewhere XAML can see it.
/// </para>
/// <para>
/// <b>Rows load a window at a time.</b> A list of ten thousand crosses the boundary as the rows on
/// screen plus a screenful of margin. The alternative — fetch everything, virtualise in XAML — is
/// what the M0 spike was worried about, and it costs a JSON encode of the whole account on every
/// refresh, several times a minute while somebody else is working in the same list.
/// </para>
/// </remarks>
public sealed class TaskListViewModel : ObservableObject, IFilterSheet
{
    /// <summary>
    /// How many rows to fetch at once.
    /// </summary>
    /// <remarks>
    /// Comfortably more than a tall window shows, so scrolling a screen does not always cost a
    /// round trip, and small enough that the first paint is one page rather than an account.
    /// </remarks>
    public const int PageSize = 200;

    private readonly IAstridCore _core;
    private string _listId = string.Empty;
    private string _listName = string.Empty;
    private bool _isLoading;
    private int _total;
    private string? _errorMessage;
    private bool _needsSignIn;
    private TaskRow? _selected;
    private string _searchQuery = string.Empty;
    private bool _isSearching;
    private bool _isFiltered;
    private string? _lastCreatedTitle;
    private int _quickAddPriority;
    private string? _quickAddAssigneeId;
    private LeadingControl _quickAddLeading = new();
    // What the person picked, as distinct from what the core resolved: only a pick is sent back,
    // and only a pick goes on the created task.
    private int? _quickAddPriorityPick;
    private string? _quickAddAssigneePick;

    public TaskListViewModel(IAstridCore core)
    {
        _core = core;
        _selection = new TaskSelection(core);
    }

    /// <summary>The rows on screen, in order.</summary>
    public ObservableCollection<TaskRow> Rows { get; } = [];

    public string ListId
    {
        get => _listId;
        private set => Set(ref _listId, value);
    }

    public string ListName
    {
        get => _listName;
        private set => Set(ref _listName, value);
    }

    /// <summary>True while a load is in flight, for a progress ring.</summary>
    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    /// <summary>How many rows there are to scroll through, after filtering.</summary>
    public int Total
    {
        get => _total;
        private set => Set(ref _total, value);
    }

    /// <summary>
    /// Something to show the user, or null.
    /// </summary>
    /// <remarks>
    /// Never set for an offline write. That is not an error — the change is in the Outbox and will
    /// go when the network does — and showing it as one is how a working offline app comes to look
    /// broken.
    /// </remarks>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => Set(ref _errorMessage, value);
    }

    /// <summary>Set when the session has gone, so the shell can send the user to sign in.</summary>
    public bool NeedsSignIn
    {
        get => _needsSignIn;
        private set => Set(ref _needsSignIn, value);
    }

    /// <summary>
    /// The row the keyboard acts on.
    /// </summary>
    /// <remarks>
    /// Held here rather than read from the ListView, because the shared shortcut scheme is
    /// selection-scoped — half its actions do nothing without one — and a selection that only
    /// exists in a control cannot be asked about from a view model or a test.
    /// </remarks>
    public TaskRow? Selected
    {
        get => _selected;
        set
        {
            // Choosing one row from outside — a plain click, j and k, the ListView — is the core's
            // `click`: back to that task alone. A gesture sets the field itself, through Steer.
            var changed = Set(ref _selected, value);
            if (!_steering)
            {
                var selection = value is null ? new SelectionState() : SelectionState.Only(value.Id);
                if (_selection.Adopt(selection))
                {
                    changed = true;
                }
            }
            if (changed)
            {
                Raise(nameof(HasSelection));
                Raise(nameof(SelectionCount));
                SelectionChanged?.Invoke();
            }
        }
    }

    public bool HasSelection => Selected is not null;

    // ── Bulk edit by extending the selection (task ea9b2075, astrid-core ADEV-696) ────────────
    //
    // The selection is the core's `{ ids, anchor, focus }`, and every gesture is a question to its
    // `selection` rule over the rows as displayed — held in `TaskSelection`, which the board shares
    // (task be3cfde9). `Selected` stays the focused task, so the detail pane keeps showing the last
    // task selected and every single-task path is untouched.

    private readonly TaskSelection _selection;
    private bool _steering;
    private SelectionNotice? _selectionNotice;

    /// <summary>Raised when the set of selected tasks changes, so the list can draw it.</summary>
    public event Action? SelectionChanged;

    /// <summary>The selected task ids, in the order the selection holds them.</summary>
    public IReadOnlyList<string> SelectedIds => _selection.Ids;

    /// <summary>How many tasks are selected. The shortcut context reports this, not only "any".</summary>
    public int SelectionCount => _selection.Count;

    public bool IsSelected(string taskId) => _selection.Contains(taskId);

    /// <summary>
    /// What the last selection-wide action skipped, as the core counted it, or null. The view words
    /// it in the notice surface it already has.
    /// </summary>
    public SelectionNotice? SelectionNotice
    {
        get => _selectionNotice;
        private set => Set(ref _selectionNotice, value);
    }

    public void ClearSelectionNotice() => SelectionNotice = null;

    /// <summary>Shift+click: the range from the anchor to <paramref name="taskId"/>.</summary>
    public void ExtendSelectionTo(string taskId) => Steer(TaskSelection.Extend(taskId));

    /// <summary>Ctrl+click: add <paramref name="taskId"/>, or take it out.</summary>
    public void ToggleSelection(string taskId) => Steer(TaskSelection.Toggle(taskId));

    /// <summary>Shift+arrow: extend to the focused task's neighbour.</summary>
    public void StepSelection(bool down) => Steer(TaskSelection.Step(down));

    /// <summary>
    /// Escape: back to the focused task alone. False when there was only one to begin with, so
    /// the key can go on to do whatever it did before.
    /// </summary>
    public bool ClearSelection()
    {
        if (SelectionCount < 2)
        {
            return false;
        }
        Steer(TaskSelection.Clear());
        return true;
    }

    /// <summary>
    /// Ask the core's rule over the rows as displayed, and take its answer: the ids, and the
    /// focused row as <see cref="Selected"/>.
    /// </summary>
    private void Steer(object gesture)
    {
        var displayed = Rows.Select(row => row.Id).ToList();
        var changed = _selection.Steer(gesture, displayed);
        var focus = _selection.Focus;
        _steering = true;
        try
        {
            Selected = focus is null ? null : Rows.FirstOrDefault(row => row.Id == focus);
        }
        finally
        {
            _steering = false;
        }
        if (changed)
        {
            Raise(nameof(SelectionCount));
            SelectionChanged?.Invoke();
        }
    }

    /// <summary>
    /// Do <paramref name="action"/> to every selected task, through the one command that expands
    /// into each task's own write in the core. Skipped tasks leave <see cref="SelectionNotice"/>.
    /// </summary>
    public async Task<SelectionOutcome?> ApplyToSelectionAsync(SelectionAction action,
        CancellationToken cancellationToken = default)
    {
        if (await _selection.ApplyAsync(action, cancellationToken) is not { } response
            || !Handle(response))
        {
            return null;
        }
        var outcome = response.Read<SelectionOutcome>() ?? new SelectionOutcome();
        SelectionNotice = outcome.Notice;
        await RefreshAsync(cancellationToken);
        return outcome;
    }

    /// <summary>
    /// What is being searched for, or empty.
    /// </summary>
    /// <remarks>
    /// Searching replaces what the list shows rather than opening a separate screen: the results
    /// are rows like any other, they complete and open the same way, and a second surface that
    /// behaved almost-but-not-quite like the list is how two code paths for one thing begin.
    /// </remarks>
    public string SearchQuery
    {
        get => _searchQuery;
        private set
        {
            if (Set(ref _searchQuery, value))
            {
                Raise(nameof(IsShowingSearchResults));
            }
        }
    }

    public bool IsShowingSearchResults => _isSearching;

    public bool IsEmpty => Rows.Count == 0 && !IsLoading;

    /// <summary>Move the selection by <paramref name="delta"/> rows, stopping at the ends.</summary>
    /// <remarks>
    /// Stopping rather than wrapping: a list that jumps from the last row to the first when
    /// somebody holds the down arrow reads as a bug, whatever the intent.
    /// </remarks>
    public void MoveSelection(int delta)
    {
        if (Rows.Count == 0)
        {
            Selected = null;
            return;
        }

        var current = Selected is null ? -1 : Rows.IndexOf(Selected);
        // With nothing selected, down picks the first row and up picks the last — which is what
        // pressing a direction key on an unfocused list is asking for.
        var next = current < 0
            ? (delta > 0 ? 0 : Rows.Count - 1)
            : Math.Clamp(current + delta, 0, Rows.Count - 1);
        Selected = Rows[next];
    }

    /// <summary>Show a different list.</summary>
    public async Task OpenAsync(string listId, string listName, CancellationToken cancellationToken = default)
    {
        // Choosing a list is a way out of a search, and leaving the query in the box while showing
        // a list's contents would be showing one thing and saying another.
        SearchQuery = string.Empty;
        _isSearching = false;
        Raise(nameof(IsShowingSearchResults));
        ListId = listId;
        ListName = listName;
        Rows.Clear();
        Total = 0;
        _emptyStateList = null;
        _tasksAreHidden = false;
        // A different list has different defaults, and anything picked for the old one was picked
        // against those. Asked after the rows, so the list draws without waiting on a decoration.
        _quickAddPriorityPick = null;
        _quickAddAssigneePick = null;
        // A new list is a new question, so it gets a new generation. Anything still in flight for
        // the previous one will find its generation stale and drop its answer rather than filling
        // the rows that have just been cleared for this one.
        await LoadWindowAsync(++_generation, cancellationToken);
        await LoadQuickAddDefaultsAsync(cancellationToken);
        await LoadListRulesAsync(_generation, cancellationToken);
    }

    /// <summary>
    /// Read once what the open list's rules ask about it, then ask them: what it says when it is
    /// empty (task 414a5c4c) and what its add-task box does (task 1c84c554).
    /// </summary>
    /// <remarks>
    /// A real list's owner, privacy and roster come from <c>listMembers</c>, which answers from the
    /// cache, so this never waits on the network and works offline. It also says who is reading.
    /// A synthesised view such as My Tasks has no list to read, and is asked about with the reader
    /// the last real list named.
    /// </remarks>
    private async Task LoadListRulesAsync(int generation, CancellationToken cancellationToken)
    {
        ListSettings? settings = null;
        IReadOnlyList<object> projects = [];
        if (!IsSynthesisedView)
        {
            var response = await _core.CallAsync(Commands.ListMembers(ListId), cancellationToken);
            if (generation != _generation)
            {
                return;
            }
            settings = response.Ok ? response.Read<ListSettings>() : null;
            if (settings is not null)
            {
                projects = await ComposerLists.ReadProjectsAsync(_core, [settings], cancellationToken);
                if (generation != _generation)
                {
                    return;
                }
            }
        }
        Access = settings is null ? new ListAccess() : new ListAccess(
            CanManage: settings.CanManageList,
            IsMember: settings.Members.Any(member => member.UserId == settings.CurrentUserId),
            IsPublic: IsPublicList(settings));
        if (!string.IsNullOrEmpty(settings?.CurrentUserId))
        {
            _viewerId = settings.CurrentUserId;
        }
        _composerList = settings is null ? null : ComposerLists.From(settings);
        _composerProjects = projects;
        AskComposer();
        // After the box: the words ask for a task only where the box is there to add it.
        _emptyStateList = settings;
        AskEmptyState();
    }

    private ListAccess _access = new();

    /// <summary>
    /// What the open list is to its reader, as the cache last described it: what the header's rule
    /// asks (task 4bb4201f). A list the cache cannot describe is an ordinary one.
    /// </summary>
    public ListAccess Access
    {
        get => _access;
        private set => Set(ref _access, value);
    }

    private static bool IsPublicList(ListSettings? list) =>
        string.Equals(list?.Privacy, "PUBLIC", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Ask the core what the open list says when it is empty.
    /// </summary>
    /// <remarks>
    /// The owner is counted with the members, as the rule's <c>memberCount</c> asks, and counted
    /// once whether the roster lists them or not. A list the cache cannot describe still asks: by
    /// its name alone it is the rule's default. Whether the reader may add is the add-task box's own
    /// answer (task 17b42e24, core ADEV-1533), so the words never ask for a task with no box to add
    /// it in. Until this list has been read, that answer is still the last list's and is not sent.
    /// </remarks>
    private void AskEmptyState()
    {
        var list = _emptyStateList;
        var memberCount = list is null
            ? 0
            : list.Members
                .Select(member => member.UserId)
                .Append(list.OwnerId)
                .Where(id => !string.IsNullOrEmpty(id))
                .Distinct(StringComparer.Ordinal)
                .Count();
        EmptyState = AstridClient.EmptyState(
            ListId == MyTasksListId ? "myTasks" : null, IsPublicList(list), memberCount, ListName,
            canAdd: list is null || ComposerCanAdd, filtered: _tasksAreHidden);
    }

    /// <summary>The open list as the cache described it, kept so the rule can be asked again.</summary>
    private ListSettings? _emptyStateList;

    /// <summary>Whether there are tasks here and a filter or a search hides every one.</summary>
    private bool _tasksAreHidden;

    /// <summary>
    /// With no rows to show, find out whether that is because there are none or because a filter or a
    /// search hides them, and say so (task e0bf2e65, core ADEV-1518).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A search that finds nothing is always the second. For a filtered list, My Tasks included, the
    /// core is asked how many rows the same list has with nothing narrowing it: a filter being on is
    /// not enough, since a list with no tasks keeps its own words whatever its filters say.
    /// </para>
    /// <para>
    /// Called before <see cref="IsEmpty"/> is raised, so the wrong words are never drawn first. An
    /// answer that arrives for a list no longer open is dropped, and a question the core cannot
    /// answer leaves the list its own words.
    /// </para>
    /// </remarks>
    private async Task ExplainNoRowsAsync(CancellationToken cancellationToken)
    {
        if (Rows.Count > 0)
        {
            _tasksAreHidden = false;
            return;
        }
        var hidden = _isSearching;
        if (!hidden && IsFiltered)
        {
            var listId = ListId;
            var answer = await _core.CallAsync(
                Commands.UnfilteredRowCount(listId, listId == MyTasksListId), cancellationToken);
            if (ListId != listId || _isSearching)
            {
                return;
            }
            hidden = answer.Ok && answer.Read<RowWindow>() is { Total: > 0 };
        }
        _tasksAreHidden = hidden;
        AskEmptyState();
    }

    private EmptyState _emptyState = new();

    /// <summary>
    /// What the list says when it has no tasks: the core's <c>emptyState</c> answer for the list
    /// on screen (task 414a5c4c, astrid-core ADEV-945). Never null.
    /// </summary>
    /// <remarks>
    /// The shell used to say one line for every list. Which line fits is the core's now; this only
    /// gathers what the rule asks about the list.
    /// </remarks>
    public EmptyState EmptyState
    {
        get => _emptyState;
        private set => Set(ref _emptyState, value);
    }

    /// <summary>The synthesised My Tasks view, which the rule gives a line of its own.</summary>
    private const string MyTasksListId = "virtual:my-tasks";

    // ── The composer (task 1c84c554, astrid-core ADEV-943) ─────────────────────────────────────

    private Composer _composer = new();
    private object? _composerList;
    private IReadOnlyList<object> _composerProjects = [];
    private string? _viewerId;
    private string _widthClass = "regular";

    /// <summary>
    /// What the add-task box shows and does on the open list: the core's <c>composer</c> answer
    /// for the <c>list</c> surface. Never null.
    /// </summary>
    /// <remarks>
    /// The box used to decide for itself. It was drawn on every list, so a read-only seat got a box
    /// whose every add the server refused, and it always said the same words. Whether this reader
    /// may add, what the box says, and whether the new task opens are the core's now.
    /// </remarks>
    public Composer Composer
    {
        get => _composer;
        private set
        {
            if (Set(ref _composer, value))
            {
                Raise(nameof(ComposerCanAdd));
                Raise(nameof(QuickAddRows));
            }
        }
    }

    /// <summary>Whether the box is drawn: the rule's gate.</summary>
    public bool ComposerCanAdd => Composer.CanAdd;

    /// <summary>
    /// The rows of the box's settings flyout, in the order the rule lists them: of <c>who</c>,
    /// <c>priority</c> and <c>due</c>, those it names (task 20517fb3).
    /// </summary>
    /// <remarks>
    /// The list a task goes to is the list that is open, so a <c>list</c> row has nothing to draw
    /// here and an id this shell does not know is not drawn either. With no answer (nobody known to
    /// ask about: local mode, an unreadable cache), the flyout keeps the order it always had,
    /// priority then who, and adds the due row last: the rule puts due on every surface, and a
    /// date needs no reader to pick it.
    /// </remarks>
    public IReadOnlyList<string> QuickAddRows =>
        Composer.Rows.Count == 0
            ? ["priority", "who", "due"]
            : Composer.Rows.Select(row => row.Id).Where(id => id is "who" or "priority" or "due").ToList();

    /// <summary>The id of the task the box made last, or null.</summary>
    public string? LastCreatedTaskId { get; private set; }

    /// <summary>
    /// How much room the list has: <c>regular</c> beside the sidebar, <c>wide</c> with the task
    /// pane open as well. The rule picks the prompt from it, and it is re-asked when it changes.
    /// </summary>
    public void SetComposerWidth(bool wide)
    {
        var widthClass = wide ? "wide" : "regular";
        if (widthClass == _widthClass)
        {
            return;
        }
        _widthClass = widthClass;
        AskComposer();
    }

    /// <summary>My Tasks and the other views the core assembles: no list to ask about.</summary>
    public bool IsSynthesisedView => string.IsNullOrEmpty(ListId) || ChangeNotification.IsVirtual(ListId);

    /// <summary>
    /// Ask the core about the add-task box. With nobody known to ask about, the box stays as it was:
    /// guessing a reader the rule would then refuse would hide the box from somebody who may add.
    /// </summary>
    private void AskComposer()
    {
        if (string.IsNullOrEmpty(_viewerId) || (_composerList is null && !IsSynthesisedView))
        {
            Composer = new Composer();
            return;
        }
        Composer = AstridClient.Composer(_composerList, _composerProjects, _viewerId, _widthClass);
    }

    /// <summary>
    /// Fetch the next window of rows.
    /// </summary>
    /// <remarks>
    /// Scrolling past the last loaded row asks for the next page, and asking twice at once would
    /// fetch the same window twice — hence the in-flight guard. Choosing a LIST is not that, and
    /// used to be turned away by the same guard: the rows were cleared for the new list, the fetch
    /// was refused because one was already running, and then the old list's answer arrived and
    /// filled them. See <see cref="LoadWindowAsync"/>.
    /// </remarks>
    public Task LoadMoreAsync(CancellationToken cancellationToken = default)
    {
        if (IsLoading)
        {
            return Task.CompletedTask;
        }
        if (Rows.Count > 0 && Rows.Count >= Total)
        {
            return Task.CompletedTask;
        }
        return LoadWindowAsync(_generation, cancellationToken);
    }

    /// <summary>
    /// One window, for one generation of the question.
    /// </summary>
    /// <remarks>
    /// The generation is what makes a late answer harmless. A response is applied only if the list
    /// it was asked for is still the list on screen; otherwise it is dropped, because rows from a
    /// list nobody is looking at are worse than no rows at all — they look exactly like the filter
    /// being broken.
    /// </remarks>
    private async Task LoadWindowAsync(int generation, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(ListId))
        {
            return;
        }

        IsLoading = true;
        try
        {
            var response = await _core
                .CallAsync(Commands.RowsForList(ListId, Rows.Count, PageSize), cancellationToken);
            if (generation != _generation)
            {
                return;
            }
            if (!Handle(response))
            {
                return;
            }

            var window = response.Read<RowWindow>();
            if (window is null)
            {
                return;
            }

            Total = window.Total;
            IsManualSort = window.SortBy == "manual";
            IsFiltered = window.IsFiltered;
            foreach (var row in window.Rows)
            {
                Rows.Add(row);
            }
            await ExplainNoRowsAsync(cancellationToken);
        }
        finally
        {
            // Only the current generation owns the flag. A stale load clearing it would let the
            // pager fire again underneath the load that replaced it.
            if (generation == _generation)
            {
                IsLoading = false;
                Raise(nameof(IsEmpty));
            }
        }
    }

    /// <summary>Which question the rows on screen are the answer to.</summary>
    private int _generation;

    /// <summary>
    /// Search, or go back to the list when the query is emptied.
    /// </summary>
    /// <remarks>
    /// What counts as a search is the core's, and it changed under this method when the pin moved
    /// to 7c52132: `searchTasks` now answers as iOS's search box does (AITD-459), where ONE
    /// character is a search and only an empty query is nothing. So the whitespace check below is
    /// the whole of this shell's rule — it goes back to the list — and everything else is asked.
    /// A minimum length here would now disagree with every other client.
    /// </remarks>
    public async Task SearchAsync(string query, CancellationToken cancellationToken = default)
    {
        SearchQuery = query;
        if (string.IsNullOrWhiteSpace(query))
        {
            _isSearching = false;
            Raise(nameof(IsShowingSearchResults));
            await RefreshAsync(cancellationToken);
            return;
        }

        _isSearching = true;
        Raise(nameof(IsShowingSearchResults));
        IsLoading = true;
        try
        {
            var response = await _core.CallAsync(
                Commands.SearchTasks(query, limit: PageSize), cancellationToken);
            if (!Handle(response))
            {
                return;
            }
            var window = response.Read<RowWindow>();
            if (window is null)
            {
                return;
            }
            Total = window.Total;
            IsManualSort = window.SortBy == "manual";
            Replace(window.Rows);
            await ExplainNoRowsAsync(cancellationToken);
        }
        finally
        {
            IsLoading = false;
            Raise(nameof(IsEmpty));
        }
    }

    /// <summary>What this list is filtered and sorted by, loaded when the sheet opens.</summary>
    public ObservableCollection<FilterGroup> FilterGroups { get; } = [];

    /// <summary>
    /// Whether anything is narrowing what the list shows.
    /// </summary>
    /// <remarks>
    /// Worth saying on the button. A list quietly hiding half its tasks because of a setting made
    /// last month — possibly on another client — is a list that looks like it lost them.
    /// </remarks>
    public bool IsFiltered
    {
        get => _isFiltered;
        private set => Set(ref _isFiltered, value);
    }

    private bool _canSetDefaultView;
    private bool _canReturnToDefaultView;

    /// <summary>
    /// Whether to offer "make this the default for everyone" (task a10dcdfb, ADEV-694).
    /// </summary>
    /// <remarks>
    /// The core's answer (owner or admin), read from the filter options and never decided here.
    /// </remarks>
    public bool CanSetDefaultView
    {
        get => _canSetDefaultView;
        private set => Set(ref _canSetDefaultView, value);
    }

    /// <summary>
    /// Whether to offer a return to the list's default view (task a10dcdfb, ADEV-694).
    /// </summary>
    /// <remarks>
    /// When the person has a view of their own that narrows the list. This app had no clear
    /// control to reuse, so this one does that job too. On a list with no default, returning to it
    /// clears the filters. Someone who already follows the default, or whose own view filters
    /// nothing, has nothing to return from.
    /// </remarks>
    public bool CanReturnToDefaultView
    {
        get => _canReturnToDefaultView;
        private set => Set(ref _canReturnToDefaultView, value);
    }

    /// <summary>Make my current view the list's default for everyone, then redraw.</summary>
    public Task<bool> SetAsDefaultViewAsync(CancellationToken cancellationToken = default) =>
        SendViewCommandAsync(Commands.SetListDefaultView(ListId), cancellationToken);

    /// <summary>Drop my own view and follow the list's default again, then redraw.</summary>
    public Task<bool> ReturnToDefaultViewAsync(CancellationToken cancellationToken = default) =>
        SendViewCommandAsync(Commands.ReturnToListDefaultView(ListId), cancellationToken);

    private async Task<bool> SendViewCommandAsync(object command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(ListId))
        {
            return false;
        }
        var response = await _core.CallAsync(command, cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        await RefreshAsync(cancellationToken);
        await LoadFiltersAsync(cancellationToken);
        ViewChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// The list's sort or filters changed on this device (task c237e69d, ADEV-704).
    /// </summary>
    /// <remarks>
    /// The board draws the same view (the core's D76), and a write of the list's own view raises
    /// no change notification here, so whoever draws the board needs telling. Raised after the
    /// list has redrawn.
    /// </remarks>
    public event Action? ViewChanged;

    private bool _isManualSort;
    private List<string>? _orderBeforeDrag;

    /// <summary>Fetch the filter and sort choices for this list.</summary>
    public async Task LoadFiltersAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(ListId))
        {
            return;
        }
        var response = await _core.CallAsync(Commands.FilterOptions(ListId), cancellationToken);
        if (!Handle(response))
        {
            return;
        }
        var options = response.Read<FilterOptions>();
        if (options is null)
        {
            return;
        }
        IsFiltered = options.IsFiltered;
        CanSetDefaultView = options.CanSetDefaultView;
        CanReturnToDefaultView = !options.FollowsDefaultView && options.IsFiltered;
        FilterGroups.Clear();
        foreach (var group in FilterTiers.Drawable(options.Groups))
        {
            FilterGroups.Add(group);
        }
        // The tiers are split once for the list and the project view alike (task 4519f4a6).
        FilterTiers.Split(options.Groups, FrequentFilterGroups, OtherFilterGroups);
    }

    /// <summary>The popover's first tier: sort, show tasks, assignee, when the core sent them.</summary>
    public ObservableCollection<FilterGroupView> FrequentFilterGroups { get; } = [];

    /// <summary>Everything else the core sent, in its order, behind "All filters".</summary>
    public ObservableCollection<FilterGroupView> OtherFilterGroups { get; } = [];

    /// <summary>
    /// Whether the rows can be dragged into an order of their own (task 7883f710).
    /// </summary>
    /// <remarks>
    /// True only when the list is sorted by hand — which every window of rows says of itself —
    /// because a drag on a list sorted by date would put a row somewhere the next refresh takes
    /// it straight back out of.
    /// </remarks>
    public bool IsManualSort
    {
        get => _isManualSort;
        private set => Set(ref _isManualSort, value);
    }

    /// <summary>A drag of the rows is starting. Remember how they stood.</summary>
    public void BeginReorder()
    {
        _orderBeforeDrag = Rows.Select(row => row.Id).ToList();
    }

    /// <summary>
    /// The drag ended. If the rows now stand in a different order, write it.
    /// </summary>
    /// <remarks>
    /// The list control moves the rows itself as they are dragged, so what is sent is simply
    /// where they came to rest — the top-level rows only, since a subtask sits under its parent
    /// and goes where it goes. The core completes the list's order from that and the rows are
    /// redrawn from it, so what is on screen is what will be there after a refresh. A drag that
    /// changed nothing, or that went to the sidebar rather than to a new place in the list,
    /// writes nothing.
    /// </remarks>
    public async Task<bool> EndReorderAsync(CancellationToken cancellationToken = default)
    {
        var before = _orderBeforeDrag;
        _orderBeforeDrag = null;
        if (before is null || string.IsNullOrEmpty(ListId))
        {
            return false;
        }
        var now = Rows.Select(row => row.Id).ToList();
        if (now.SequenceEqual(before))
        {
            return false;
        }
        var order = Rows.Where(row => row.Depth == 0).Select(row => row.Id).ToList();
        var response = await _core.CallAsync(Commands.SetManualOrder(ListId, order), cancellationToken);
        var written = Handle(response);
        // Either way the rows are redrawn from the core: its order is the truth, and a refused
        // write must not leave the screen showing an arrangement that was never kept.
        await RefreshAsync(cancellationToken);
        return written;
    }

    /// <summary>Set one filter, and redraw the list it changes.</summary>
    public async Task<bool> SetFilterAsync(string field, string? value,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(ListId))
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.SetFilter(ListId, field, value), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        await RefreshAsync(cancellationToken);
        await LoadFiltersAsync(cancellationToken);
        ViewChanged?.Invoke();
        return true;
    }

    /// <summary>Reload from the top. What a change notification and a pull-to-refresh both do.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        // A refresh while search results are on screen re-runs the search. Reloading the list
        // underneath would replace what somebody is reading with something they did not ask for,
        // every time a colleague touched anything.
        if (_isSearching)
        {
            await SearchAsync(SearchQuery, cancellationToken);
            return;
        }
        if (string.IsNullOrEmpty(ListId))
        {
            return;
        }

        // Ask for as many rows as are already on screen, so a refresh does not scroll the list back
        // to the top under somebody's cursor.
        var wanted = Math.Max(PageSize, Rows.Count);
        IsLoading = true;
        try
        {
            var response = await _core
                .CallAsync(Commands.RowsForList(ListId, 0, wanted), cancellationToken);
            if (!Handle(response))
            {
                return;
            }

            var window = response.Read<RowWindow>();
            if (window is null)
            {
                return;
            }

            Total = window.Total;
            IsManualSort = window.SortBy == "manual";
            IsFiltered = window.IsFiltered;
            Replace(window.Rows);
            // Keep the selection across a refresh, by id: the row object is replaced every time,
            // and a selection that vanishes whenever a colleague edits something in the same list
            // makes the keyboard unusable. The core's `refresh` drops only what left the view
            // (task ea9b2075); one selected task needs no question.
            if (SelectionCount > 1)
            {
                Steer(TaskSelection.Refresh());
            }
            else
            {
                var selectedId = Selected?.Id;
                Selected = selectedId is null
                    ? null
                    : Rows.FirstOrDefault(row => row.Id == selectedId);
            }
            await ExplainNoRowsAsync(cancellationToken);
        }
        finally
        {
            IsLoading = false;
            Raise(nameof(IsEmpty));
        }
    }

    /// <summary>
    /// The title of the task just added, as the core made it — after any <c>#list</c> tags came
    /// out — so the screen can say what happened (task 79d4604c). Null once the notice is gone.
    /// </summary>
    /// <remarks>
    /// The web answers a quick add with a toast, "Task created: … has been added". Here the box
    /// empties and the row appears, but a row among fifty is easy to miss and a person who is not
    /// sure the task went in adds it again. The row also carries a pending mark until the server
    /// has it; this is the word beside the box.
    /// </remarks>
    public string? LastCreatedTitle
    {
        get => _lastCreatedTitle;
        private set
        {
            if (Set(ref _lastCreatedTitle, value))
            {
                Raise(nameof(HasCreatedNotice));
            }
        }
    }

    public bool HasCreatedNotice => LastCreatedTitle is not null;

    /// <summary>Take the notice down; the shell does this a moment after it appears.</summary>
    public void ClearCreatedNotice() => LastCreatedTitle = null;

    // ── Quick add's leading control (task 8aa5732c) ──────────────────────────────────────────

    /// <summary>The rows the quick-add assignee picker offers, as the core listed them.</summary>
    public ObservableCollection<AssigneeOption> QuickAddAssignees { get; } = [];

    /// <summary>
    /// What the task quick-add is about to make would look like: the priority, who it would go to,
    /// and which of the three leading states that produces.
    /// </summary>
    /// <remarks>
    /// Asked of the core, never worked out here. A list with no default assignee makes a task that
    /// is the reader's, so the control above the box has to draw a checkbox — and a shell that
    /// decided that for itself would preview one thing and create another (task e2505d10 is that
    /// bug seen from the row's end). The core answers by making the draft <c>createTask</c> would
    /// make and reading it back, so the two cannot drift.
    /// </remarks>
    public int QuickAddPriority
    {
        get => _quickAddPriority;
        private set => Set(ref _quickAddPriority, value);
    }

    /// <summary>Who the task would go to, resolved. Null is nobody.</summary>
    public string? QuickAddAssigneeId
    {
        get => _quickAddAssigneeId;
        private set
        {
            if (Set(ref _quickAddAssigneeId, value))
            {
                Raise(nameof(QuickAddMark));
            }
        }
    }

    public LeadingControl QuickAddLeading
    {
        get => _quickAddLeading;
        private set
        {
            if (Set(ref _quickAddLeading, value))
            {
                Raise(nameof(QuickAddIsCheckbox));
                Raise(nameof(QuickAddIsSquare));
            }
        }
    }

    /// <summary>Yours: the checkbox art the rows use, tinted by the priority.</summary>
    public bool QuickAddIsCheckbox => QuickAddLeading.Kind == "checkbox";

    /// <summary>Somebody else's, or nobody's: a priority-coloured square with a mark in it.</summary>
    public bool QuickAddIsSquare => !QuickAddIsCheckbox;

    // `QuickAddCheckboxAsset` was here, naming one of the sixteen PNGs. Quick-add binds
    // `QuickAddPriority` straight to `PriorityMark` now (task 82e4ad32), so the mark above the box
    // and the mark on the row it makes are the same art drawn from the same token rather than two
    // pictures that resemble each other.

    /// <summary>What goes in the square: their initials, or the unassigned mark for nobody.</summary>
    public string QuickAddMark => QuickAddAssignees
        .FirstOrDefault(option => option.UserId == QuickAddAssigneeId)?.Glyph ?? "—";

    /// <summary>
    /// Ask what quick-add would make, with whatever has been picked so far.
    /// </summary>
    /// <remarks>
    /// Re-asked after every pick rather than adjusted here, because which of the three states a
    /// pick produces is the same rule that produced the first answer. A failure leaves the last
    /// answer standing and raises nothing: the box still adds tasks without its preview, and an
    /// error banner over a decoration would be worse than the missing decoration.
    /// </remarks>
    public async Task LoadQuickAddDefaultsAsync(CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(
            Commands.QuickAddDefaults(
                // A pseudo-list such as My Tasks has no id, and the core falls back to the reader
                // there rather than to nobody.
                string.IsNullOrEmpty(ListId) ? null : ListId,
                _quickAddAssigneePick,
                _quickAddPriorityPick),
            cancellationToken);
        if (!response.Ok || response.Read<QuickAddDefaults>() is not { } defaults)
        {
            return;
        }

        QuickAddPriority = defaults.Priority;
        QuickAddLeading = defaults.Leading;
        Replace(QuickAddAssignees, defaults.Options);
        // After the options, so the mark can be read off them.
        QuickAddAssigneeId = defaults.AssigneeId;
        Raise(nameof(QuickAddMark));
    }

    /// <summary>
    /// Ask the server who a task here may be given to, as the picker opens (task 72241d08). With no
    /// connection the cached rows stand.
    /// </summary>
    public async Task RefreshQuickAddAssigneesAsync(CancellationToken cancellationToken = default)
    {
        var listId = ListId;
        var asked = await _core.CallAsync(Commands.SearchAssignable(null, listId), cancellationToken);
        if (asked.Ok && ListId == listId)
        {
            await LoadQuickAddDefaultsAsync(cancellationToken);
        }
    }

    /// <summary>Choose the priority the next task is born with.</summary>
    public Task PickQuickAddPriorityAsync(int priority, CancellationToken cancellationToken = default)
    {
        _quickAddPriorityPick = priority;
        return LoadQuickAddDefaultsAsync(cancellationToken);
    }

    /// <summary>
    /// Choose who the next task goes to. <paramref name="userId"/> is null for the unassigned row.
    /// </summary>
    /// <remarks>
    /// Nobody is sent as <c>"unassigned"</c>, not as a null. A null means "nothing chosen", and the
    /// list's own default would fill it back in — so a null here would make choosing nobody do
    /// nothing at all in exactly the lists where it matters.
    /// </remarks>
    public Task PickQuickAddAssigneeAsync(string? userId, CancellationToken cancellationToken = default)
    {
        _quickAddAssigneePick = userId ?? "unassigned";
        return LoadQuickAddDefaultsAsync(cancellationToken);
    }

    // ── Quick add's due row (task 20517fb3, astrid-core ADEV-943) ──────────────────────────────

    private DuePick? _quickAddDue;

    /// <summary>The core's quick date choices for the task the box is about to make.</summary>
    public ObservableCollection<DuePick> QuickAddDuePicks { get; } = [];

    /// <summary>Whether a date has been picked for the next task.</summary>
    public bool QuickAddHasDue => _quickAddDue is not null;

    /// <summary>
    /// Ask the core for the due choices, with the date picked so far as its draft.
    /// </summary>
    /// <remarks>
    /// Asked when the flyout opens rather than with the list, so "Today" is the day it is opened
    /// on. The instants are the core's (<c>rows::due_picks</c>), as the task detail's are: an
    /// all-day date at the reader's calendar day, which a shell computing midnight for itself
    /// would put on the day before for anyone west of UTC. A failure leaves the last answer.
    /// </remarks>
    public async Task LoadQuickAddDuePicksAsync(CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(
            Commands.DueDateOptionsForDraft(_quickAddDue?.DueDateTime, isAllDay: _quickAddDue?.Hour is null),
            cancellationToken);
        if (!response.Ok || response.Read<DueDateOptions>() is not { } options)
        {
            return;
        }
        Replace(QuickAddDuePicks, options.Dates);
    }

    /// <summary>
    /// Choose the date the next task is born with. Choosing the one already chosen takes it off,
    /// since the core offers no "No due date" choice (task 6ee938cc).
    /// </summary>
    public Task PickQuickAddDueAsync(DuePick pick, CancellationToken cancellationToken = default)
    {
        _quickAddDue = pick.IsSelected || pick.DueDateTime is null ? null : pick;
        Raise(nameof(QuickAddHasDue));
        return LoadQuickAddDuePicksAsync(cancellationToken);
    }

    /// <summary>Add a task to this list.</summary>
    public async Task<bool> CreateTaskAsync(string title, CancellationToken cancellationToken = default)
    {
        var trimmed = title.Trim();
        if (trimmed.Length == 0)
        {
            // An empty title is a stray Enter, not a task. Creating one puts an untitled row in
            // somebody's list that they then have to find and delete.
            return false;
        }

        var listIds = string.IsNullOrEmpty(ListId) ? Array.Empty<string>() : [ListId];
        // From the quick-add box, so the core may read `#list` tags out of it — or not, as the
        // account's smart parsing says (task 6ac2639a).
        var response = await _core
            .CallAsync(Commands.CreateTask(trimmed, listIds, quickAdd: true,
                // Only what was PICKED, never the resolved preview. Passing the preview back would
                // be the shell asserting a default it was merely shown, and a list whose default
                // changed between opening the box and hitting + would be overruled by a stale one.
                // Unpicked, these are absent and the core applies the list's own defaults —
                // the same pass that produced the preview (task 8aa5732c).
                priority: _quickAddPriorityPick,
                assigneeId: _quickAddAssigneePick,
                // The due row's pick, as the core's instant (task 20517fb3). Unpicked, absent.
                dueDateTime: _quickAddDue?.DueDateTime,
                isAllDay: _quickAddDue is null ? null : _quickAddDue.Hour is null,
                // The reader's language decides which words are dates and priorities.
                locale: System.Globalization.CultureInfo.CurrentUICulture.Name), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        LastCreatedTaskId = response.Value.TryGetProperty("id", out var id)
                            && id.ValueKind == System.Text.Json.JsonValueKind.String
            ? id.GetString()
            : null;
        LastCreatedTitle = response.Value.TryGetProperty("title", out var made)
                           && made.GetString() is { Length: > 0 } named
            ? named
            : trimmed;

        // The next task starts from the list's defaults again, as the web's box does: a priority
        // chosen for one task is not a mode the box stays in.
        _quickAddPriorityPick = null;
        _quickAddAssigneePick = null;
        _quickAddDue = null;
        Raise(nameof(QuickAddHasDue));
        await LoadQuickAddDefaultsAsync(cancellationToken);

        await RefreshAsync(cancellationToken);
        return true;
    }

    /// <summary>The picker a row's mark opens when the core says to ask rather than to finish.</summary>
    public LeadingPickerViewModel LeadingPicker => _leadingPicker ??=
        new LeadingPickerViewModel(_core, RefreshAsync);

    private LeadingPickerViewModel? _leadingPicker;

    /// <summary>
    /// A row's mark, tapped: do whatever the core said this control does (task 3c0dfb73).
    /// </summary>
    /// <remarks>
    /// The three answers, all three of them. The shell read only <c>copy</c> until this task and
    /// completed on everything else, so a row nobody owned finished on a click that the core had
    /// said should first ask whose it is (AITD-382) — and so did somebody else's (AITD-375).
    /// </remarks>
    public async Task<LeadingOutcome> ActivateLeadingAsync(string taskId,
        CancellationToken cancellationToken = default)
    {
        if (Rows.FirstOrDefault(candidate => candidate.Id == taskId) is not { } row)
        {
            // A row that is no longer here is not a row to guess about. Completing on a miss is
            // what made this a trapdoor in the first place.
            return LeadingOutcome.Gone;
        }
        if (row.IsCopyOnly)
        {
            await CopyAsync(taskId, cancellationToken);
            return LeadingOutcome.Copied;
        }
        if (row.OpensPicker)
        {
            await LeadingPicker.OpenAsync(row, cancellationToken);
            return LeadingOutcome.OpenPicker;
        }
        await SetCompletedAsync(taskId, completed: !row.Completed, cancellationToken);
        return LeadingOutcome.Completed;
    }

    /// <summary>
    /// Complete or un-complete a row.
    /// </summary>
    /// <remarks>
    /// Always the <c>completeTask</c> command, never an update with a completed flag: a repeating
    /// task rolls forward instead of finishing, and only that path does it. See
    /// <c>astrid_core::services::task</c>.
    /// </remarks>
    public async Task<bool> SetCompletedAsync(string taskId, bool completed,
        CancellationToken cancellationToken = default)
    {
        // The row flips before the core is asked, and flips back only if the core refuses. The
        // cache write is sub-millisecond, but the round trip to it and the re-read behind it
        // are not, and a checkbox that fills a beat after the click reads as a slow app.
        var before = Flip(taskId, row => row with { Completed = completed });
        var response = await _core
            .CallAsync(Commands.CompleteTask(taskId, completed), cancellationToken);
        if (!Handle(response))
        {
            Unflip(before);
            return false;
        }

        // The re-read is what makes the flip honest: a repeating task rolled forward rather than
        // finishing, and only the core knows what the row looks like now.
        await RefreshAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Copy a task to the reader's own tasks (task f6bc59e8): what the mark on a row in a public
    /// list does, where the web draws its copy control in place of the checkbox.
    /// </summary>
    /// <remarks>
    /// No target list, which is what the web's control sends: the copy lands with the person,
    /// assigned to them, not in the public list it was copied from. Online-only — the server
    /// makes the copy.
    /// </remarks>
    public async Task<bool> CopyAsync(string taskId, CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(
            Commands.CopyTask(taskId, targetListId: null, includeComments: false), cancellationToken);
        return Handle(response);
    }

    /// <summary>Set a task's priority.</summary>
    public async Task<bool> SetPriorityAsync(string taskId, int priority,
        CancellationToken cancellationToken = default)
    {
        var before = Flip(taskId, row => row with { Priority = priority });
        var response = await _core.CallAsync(
            Commands.UpdateTask(taskId, new Dictionary<string, object?> { ["priority"] = priority }),
            cancellationToken);
        if (!Handle(response))
        {
            Unflip(before);
            return false;
        }
        await RefreshAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Change one row on screen, now, and hand back what it was so a refusal can put it back.
    /// </summary>
    /// <returns>The row as it was, with its position; null when the task is not on screen.</returns>
    private (int Index, TaskRow Row)? Flip(string taskId, Func<TaskRow, TaskRow> change)
    {
        for (var index = 0; index < Rows.Count; index++)
        {
            if (Rows[index].Id == taskId)
            {
                var before = Rows[index];
                Rows[index] = change(before);
                return (index, before);
            }
        }
        return null;
    }

    private void Unflip((int Index, TaskRow Row)? before)
    {
        if (before is { } was && was.Index < Rows.Count && Rows[was.Index].Id == was.Row.Id)
        {
            Rows[was.Index] = was.Row;
        }
    }

    /// <summary>
    /// Take a task's due date off.
    /// </summary>
    /// <remarks>
    /// An explicit null, which is what clears a field — an absent one would leave the date exactly
    /// where it was. See <c>astrid_core::services::TaskChanges</c>.
    /// </remarks>
    public async Task<bool> ClearDueDateAsync(string taskId, CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(
            Commands.UpdateTask(taskId, new Dictionary<string, object?> { ["dueDateTime"] = null }),
            cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        await RefreshAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteTaskAsync(string taskId, CancellationToken cancellationToken = default)
    {
        var response = await _core
            .CallAsync(Commands.DeleteTask(taskId), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }

        // Take it off screen without a round trip: it is already gone from the cache.
        var existing = Rows.FirstOrDefault(row => row.Id == taskId);
        if (existing is not null)
        {
            Rows.Remove(existing);
            Total = Math.Max(0, Total - 1);
            await ExplainNoRowsAsync(cancellationToken);
            Raise(nameof(IsEmpty));
        }
        return true;
    }

    /// <summary>
    /// Read a response, and decide what the user should be told.
    /// </summary>
    /// <returns><c>true</c> when the caller should carry on.</returns>
    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }

    private bool Handle(AstridResponse response)
    {
        if (response.Ok)
        {
            ErrorMessage = null;
            return true;
        }

        NeedsSignIn = response.NeedsSignIn;
        // Offline is not a failure to report: the write is journalled. Everything else is.
        ErrorMessage = response.IsStillPending ? null : response.Error?.Words;
        return false;
    }

    /// <summary>
    /// Swap in a new set of rows, keeping the collection object the list is bound to.
    /// </summary>
    /// <remarks>
    /// Rows that have not changed are left alone, so a refresh does not tear down and rebuild every
    /// visible row — which loses the caret in an inline edit and makes the list flash.
    /// </remarks>
    private void Replace(IReadOnlyList<TaskRow> rows)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            if (index < Rows.Count)
            {
                if (!Rows[index].Equals(rows[index]))
                {
                    Rows[index] = rows[index];
                }
            }
            else
            {
                Rows.Add(rows[index]);
            }
        }

        while (Rows.Count > rows.Count)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }
    }
}

/// <summary>What a list is to its reader (task 4bb4201f): the facts the header's rule asks for.</summary>
/// <param name="CanManage">The reader owns or administers it — the core's answer.</param>
/// <param name="IsMember">The reader is on its roster.</param>
/// <param name="IsPublic">Anybody may read it.</param>
public sealed record ListAccess(bool CanManage = false, bool IsMember = false, bool IsPublic = false);
