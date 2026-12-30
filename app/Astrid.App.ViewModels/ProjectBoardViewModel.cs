using System.Collections.ObjectModel;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// The multi-list project board: each chosen list is a ROW — a swimlane — and the project's
/// status columns stay the columns (task f8b844dd; core AWTD-1676, web AWTD-1660).
/// </summary>
/// <remarks>
/// <para>
/// A different layout from <see cref="BoardViewModel"/> rather than a variation of it. That one
/// draws one list's cards under its project's columns; this draws several lists' cards under one
/// project's columns, one row each, and has a second thing to persist on top: which lists are
/// rows at all.
/// </para>
/// <para>
/// It decides none of it. Which lists are rows, in what order, which lists could be added, which
/// column a card falls in and whether another row would fit are all <c>astrid_rules::board_rows</c>
/// — locked there against astrid-web's own implementation by the <c>board-rows.json</c> fixture,
/// because a swimlane that disagrees between two clients is a board that lost somebody's work
/// without raising anything.
/// </para>
/// <para>
/// <strong>Nothing saved is not an empty set.</strong> The core is careful to distinguish the two
/// and this keeps both: <see cref="ProjectBoardRowsAnswer.SavedListIds"/> is <c>null</c> until
/// somebody chooses rows, which means the board shows the project's own lists; an empty set is a
/// board emptied on purpose. Both draw no swimlanes and they are not the same board, so they do
/// not say the same thing — see <see cref="ShowsNoRowsNotice"/> and
/// <see cref="ShowsEmptiedNotice"/>.
/// </para>
/// </remarks>
public sealed class ProjectBoardViewModel : ObservableObject, IFilterSheet
{
    private readonly IAstridCore _core;
    /// <summary>A move into Waiting that is waiting on a date or a task.</summary>
    private readonly PendingWait _pendingWait;
    /// <summary>
    /// The lists as last cached, by id — what names a row header and the "Add list" menu.
    /// </summary>
    /// <remarks>
    /// The core answers in ids, because which lists are rows is a rule about lists and not about
    /// their names. Turning an id into a word is rendering, so it happens here; and a row whose
    /// list is not in the cache keeps its id as its name rather than disappearing, because the
    /// core said to draw it.
    /// </remarks>
    private readonly Dictionary<string, ListSummary> _lists = new(StringComparer.Ordinal);
    private string _projectId = string.Empty;
    private ProjectBoardRowsAnswer? _answer;
    /// <summary>The core's project view as last drawn (task d354ed6c), or null if it did not answer.</summary>
    private ProjectViewAnswer? _view;
    /// <summary>
    /// The mode the switch asked for this session, which wins over the saved one so the view flips
    /// before the save returns, and stays flipped offline, where the save cannot go.
    /// </summary>
    private string? _viewModeAsked;
    private bool _isLoading;
    private string? _errorMessage;

    /// <summary>How far back Done reaches, one period per project board (task e68cd584).</summary>
    private readonly DoneSincePeriod _doneSince;

    public ProjectBoardViewModel(IAstridCore core, Func<DateTimeOffset>? now = null)
    {
        _core = core;
        _doneSince = new DoneSincePeriod(now);
        _pendingWait = new PendingWait(() => Raise(nameof(WaitPrompt)));
        Goals = new GoalsViewModel(core);
    }

    /// <summary>The board's goals and guardrails, above its columns (task ec11e539).</summary>
    public GoalsViewModel Goals { get; }

    /// <summary>The rows, in the order the core gave them.</summary>
    public ObservableCollection<ProjectBoardRowView> Rows { get; } = [];

    /// <summary>
    /// The project's columns, for the one header strip above every row.
    /// </summary>
    /// <remarks>
    /// Taken from the rows rather than asked for separately: every row answers under the same
    /// columns — that is what makes this a board and not several — so the first row's are the
    /// board's. A board with no rows has no strip to draw, and says why it is empty instead.
    /// </remarks>
    public IReadOnlyList<BoardColumn> Columns { get; private set; } = [];

    /// <summary>The header strip's heads, one per column of <see cref="Columns"/>, in its order.</summary>
    public IReadOnlyList<ProjectBoardColumnHead> Heads { get; private set; } = [];

    /// <summary>The Done menu as the core last answered it for this project and today.</summary>
    internal ViewOptions DoneSinceMenu => _doneSince.Menu;

    /// <summary>The day a picked date counts from, when the period is <c>date</c>.</summary>
    internal DateOnly? DoneSinceDate => _doneSince.DateFor(_projectId);

    /// <summary>Choose one of the Done menu's presets, or All time, and read every lane again.</summary>
    public Task ChooseDoneSinceAsync(string kind, CancellationToken cancellationToken = default)
    {
        _doneSince.Choose(_projectId, kind);
        return RefreshAsync(cancellationToken);
    }

    /// <summary>Choose Pick a date…'s day, counted from the start of that local day.</summary>
    public Task ChooseDoneSinceDateAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        _doneSince.ChooseDate(_projectId, date);
        return RefreshAsync(cancellationToken);
    }

    /// <summary>Put these columns on the header strip, and say so.</summary>
    private void SetColumns(IReadOnlyList<BoardColumn> columns)
    {
        Columns = columns;
        Heads = columns
            .Select(column => new ProjectBoardColumnHead(this, column))
            .ToList();
        Raise(nameof(Heads));
        Raise(nameof(Columns));
    }

    /// <summary>The project this board was last loaded for, or empty if it has not been.</summary>
    public string ProjectId => _projectId;

    /// <summary>
    /// The list view's sections (task d354ed6c): one per list when sorted by List, otherwise one
    /// with no head. Empty in board view.
    /// </summary>
    public ObservableCollection<ProjectViewSection> Sections { get; } = [];

    /// <summary>Whether the project is drawn as a list rather than a board — the core's answer.</summary>
    public bool IsListMode => _view?.ViewMode == "list";

    /// <summary>Whether the project is drawn as a board: lanes, or one flat board.</summary>
    public bool IsBoardMode => !IsListMode;

    /// <summary>Whether this is the flat board: one board for the whole project, no lanes.</summary>
    private bool IsFlatBoard => _view is { Grouped: false } && IsBoardMode;

    /// <summary>
    /// The lists whose tasks are on screen: the lanes', or every row list of the project view,
    /// whose flat board and sections name no list of their own.
    /// </summary>
    public IEnumerable<string> DrawnListIds => _view is not null && (IsListMode || IsFlatBoard)
        ? _answer?.RowListIds ?? []
        : Rows.Select(row => row.ListId);

    /// <summary>Whether the saved filters narrow the project view.</summary>
    public bool IsFiltered => _view?.IsFiltered == true;

    // ── The empty project (task 2a34590c, core ADEV-945) ────────────────────────────────────────

    private EmptyState _emptyState = new();

    /// <summary>Whether the composer rule has been asked for the project on screen.</summary>
    private bool _composerAsked;

    /// <summary>Whether there are tasks here and the saved filters hide every one.</summary>
    private bool _tasksAreHidden;

    /// <summary>
    /// What the list view says when the project has no tasks: the core's <c>emptyState</c> answer
    /// for the <c>project</c> surface. Never null.
    /// </summary>
    public EmptyState EmptyState
    {
        get => _emptyState;
        private set => Set(ref _emptyState, value);
    }

    /// <summary>
    /// Whether the list view says <see cref="EmptyState"/>. The board has notices of its own.
    /// </summary>
    /// <remarks>
    /// Not before the composer rule has been asked for this project: until then nobody knows
    /// whether this reader may add, and the words could ask for a task they may not add.
    /// </remarks>
    public bool ShowsEmptyState => IsListMode && _composerAsked && !HasSectionRows;

    /// <summary>Whether the list view draws its sections. With no task in any, the words take their place.</summary>
    public bool ShowsSections => IsListMode && HasSectionRows;

    private bool HasSectionRows => Sections.Any(section => section.Rows.Count > 0);

    /// <summary>
    /// Ask the core what this project says when it is empty, then say whether it is.
    /// </summary>
    /// <remarks>
    /// Whether the reader may add is the composer rule's own answer, so the words and the box agree;
    /// with nobody known to ask about, the box is there and so is the question. The lists counted
    /// are the project's own and any drawn as rows: a board emptied on purpose has no rows, and its
    /// project still has its lists.
    /// </remarks>
    private void AskEmptyState()
    {
        if (IsListMode && !HasSectionRows)
        {
            var listCount = _lists.Values
                .Where(list => list.ProjectId == _projectId)
                .Select(list => list.Id)
                .Union(_answer?.RowListIds ?? [], StringComparer.Ordinal)
                .Count();
            EmptyState = AstridClient.ProjectEmptyState(
                listCount, canAdd: _composer?.CanAdd != false, filtered: _tasksAreHidden);
        }
        Raise(nameof(ShowsEmptyState));
        Raise(nameof(ShowsSections));
    }

    /// <summary>
    /// Whether the saved filters are why the list view has no rows: they are on, and one of the
    /// project's lists has a task with nothing narrowing it.
    /// </summary>
    /// <remarks>
    /// The count a list asks for the same reason (task e0bf2e65). A filter being on is not enough:
    /// a project with no tasks keeps its own words. A list the core cannot answer for counts as none.
    /// </remarks>
    private async Task<bool> FiltersHideEveryTaskAsync(ProjectViewAnswer view,
        IReadOnlyList<string> listIds, CancellationToken cancellationToken)
    {
        if (view is not { ViewMode: "list", IsFiltered: true }
            || view.Groups.Any(group => group.TaskIds.Count > 0))
        {
            return false;
        }
        foreach (var listId in listIds)
        {
            var response = await _core.CallAsync(
                Commands.UnfilteredRowCount(listId, isMyTasks: false), cancellationToken);
            if (response.Ok && response.Read<RowWindow>() is { Total: > 0 })
            {
                return true;
            }
        }
        return false;
    }

    // ── Sort & Filters (task 4519f4a6, spec rules 4, 5, 8) ──────────────────────────────────────

    /// <summary>The header popover's first tier, from the project view's own sheet.</summary>
    public ObservableCollection<FilterGroupView> FrequentFilterGroups { get; } = [];

    /// <summary>Everything else the project view's sheet holds, behind "All filters".</summary>
    public ObservableCollection<FilterGroupView> OtherFilterGroups { get; } = [];

    /// <summary>A project view is one person's; it has no default for everyone to set.</summary>
    public bool CanSetDefaultView => false;

    /// <summary>And so no default to go back to.</summary>
    public bool CanReturnToDefaultView => false;

    /// <summary>
    /// Fetch the project view's Sort &amp; Filters: a list's groups, with List among the sorts and
    /// "Also in" limited to the project's lists — the core's <c>projectViewFilterOptions</c>.
    /// </summary>
    public async Task LoadFiltersAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_projectId))
        {
            return;
        }
        var response = await _core.CallAsync(
            Commands.ProjectViewFilterOptions(_projectId, wide: true), cancellationToken);
        if (!response.Ok || response.Read<ProjectViewFilterOptions>() is not { } options)
        {
            return;
        }
        FilterTiers.Split(options.Groups, FrequentFilterGroups, OtherFilterGroups);
    }

    /// <summary>
    /// Save a pick as this person's view of the project, then redraw from the core.
    /// </summary>
    /// <remarks>
    /// The pick's field and value go back untranslated, one field of the view's patch, so the rest
    /// of the view stays as saved. Online only, like every project-view save: a refusal is said and
    /// nothing is redrawn, because the view on screen is still the one that was saved.
    /// </remarks>
    public async Task<bool> SetFilterAsync(string field, string? value,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_projectId))
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.SaveProjectViewField(_projectId, field, value), cancellationToken);
        if (!response.Ok)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        ErrorMessage = null;
        await ReloadRowsAsync(cancellationToken);
        await LoadFiltersAsync(cancellationToken);
        return true;
    }

    // ── The composer (task 4519f4a6, spec rule 7) ───────────────────────────────────────────────

    /// <summary>Where the core says a new task goes, as of the last draw.</summary>
    private string? _newTaskListId;

    /// <summary>A list chosen in the composer's picker, which wins until the project changes.</summary>
    private string? _newTaskListPicked;

    /// <summary>
    /// The core's <c>composer</c> answer for this project (task 6f248704), or null when nobody is
    /// known to ask about — local mode, or rosters the cache cannot describe. Null keeps the
    /// composer as it was before it asked: every row list on offer.
    /// </summary>
    private Composer? _composer;

    /// <summary>The list the composer adds to: the one picked, else the core's answer.</summary>
    /// <remarks>
    /// The saved view's default (spec rule 7) stands while this reader may add to it. When they
    /// may not, the composer rule's one list, or the first it offers, takes its place: a default
    /// that the server would refuse is no default at all.
    /// </remarks>
    public string? NewTaskListId => Addable(_newTaskListPicked) ?? Addable(_newTaskListId) ?? FallbackListId;

    /// <summary>That list's name, for "Add a task to {list}".</summary>
    public string NewTaskListName => NewTaskListId is { Length: > 0 } id ? NameOfList(id) : string.Empty;

    /// <summary>Whether the composer is drawn: the rule's gate, and somewhere to add to.</summary>
    public bool CanAddTask => _composer?.CanAdd != false && !string.IsNullOrEmpty(NewTaskListId);

    /// <summary>
    /// Whether the composer offers a choice of list: the rule's <c>list</c> row. A project with one
    /// list this reader may add to has nothing to choose.
    /// </summary>
    public bool CanPickNewTaskList => _composer is null || _composer.ListChoices is { Count: > 0 };

    /// <summary>
    /// What the composer's picker offers: the lists the rule says this reader may add to, in the
    /// rows' order — or, with nobody known to ask about, every row list.
    /// </summary>
    public IReadOnlyList<ListSummary> NewTaskListChoices => (_composer is null
            ? _answer?.RowListIds ?? []
            : _composer.ListChoices?.Select(pick => pick.Id) ?? [])
        .Select(id => _lists.TryGetValue(id, out var list) ? list : new ListSummary { Id = id, Name = id })
        .ToList();

    /// <summary><paramref name="listId"/>, if the composer may add to it; else null.</summary>
    private string? Addable(string? listId)
    {
        if (string.IsNullOrEmpty(listId))
        {
            return null;
        }
        if (_composer is null)
        {
            return listId;
        }
        return _composer.ListChoices is { } choices
            ? choices.Any(pick => pick.Id == listId) ? listId : null
            : _composer.Defaults.ListId == listId ? listId : null;
    }

    /// <summary>Where a task goes when neither the pick nor the saved default may be added to.</summary>
    private string? FallbackListId => _composer is { CanAdd: true }
        ? _composer.Defaults.ListId ?? _composer.ListChoices?.FirstOrDefault()?.Id
        : null;

    /// <summary>
    /// Ask the composer rule about this project's lists (task 6f248704): the <c>project</c>
    /// surface in list view, <c>projectBoardColumn</c> on a board.
    /// </summary>
    /// <remarks>
    /// Each list's owner, privacy and roster come from <c>listMembers</c>, which answers from the
    /// cache, so this works offline. A list the cache cannot describe is left out of the question
    /// rather than guessed at. Asked once per project opened: a card moving does not change who
    /// may add.
    /// </remarks>
    private async Task LoadComposerAsync(string projectId, CancellationToken cancellationToken)
    {
        var lists = new List<ListSettings>();
        string? viewer = null;
        foreach (var listId in _answer?.RowListIds ?? [])
        {
            var settings = await ComposerLists.ReadAsync(_core, listId, cancellationToken);
            if (projectId != _projectId)
            {
                return;
            }
            if (settings is null)
            {
                continue;
            }
            if (!string.IsNullOrEmpty(settings.CurrentUserId))
            {
                viewer = settings.CurrentUserId;
            }
            lists.Add(settings);
        }
        var projects = await ComposerLists.ReadProjectsAsync(_core, lists, cancellationToken);
        if (projectId != _projectId)
        {
            return;
        }
        _composer = viewer is null || lists.Count == 0
            ? null
            : AstridClient.Composer(IsListMode ? "project" : "projectBoardColumn", null,
                lists.Select(ComposerLists.From).ToList(), projects, viewer, "regular");
        _composerAsked = true;
        AskEmptyState();
        RaiseComposer();
    }

    /// <summary>Send the next task to another of the project's lists.</summary>
    public void PickNewTaskList(string listId)
    {
        _newTaskListPicked = string.IsNullOrEmpty(listId) ? null : listId;
        RaiseComposer();
    }

    /// <summary>
    /// Add a task from the composer, to the list it names — or, for a section's own add, to the
    /// list the core resolves for <paramref name="groupListId"/>.
    /// </summary>
    /// <remarks>
    /// Created through the core like the list's quick-add, so it goes through the Outbox and works
    /// offline. Which list is the core's <c>projectViewNewTaskList</c>, asked at the moment of adding
    /// so a filter saved on another device since the last draw still counts.
    /// </remarks>
    public async Task<bool> CreateTaskAsync(string title, string? groupListId = null,
        CancellationToken cancellationToken = default)
    {
        var trimmed = title.Trim();
        if (trimmed.Length == 0 || string.IsNullOrEmpty(_projectId))
        {
            // An empty title is a stray Enter, not a task.
            return false;
        }
        var listId = Addable(_newTaskListPicked)
            ?? Addable(await NewTaskListIdAsync(groupListId, cancellationToken))
            ?? NewTaskListId;
        if (string.IsNullOrEmpty(listId))
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.CreateTask(trimmed, [listId], quickAdd: true,
                locale: System.Globalization.CultureInfo.CurrentUICulture.Name),
            cancellationToken);
        if (!response.Ok && !response.IsStillPending)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        ErrorMessage = null;
        await RefreshAsync(cancellationToken);
        return true;
    }

    /// <summary>Ask the core which list a new task goes to; null if it could not say.</summary>
    private async Task<string?> NewTaskListIdAsync(string? groupListId,
        CancellationToken cancellationToken)
    {
        var response = await _core.CallAsync(
            Commands.ProjectViewNewTaskList(_projectId, groupListId), cancellationToken);
        return response.Ok
               && response.Value.ValueKind == System.Text.Json.JsonValueKind.Object
               && response.Value.TryGetProperty("listId", out var id)
               && id.GetString() is { Length: > 0 } named
            ? named
            : null;
    }

    private void RaiseComposer()
    {
        Raise(nameof(NewTaskListId));
        Raise(nameof(NewTaskListName));
        Raise(nameof(CanAddTask));
        Raise(nameof(CanPickNewTaskList));
        Raise(nameof(NewTaskListChoices));
    }

    /// <summary>
    /// Flip between list and board (task d354ed6c): the header's existing switch, not a new
    /// control. Drawn at once from the core, then saved as this person's view of the project.
    /// </summary>
    /// <remarks>
    /// The save is online only — a view preference the server checks — so offline it fails and the
    /// mode asked for still holds for this session; nothing is lost that was ever saved.
    /// </remarks>
    public async Task SetViewModeAsync(string viewMode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_projectId))
        {
            return;
        }
        _viewModeAsked = viewMode;
        await ReloadRowsAsync(cancellationToken);
        await _core.CallAsync(Commands.SaveProjectView(_projectId, viewMode: viewMode),
            cancellationToken);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => Set(ref _errorMessage, value);
    }

    /// <summary>Whether the board on screen is the last answer rather than the server's.</summary>
    public bool IsFromCache => _answer?.FromCache == true;

    /// <summary>Whether another row would fit — the core's hundred-row ceiling.</summary>
    /// <remarks>
    /// The shell stops offering rather than offering a control whose only outcome is a refusal,
    /// the same trade the board toggle makes on a list with no board.
    /// </remarks>
    public bool CanAddRow => _answer?.CanAddRow == true && AddListCandidates.Count > 0;

    /// <summary>What "Add list" offers, in the order the core put them in.</summary>
    /// <remarks>
    /// Not re-sorted here. The core sorts by name with case folded, so that four clients offer one
    /// order; a shell that sorted again would be a second rule about it, and would disagree with
    /// the others on exactly the names that are hard — "iOS" among the I's rather than after every
    /// capital.
    /// </remarks>
    public IReadOnlyList<ListSummary> AddListCandidates { get; private set; } = [];

    /// <summary>
    /// Whether this board was emptied on purpose, as against never set up.
    /// </summary>
    /// <remarks>
    /// An empty <c>savedListIds</c>, not an absent one. The core goes out of its way to tell the
    /// two apart — an emptied board stays empty rather than falling back to the project's lists —
    /// and this is where that distinction has to survive, because it is the only thing that makes
    /// the two empty boards read differently.
    /// </remarks>
    public bool IsEmptiedOnPurpose => _answer?.SavedListIds is { Count: 0 };

    /// <summary>Whether to say that this board has no rows yet.</summary>
    public bool ShowsNoRowsNotice =>
        IsBoardMode && Rows.Count == 0 && !IsEmptiedOnPurpose && ErrorMessage is null
        && _answer is not null;

    /// <summary>Whether to say that this board was emptied, and how to put a list back.</summary>
    public bool ShowsEmptiedNotice =>
        IsBoardMode && Rows.Count == 0 && IsEmptiedOnPurpose && ErrorMessage is null;

    /// <summary>
    /// The condition the shell must ask for before a move into Waiting can happen, if one is
    /// outstanding.
    /// </summary>
    public WaitPrompt? WaitPrompt => _pendingWait.Prompt;

    /// <summary>Open a project's board: which lists are rows, then each row's cards.</summary>
    public async Task LoadAsync(string projectId, CancellationToken cancellationToken = default)
    {
        if (projectId != _projectId)
        {
            // The switch's choice was for the project it was made on, and so was the composer's.
            _viewModeAsked = null;
            _newTaskListPicked = null;
            _composer = null;
            _composerAsked = false;
            Raise(nameof(ShowsEmptyState));
        }
        _projectId = projectId;
        IsLoading = true;
        try
        {
            await LoadListNamesAsync(cancellationToken);
            await ReloadRowsAsync(cancellationToken);
            // Before the goals, which may wait on the network: this answers from the cache, and an
            // empty project says nothing until it has.
            await LoadComposerAsync(projectId, cancellationToken);
            await Goals.LoadForProjectAsync(projectId, cancellationToken);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Reload what is on screen: the rows, and the cards in them.
    /// </summary>
    /// <remarks>
    /// The list names are NOT re-read. They are needed to turn the core's ids into words and they
    /// do not change when a card moves, so a refresh after every drag would be a second round trip
    /// for nothing. Opening the board reads them.
    /// </remarks>
    public Task RefreshAsync(CancellationToken cancellationToken = default) =>
        string.IsNullOrEmpty(_projectId)
            ? Task.CompletedTask
            : ReloadRowsAsync(cancellationToken);

    /// <summary>Whether a card for this task is on the board as last loaded.</summary>
    public bool Has(string taskId) => Rows
        .Any(row => row.Columns.Any(column => column.Cards.Any(card => card.Id == taskId)))
        || Sections.Any(section => section.Rows.Any(row => row.Id == taskId));

    /// <summary>Add a list as a row, at the end.</summary>
    /// <remarks>
    /// Sends the one list and lets the core do the arithmetic against the rows it last drew, which
    /// is what the command is shaped for: reading the set, appending here and writing it back would
    /// drop a row somebody added on another device in between.
    /// </remarks>
    public Task<bool> AddRowAsync(string listId, CancellationToken cancellationToken = default) =>
        SaveRowsAsync(Commands.SaveProjectBoardRows(_projectId, addListId: listId),
            cancellationToken);

    /// <summary>Take a row off the board — the cross on its header.</summary>
    /// <remarks>
    /// The list and its tasks are untouched: which lists this person's board draws is a view
    /// preference, saved per person per project, and removing a row is not removing anything from
    /// the project.
    /// </remarks>
    public Task<bool> RemoveRowAsync(string listId, CancellationToken cancellationToken = default) =>
        SaveRowsAsync(Commands.SaveProjectBoardRows(_projectId, removeListId: listId),
            cancellationToken);

    /// <summary>
    /// Save the whole ordered set of rows — including an empty one, which empties the board.
    /// </summary>
    /// <remarks>
    /// An empty set is sent as <c>[]</c>: the command's serializer drops nulls, so an empty list
    /// is the only way to say "no rows" rather than "I am not naming the rows in this write".
    /// </remarks>
    public Task<bool> SetRowsAsync(IReadOnlyList<string> listIds,
        CancellationToken cancellationToken = default) =>
        SaveRowsAsync(Commands.SaveProjectBoardRows(_projectId, listIds: listIds),
            cancellationToken);

    /// <summary>
    /// Move a card to another column of the row it is in.
    /// </summary>
    /// <param name="rowListId">The row the card was dragged on, which is the list it is in.</param>
    /// <param name="index">
    /// The slot it was dropped on among the cell's other cards (<see cref="DropSlot"/>), or null
    /// for a move that names no place — the keyboard's menu. In a lane a slot makes the drop that
    /// list's reorder (task dd6b054f, spec rule 6), which writes its manual order; no slot keeps
    /// the column move, which leaves the list's order and sort alone.
    /// </param>
    /// <remarks>
    /// The whole board is reloaded rather than the card moved in place, for the reason the
    /// single-list board reloads: a move can change more than one column — a repeating card dropped
    /// on Done rolls forward and stays where it was — and a card on two row lists is a card in two
    /// rows, so one move can redraw two swimlanes.
    /// </remarks>
    public async Task<bool> MoveAsync(string taskId, string columnId, string rowListId,
        WaitCondition? wait = null, int? index = null, CancellationToken cancellationToken = default)
    {
        // The flat board has no list to reorder: only another column writes anything, and the core
        // says what (spec rule 6). A lane drop with a slot is that lane's list's reorder; a lane
        // move with none keeps the column move.
        var command = IsFlatBoard
            ? Commands.MoveProjectViewCard(_projectId, taskId, columnId, wait: wait)
            : index is { } slot && !string.IsNullOrEmpty(rowListId)
                ? Commands.MoveProjectViewCard(_projectId, taskId, columnId, slot,
                    groupListId: rowListId, wait: wait)
                : Commands.MoveTaskToColumn(taskId, columnId, ColumnContextListId(rowListId), wait);
        var response = await _core.CallAsync(command, cancellationToken);
        if (response.NeedsWaitCondition)
        {
            // Nothing was written, so the card is still where it was. Ask, rather than report.
            _pendingWait.Ask(
                new WaitPrompt(columnId, NameOf(columnId), taskId, null),
                (condition, token) => MoveAsync(taskId, columnId, rowListId, condition, index, token));
            return false;
        }
        if (!response.Ok)
        {
            // Offline is not a failure: the move is in the Outbox and the board already shows it.
            ErrorMessage = response.IsStillPending ? null : response.Error?.Words;
        }
        await RefreshAsync(cancellationToken);
        return response.Ok;
    }

    /// <summary>Answer an outstanding <see cref="WaitPrompt"/>, which sends the move again.</summary>
    public Task<bool> ResolveWaitAsync(WaitCondition condition,
        CancellationToken cancellationToken = default) =>
        _pendingWait.ResolveAsync(condition, cancellationToken);

    /// <summary>Drop the prompt and leave the card where it was.</summary>
    public void CancelWaitPrompt() => _pendingWait.Cancel();

    /// <summary>
    /// Which list id a column move should name, for a card dragged on <paramref name="rowListId"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The core resolves a move's target against the columns of the project the given list belongs
    /// to — that is the documented purpose of the id, and the reason the single-list board sends
    /// the list it was opened from. This board was opened from a PROJECT, and a row's list is
    /// allowed to belong to another one: the core draws a foreign list's cards under this project's
    /// columns on purpose (D67). Sending that foreign id would resolve the other project's columns,
    /// and the column being dropped on would not be among them.
    /// </para>
    /// <para>
    /// So the row's own list when it is this project's — which is every ordinary row — and
    /// otherwise any list of this project, because the id names the project and nothing else. Which
    /// list the card is filed in is not changed by a column move and is not what this is for.
    /// </para>
    /// </remarks>
    private string ColumnContextListId(string rowListId)
    {
        if (_lists.TryGetValue(rowListId, out var row) && row.ProjectId == _projectId)
        {
            return rowListId;
        }
        return _lists.Values.FirstOrDefault(list => list.ProjectId == _projectId)?.Id ?? rowListId;
    }

    /// <summary>A column's name as the core last gave it, for the wait prompt's title.</summary>
    private string NameOf(string columnId) =>
        Columns.FirstOrDefault(column => column.Id == columnId)?.Name ?? columnId;

    /// <summary>A row list's name, or its id when the lists have not caught up with it.</summary>
    internal string NameOfList(string listId) =>
        _lists.TryGetValue(listId, out var list) && !string.IsNullOrEmpty(list.Name)
            ? list.Name
            : listId;

    /// <summary>A row list's colour, for the dot on its header — the sidebar's own fallback.</summary>
    internal string ColorOfList(string listId) =>
        _lists.TryGetValue(listId, out var list) ? list.DisplayColor : "#3b82f6";

    /// <summary>Read the cached lists, which is what names the rows and the candidates.</summary>
    private async Task LoadListNamesAsync(CancellationToken cancellationToken)
    {
        var response = await _core.CallAsync(Commands.Lists(), cancellationToken);
        if (!response.Ok)
        {
            // Not an error worth a banner: the rows still draw, under their ids.
            return;
        }
        _lists.Clear();
        foreach (var list in response.ReadArray<ListSummary>())
        {
            _lists[list.Id] = list;
        }
    }

    /// <summary>Ask which lists are rows, then ask each row for its cards.</summary>
    private async Task ReloadRowsAsync(CancellationToken cancellationToken)
    {
        var response = await _core.CallAsync(
            Commands.ProjectBoardRows(_projectId), cancellationToken);
        if (!response.Ok || response.Read<ProjectBoardRowsAnswer>() is not { } answer)
        {
            ErrorMessage = response.Error?.Words;
            _answer = null;
            _view = null;
            Sections.Clear();
            await RebuildAsync([], cancellationToken);
            return;
        }
        ErrorMessage = null;

        // The rows read comes first: it refreshes the saved view the project view is built from.
        var viewResponse = await _core.CallAsync(
            Commands.ProjectView(_projectId, wide: true, viewMode: _viewModeAsked,
                doneSince: _doneSince.Ask(_projectId)),
            cancellationToken);
        _view = viewResponse.Ok ? viewResponse.Read<ProjectViewAnswer>() : null;
        RaiseMode();
        // Where the composer adds, from the same saved view (spec rule 7).
        _newTaskListId = _view is null ? null : await NewTaskListIdAsync(null, cancellationToken);
        if (_view is null || (_view.Grouped && IsBoardMode))
        {
            // Board view sorted by List is the lane board, so the lanes are drawn as they always
            // were, a row each with its head. The core proves the two equal until a filter is set:
            // a lane's own board knows nothing of the project's filters, so `InView` applies them.
            Sections.Clear();
            await AdoptAsync(answer, cancellationToken);
            return;
        }
        _answer = answer;
        AddListCandidates = answer.CandidateListIds
            .Select(id => _lists.TryGetValue(id, out var list)
                ? list
                : new ListSummary { Id = id, Name = id })
            .ToList();
        // Asked before the sections are drawn, so the wrong words are never drawn first.
        var (drawing, projectId) = (_view, _projectId);
        var hidden = await FiltersHideEveryTaskAsync(drawing, answer.RowListIds, cancellationToken);
        if (projectId != _projectId)
        {
            return;
        }
        _tasksAreHidden = hidden;
        DrawView(drawing);
    }

    /// <summary>Raise everything that follows the project view's mode.</summary>
    private void RaiseMode()
    {
        Raise(nameof(IsListMode));
        Raise(nameof(IsBoardMode));
        Raise(nameof(IsFiltered));
    }

    /// <summary>
    /// Draw the project view the core arranged: the list view's sections, or the flat board.
    /// </summary>
    /// <remarks>
    /// Ids become rows from the answer's <c>rows</c>, which carry every list chip; a group names
    /// which of them to draw (its own list's is dropped), so the row is drawn with those alone.
    /// </remarks>
    private void DrawView(ProjectViewAnswer view)
    {
        var rows = view.Rows
            .GroupBy(row => row.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        IReadOnlyList<TaskRow> RowsOf(ProjectViewGroup group, IEnumerable<string> ids) => ids
            .Where(rows.ContainsKey)
            .Select(id => WithChips(rows[id], group))
            .ToList();

        Sections.Clear();
        Rows.Clear();
        if (IsListMode)
        {
            foreach (var group in view.Groups)
            {
                Sections.Add(new ProjectViewSection(this, group.ListId, RowsOf(group, group.TaskIds)));
            }
            SetColumns([]);
        }
        else
        {
            var group = view.Groups.FirstOrDefault() ?? new ProjectViewGroup();
            var columns = group.Columns
                .Select(column => new BoardColumn
                {
                    Id = column.Id,
                    Name = column.Name,
                    Description = column.Description,
                    Kind = column.Kind,
                    Total = column.TaskIds.Count,
                    Cards = RowsOf(group, column.TaskIds),
                })
                .ToList();
            Rows.Add(new ProjectBoardRowView(this, string.Empty, columns));
            SetColumns(columns);
        }
        AskEmptyState();
        RaiseComposer();
        Raise(nameof(CanAddRow));
        Raise(nameof(AddListCandidates));
        Raise(nameof(IsFromCache));
        Raise(nameof(IsEmptiedOnPurpose));
        Raise(nameof(ShowsNoRowsNotice));
        Raise(nameof(ShowsEmptiedNotice));
    }

    /// <summary>A row with only the chips its group names, in the group's order.</summary>
    private static TaskRow WithChips(TaskRow row, ProjectViewGroup group)
    {
        var named = group.Chips.TryGetValue(row.Id, out var ids) ? ids : [];
        return row with
        {
            ListChips = named
                .Select(id => row.ListChips.FirstOrDefault(chip => chip.Id == id))
                .OfType<ListChip>()
                .ToList(),
        };
    }

    /// <summary>
    /// Take a rows answer — a read's or a write's — and draw the board it describes.
    /// </summary>
    /// <remarks>
    /// A write answers in the same shape as the read for exactly this reason: the board after a row
    /// is added is the core's answer, not this class's guess at what its own write did.
    /// </remarks>
    private async Task AdoptAsync(ProjectBoardRowsAnswer answer,
        CancellationToken cancellationToken)
    {
        _answer = answer;
        AddListCandidates = answer.CandidateListIds
            .Select(id => _lists.TryGetValue(id, out var list)
                ? list
                : new ListSummary { Id = id, Name = id })
            .ToList();
        await RebuildAsync(answer.RowListIds, cancellationToken);
    }

    /// <summary>Ask each row for its cards, then put the swimlanes on screen.</summary>
    private async Task RebuildAsync(IReadOnlyList<string> rowListIds,
        CancellationToken cancellationToken)
    {
        var drawn = new List<ProjectBoardRowView>(rowListIds.Count);
        // Asked once, so every lane reaches back to the same instant.
        var doneSince = _doneSince.Ask(_projectId);
        foreach (var listId in rowListIds)
        {
            var response = await _core.CallAsync(
                Commands.ProjectBoardRow(_projectId, listId, doneSince: doneSince),
                cancellationToken);
            // A row the core would not answer for is drawn empty rather than dropped: the rows
            // answer said to draw it, and a swimlane that silently disappears reads as a list
            // somebody removed.
            var columns = response.Ok ? response.Read<Board>()?.Columns ?? [] : [];
            drawn.Add(new ProjectBoardRowView(this, listId, InView(listId, columns)));
        }

        Rows.Clear();
        foreach (var row in drawn)
        {
            Rows.Add(row);
        }
        SetColumns(drawn.Count > 0 ? drawn[0].Source : []);
        AskEmptyState();
        RaiseComposer();
        Raise(nameof(CanAddRow));
        Raise(nameof(AddListCandidates));
        Raise(nameof(IsFromCache));
        Raise(nameof(IsEmptiedOnPurpose));
        Raise(nameof(ShowsNoRowsNotice));
        Raise(nameof(ShowsEmptiedNotice));
    }

    /// <summary>
    /// A lane's columns with only the cards the project's saved filters keep (task d5c40949).
    /// </summary>
    /// <remarks>
    /// Which cards those are is the core's <c>projectView</c> answer, never decided here. With no
    /// filter set, or a lane the answer does not name, the columns are as the lane's board gave them.
    /// </remarks>
    private IReadOnlyList<BoardColumn> InView(string listId, IReadOnlyList<BoardColumn> columns)
    {
        if (_view is not { IsFiltered: true, Grouped: true } view
            || view.Groups.FirstOrDefault(group => group.ListId == listId) is not { } lane)
        {
            return columns;
        }
        return columns
            .Select(column =>
            {
                var kept = lane.Columns.FirstOrDefault(other => other.Id == column.Id)?.TaskIds ?? [];
                return column with
                {
                    Cards = column.Cards.Where(card => kept.Contains(card.Id)).ToList(),
                    Total = kept.Count,
                };
            })
            .ToList();
    }

    /// <summary>
    /// Send a rows write and draw whatever it answers.
    /// </summary>
    /// <remarks>
    /// Unlike a card move, a refusal here is reported and nothing is redrawn — the board is still
    /// the board it was, because the core refuses before the write leaves the device when it can
    /// (more than a hundred rows, an empty id) and the server refuses the rest. And unlike a card
    /// move, <em>offline is a failure worth saying</em>: this write is online-only in the core,
    /// exactly as it is on the web, because it is a view preference the server checks against what
    /// this person can see rather than task data the Outbox can carry. A board that drew rows which
    /// were never saved would forget them on the next load with nothing to explain it.
    /// </remarks>
    private async Task<bool> SaveRowsAsync(object command, CancellationToken cancellationToken)
    {
        var response = await _core.CallAsync(command, cancellationToken);
        if (!response.Ok || response.Read<ProjectBoardRowsAnswer>() is not { } answer)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        ErrorMessage = null;
        if (IsFiltered)
        {
            // The filters' answer was for the rows before this write, so ask for the view again.
            await ReloadRowsAsync(cancellationToken);
            return true;
        }
        await AdoptAsync(answer, cancellationToken);
        return true;
    }
}

/// <summary>
/// One column's name on the project board's header strip, with Done's period menu (task e68cd584).
/// </summary>
public sealed class ProjectBoardColumnHead : IDoneSinceHeader
{
    private readonly ProjectBoardViewModel _board;
    private readonly BoardColumn _column;

    internal ProjectBoardColumnHead(ProjectBoardViewModel board, BoardColumn column)
    {
        _board = board;
        _column = column;
    }

    public string Name => _column.Name;

    /// <inheritdoc />
    public bool HasDoneSince => _column.Kind == "done" && DoneSinceChoices.Count > 0;

    /// <inheritdoc />
    public IReadOnlyList<DoneSincePick> DoneSinceChoices => _board.DoneSinceMenu.DoneSince;

    /// <inheritdoc />
    public string DoneSinceMenuTitleKey => _board.DoneSinceMenu.MenuTitleKey;

    /// <inheritdoc />
    public string? DoneSinceTitleKey => DoneSinceChoices.FirstOrDefault(pick => pick.IsSelected)?.TitleKey;

    /// <inheritdoc />
    public DateOnly? DoneSinceDate => _board.DoneSinceDate;

    /// <inheritdoc />
    public Task ChooseDoneSinceAsync(string kind) => _board.ChooseDoneSinceAsync(kind);

    /// <inheritdoc />
    public Task ChooseDoneSinceDateAsync(DateOnly date) => _board.ChooseDoneSinceDateAsync(date);
}

/// <summary>
/// One row of a project board: a list, and its cards under the project's columns.
/// </summary>
public sealed class ProjectBoardRowView
{
    private readonly ProjectBoardViewModel _board;

    internal ProjectBoardRowView(ProjectBoardViewModel board, string listId,
        IReadOnlyList<BoardColumn> columns)
    {
        _board = board;
        ListId = listId;
        Source = columns;
        Columns = columns.Select(column => new ProjectBoardColumnView(listId, column)).ToList();
    }

    /// <summary>The list this row draws; empty for the flat board's one lane (task d354ed6c).</summary>
    public string ListId { get; }

    /// <summary>Whether the row has a head: a lane does, the flat board's one row does not.</summary>
    public bool ShowsHead => !string.IsNullOrEmpty(ListId);

    /// <summary>Its name, or its id when the cached lists do not have it.</summary>
    public string Name => _board.NameOfList(ListId);

    /// <summary>The dot on the row header, as the sidebar draws a list's.</summary>
    public string Color => _board.ColorOfList(ListId);

    /// <summary>The columns as the core described them, for the board's header strip.</summary>
    internal IReadOnlyList<BoardColumn> Source { get; }

    /// <summary>This row's cells, left to right.</summary>
    public IReadOnlyList<ProjectBoardColumnView> Columns { get; }

    /// <summary>Take this row off the board. The list itself is untouched.</summary>
    public Task<bool> RemoveAsync() => _board.RemoveRowAsync(ListId);
}

/// <summary>
/// One section of the project's list view (task d354ed6c): a list's tasks when sorted by List, or
/// the whole project's with no head.
/// </summary>
public sealed class ProjectViewSection
{
    private readonly ProjectBoardViewModel _board;

    internal ProjectViewSection(ProjectBoardViewModel board, string? listId,
        IReadOnlyList<TaskRow> rows)
    {
        _board = board;
        ListId = listId ?? string.Empty;
        Rows = rows;
    }

    /// <summary>The section's list; empty for the flat list's one section.</summary>
    public string ListId { get; }

    /// <summary>Whether the section is a list's, and so has a head naming it.</summary>
    public bool ShowsHead => !string.IsNullOrEmpty(ListId);

    public string Name => ShowsHead ? _board.NameOfList(ListId) : string.Empty;

    /// <summary>The dot on the head, as the sidebar draws a list's.</summary>
    public string Color => _board.ColorOfList(ListId);

    /// <summary>The rows, in the core's order, each with the chips its section names.</summary>
    public IReadOnlyList<TaskRow> Rows { get; }
}

/// <summary>
/// One cell of a project board: the cards of one row's list that are in one of the project's
/// columns.
/// </summary>
/// <remarks>
/// It carries the row's list id as well as the column's, because a drop needs both — which column
/// it landed in, and which row it was dragged on. The single-list board can keep the column id in
/// a <c>Tag</c>; two ids do not fit in one.
/// </remarks>
public sealed class ProjectBoardColumnView
{
    private readonly BoardColumn _column;

    internal ProjectBoardColumnView(string rowListId, BoardColumn column)
    {
        RowListId = rowListId;
        _column = column;
        // Done's cards carry their finished-on pill here too, as on the single-list board and on
        // every other platform's swimlanes (Jon, 2026-11-19). The order stays the core's.
        Cards = CompletedDayPill.OnCards(column);
    }

    /// <summary>The list of the row this cell is in.</summary>
    public string RowListId { get; }

    /// <summary>A status role, or one of the two virtual ids for Inbox and Done.</summary>
    public string Id => _column.Id;

    public string Name => _column.Name;

    /// <summary><c>inbox</c>, <c>status</c> or <c>done</c>.</summary>
    public string Kind => _column.Kind;

    /// <summary>How many of this row's cards the column holds, not how many were carried.</summary>
    public int Total => _column.Total;

    /// <summary>The cards, as the core sent them and in its order; Done's with their pill.</summary>
    public IReadOnlyList<TaskRow> Cards { get; }
}

/// <summary>
/// Which slot a card was dropped on in a cell (task dd6b054f): the index the core's reorder takes,
/// 0 the top and the count of the cell's OTHER cards the bottom.
/// </summary>
/// <remarks>
/// Geometry only — where the pointer was against where each card is drawn. What a slot writes is
/// the core's <c>project_view::reorder</c>. The dragged card is left out because the core counts
/// the column without it: a card dropped just below itself has not moved.
/// </remarks>
public static class DropSlot
{
    /// <summary>One card as drawn: its task, and its top and height in the cell's coordinates.</summary>
    public readonly record struct Card(string Id, double Top, double Height);

    /// <summary>
    /// The slot for a drop at <paramref name="y"/>: how many of the other cards, in drawn order,
    /// have their middle above the pointer.
    /// </summary>
    public static int Among(IEnumerable<Card> cards, double y, string draggedId) => cards
        .Where(card => card.Id != draggedId)
        .Count(card => card.Top + card.Height / 2 < y);
}
