using System.Collections.ObjectModel;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// The lists down the side, and which one is open.
/// </summary>
/// <remarks>
/// Board columns never appear here, nor labels, milestones or iterations. A column is a state a
/// task is in, not a place to put one, and a sidebar that offers "Doing" beside "Home" invites
/// somebody to file a task into a state. The core answers that question, and the ordering, and the
/// number beside each entry, in one <c>sidebar</c> call (task e22621e2); this binds the answer.
/// </remarks>
public sealed class SidebarViewModel : ObservableObject
{
    private readonly IAstridCore _core;
    private readonly IDevicePreferences _device;
    private ListSummary? _selected;
    private bool _isLoading;
    private string? _errorMessage;

    /// <param name="core">Where the sidebar's sections come from.</param>
    /// <param name="device">
    /// What this device remembers of which sections are hidden. Without one, nothing is remembered.
    /// </param>
    public SidebarViewModel(IAstridCore core, IDevicePreferences? device = null)
    {
        _core = core;
        _device = device ?? NoDevicePreferences.Instance;
        foreach (var section in new[] { PublicSharedSection, PublicSection })
        {
            if (_device.Flag(DevicePreferences.SidebarSectionHidden + section, false))
            {
                _hidden.Add(section);
            }
        }
    }

    /// <summary>
    /// My Tasks: what you are holding, wherever it lives. Above the favourites, because it is the
    /// view the app opens on rather than one of the lists.
    /// </summary>
    /// <remarks>
    /// Its id and name are the core's — it has no row on the server, so nothing else could name
    /// it, and inventing the id here would be the shell deciding what My Tasks is.
    /// </remarks>
    public ObservableCollection<ListSummary> MyTasks { get; } = [];

    /// <summary>Favourites, in the order the user arranged them.</summary>
    public ObservableCollection<ListSummary> Favorites { get; } = [];

    /// <summary>Everything else that can hold a task.</summary>
    public ObservableCollection<ListSummary> Lists { get; } = [];

    /// <summary>
    /// The projects, each expanding to its lists (task f8b844dd; core AWTD-1681).
    /// </summary>
    /// <remarks>
    /// Empty when the core drew no section — Project Mode off, or no project this reader can see.
    /// Whether the heading appears is <see cref="ShowsProjects"/>, which is that distinction and
    /// not "are there any rows": the core answers with no section rather than an empty one.
    /// </remarks>
    public ObservableCollection<SidebarProjectView> Projects { get; } = [];

    /// <summary>Whether to draw the Projects heading at all.</summary>
    public bool ShowsProjects => Projects.Count > 0;

    /// <summary>
    /// Which projects are expanded, by id.
    /// </summary>
    /// <remarks>
    /// Held here rather than on <see cref="SidebarProjectView"/>, which is rebuilt on every load:
    /// the sidebar reloads several times a minute, and an expansion kept on the row object would
    /// collapse under the reader every time anything refreshed.
    /// </remarks>
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);

    internal bool IsExpanded(string projectId) => _expanded.Contains(projectId);

    /// <summary>Open or close a project's lists.</summary>
    internal void ToggleExpanded(string projectId)
    {
        if (!_expanded.Remove(projectId))
        {
            _expanded.Add(projectId);
        }
        Rebuild();
    }

    public ListSummary? Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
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

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        IsLoading = true;
        try
        {
            var response = await _core.CallAsync(Commands.Sidebar(ViewerId), cancellationToken);
            if (!response.Ok)
            {
                ErrorMessage = response.IsStillPending ? null : response.Error?.Words;
                return;
            }
            ErrorMessage = null;

            // Bound, not assembled. The core has already dropped what is not a place, put both
            // sections in order and put each entry's badge on it (task e22621e2) — one call where
            // there were three, and no second opinion about any of the three questions.
            var sections = response.Read<SidebarSections>() ?? new SidebarSections();

            Replace(MyTasks, sections.MyTasks is null ? [] : [sections.MyTasks]);
            Replace(Favorites, sections.Favorites);
            Replace(Lists, sections.Lists);
            // A list in a project is in BOTH sections, which is the core's decision and the
            // web's: the Projects section is a second way in, not a move.
            _projects = sections.Projects ?? [];
            Rebuild();
            // The public sections (task cba2b772, core ADEV-1076): the core's capped answer, bound
            // as it arrives. No section is an empty one here, and the heading follows that.
            Replace(PublicSharedLists, sections.PublicSharedLists?.Lists ?? []);
            Replace(PublicLists, sections.PublicLists?.Lists ?? []);
            _publicSharedSeeAll = sections.PublicSharedLists?.SeeAll ?? false;
            _publicSeeAll = sections.PublicLists?.SeeAll ?? false;
            RaisePublic();
            Arrange(sections.Order);

            // Keep the open list open across a refresh. Re-selecting by identity would drop the
            // selection every time the list was re-fetched, which is several times a minute.
            if (Selected is not null)
            {
                Selected = sections.Favorites.Concat(sections.Lists)
                    .FirstOrDefault(list => list.Id == Selected.Id) ?? Selected;
            }
            Selected ??= MyTasks.FirstOrDefault()
                ?? Favorites.FirstOrDefault()
                ?? Lists.FirstOrDefault();
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<bool> CreateListAsync(string name, CancellationToken cancellationToken = default)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        var response = await _core.CallAsync(Commands.CreateList(trimmed), cancellationToken);
        if (!response.Ok)
        {
            ErrorMessage = response.IsStillPending ? null : response.Error?.Words;
            return false;
        }

        await LoadAsync(cancellationToken);
        var created = response.Read<ListSummary>();
        if (created is not null)
        {
            Selected = Favorites.Concat(Lists).FirstOrDefault(list => list.Id == created.Id) ?? Selected;
        }
        return true;
    }

    public async Task<bool> SetFavoriteAsync(string listId, bool favorite,
        CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.SetListFavorite(listId, favorite), cancellationToken);
        if (!response.Ok)
        {
            ErrorMessage = response.IsStillPending ? null : response.Error?.Words;
            return false;
        }
        await LoadAsync(cancellationToken);
        return true;
    }

    private static void Replace(ObservableCollection<ListSummary> target, IEnumerable<ListSummary> source)
    {
        var wanted = source.ToList();
        for (var index = 0; index < wanted.Count; index++)
        {
            if (index < target.Count)
            {
                if (!target[index].Equals(wanted[index]))
                {
                    target[index] = wanted[index];
                }
            }
            else
            {
                target.Add(wanted[index]);
            }
        }
        while (target.Count > wanted.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    /// <summary>
    /// The sections this sidebar draws, by the core's name for each, in the order the XAML
    /// declares them.
    /// </summary>
    /// <remarks>
    /// This is not an order the shell chooses. It decides only the place of a section the core's
    /// <c>order</c> leaves out, which a core older than ADEV-1042 does for all of them. Then the
    /// sidebar stays as it was drawn before it asked.
    /// </remarks>
    private static readonly string[] DrawnSections =
        ["myTasks", "favorites", "lists", "projects", PublicSharedSection, PublicSection];

    private int[] _rows = [0, 1, 2, 3, 4, 5];

    // ── The public sections (task cba2b772, core ADEV-1042/ADEV-1076, D80) ─────────────────────

    /// <summary>
    /// Who is reading: the signed-in account's id, which the shell sets once it knows it, or null.
    /// </summary>
    /// <remarks>
    /// The core draws the public sections, and drops a foreign public list from Lists, only for a
    /// named reader (ADEV-1076). It does not take the session's user in place of a missing id
    /// there, so the sidebar sends it.
    /// </remarks>
    public string? ViewerId { get; set; }

    private bool _publicSectionsAllowed = true;
    private bool _publicSharedSeeAll;
    private bool _publicSeeAll;

    /// <summary>Public lists anyone may add to that the reader does not manage: at most two.</summary>
    public ObservableCollection<ListSummary> PublicSharedLists { get; } = [];

    /// <summary>Suggested public lists, copy-only, that the reader does not manage: at most two.</summary>
    public ObservableCollection<ListSummary> PublicLists { get; } = [];

    /// <summary>
    /// Whether the server's <c>public_lists</c> flag lets these sections be drawn at all (task
    /// 01666956). The shell sets it from the flag.
    /// </summary>
    /// <remarks>
    /// The core reads the last catalogue it fetched, and a catalogue cached before the flag went
    /// off would otherwise keep drawing sections the server has taken away.
    /// </remarks>
    public bool PublicSectionsAllowed
    {
        get => _publicSectionsAllowed;
        set
        {
            if (_publicSectionsAllowed != value)
            {
                _publicSectionsAllowed = value;
                Raise();
                RaisePublic();
            }
        }
    }

    /// <summary>Whether to draw the shared public section: the core sent one, and the flag is on.</summary>
    public bool ShowsPublicSharedLists => PublicSectionsAllowed && PublicSharedLists.Count > 0;

    /// <summary>Whether to draw the suggested public section.</summary>
    public bool ShowsPublicLists => PublicSectionsAllowed && PublicLists.Count > 0;

    /// <summary>Whether "See all" follows the shared section's rows: the core's answer.</summary>
    public bool PublicSharedListsSeeAll =>
        ShowsPublicSharedLists && PublicSharedListsExpanded && _publicSharedSeeAll;

    /// <summary>Whether "See all" follows the suggested section's rows.</summary>
    public bool PublicListsSeeAll => ShowsPublicLists && PublicListsExpanded && _publicSeeAll;

    // ── Hiding a public section (task b1e3c144, core D79) ──────────────────────────────────────

    /// <summary>The core's name for the shared public section.</summary>
    public const string PublicSharedSection = "publicSharedLists";

    /// <summary>The core's name for the suggested public section.</summary>
    public const string PublicSection = "publicLists";

    /// <summary>The sections hidden on this device. The core is never told (D79 §5).</summary>
    private readonly HashSet<string> _hidden = new(StringComparer.Ordinal);

    /// <summary>Whether the shared section's rows are drawn under its heading.</summary>
    public bool PublicSharedListsExpanded => !_hidden.Contains(PublicSharedSection);

    /// <summary>Whether the suggested section's rows are drawn under its heading.</summary>
    public bool PublicListsExpanded => !_hidden.Contains(PublicSection);

    /// <summary>The shared section's chevron, which is a project row's.</summary>
    public string PublicSharedListsChevron => ChevronFor(PublicSharedListsExpanded);

    /// <summary>The suggested section's chevron.</summary>
    public string PublicListsChevron => ChevronFor(PublicListsExpanded);

    /// <summary>A chevron's glyph, for a project and a section alike: down when open, right when shut.</summary>
    internal static string ChevronFor(bool expanded) => expanded ? "\uE70D" : "\uE76C";

    /// <summary>
    /// Hide a section's rows and its "See all", or show them again. The heading stays either way.
    /// </summary>
    /// <remarks>Only "hidden" is remembered, so showing a section clears its flag.</remarks>
    public void ToggleSection(string section)
    {
        var key = DevicePreferences.SidebarSectionHidden + section;
        if (_hidden.Remove(section))
        {
            _device.ClearFlag(key);
        }
        else
        {
            _hidden.Add(section);
            _device.SetFlag(key, true);
        }
        Raise(nameof(PublicSharedListsExpanded));
        Raise(nameof(PublicListsExpanded));
        Raise(nameof(PublicSharedListsChevron));
        Raise(nameof(PublicListsChevron));
        RaisePublic();
    }

    private void RaisePublic()
    {
        Raise(nameof(ShowsPublicSharedLists));
        Raise(nameof(ShowsPublicLists));
        Raise(nameof(PublicSharedListsSeeAll));
        Raise(nameof(PublicListsSeeAll));
    }

    /// <summary>The row of the sidebar's section grid that My Tasks sits in (task cba2b772).</summary>
    public int MyTasksRow => _rows[0];

    /// <summary>The row the Favourites section sits in.</summary>
    public int FavoritesRow => _rows[1];

    /// <summary>The row the Lists section sits in.</summary>
    public int ListsRow => _rows[2];

    /// <summary>The row the Projects section sits in.</summary>
    public int ProjectsRow => _rows[3];

    /// <summary>The row the shared public section sits in.</summary>
    public int PublicSharedListsRow => _rows[4];

    /// <summary>The row the suggested public section sits in.</summary>
    public int PublicListsRow => _rows[5];

    /// <summary>
    /// Place each section where the core's <c>order</c> puts it (task cba2b772, core ADEV-1042).
    /// </summary>
    /// <remarks>
    /// A name in the order that this shell has no section for takes no row. A section the order
    /// leaves out goes after the ones it names, so no section can be lost. The rows are ranks,
    /// 0 to 5, so the grid needs only six.
    /// </remarks>
    private void Arrange(IReadOnlyList<string> order)
    {
        int Rank(int drawn)
        {
            var named = order.Select((name, at) => (name, at))
                .FirstOrDefault(entry => entry.name == DrawnSections[drawn]);
            return named.name is null ? order.Count + drawn : named.at;
        }

        var ranked = Enumerable.Range(0, DrawnSections.Length).OrderBy(Rank).ToList();
        var rows = new int[DrawnSections.Length];
        for (var row = 0; row < ranked.Count; row++)
        {
            rows[ranked[row]] = row;
        }
        if (rows.SequenceEqual(_rows))
        {
            return;
        }
        _rows = rows;
        Raise(nameof(MyTasksRow));
        Raise(nameof(FavoritesRow));
        Raise(nameof(ListsRow));
        Raise(nameof(ProjectsRow));
        Raise(nameof(PublicSharedListsRow));
        Raise(nameof(PublicListsRow));
    }

    /// <summary>The projects as the core last sent them, before the expansion is applied.</summary>
    private IReadOnlyList<SidebarProject> _projects = [];

    /// <summary>
    /// A project's name as the core last sent it — its own fallback chain already applied — or
    /// null when the sidebar does not have it (task dd6b054f).
    /// </summary>
    public string? ProjectName(string projectId) =>
        _projects.FirstOrDefault(project => project.Id == projectId)?.Name is { Length: > 0 } name
            ? name
            : null;

    /// <summary>
    /// Draw the Projects section: each project, and its lists when it is open.
    /// </summary>
    /// <remarks>
    /// Rebuilt whole rather than patched in place, like <see cref="BoardViewModel"/>'s columns:
    /// the rows are few and a chevron turning is not a scroll position worth preserving, while a
    /// patch would have to reconcile two dimensions — which projects moved, and which of their
    /// lists did.
    /// </remarks>
    private void Rebuild()
    {
        Projects.Clear();
        foreach (var project in _projects)
        {
            Projects.Add(new SidebarProjectView(this, project));
        }
        Raise(nameof(ShowsProjects));
    }
}

/// <summary>
/// One project in the sidebar: the row that opens its board, and its lists when it is expanded
/// (task f8b844dd).
/// </summary>
public sealed class SidebarProjectView
{
    private readonly SidebarViewModel _sidebar;
    private readonly SidebarProject _project;

    internal SidebarProjectView(SidebarViewModel sidebar, SidebarProject project)
    {
        _sidebar = sidebar;
        _project = project;
    }

    public string Id => _project.Id;

    public string Name => _project.Name;

    /// <summary>Already resolved by the core, so there is no default to choose here.</summary>
    public string Color => _project.Color;

    /// <summary>
    /// Its lists when it is open, and nothing when it is shut.
    /// </summary>
    /// <remarks>
    /// Empty rather than hidden by a Visibility binding, so a collapsed project costs no row
    /// objects at all — the sidebar is rebuilt several times a minute.
    /// </remarks>
    public IReadOnlyList<ListSummary> Lists =>
        _sidebar.IsExpanded(Id) ? _project.Lists : [];

    /// <summary>Whether its lists are showing — which way the chevron points.</summary>
    public bool IsExpanded => _sidebar.IsExpanded(Id);

    /// <summary>The chevron's glyph: down when open, right when shut.</summary>
    public string Chevron => SidebarViewModel.ChevronFor(IsExpanded);

    /// <summary>Whether it has any lists to expand to.</summary>
    /// <remarks>
    /// A project with none still has its row — it is how it gets its first list — but a chevron
    /// that opens onto nothing is a control that does nothing.
    /// </remarks>
    public bool CanExpand => _project.Lists.Count > 0;

    /// <summary>Open or close this project's lists.</summary>
    public void ToggleExpanded() => _sidebar.ToggleExpanded(Id);
}
