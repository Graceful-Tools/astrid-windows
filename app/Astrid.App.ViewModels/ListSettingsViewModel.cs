using System.Collections.ObjectModel;
using System.Text.Json;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// One list's settings, and who it is shared with.
/// </summary>
/// <remarks>
/// <para>
/// Membership reaches the network rather than the Outbox, and that is deliberate in the core: an
/// invitation is not a local fact, and an optimistic member row would be indistinguishable from a
/// real one to every permission check that read it afterwards. So these calls can fail while
/// offline, and they say so instead of pretending.
/// </para>
/// <para>
/// What this account may do arrives with the members. Whether somebody can change a role is a
/// permission rule, and a screen that worked it out itself would be the fourth implementation of a
/// rule whose failure mode is a control that 403s — or one quietly missing for somebody who should
/// have it.
/// </para>
/// </remarks>
public sealed partial class ListSettingsViewModel : ObservableObject
{
    private readonly IAstridCore _core;
    private string _listId = string.Empty;
    private string _name = string.Empty;
    private bool _canManageMembers;
    private bool _canManageList;
    private bool _canDeleteList;
    private bool _canLeave;
    private bool _canTransferOwnership;
    private bool _showsDefaultPriority;
    private bool _showsDefaultDueDate;
    private string? _transferAvailability;
    private bool _isLoading;
    private string? _errorMessage;
    private bool _needsSignIn;
    private string _color = "#3b82f6";
    private string? _privacy;
    private string? _imageUrl;
    private string? _imageSource;
    private bool _isFavorite;
    private string? _projectId;

    public ListSettingsViewModel(IAstridCore core)
    {
        _core = core;
        Goals = new GoalsViewModel(core);
        AgentPolicy = new AgentPolicyViewModel(core);
        Ideas = new IdeasViewModel(core);
    }

    /// <summary>
    /// "How ideas are judged" (task e45ff066): the core's <c>ideas</c> section, the project's
    /// trade-off layer, drawn from the policy the agent policy reads.
    /// </summary>
    public IdeasViewModel Ideas { get; }

    /// <summary>
    /// The list's agent policy (task 995db69f): the core's <c>agentPolicy</c> section, the list's
    /// own layer, read and written through the core's orchestration-policy commands.
    /// </summary>
    public AgentPolicyViewModel AgentPolicy { get; }

    /// <summary>
    /// The list's goals and guardrails (task a2174b80): the core's <c>goals</c> section. Read with
    /// <c>getListGoals</c> and written with <c>setListGoals</c>, so a list in no project can be given
    /// its first goal and the server makes the project. The editor is the board's own.
    /// </summary>
    public GoalsViewModel Goals { get; }

    /// <summary>Who the list is shared with, as the server has them, and what may be done to each.</summary>
    public ObservableCollection<ListMemberRow> Members { get; } = [];

    public string ListId
    {
        get => _listId;
        private set => Set(ref _listId, value);
    }

    public string Name
    {
        get => _name;
        private set => Set(ref _name, value);
    }

    private string _description = string.Empty;

    /// <summary>What the list is for; empty for none (task 2f92f769).</summary>
    public string Description
    {
        get => _description;
        private set => Set(ref _description, value);
    }

    public bool CanManageMembers
    {
        get => _canManageMembers;
        private set => Set(ref _canManageMembers, value);
    }

    // ── How the list looks, and who can see it (task 53780e75) ─────────────────────────────

    /// <summary>The colour every screen draws the list in.</summary>
    public string Color
    {
        get => _color;
        private set
        {
            if (Set(ref _color, value))
            {
                RefreshSwatches();
            }
        }
    }

    /// <summary>The web's palette, as swatches with the current one marked.</summary>
    public ObservableCollection<ColorSwatch> ColorChoices { get; } = [];

    /// <summary><c>PRIVATE</c>, <c>SHARED</c> or <c>PUBLIC</c>; null when the server never said.</summary>
    public string? Privacy
    {
        get => _privacy;
        private set
        {
            if (Set(ref _privacy, value))
            {
                Raise(nameof(IsPrivate));
                Raise(nameof(IsShared));
                Raise(nameof(IsPublic));
            }
        }
    }

    public bool IsPrivate => Privacy == "PRIVATE";

    public bool IsShared => Privacy == "SHARED";

    public bool IsPublic => Privacy == "PUBLIC";

    /// <summary>Whether this account keeps the list in its Favourites.</summary>
    public bool IsFavorite
    {
        get => _isFavorite;
        private set => Set(ref _isFavorite, value);
    }

    // ── The list's picture (task 3a913e52) ───────────────────────────────────────────────────

    /// <summary>The picture as stored — a site path or an address — or null for none.</summary>
    public string? ImageUrl
    {
        get => _imageUrl;
        private set
        {
            if (Set(ref _imageUrl, value))
            {
                Raise(nameof(HasImage));
            }
        }
    }

    public bool HasImage => !string.IsNullOrEmpty(ImageUrl);

    /// <summary>Where the picture can be drawn from, as the core answered: a cached local path or an address.</summary>
    public string? ImageSource
    {
        get => _imageSource;
        private set => Set(ref _imageSource, value);
    }

    /// <summary>
    /// Put a picture from this machine on the list. The core sends the file and writes the
    /// address; the settings then show what it answered.
    /// </summary>
    public async Task<bool> SetImageAsync(string path, CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.SetListImage(ListId, path), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        if (response.Value.TryGetProperty("imageUrl", out var url) && url.ValueKind == JsonValueKind.String)
        {
            ImageUrl = url.GetString();
        }
        await LoadImageAsync(cancellationToken);
        return true;
    }

    /// <summary>Take the picture off the list: an ordinary edit, through the Outbox.</summary>
    public async Task<bool> ClearImageAsync(CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(
            Commands.UpdateList(ListId, new Dictionary<string, object?> { ["imageUrl"] = null }),
            cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        ImageUrl = null;
        ImageSource = null;
        return true;
    }

    /// <summary>Ask the core where the picture can be drawn from; nothing to draw when there is none.</summary>
    public async Task LoadImageAsync(CancellationToken cancellationToken = default)
    {
        if (!HasImage || string.IsNullOrEmpty(ListId))
        {
            ImageSource = null;
            return;
        }
        var response = await _core.CallAsync(Commands.ListImage(ListId), cancellationToken);
        ImageSource = response.Ok ? response.Read<ListImage>()?.Source : null;
    }

    /// <summary>Give the list a colour. An ordinary edit, through the Outbox.</summary>
    public async Task<bool> SetColorAsync(string color, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(color) || color == Color)
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.UpdateList(ListId, new Dictionary<string, object?> { ["color"] = color }),
            cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        Color = color;
        return true;
    }

    /// <summary>
    /// Keep the list in Favourites, or not.
    /// </summary>
    /// <remarks>
    /// Its own command rather than a list update: a favourite is this account's, not the list's,
    /// and the core writes it the way the server stores it.
    /// </remarks>
    public async Task<bool> SetFavoriteAsync(bool favorite, CancellationToken cancellationToken = default)
    {
        if (favorite == IsFavorite)
        {
            return false;
        }
        var response = await _core.CallAsync(Commands.SetListFavorite(ListId, favorite), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        IsFavorite = favorite;
        return true;
    }

    // ── The board's columns (task e5214fba) ────────────────────────────────────────────────
    //
    // Shown only when the list has a board. What each write is allowed to do — the name checks,
    // which columns move or go — is the core's, locked against the web; a refusal comes back as
    // the error message the web would show.

    /// <summary>The board this list belongs to, when it belongs to one.</summary>
    public string? ProjectId
    {
        get => _projectId;
        private set
        {
            if (Set(ref _projectId, value))
            {
                Raise(nameof(HasBoard));
            }
        }
    }

    public bool HasBoard => !string.IsNullOrEmpty(ProjectId);

    /// <summary>The board's editable columns: the three defaults, then its own.</summary>
    public ObservableCollection<BoardStatus> Statuses { get; } = [];

    public Task<bool> AddStatusAsync(string name, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(name)
            ? Task.FromResult(false)
            : ChangeStatusesAsync(Commands.AddBoardStatus(ListId, name.Trim()), cancellationToken);

    public Task<bool> RenameStatusAsync(string role, string name, CancellationToken cancellationToken = default)
    {
        var current = Statuses.FirstOrDefault(status => status.Id == role);
        if (string.IsNullOrWhiteSpace(name) || current is null || current.Name == name.Trim())
        {
            return Task.FromResult(false);
        }
        return ChangeStatusesAsync(Commands.RenameBoardStatus(ListId, role, name.Trim()), cancellationToken);
    }

    /// <param name="direction"><c>up</c> or <c>down</c>.</param>
    public Task<bool> MoveStatusAsync(string role, string direction, CancellationToken cancellationToken = default) =>
        ChangeStatusesAsync(Commands.ReorderBoardStatus(ListId, role, direction), cancellationToken);

    public Task<bool> RemoveStatusAsync(string role, CancellationToken cancellationToken = default) =>
        ChangeStatusesAsync(Commands.RemoveBoardStatus(ListId, role), cancellationToken);

    /// <summary>One column write, then the settings are re-read so the section shows the board as it is.</summary>
    private async Task<bool> ChangeStatusesAsync(object command, CancellationToken cancellationToken)
    {
        var response = await _core.CallAsync(command, cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        await LoadAsync(ListId, cancellationToken);
        return true;
    }

    // ── The project section (task 1b37ff8d) ────────────────────────────────────────────────
    //
    // The core's project section: in a project, a picker, the board toggle and the project key;
    // in none, Create a project. Where the list may move is the core's (listProjectMoves, D68),
    // named from the cached projects; the move goes through the Outbox (setListProject). Creating
    // a project and changing its key are online only in the core, so a refusal is said.

    /// <summary>The <see cref="DefaultChoice.Field"/> a project choice carries.</summary>
    public const string ProjectField = "project";

    private DefaultChoice? _selectedProject;
    private string? _projectKey;

    /// <summary>The project it is in, then where the core says it may move, then None if it may leave.</summary>
    public ObservableCollection<DefaultChoice> ProjectChoices { get; } = [];

    public DefaultChoice? SelectedProject
    {
        get => _selectedProject;
        private set => Set(ref _selectedProject, value);
    }

    /// <summary>The project's task-id key, as cached; null for a project made before keys existed.</summary>
    public string? ProjectKey
    {
        get => _projectKey;
        private set => Set(ref _projectKey, value);
    }

    /// <summary>Whether Create a project is offered: an editor, on a list in no project.</summary>
    public bool CanCreateProject => !HasBoard && CanManageList;

    /// <summary>Move the list into a project, or out of one with null. Then the settings are re-read.</summary>
    public async Task<bool> MoveToProjectAsync(string? projectId, CancellationToken cancellationToken = default)
    {
        if (projectId == ProjectId)
        {
            return false;
        }
        if (!await MayMoveAsync(projectId, cancellationToken))
        {
            // The picker already shows what was chosen; this puts back the project the list is in.
            Raise(nameof(SelectedProject));
            return false;
        }
        var response = await _core.CallAsync(Commands.SetListProject(ListId, projectId), cancellationToken);
        if (!response.Ok)
        {
            ErrorMessage = response.Error?.Words;
            Raise(nameof(SelectedProject));
            return false;
        }
        await LoadAsync(ListId, cancellationToken);
        return true;
    }

    /// <summary>Turn the list into a board in one request. Online only; then the settings are re-read.</summary>
    public async Task<bool> CreateProjectAsync(CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.CreateBoardForList(ListId), cancellationToken);
        if (!response.Ok)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        ErrorMessage = null;
        await LoadAsync(ListId, cancellationToken);
        return true;
    }

    /// <summary>
    /// Change the project's key. The same key, or a blank one, sends nothing; a refusal puts the
    /// key that was showing back.
    /// </summary>
    public async Task<bool> SetProjectKeyAsync(string key, CancellationToken cancellationToken = default)
    {
        var trimmed = key.Trim();
        if (ProjectId is not { Length: > 0 } projectId || trimmed.Length == 0 || trimmed == ProjectKey)
        {
            Raise(nameof(ProjectKey));
            return false;
        }
        var response = await _core.CallAsync(Commands.UpdateProjectKey(projectId, trimmed), cancellationToken);
        if (!response.Ok || response.Read<ProjectSummary>() is not { } saved)
        {
            ErrorMessage = response.Error?.Words;
            // The box still holds what was typed; this redraws the key the core has.
            Raise(nameof(ProjectKey));
            return false;
        }
        ErrorMessage = null;
        ProjectKey = saved.Key;
        return true;
    }

    /// <summary>Read what the picker offers and the key, for an editor on a list in a project.</summary>
    private async Task LoadProjectAsync(CancellationToken cancellationToken)
    {
        Raise(nameof(CanCreateProject));
        if (ProjectId is not { Length: > 0 } projectId || !CanManageList)
        {
            Replace(ProjectChoices, []);
            SelectedProject = null;
            ProjectKey = null;
            return;
        }
        var projects = await _core.CallAsync(Commands.Projects(), cancellationToken);
        var byId = (projects.Ok ? projects.ReadArray<ProjectSummary>() : [])
            .ToDictionary(project => project.Id, StringComparer.Ordinal);
        var moves = await _core.CallAsync(Commands.ListProjectMoves(ListId), cancellationToken);
        var offered = moves.Ok ? moves.Read<ListProjectMoves>() : null;

        string Name(string id) => byId.TryGetValue(id, out var project) ? project.Name : id;
        var choices = new List<DefaultChoice> { new(ProjectField, projectId, null, Name(projectId), true) };
        choices.AddRange((offered?.Destinations ?? [])
            .Where(id => id != projectId)
            .Select(id => new DefaultChoice(ProjectField, id, null, Name(id), false)));
        if (offered?.CanLeave == true)
        {
            choices.Add(new DefaultChoice(ProjectField, null, "defaults.no_repository", null, false));
        }
        Replace(ProjectChoices, choices);
        SelectedProject = choices[0];
        ProjectKey = byId.TryGetValue(projectId, out var current) ? current.Key : null;
    }

    // ── The board's rows (task 44e3c6b7) ───────────────────────────────────────────────────
    //
    // Which lists this person's board for the project draws as swimlanes. Which lists those are,
    // what Add offers and whether another fits are the core's (astrid_rules::board_rows, locked
    // against web by board-rows.json); this asks and draws. The board itself edits the same set
    // (ProjectBoardViewModel), so both read the one saved answer.

    private ProjectBoardRowsAnswer? _boardRows;
    private readonly Dictionary<string, ListSummary> _rowLists = new(StringComparer.Ordinal);

    /// <summary>The board's rows, in the core's order.</summary>
    public ObservableCollection<BoardRowChoice> BoardRows { get; } = [];

    /// <summary>The lists Add offers, in the core's order.</summary>
    public IReadOnlyList<ListSummary> BoardRowCandidates { get; private set; } = [];

    /// <summary>Whether Add has anything to offer and another row would fit.</summary>
    public bool CanAddBoardRow => _boardRows?.CanAddRow == true && BoardRowCandidates.Count > 0;

    /// <summary>Add a list as a row, at the end. The core does the arithmetic against its last answer.</summary>
    public Task<bool> AddBoardRowAsync(string listId, CancellationToken cancellationToken = default) =>
        SaveBoardRowsAsync(addListId: listId, cancellationToken: cancellationToken);

    /// <summary>Take a row off the board. The list and its tasks are untouched.</summary>
    public Task<bool> RemoveBoardRowAsync(string listId, CancellationToken cancellationToken = default) =>
        SaveBoardRowsAsync(removeListId: listId, cancellationToken: cancellationToken);

    /// <summary>
    /// Move a row one place up (<paramref name="offset"/> −1) or down (+1), saving the whole order.
    /// A row already at that edge does not move, and nothing is sent.
    /// </summary>
    public Task<bool> MoveBoardRowAsync(string listId, int offset, CancellationToken cancellationToken = default)
    {
        var order = BoardRows.Select(row => row.ListId).ToList();
        var from = order.IndexOf(listId);
        var to = from + Math.Sign(offset);
        if (from < 0 || to < 0 || to >= order.Count)
        {
            return Task.FromResult(false);
        }
        (order[from], order[to]) = (order[to], order[from]);
        return SaveBoardRowsAsync(listIds: order, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// The rows were dragged into a new order on screen. Saves that order; an order the core
    /// already holds sends nothing, and a refused save puts the rows back where the core has them.
    /// </summary>
    public async Task<bool> ReorderBoardRowsAsync(IReadOnlyList<string> listIds,
        CancellationToken cancellationToken = default)
    {
        if (listIds.SequenceEqual(_boardRows?.RowListIds ?? []))
        {
            return false;
        }
        if (await SaveBoardRowsAsync(listIds: listIds, cancellationToken: cancellationToken))
        {
            return true;
        }
        AdoptBoardRows(_boardRows);
        return false;
    }

    /// <summary>Read the rows for the list's project, or clear them for a list in none.</summary>
    private async Task LoadBoardRowsAsync(CancellationToken cancellationToken)
    {
        if (ProjectId is not { Length: > 0 } projectId)
        {
            AdoptBoardRows(null);
            return;
        }
        var lists = await _core.CallAsync(Commands.Lists(), cancellationToken);
        _rowLists.Clear();
        if (lists.Ok)
        {
            foreach (var list in lists.ReadArray<ListSummary>())
            {
                _rowLists[list.Id] = list;
            }
        }
        var response = await _core.CallAsync(Commands.ProjectBoardRows(projectId), cancellationToken);
        AdoptBoardRows(response.Ok ? response.Read<ProjectBoardRowsAnswer>() : null);
    }

    /// <summary>
    /// Send a rows write and draw what it answers. Online-only in the core, as on web, so a
    /// refusal is said and the rows stay as they were.
    /// </summary>
    private async Task<bool> SaveBoardRowsAsync(IReadOnlyList<string>? listIds = null,
        string? addListId = null, string? removeListId = null,
        CancellationToken cancellationToken = default)
    {
        if (ProjectId is not { Length: > 0 } projectId)
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.SaveProjectBoardRows(projectId, listIds, addListId, removeListId), cancellationToken);
        if (!response.Ok || response.Read<ProjectBoardRowsAnswer>() is not { } answer)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        ErrorMessage = null;
        AdoptBoardRows(answer);
        return true;
    }

    private void AdoptBoardRows(ProjectBoardRowsAnswer? answer)
    {
        _boardRows = answer;
        Replace(BoardRows, (answer?.RowListIds ?? [])
            .Select(id => new BoardRowChoice(id, ListName(id), ListColor(id)))
            .ToList());
        BoardRowCandidates = (answer?.CandidateListIds ?? [])
            .Select(id => _rowLists.TryGetValue(id, out var list) ? list : new ListSummary { Id = id, Name = id })
            .ToList();
        Raise(nameof(BoardRowCandidates));
        Raise(nameof(CanAddBoardRow));
    }

    // ── Connected services (task 39457485) ────────────────────────────────────────────────
    //
    // The project's connectors to outside services: the core's connectedServices section, drawn
    // only inside a project. What Connect offers is the rules door's (projectSourceOffering over the
    // capabilities' goalSignals); the writes are online-only in the core, since a credential must
    // not sit in the Outbox, so a refusal is said and the connectors stay as they were. A custom
    // endpoint (task e45ff066) is offered after the metric and experiment services when the server
    // allows one — where web's metric picker and judging sources offer it — and asks for what the
    // rules door's projectSourceConnectFields says.

    /// <summary>The project's connectors, as the server (or, offline, the cache) has them.</summary>
    public ObservableCollection<Connector> Connectors { get; } = [];

    /// <summary>The services Connect offers, in the core's order: metric, experiment, estimator.</summary>
    public IReadOnlyList<SourceChoice> ConnectChoices { get; private set; } = [];

    /// <summary>Whether Connect has anything to offer.</summary>
    public bool CanConnect => HasBoard && ConnectChoices.Count > 0;

    /// <summary>Connect one offered service to the project, and draw the connector it answers.</summary>
    public async Task<bool> ConnectSourceAsync(SourceChoice choice, CancellationToken cancellationToken = default)
    {
        if (ProjectId is not { Length: > 0 } projectId)
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.ConnectProjectSource(projectId, choice.Kind, choice.ServiceKey), cancellationToken);
        if (!response.Ok || response.Read<Connector>() is not { } connector)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        ErrorMessage = null;
        Connectors.Add(connector);
        return true;
    }

    /// <summary>
    /// Call a connector's service once. True when it answered. A service that did not answer is not
    /// a failed command: the connector is redrawn with the server's reason on it.
    /// </summary>
    public async Task<bool> TestConnectorAsync(string connectorId, CancellationToken cancellationToken = default)
    {
        if (ProjectId is not { Length: > 0 } projectId)
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.TestProjectConnector(projectId, connectorId), cancellationToken);
        if (!response.Ok || response.Read<ConnectorTest>() is not { } tested)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        ErrorMessage = null;
        var index = Connectors.ToList().FindIndex(connector => connector.Id == connectorId);
        if (index >= 0)
        {
            Connectors[index] = tested.Connector;
        }
        return tested.Ok;
    }

    /// <summary>Remove a connector, and draw the connectors the server says are left.</summary>
    public async Task<bool> RemoveConnectorAsync(string connectorId, CancellationToken cancellationToken = default)
    {
        if (ProjectId is not { Length: > 0 } projectId)
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.RemoveProjectConnector(projectId, connectorId), cancellationToken);
        if (!response.Ok || response.Read<ProjectConnectors>() is not { } answer)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        ErrorMessage = null;
        Replace(Connectors, answer.Connectors.ToList());
        return true;
    }

    /// <summary>Read the project's connectors and what may be connected, or clear both outside a project.</summary>
    private async Task LoadConnectorsAsync(CancellationToken cancellationToken)
    {
        if (ProjectId is not { Length: > 0 } projectId)
        {
            Replace(Connectors, []);
            AdoptOffering(new SourcesOffering());
            return;
        }
        var capabilities = await _core.CallAsync(Commands.RefreshCapabilities(), cancellationToken);
        AdoptOffering(AstridClient.ProjectSourceOffering(
            capabilities.Ok && capabilities.Value.ValueKind == JsonValueKind.Object
                && capabilities.Value.TryGetProperty("goalSignals", out var signals)
                ? signals
                : null));
        var response = await _core.CallAsync(Commands.GetProjectConnectors(projectId), cancellationToken);
        Replace(Connectors, (response.Read<ProjectConnectors>()?.Connectors ?? []).ToList());
    }

    private void AdoptOffering(SourcesOffering offering)
    {
        IEnumerable<SourceChoice> Custom(string kind) =>
            offering.CustomEndpoints ? [new SourceChoice(kind, SourceChoice.CustomService, string.Empty)] : [];
        ConnectChoices =
        [
            .. offering.Metric.Select(service => new SourceChoice("metric", service.Key, service.Name)),
            .. Custom("metric"),
            .. offering.Experiment.Select(service => new SourceChoice("experiment", service.Key, service.Name)),
            .. Custom("experiment"),
            .. offering.Estimator.Select(service => new SourceChoice("estimator", service.Key, service.Name)),
        ];
        Raise(nameof(ConnectChoices));
        Raise(nameof(CanConnect));
    }

    private SourceChoice? _customEndpoint;
    private ConnectFields _customFields = new();

    /// <summary>Whether the custom endpoint's fields are open.</summary>
    public bool ShowsCustomEndpoint => _customEndpoint is not null;

    /// <summary>Whether the open custom endpoint may be given a key (sent once, never shown again).</summary>
    public bool CustomEndpointTakesCredential => _customFields.Optional.Contains("credential")
        || _customFields.Required.Contains("credential");

    /// <summary>Open the fields a custom endpoint asks for, as the rules door says.</summary>
    public void BeginCustomEndpoint(SourceChoice choice)
    {
        _customEndpoint = choice;
        _customFields = AstridClient.ProjectSourceConnectFields(choice.ServiceKey);
        Raise(nameof(ShowsCustomEndpoint));
        Raise(nameof(CustomEndpointTakesCredential));
    }

    /// <summary>Close the custom endpoint's fields without connecting.</summary>
    public void CancelCustomEndpoint()
    {
        _customEndpoint = null;
        Raise(nameof(ShowsCustomEndpoint));
    }

    /// <summary>
    /// Connect the open custom endpoint. A field the rules door requires and the reader left empty
    /// sends nothing; an empty key is not sent. On success the fields close and the connector draws.
    /// </summary>
    public async Task<bool> ConnectCustomEndpointAsync(string endpointUrl, string? credential,
        CancellationToken cancellationToken = default)
    {
        if (_customEndpoint is not { } choice || ProjectId is not { Length: > 0 } projectId)
        {
            return false;
        }
        var url = endpointUrl.Trim();
        var key = string.IsNullOrWhiteSpace(credential) ? null : credential;
        if ((_customFields.Required.Contains("endpointUrl") && url.Length == 0)
            || (_customFields.Required.Contains("credential") && key is null))
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.ConnectProjectSource(projectId, choice.Kind, choice.ServiceKey,
                url.Length == 0 ? null : url, CustomEndpointTakesCredential ? key : null),
            cancellationToken);
        if (!response.Ok || response.Read<Connector>() is not { } connector)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        ErrorMessage = null;
        Connectors.Add(connector);
        CancelCustomEndpoint();
        return true;
    }

    /// <summary>A row list's name, or its id when the lists have not caught up with it.</summary>
    private string ListName(string listId) =>
        _rowLists.TryGetValue(listId, out var list) && !string.IsNullOrEmpty(list.Name) ? list.Name : listId;

    private string ListColor(string listId) =>
        _rowLists.TryGetValue(listId, out var list) ? list.DisplayColor : "#3b82f6";

    // ── The coding agent (task f44b4a0c) ───────────────────────────────────────────────────
    //
    // The web's admin tab has an AI Agent picker and "Repository the coding agent works in":
    // which agent picks the list's tasks up, and which GitHub repo it commits to — the binding
    // that turns a board into something a fixall loop can act on. The choices come from the
    // account (its agents) and its GitHub connection (its repositories), fetched when the flyout
    // opens; the two combos reuse the defaults' choice rows.

    private string? _defaultAgentId;
    private string? _githubRepositoryId;
    private bool _githubConnected = true;
    private IReadOnlyList<AgentChoice> _agents = [];
    private IReadOnlyList<RepositoryChoice> _repositories = [];

    public ObservableCollection<DefaultChoice> AgentChoices { get; } = [];
    public ObservableCollection<DefaultChoice> RepositoryChoices { get; } = [];

    public DefaultChoice? SelectedAgent => AgentChoices.FirstOrDefault(choice => choice.IsSelected);
    public DefaultChoice? SelectedRepository => RepositoryChoices.FirstOrDefault(choice => choice.IsSelected);

    /// <summary>Which agent picks this list's tasks up; null for the account's default.</summary>
    public string? DefaultAgentId => _defaultAgentId;

    /// <summary><c>owner/name</c> of the repository a coding agent commits to; null for none.</summary>
    public string? GithubRepositoryId => _githubRepositoryId;

    /// <summary>False means the repositories are empty because GitHub is not connected.</summary>
    public bool GithubConnected
    {
        get => _githubConnected;
        private set
        {
            if (Set(ref _githubConnected, value))
            {
                Raise(nameof(NeedsGithub));
            }
        }
    }

    public bool NeedsGithub => !GithubConnected;

    /// <summary>Fetch the agents and repositories this list could be set to. Called as the flyout opens.</summary>
    public async Task LoadAgentOptionsAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(ListId))
        {
            return;
        }
        var response = await _core.CallAsync(Commands.ListAgentOptions(ListId), cancellationToken);
        if (!Handle(response))
        {
            return;
        }
        var options = response.Read<ListAgentOptions>();
        if (options is null)
        {
            return;
        }
        _agents = options.Agents;
        _repositories = options.Repositories;
        _defaultAgentId = options.DefaultAgentId;
        _githubRepositoryId = options.GithubRepositoryId;
        GithubConnected = options.GithubConnected;
        RefreshAgentChoices();
    }

    private void RefreshAgentChoices()
    {
        var agents = new List<DefaultChoice>
        {
            new("agent", null, "defaults.account_agent", null, string.IsNullOrEmpty(_defaultAgentId)),
        };
        agents.AddRange(_agents.Select(agent =>
            new DefaultChoice("agent", agent.Id, null, agent.Name, agent.Id == _defaultAgentId)));
        // An agent set on the web that this account can no longer run is still shown as set,
        // rather than silently reading as "account default".
        if (_defaultAgentId is { } chosen && agents.All(choice => choice.Value != chosen))
        {
            agents.Add(new DefaultChoice("agent", chosen, null, chosen, true));
        }
        Replace(AgentChoices, agents);

        var repositories = new List<DefaultChoice>
        {
            new("repository", null, "defaults.no_repository", null, string.IsNullOrEmpty(_githubRepositoryId)),
        };
        repositories.AddRange(_repositories.Select(repository =>
            new DefaultChoice("repository", repository.FullName, null, repository.FullName,
                repository.FullName == _githubRepositoryId)));
        if (_githubRepositoryId is { } repo && repositories.All(choice => choice.Value != repo))
        {
            repositories.Add(new DefaultChoice("repository", repo, null, repo, true));
        }
        Replace(RepositoryChoices, repositories);

        Raise(nameof(DefaultAgentId));
        Raise(nameof(GithubRepositoryId));
        Raise(nameof(SelectedAgent));
        Raise(nameof(SelectedRepository));
    }

    // ── What a new task starts as (task c4102c67) ──────────────────────────────────────────
    //
    // The web's admin tab has Default Priority, Assignee, Repeating, When and When Time, and its
    // quick-add applies them. The core applies them here too, at the door; this only offers the
    // choices and writes the one picked. Every choice carries either a resource key or a name,
    // never a word of its own.

    private ListDefaults _defaults = new();

    public ObservableCollection<DefaultChoice> DefaultPriorityChoices { get; } = [];
    public ObservableCollection<DefaultChoice> DefaultAssigneeChoices { get; } = [];
    public ObservableCollection<DefaultChoice> DefaultRepeatChoices { get; } = [];
    public ObservableCollection<DefaultChoice> DefaultWhenChoices { get; } = [];
    public ObservableCollection<DefaultChoice> DefaultTimeChoices { get; } = [];

    public DefaultChoice? SelectedDefaultPriority => DefaultPriorityChoices.FirstOrDefault(choice => choice.IsSelected);
    public DefaultChoice? SelectedDefaultAssignee => DefaultAssigneeChoices.FirstOrDefault(choice => choice.IsSelected);
    public DefaultChoice? SelectedDefaultRepeat => DefaultRepeatChoices.FirstOrDefault(choice => choice.IsSelected);
    public DefaultChoice? SelectedDefaultWhen => DefaultWhenChoices.FirstOrDefault(choice => choice.IsSelected);
    public DefaultChoice? SelectedDefaultTime => DefaultTimeChoices.FirstOrDefault(choice => choice.IsSelected);

    /// <summary>The list's defaults, as last loaded.</summary>
    public ListDefaults Defaults => _defaults;

    /// <summary>
    /// One picker's rows, from the core's answer: a key becomes a key, and a value with no key is
    /// an hour, which only the reader's clock can spell.
    /// </summary>
    private static List<DefaultChoice> Choices(string field, IReadOnlyList<DefaultPick> picks) =>
        picks.Select(pick => new DefaultChoice(
            field,
            pick.Value,
            pick.Key,
            pick.Key is null && pick.Value is { } time ? TimeLabel(time) : null,
            pick.IsSelected)).ToList();

    private void RefreshDefaultChoices(ListDefaults defaults, IReadOnlyList<ListMember> members)
    {
        _defaults = defaults;

        // What may be chosen, and which row is ticked, is the core's
        // (astrid_rules::rows::list_default_picks, locked by contracts/fixtures/list-default-picks.json).
        // Four tables used to live here, and iOS and Android held their own copies — task 92830d81.
        var picks = AstridClient.ListDefaultPicks(defaults);

        Replace(DefaultPriorityChoices, Choices("priority", picks.Priority));
        Replace(DefaultRepeatChoices, Choices("repeating", picks.Repeating));
        Replace(DefaultWhenChoices, Choices("dueDate", picks.DueDate));
        Replace(DefaultTimeChoices, Choices("dueTime", picks.DueTime));

        // The assignee default stays the shell's: it is this list's members plus two fixed
        // choices, which is data the shell already has rather than a table it invented.
        var assignees = new List<DefaultChoice>
        {
            new("assignee", null, "defaults.task_creator", null, string.IsNullOrEmpty(defaults.AssigneeId)),
            new("assignee", "unassigned", "assignee.unassigned", null, defaults.AssigneeId == "unassigned"),
        };
        assignees.AddRange(members.Select(member =>
            new DefaultChoice("assignee", member.UserId, null, member.DisplayName, defaults.AssigneeId == member.UserId)));
        Replace(DefaultAssigneeChoices, assignees);

        Raise(nameof(Defaults));
        Raise(nameof(SelectedDefaultPriority));
        Raise(nameof(SelectedDefaultAssignee));
        Raise(nameof(SelectedDefaultRepeat));
        Raise(nameof(SelectedDefaultWhen));
        Raise(nameof(SelectedDefaultTime));
    }

    /// <summary><c>HH:MM</c> in the reader's own clock form.</summary>
    private static string TimeLabel(string time) =>
        TimeSpan.TryParse(time, System.Globalization.CultureInfo.InvariantCulture, out var span)
            ? DateTime.Today.Add(span).ToString("t", System.Globalization.CultureInfo.CurrentCulture)
            : time;

    /// <summary>
    /// A default was chosen. Writes only the field the choice belongs to — except that choosing no
    /// *When* also resets the repeat, as the web does: a task with no date cannot repeat.
    /// </summary>
    public async Task<bool> ChooseDefaultAsync(DefaultChoice choice, CancellationToken cancellationToken = default)
    {
        if (choice.IsSelected)
        {
            return false;
        }
        if (choice.Field == RecentlyCompletedField)
        {
            return await ChooseRecentlyCompletedAsync(choice, cancellationToken);
        }
        if (choice.Field == ProjectField)
        {
            return await MoveToProjectAsync(choice.Value, cancellationToken);
        }
        var changes = new Dictionary<string, object?>();
        switch (choice.Field)
        {
            case "priority":
                changes["defaultPriority"] = int.TryParse(choice.Value, out var level) ? level : 0;
                break;
            case "assignee":
                changes["defaultAssigneeId"] = choice.Value;
                break;
            case "repeating":
                changes["defaultRepeating"] = choice.Value ?? "never";
                break;
            case "dueDate":
                changes["defaultDueDate"] = choice.Value ?? "none";
                if (choice.Value is null or "none")
                {
                    changes["defaultRepeating"] = "never";
                }
                break;
            case "dueTime":
                changes["defaultDueTime"] = choice.Value;
                break;
            case "agent":
                changes["defaultAgentId"] = choice.Value;
                break;
            case "repository":
                changes["githubRepositoryId"] = choice.Value;
                break;
            default:
                return false;
        }
        var response = await _core.CallAsync(Commands.UpdateList(ListId, changes), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        if (choice.Field is "agent" or "repository")
        {
            if (choice.Field == "agent")
            {
                _defaultAgentId = choice.Value;
            }
            else
            {
                _githubRepositoryId = choice.Value;
            }
            RefreshAgentChoices();
            return true;
        }
        var updated = _defaults with
        {
            Priority = choice.Field == "priority" && int.TryParse(choice.Value, out var chosen) ? chosen : _defaults.Priority,
            AssigneeId = choice.Field == "assignee" ? choice.Value : _defaults.AssigneeId,
            Repeating = choice.Field == "repeating" ? choice.Value ?? "never"
                : choice.Field == "dueDate" && choice.Value is null or "none" ? "never"
                : _defaults.Repeating,
            DueDate = choice.Field == "dueDate" ? choice.Value ?? "none" : _defaults.DueDate,
            DueTime = choice.Field == "dueTime" ? choice.Value : _defaults.DueTime,
        };
        RefreshDefaultChoices(updated, Members.Select(row => row.Member).ToList());
        return true;
    }

    // ── Recently completed (task abacbc78, astrid-core ADEV-577) ────────────────────────────
    //
    // How long completed tasks stay in the list's default view and a board's Done column. The rows,
    // their order and which one a stored window ticks are the core's (rows::recently_completed_picks,
    // locked by contracts/fixtures/recently-completed-picks.json); this offers them, collects the
    // one thing the core cannot — a date — and writes the window through updateList.

    private const string RecentlyCompletedField = "recentlyCompleted";

    /// <summary>
    /// The row that carries no window because its window is built from a date the reader picks.
    /// The core's CONSUMERS.md names it so: "the shell collects the date and stores since-date".
    /// </summary>
    private const string SpecificDateKey = "recently_completed.preset.since_specific_date";

    private RecentlyCompletedWindow? _recentlyCompletedWindow;
    private IReadOnlyList<RecentlyCompletedPick> _recentlyCompletedPicks = [];

    /// <summary>What "today" is when "since a specific date" is chosen from another row. Tests pin it.</summary>
    public Func<DateOnly> Today { get; init; } = () => DateOnly.FromDateTime(DateTime.Now);

    public ObservableCollection<DefaultChoice> RecentlyCompletedChoices { get; } = [];

    /// <summary>The row the list's window ticks; null for a window no row offers.</summary>
    public DefaultChoice? SelectedRecentlyCompleted => RecentlyCompletedChoices.FirstOrDefault(choice => choice.IsSelected);

    /// <summary>Whether the window is a date, which is when the date picker shows.</summary>
    public bool HasRecentlyCompletedDate => _recentlyCompletedWindow?.Kind == "since-date";

    /// <summary>The window's date, when it is one.</summary>
    public DateOnly? RecentlyCompletedDate =>
        HasRecentlyCompletedDate
        && DateOnly.TryParseExact(_recentlyCompletedWindow!.Date, "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)
            ? date
            : null;

    private void RefreshRecentlyCompleted(RecentlyCompletedWindow? window)
    {
        _recentlyCompletedWindow = window;
        _recentlyCompletedPicks = AstridClient.RecentlyCompletedPicks(window);
        Replace(RecentlyCompletedChoices, _recentlyCompletedPicks
            .Select(pick => new DefaultChoice(RecentlyCompletedField, pick.Key, pick.Key, null, pick.IsSelected))
            .ToList());
        Raise(nameof(SelectedRecentlyCompleted));
        Raise(nameof(HasRecentlyCompletedDate));
        Raise(nameof(RecentlyCompletedDate));
    }

    /// <summary>
    /// A row was chosen. "Since a specific date" keeps a date already stored, or starts at today,
    /// as web does; every other row stores the window the core gave it, the default none.
    /// </summary>
    private Task<bool> ChooseRecentlyCompletedAsync(DefaultChoice choice, CancellationToken cancellationToken)
    {
        var pick = _recentlyCompletedPicks.FirstOrDefault(candidate => candidate.Key == choice.Value);
        if (pick is null)
        {
            return Task.FromResult(false);
        }
        var window = pick.Key == SpecificDateKey
            ? SinceDate(RecentlyCompletedDate ?? Today())
            : pick.Window;
        return WriteRecentlyCompletedAsync(window, cancellationToken);
    }

    /// <summary>
    /// A date was picked for "since a specific date". The picker reports its value back whenever it
    /// is set, so the date already stored is no change.
    /// </summary>
    public Task<bool> SetRecentlyCompletedDateAsync(DateOnly date, CancellationToken cancellationToken = default) =>
        !HasRecentlyCompletedDate || RecentlyCompletedDate == date
            ? Task.FromResult(false)
            : WriteRecentlyCompletedAsync(SinceDate(date), cancellationToken);

    private static RecentlyCompletedWindow SinceDate(DateOnly date) => new()
    {
        Kind = "since-date",
        Date = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
    };

    private async Task<bool> WriteRecentlyCompletedAsync(RecentlyCompletedWindow? window, CancellationToken cancellationToken)
    {
        var response = await _core.CallAsync(
            Commands.UpdateList(ListId, new Dictionary<string, object?> { ["recentlyCompletedWindow"] = window }),
            cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        RefreshRecentlyCompleted(window);
        return true;
    }

    private void RefreshSwatches()
    {
        for (var index = 0; index < ColorChoices.Count; index++)
        {
            var swatch = ColorChoices[index];
            var selected = string.Equals(swatch.Hex, Color, StringComparison.OrdinalIgnoreCase);
            if (swatch.IsSelected != selected)
            {
                ColorChoices[index] = swatch with { IsSelected = selected };
            }
        }
    }

    public bool CanManageList
    {
        get => _canManageList;
        private set => Set(ref _canManageList, value);
    }

    public bool CanDeleteList
    {
        get => _canDeleteList;
        private set => Set(ref _canDeleteList, value);
    }

    /// <summary>
    /// Whether the "Defaults for new tasks" section offers a default PRIORITY (task 897e25c5).
    /// </summary>
    /// <remarks>
    /// Two answers, both needed: the list is still the owner's to manage, and the board still has
    /// no Priority field for a default to land in. A default for a field that does not exist is a
    /// setting that can never apply, so it is not offered — <c>supports.priority</c> is the core's
    /// answer, and absent means classic, so a list the server says nothing about keeps the choice.
    /// </remarks>
    public bool ShowsDefaultPriority
    {
        get => _showsDefaultPriority;
        private set => Set(ref _showsDefaultPriority, value);
    }

    /// <summary>
    /// Whether the defaults section offers a default When and When-time (task 897e25c5): the same
    /// rule as <see cref="ShowsDefaultPriority"/>, on <c>supports.dueDate</c>.
    /// </summary>
    public bool ShowsDefaultDueDate
    {
        get => _showsDefaultDueDate;
        private set => Set(ref _showsDefaultDueDate, value);
    }

    /// <summary>Leaving is for a list somebody else owns; an owner leaving would strand it.</summary>
    public bool CanLeave
    {
        get => _canLeave;
        private set => Set(ref _canLeave, value);
    }

    /// <summary>
    /// The owner is offered a handover instead of Leave (Apple AITD-392). Whether there is anybody
    /// to hand the list to is the server's answer, asked when the control opens.
    /// </summary>
    public bool CanTransferOwnership
    {
        get => _canTransferOwnership;
        private set => Set(ref _canTransferOwnership, value);
    }

    /// <summary>
    /// What the probe said: <c>available</c>, <c>noEligibleOwners</c>, <c>notPermitted</c> or
    /// <c>unavailable</c>; null before it has been asked. Four states kept apart on purpose — a
    /// 403 and an empty roster want different words.
    /// </summary>
    public string? TransferAvailability
    {
        get => _transferAvailability;
        private set
        {
            if (Set(ref _transferAvailability, value))
            {
                Raise(nameof(HasEligibleOwners));
                Raise(nameof(NoEligibleOwners));
                Raise(nameof(TransferUnavailable));
            }
        }
    }

    public bool HasEligibleOwners => TransferAvailability == "available";

    /// <summary>You may, but there is nobody yet — invite someone first.</summary>
    public bool NoEligibleOwners => TransferAvailability == "noEligibleOwners";

    /// <summary>The route is not deployed, or the network failed: not from here, use the web.</summary>
    public bool TransferUnavailable => TransferAvailability == "unavailable";

    /// <summary>The members the list may be handed to, as the server listed them.</summary>
    public ObservableCollection<UserSummary> EligibleOwners { get; } = [];

    /// <summary>Ask who the list may be handed to. Called when the Transfer control opens.</summary>
    public async Task ProbeTransferAsync(CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.EligibleNewOwners(ListId), cancellationToken);
        var probe = response.Ok ? response.Read<TransferAvailability>() : null;
        Replace(EligibleOwners, probe?.Owners ?? []);
        TransferAvailability = probe?.Availability ?? "unavailable";
    }

    /// <summary>Hand the list to a member and leave it, in one call.</summary>
    public async Task<bool> TransferOwnershipAsync(string newOwnerId, CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.TransferListOwnership(ListId, newOwnerId), cancellationToken);
        return Handle(response);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    /// <summary>
    /// The session has expired.
    /// </summary>
    /// <remarks>
    /// Membership is the first thing to notice, because it is the only screen here that reaches
    /// the network on its own. Reporting "the session is not valid" as a red line beside an empty
    /// member list would leave somebody staring at a message instead of a sign-in button.
    /// </remarks>
    public bool NeedsSignIn
    {
        get => _needsSignIn;
        private set => Set(ref _needsSignIn, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => Set(ref _errorMessage, value);
    }

    /// <summary>
    /// Where this list is mirrored, and where it could be.
    /// </summary>
    /// <remarks>
    /// Google and GitHub work differently and the panel says so: a GitHub link is synced by a cron
    /// on the server whether or not this app is running, and a Google one is synced by this app
    /// when it runs.
    /// </remarks>
    public ObservableCollection<ExternalProvider> Providers { get; } = [];

    /// <summary>Load where this list is mirrored.</summary>
    public async Task LoadExternalAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(ListId))
        {
            return;
        }
        var response = await _core.CallAsync(Commands.ExternalSync(ListId), cancellationToken);
        if (!Handle(response))
        {
            return;
        }
        var sync = response.Read<ExternalSync>();
        if (sync is not null)
        {
            Replace(Providers, sync.Providers);
        }
    }

    /// <summary>Start connecting a provider. Answers with the URL a browser should open.</summary>
    public async Task<string?> ConnectProviderAsync(string provider,
        CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(
            Commands.ConnectProvider(provider), cancellationToken);
        if (!Handle(response))
        {
            return null;
        }
        return response.Value.TryGetProperty("authorizeUrl", out var url) ? url.GetString() : null;
    }

    /// <summary>Mirror this list to a container, or stop.</summary>
    public async Task<bool> SetLinkAsync(string provider, string? containerId, string? linkId,
        CancellationToken cancellationToken = default)
    {
        var response = containerId is null && linkId is not null
            ? await _core.CallAsync(Commands.UnlinkList(provider, linkId), cancellationToken)
            : await _core.CallAsync(
                Commands.LinkList(provider, ListId, containerId ?? string.Empty), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        await LoadExternalAsync(cancellationToken);
        return true;
    }

    /// <summary>Load one list's settings and members.</summary>
    /// <remarks>
    /// From the cache first, so the flyout opens at once and opens offline — the list's own
    /// name, colour, privacy and columns never needed a connection, and one network call used to
    /// take them all down with it. Then the server's roster, which may have moved since the last
    /// sync; a refresh that cannot happen leaves the cached answer standing and says nothing,
    /// because a roster a minute stale is not wrong, only as current as the last pass.
    /// </remarks>
    public async Task LoadAsync(string listId, CancellationToken cancellationToken = default)
    {
        if (ListId != listId)
        {
            ShowOwnAgents([]);
            InvitesWholeProject = false;
        }
        ListId = listId;
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            await ReadProjectPeopleFlagAsync(cancellationToken);
            var cached = await _core.CallAsync(Commands.ListMembers(listId), cancellationToken);
            if (!Handle(cached))
            {
                return;
            }
            Apply(cached);

            var fresh = await _core.CallAsync(Commands.RefreshListMembers(listId), cancellationToken);
            if (fresh.Ok)
            {
                Apply(fresh);
            }
            else if (fresh.NeedsSignIn)
            {
                NeedsSignIn = true;
            }
            await LoadInvitationsAsync(ask: true, cancellationToken);
            await LoadOwnAgentsAsync(cancellationToken);
            await LoadImageAsync(cancellationToken);
            await LoadProjectAsync(cancellationToken);
            await LoadBoardRowsAsync(cancellationToken);
            await Goals.LoadForListAsync(listId, cancellationToken);
            await LoadConnectorsAsync(cancellationToken);
            AgentPolicy.MemberNames = Members
                .GroupBy(row => row.Member.UserId)
                .ToDictionary(group => group.Key, group => group.First().Member.DisplayName);
            await AgentPolicy.LoadForListAsync(listId, cancellationToken);
            Ideas.Adopt(AgentPolicy.Policy, Goals.Goals);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void Apply(AstridResponse response)
    {
        {
            if (response.Read<ListSettings>() is not { } settings)
            {
                return;
            }
            _drawnAnswer = response.Value.GetRawText();
            _settings = settings;
            Name = settings.Name;
            Description = settings.Description ?? string.Empty;
            Replace(ColorChoices, settings.ColorChoices
                .Select(hex => new ColorSwatch(hex, string.Equals(hex, settings.Color, StringComparison.OrdinalIgnoreCase)))
                .ToList());
            Color = settings.Color;
            Privacy = settings.Privacy;
            ImageUrl = settings.ImageUrl;
            IsFavorite = settings.IsFavorite;
            ProjectId = settings.ProjectId;
            Replace(Statuses, settings.Statuses);
            _defaultAgentId = settings.DefaultAgentId;
            _githubRepositoryId = settings.GithubRepositoryId;
            RefreshAgentChoices();
            RefreshDefaultChoices(settings.Defaults, settings.Members);
            RefreshRecentlyCompleted(settings.RecentlyCompletedWindow);
            CanManageList = settings.CanManageList;
            CanDeleteList = settings.CanDeleteList;
            // A default is offered where the list both may be managed and has the field for it to
            // land in (task 897e25c5).
            ShowsDefaultPriority = settings.CanManageList && settings.Supports.Priority;
            ShowsDefaultDueDate = settings.CanManageList && settings.Supports.DueDate;
            ApplyPeople(settings);
            RefreshLayout();
        }
    }

    /// <summary>Who is on the list, and what the reader may do about them.</summary>
    private void ApplyPeople(ListSettings settings)
    {
        CanManageMembers = settings.CanManageMembers;
        CanLeave = settings.CanLeave;
        CanTransferOwnership = settings.CanTransferOwnership;
        Replace(Members, settings.Members
            .Select(member => new ListMemberRow(member, settings.CanManageMembers))
            .ToList());
        ApplyRoster(settings);
    }

    // ── The layout (task 79a79fa2, astrid-core ADEV-528) ────────────────────────────────────
    //
    // Which tabs there are, in what order, which sections each holds and when each shows is the
    // core's one layout, shared with iOS, the Mac and web. The flyout draws what comes back; the
    // only thing this side knows is which sections it has an editor for.

    /// <summary>
    /// The sections this shell has an editor for. Anything else the core lays out is left out until
    /// it has one (docs/PARITY.md), rather than drawn as a heading over nothing.
    /// </summary>
    public static readonly IReadOnlySet<string> DrawnSections = new HashSet<string>(StringComparer.Ordinal)
    {
        "members",
        "project",
        "insights",
        "nameAndDescription",
        "appearance",
        "defaultTaskSettings",
        "externalSync",
        "recentlyCompleted",
        "listId",
        "dangerZone",
        "boardColumns",
        "boardRows",
        "goals",
        "connectedServices",
        "ideas",
        "aiAgent",
        "agentPolicy",
    };

    /// <summary>The core's tabs and sections, in its order, cut to what this shell can draw.</summary>
    public static IReadOnlyList<SettingsTab> Drawable(ListSettingsLayout layout) =>
        layout.Tabs
            .Select(tab => tab with { Sections = tab.Sections.Where(s => DrawnSections.Contains(s.Id)).ToList() })
            .Where(tab => tab.Sections.Count > 0)
            .ToList();

    private IReadOnlyList<SettingsTab> _tabs = [];

    /// <summary>The flyout's tabs, each with the sections it draws, in the core's order.</summary>
    public IReadOnlyList<SettingsTab> Tabs
    {
        get => _tabs;
        private set => Set(ref _tabs, value);
    }

    /// <summary>
    /// Ask the core for the layout of this list for this reader. A project here always shows a
    /// board, so "in a project" and "has a board" are one fact on Windows. Filters stay in the
    /// toolbar, as on web.
    /// </summary>
    private void RefreshLayout() =>
        Tabs = Drawable(AstridClient.ListSettings(new ListSettingsInput
        {
            InProject = HasBoard,
            HasBoard = HasBoard,
            CanEditSettings = CanManageList,
        }));

    // ── Your own agents (task 72241d08, ADEV-1401) ──────────────────────────────────────────
    //
    // Web's MyListAgents: whoever can edit the list's tasks brings their own agents to it, takes
    // them off, and says who may give them work here. Not only the list's admins, who get no say
    // over somebody else's agent.

    private ListSettings? _settings;

    /// <summary>The reader's own agents: the ones on this list, and the ones they may add to it.</summary>
    public ObservableCollection<OwnAgentRow> OwnAgents { get; } = [];

    public bool HasOwnAgents => OwnAgents.Count > 0;

    private void ShowOwnAgents(IReadOnlyList<OwnAgentRow> rows)
    {
        Replace(OwnAgents, rows);
        Raise(nameof(HasOwnAgents));
    }

    /// <summary>A failure leaves the section as it was: a server without agents of your own has none.</summary>
    private async Task LoadOwnAgentsAsync(CancellationToken cancellationToken)
    {
        var listId = ListId;
        var response = await _core.CallAsync(Commands.CustomAgents(), cancellationToken);
        if (!response.Ok || _settings is not { } settings || ListId != listId)
        {
            return;
        }
        ShowOwnAgents(response.ReadArray<CustomAgent>()
            .Select(agent => OwnAgentRow.For(agent, listId, () => AstridClient.MayAddAgent(agent, settings)))
            .OfType<OwnAgentRow>()
            .ToList());
    }

    /// <summary>Put an agent of the reader's own on this list, as a member.</summary>
    public async Task<bool> AddOwnAgentAsync(string agentId, CancellationToken cancellationToken = default) =>
        OwnAgents.FirstOrDefault(row => row.Id == agentId) is { } row
        && await InviteAsync(row.Agent.Email, cancellationToken: cancellationToken);

    /// <summary>
    /// Say who may give the reader's own agent work on this list. The rows are read again either way,
    /// so a refused choice goes back to what the server holds.
    /// </summary>
    public async Task<bool> ChooseWorkFromAsync(WorkFromChoice choice, CancellationToken cancellationToken = default)
    {
        var done = Handle(await _core.CallAsync(
            Commands.SetAgentWorkFrom(choice.AgentId, ListId, choice.Value), cancellationToken));
        await LoadOwnAgentsAsync(cancellationToken);
        return done;
    }

    /// <summary>Invite somebody by email.</summary>
    public async Task<bool> InviteAsync(string email, string role = "member",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.InviteToList(ListId, email.Trim(), role), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        await LoadAsync(ListId, cancellationToken);
        return true;
    }

    public async Task<bool> SetRoleAsync(string userId, string role,
        CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(
            Commands.SetMemberRole(ListId, userId, role), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        await LoadAsync(ListId, cancellationToken);
        return true;
    }

    public async Task<bool> RemoveAsync(string userId, CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(
            Commands.RemoveMember(ListId, userId), cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        await LoadAsync(ListId, cancellationToken);
        return true;
    }

    /// <summary>Leave a list somebody else owns.</summary>
    public async Task<bool> LeaveAsync(CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(Commands.LeaveList(ListId), cancellationToken);
        return Handle(response);
    }

    /// <summary>Rename the list. An ordinary edit, so it goes through the Outbox.</summary>
    public async Task<bool> RenameAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim() == Name)
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.UpdateList(ListId, new Dictionary<string, object?> { ["name"] = name.Trim() }),
            cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        Name = name.Trim();
        return true;
    }

    /// <summary>
    /// Change what the list is for (task 2f92f769). Unlike a name, it may be emptied; the same
    /// text is no change, since the box commits every time focus leaves it.
    /// </summary>
    public async Task<bool> SetDescriptionAsync(string description,
        CancellationToken cancellationToken = default)
    {
        var text = description.Trim();
        if (text == Description)
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.UpdateList(ListId, new Dictionary<string, object?> { ["description"] = text }),
            cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        Description = text;
        return true;
    }

    /// <summary>Private, shared, or public.</summary>
    public async Task<bool> SetPrivacyAsync(string privacy,
        CancellationToken cancellationToken = default)
    {
        if (privacy == Privacy)
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.UpdateList(ListId, new Dictionary<string, object?> { ["privacy"] = privacy }),
            cancellationToken);
        if (!Handle(response))
        {
            return false;
        }
        Privacy = privacy;
        return true;
    }

    /// <summary>
    /// Report what went wrong, except when nothing did.
    /// </summary>
    /// <remarks>
    /// An offline write is in the Outbox and will go, so it is not an error — but membership does
    /// NOT go through the Outbox, so an offline invitation genuinely did not happen and has to say
    /// so. That is why this reports what the core answered rather than deciding for itself.
    /// </remarks>
    private bool Handle(AstridResponse response)
    {
        if (response.Ok)
        {
            ErrorMessage = null;
            return true;
        }
        if (response.NeedsSignIn)
        {
            NeedsSignIn = true;
            ErrorMessage = null;
            return false;
        }
        ErrorMessage = response.IsStillPending
            ? Messages.InviteNeedsConnection
            : response.Error?.Words;
        return false;
    }

    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }
}

/// <summary>
/// One choice for one of a list's defaults (task c4102c67): which field, what it writes, and
/// how it is named — by a resource key, or by a member's name.
/// </summary>
public sealed record DefaultChoice(string Field, string? Value, string? TitleKey, string? Text, bool IsSelected);

/// <summary>One choice of "Who can give it work", for one agent (task 72241d08).</summary>
public sealed record WorkFromChoice(string AgentId, string Value, string TitleKey, bool IsSelected);

/// <summary>
/// One of the reader's own agents in a list's settings (task 72241d08): on the list, with who may
/// give it work, or offered to be added.
/// </summary>
public sealed class OwnAgentRow
{
    private OwnAgentRow(CustomAgent agent, bool isOnList, WorkFromSetting setting)
    {
        Agent = agent;
        IsOnList = isOnList;
        WorkFromTitleKey = setting.TitleKey;
        WorkFrom = setting.Choices
            .Select(choice => new WorkFromChoice(agent.Id, choice.Value, choice.TitleKey, choice.IsSelected))
            .ToList();
    }

    /// <summary>Null for an agent that is not on the list and may not be added to it.</summary>
    internal static OwnAgentRow? For(CustomAgent agent, string listId, Func<bool> mayAdd)
    {
        var seat = agent.Lists.FirstOrDefault(list => list.Id == listId);
        return seat is null && !mayAdd()
            ? null
            : new OwnAgentRow(agent, seat is not null, AstridClient.PersonalAgentWorkFrom(seat?.WorkFrom));
    }

    public CustomAgent Agent { get; }

    public string Id => Agent.Id;

    public string DisplayName => Agent.ToString();

    public string? Image => Agent.Image;

    public bool IsOnList { get; }

    public string WorkFromTitleKey { get; }

    public IReadOnlyList<WorkFromChoice> WorkFrom { get; }

    public WorkFromChoice? SelectedWorkFrom => WorkFrom.FirstOrDefault(choice => choice.IsSelected);
}

/// <summary>
/// One person on the list, as the flyout draws them: the member the core answered with, plus
/// whether this account may take them off it (task 93ffa9ea).
/// </summary>
/// <remarks>
/// <c>CanRemove</c> is carried, not worked out: whether a roster can be changed at all is the
/// core's answer — the permission rules, and then whether the backend keeps its membership in
/// Astrid at all, which a GitHub-backed board does not. A row that decided it would be the
/// implementation that 403s.
/// </remarks>
public sealed record ListMemberRow(ListMember Member, bool CanRemove)
{
    public string UserId => Member.UserId;

    public string DisplayName => Member.DisplayName;

    public string RoleKey => Member.RoleKey;

    /// <summary>The face when there is no photo: initials on the accent (DS38, task 5cc5862a).</summary>
    public string Initials => Member.Initials;

    /// <summary>The photo, drawn over the initials when there is one.</summary>
    public string? Image => Member.User?.Image;
}

/// <summary>
/// One row of the project's board, as the board rows editor draws it (task 44e3c6b7): which list,
/// and how it is named and coloured.
/// </summary>
public sealed record BoardRowChoice(string ListId, string Name, string Color);

/// <summary>
/// One service Connect offers (task 39457485): which kind of source it would be, and the service as
/// the server names it. From the rules door's <c>projectSourceOffering</c>, in its order. A custom
/// endpoint (task e45ff066) has no server name; the view words it from the catalog.
/// </summary>
public sealed record SourceChoice(string Kind, string ServiceKey, string Name)
{
    /// <summary>The service key of a custom endpoint: astrid-core's <c>rows::list_settings::CUSTOM_SERVICE</c>.</summary>
    public const string CustomService = "custom";

    /// <summary>Whether this is a custom endpoint, which asks for its URL before it connects.</summary>
    public bool IsCustom => ServiceKey == CustomService;
}

/// <summary>One colour the list could wear, and whether it does.</summary>
public sealed record ColorSwatch(string Hex, bool IsSelected);
