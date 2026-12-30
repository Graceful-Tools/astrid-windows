using System.Collections.ObjectModel;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// The AI agents page: the Agent Hub's modes and credentials, Copilot, the webhook, and the
/// account's own agents.
/// </summary>
/// <remarks>
/// Everything here is online-only, like everything that is not a task: a key or a webhook queued
/// on this machine would be a secret sitting in a write journal for no good reason.
/// </remarks>
public sealed class AgentSettingsViewModel : ObservableObject
{
    private readonly SettingsSession _session;
    private bool _copilotConnected;
    private WebhookSettings _webhook = new();
    private string? _webhookUrl;
    private string? _newWebhookSecret;
    private string? _webhookTestResult;
    private MintedClient? _webhookCredentials;
    private MintedAccessToken? _copilotToken;

    private readonly ConnectionsViewModel? _connections;
    private readonly Func<DateTimeOffset> _now;
    private IReadOnlyDictionary<string, string> _lastWorkedAt = new Dictionary<string, string>();
    private string? _expandedRowKey;

    public AgentSettingsViewModel(SettingsSession session, ConnectionsViewModel? connections = null,
        Func<DateTimeOffset>? now = null)
    {
        _session = session;
        _connections = connections;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        if (connections is not null)
        {
            // A connection filed on a row, or revoked from one, can change whether it is connected.
            connections.PropertyChanged += (_, changed) =>
            {
                if (changed.PropertyName == nameof(ConnectionsViewModel.OnAgentRows))
                {
                    RebuildRows();
                }
            };
        }
    }

    /// <summary>The AI agents, and the mode each is set to.</summary>
    public ObservableCollection<AgentSummary> Agents { get; } = [];

    // ── The agent rows (task b0693462) ───────────────────────────────────────────────────────
    //
    // astrid-web DESIGN_SYSTEM.md → Agents & Connections → Agent row. Which rows, in which order,
    // which mailbox each shows and whether it is connected are the core's answers (agentRows,
    // agentIdentity, agentRowStatus); this gathers the inputs web gathers and draws the answers.

    /// <summary>One row per agent, in the core's order, custom agents last.</summary>
    public ObservableCollection<AgentRowView> Rows { get; } = [];

    /// <summary>Open one row's Manage view, or close it if it is the open one.</summary>
    public void ToggleRow(string key)
    {
        _expandedRowKey = _expandedRowKey == key ? null : key;
        RebuildRows();
    }

    /// <summary>
    /// Open one row's Manage view and leave it open: a provider key's Manage under section 3
    /// (task f8dc67f2), which is a link to the row, not a toggle.
    /// </summary>
    public void OpenRow(string key)
    {
        _expandedRowKey = key;
        RebuildRows();
    }

    /// <summary>
    /// The provider keys Astrid holds, for section 3 ("Astrid can access", task f8dc67f2): one per
    /// stored key, named on the agent row it runs. The key itself is edited on that row.
    /// </summary>
    public IReadOnlyList<ProviderKeyRow> ProviderKeys { get; private set; } = [];

    public bool HasProviderKeys => ProviderKeys.Count > 0;

    /// <summary>Section 3's provider keys, in the hub's order, from the core's row specs.</summary>
    private void RebuildProviderKeys(IReadOnlyList<AgentRowSpec> specs)
    {
        ProviderKeys = Credentials
            .Where(credential => credential.Configured)
            .Select(credential =>
            {
                var runs = specs.FirstOrDefault(spec => !spec.OAuth && spec.Service == credential.ServiceId);
                return new ProviderKeyRow
                {
                    ServiceId = credential.ServiceId,
                    Label = credential.ToString(),
                    UsedBy = runs?.Label,
                    RowKey = runs?.Key,
                };
            })
            .ToList();
        Raise(nameof(ProviderKeys));
        Raise(nameof(HasProviderKeys));
    }

    /// <summary>Ask the core again for every row, from the hub and the connections in hand.</summary>
    public void RebuildRows()
    {
        var domain = BrandDefaults.Domain;
        var now = _now();
        var groups = _connections?.OnAgentRows ?? [];
        var webhookActive = _connections?.Sections
            .SelectMany(section => section.Rows)
            .Any(row => row.Kind == "webhook" && row.IsActive) ?? false;
        var rows = new List<AgentRowView>();
        var specs = AstridClient.AgentRows();
        RebuildProviderKeys(specs);
        foreach (var spec in specs)
        {
            var summary = Agents.FirstOrDefault(agent => agent.Id == spec.ModeMailbox);
            // Web's default for a mailbox the server has no mode for.
            var mode = summary?.Mode ?? "polling";
            var attached = groups
                .Where(group => group.RowKey == spec.Key)
                .SelectMany(group => group.Rows)
                .ToList();
            var credential = Credentials.FirstOrDefault(c => c.ServiceId == spec.Service);
            var status = AstridClient.AgentRowStatus(
                mode,
                spec.OAuth ? CopilotConnected : credential?.Configured == true,
                attached.Select(row => (row.Status, row.LastUsedAt)),
                webhookActive,
                LatestWork(spec.Mailboxes, domain),
                now);
            var identity = AstridClient.AgentIdentity(spec.Key, mode) ?? spec.ModeMailbox;
            rows.Add(new AgentRowView
            {
                Key = spec.Key,
                Label = spec.Label,
                Mailbox = $"{identity}@{domain}",
                Mode = mode,
                ModeMailbox = spec.ModeMailbox,
                PollMailbox = spec.PollMailbox,
                Modes = summary?.Modes ?? [],
                IsConnected = status.Connected,
                StatusKey = status.StatusKey,
                LastSeen = status.LastSeen,
                ServiceId = spec.OAuth ? null : spec.Service,
                KeyConfigured = credential?.Configured == true,
                Attached = attached,
                IsExpanded = _expandedRowKey == spec.Key,
                // The webhook settings are drawn in this row's Manage view (task f8dc67f2).
                WebhookHost = mode == "webhook" ? this : null,
            });
        }
        // Each custom agent is its own identity, polled, and connected by what is filed on it.
        foreach (var group in groups.Where(group => group.RowKey == "custom-agents"))
        {
            var key = $"custom-agents/{group.Label}";
            var status = AstridClient.AgentRowStatus(
                "polling", false, group.Rows.Select(row => (row.Status, row.LastUsedAt)), false, null, now);
            rows.Add(new AgentRowView
            {
                Key = key,
                Label = group.Label,
                Mailbox = group.Rows.Select(row => row.ActsAs).FirstOrDefault(actsAs => actsAs is not null) ?? string.Empty,
                Mode = "polling",
                IsConnected = status.Connected,
                StatusKey = status.StatusKey,
                LastSeen = status.LastSeen,
                Attached = group.Rows,
                IsExpanded = _expandedRowKey == key,
            });
        }
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(row);
        }
    }

    /// <summary>The latest work as any of the row's mailboxes, as web reduces it.</summary>
    private string? LatestWork(IEnumerable<string> mailboxes, string domain) =>
        mailboxes
            .Select(mailbox => _lastWorkedAt.TryGetValue($"{mailbox}@{domain}", out var at) ? at : null)
            .Where(at => !string.IsNullOrEmpty(at))
            .Select(at => at!)
            .Max(StringComparer.Ordinal);

    /// <summary>Which services have a key stored. Never the keys.</summary>
    public ObservableCollection<AgentCredential> Credentials { get; } = [];

    // ── The model behind @astrid (task 810e1876) ─────────────────────────────────────────────
    //
    // The web's selector picks the account's default agent — the one that answers @astrid for
    // My Tasks and private lists — from the agents the server can run. The rows and the choice
    // are the core's answer; this only shows them and sends a choice back.

    private string? _selectedAstridModelId;
    private bool _astridModelsLoaded;

    /// <summary>The agents that could power @astrid, minus Astrid itself.</summary>
    public ObservableCollection<AstridModelOption> AstridModels { get; } = [];

    /// <summary>The chosen agent's id; null leaves the server to pick.</summary>
    public string? SelectedAstridModelId
    {
        get => _selectedAstridModelId;
        private set
        {
            if (Set(ref _selectedAstridModelId, value))
            {
                Raise(nameof(LetsAstridChoose));
            }
        }
    }

    public bool LetsAstridChoose => SelectedAstridModelId is null;

    public bool HasAstridModels => AstridModels.Count > 0;

    /// <summary>Asked, answered, and none: the "add a key or an agent" line.</summary>
    public bool NoAstridModels => _astridModelsLoaded && AstridModels.Count == 0;

    /// <summary>Load the selector. A failure leaves it empty rather than turning the page into an error.</summary>
    public async Task LoadAstridModelAsync(CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(Commands.AstridModel(), cancellationToken);
        if (response.Ok)
        {
            ApplyAstridModel(response.Read<AstridModelChoices>());
        }
    }

    /// <summary>Choose the agent that powers @astrid, or none.</summary>
    public async Task<bool> ChooseAstridModelAsync(string? agentId, CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(Commands.SetAstridModel(agentId), cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.IsStillPending
                ? Messages.NeedsConnection
                : response.Error?.Words;
            return false;
        }
        _session.ErrorMessage = null;
        ApplyAstridModel(response.Read<AstridModelChoices>());
        return true;
    }

    private void ApplyAstridModel(AstridModelChoices? choices)
    {
        AstridModels.Clear();
        foreach (var option in choices?.Options ?? [])
        {
            AstridModels.Add(option);
        }
        SelectedAstridModelId = choices?.Selected;
        _astridModelsLoaded = true;
        Raise(nameof(HasAstridModels));
        Raise(nameof(NoAstridModels));
    }

    // ── Who answers Messages (task b3ac35c9, ADEV-1288) ──────────────────────────────────────
    //
    // Astrid's own row: "Astrid runs it" on a key it holds, or "I run it" on the person's own
    // computer. The server offers the choice by sending a mode for Astrid; without one the row is
    // the model picker alone.

    /// <summary>Astrid's own mailbox, which her Messages mode is stored under.</summary>
    private const string MessagesMailbox = "astrid";

    private MessagesAgent _messagesAgent = MessagesAgent.All[0];

    /// <summary>The agents "I run it" can be answered with (task fca90c96).</summary>
    public IReadOnlyList<MessagesAgent> MessagesAgents => MessagesAgent.All;

    /// <summary>
    /// The one the setup steps are for. Not saved: the command carries it, and that computer
    /// remembers it. A key on screen was made for the last one, so it goes.
    /// </summary>
    public MessagesAgent MessagesAgent
    {
        get => _messagesAgent;
        set
        {
            if (value is not null && Set(ref _messagesAgent, value))
            {
                ForgetComputerCredentials();
                Raise(nameof(ComputerCommand));
            }
        }
    }

    /// <summary>What the person runs on their computer, as web shows it.</summary>
    /// <remarks>
    /// 1.6 is the first version that can answer with Codex; a plain <c>@1</c> could run an older
    /// copy already on the computer (tasks 7800b5ad, 65c53d9a).
    /// </remarks>
    public string ComputerCommand =>
        $"npx --yes --package=@gracefultools/astrid-sdk@1.6 astrid-agent chat --install --harness {MessagesAgent.Harness}";

    private MintedClient? _computerCredentials;
    private bool _isCreatingComputerCredentials;

    /// <summary>
    /// The ID and secret <see cref="ComputerCommand"/> asks for, the once the server shows them
    /// (task 0d73634d). In memory only, until the settings close.
    /// </summary>
    public MintedClient? ComputerCredentials
    {
        get => _computerCredentials;
        private set
        {
            if (Set(ref _computerCredentials, value))
            {
                Raise(nameof(HasComputerCredentials));
                Raise(nameof(OffersComputerCredentials));
            }
        }
    }

    public bool HasComputerCredentials => ComputerCredentials is not null;

    /// <summary>The pair takes the button's place, as on web, so a second press cannot make a second key.</summary>
    public bool OffersComputerCredentials => !HasComputerCredentials;

    public bool CanCreateComputerCredentials => !_isCreatingComputerCredentials;

    /// <summary>
    /// Make the pair, from web's preset for a person's own computer, for the chosen agent.
    /// </summary>
    public async Task<bool> MintComputerCredentialsAsync(CancellationToken cancellationToken = default)
    {
        SetCreatingComputerCredentials(true);
        var agent = MessagesAgent;
        var made = await MintCredentialsAsync("ownComputer", agent.Harness, cancellationToken);
        // Another agent chosen while the server was making it: this pair is not that agent's.
        ComputerCredentials = agent == MessagesAgent ? made : null;
        SetCreatingComputerCredentials(false);
        return HasComputerCredentials;
    }

    private void SetCreatingComputerCredentials(bool creating)
    {
        _isCreatingComputerCredentials = creating;
        Raise(nameof(CanCreateComputerCredentials));
    }

    /// <summary>Forget the pair on screen. Called when the settings close.</summary>
    public void ForgetComputerCredentials() => ComputerCredentials = null;

    private string? _messagesMode;
    private ChatComputerSeen? _computer;
    private bool _computerTested;
    private bool _isTestingComputer;

    public bool OffersMessagesChoice => _messagesMode is not null;

    public bool ComputerAnswers => _messagesMode == "polling";

    public bool AstridAnswers => !ComputerAnswers;

    /// <summary>How fast each choice answers, and whose plan it uses.</summary>
    public string MessagesNoteKey => ComputerAnswers ? "chat.computer.agent_note" : "chat.computer.server_note";

    /// <summary>When a computer last checked in, ISO; null when none has.</summary>
    public string? ComputerLastSeen => _computer?.LastSeenAt;

    public bool HasComputerLastSeen => ComputerLastSeen is not null;

    /// <summary>What the last Test found, as a key; null before one.</summary>
    public string? ComputerTestKey => !_computerTested ? null
        : _computer?.Online == true ? "chat.computer.connected" : "chat.computer.not_seen";

    public bool CanTestComputer => !_isTestingComputer;

    /// <summary>Choose who answers. Shown at once, and put back if the server refuses.</summary>
    public async Task<bool> ChooseMessagesRunnerAsync(bool ownComputer, CancellationToken cancellationToken = default)
    {
        var previous = _messagesMode;
        var mode = ownComputer ? "polling" : "api";
        if (previous is null || previous == mode)
        {
            return true;
        }
        ApplyMessagesMode(mode);
        var response = await _session.Core.CallAsync(
            Commands.SetAgentMode(MessagesMailbox, mode), cancellationToken);
        if (!response.Ok)
        {
            ApplyMessagesMode(previous);
            _session.ErrorMessage = response.IsStillPending
                ? Messages.NeedsConnection
                : response.Error?.Words;
            return false;
        }
        _session.ErrorMessage = null;
        await ReadComputerAsync(cancellationToken);
        return true;
    }

    /// <summary>Ask whether the person's computer has checked in, and say so.</summary>
    public async Task TestComputerAsync(CancellationToken cancellationToken = default)
    {
        SetTestingComputer(true);
        var asked = await ReadComputerAsync(cancellationToken);
        if (asked)
        {
            _computerTested = true;
            RaiseComputer();
        }
        else
        {
            _session.ErrorMessage = Messages.NeedsConnection;
        }
        SetTestingComputer(false);
    }

    private void SetTestingComputer(bool testing)
    {
        _isTestingComputer = testing;
        Raise(nameof(CanTestComputer));
    }

    private void ApplyMessagesMode(string? mode)
    {
        _messagesMode = mode;
        // A result is about the choice it was asked under.
        _computerTested = false;
        Raise(nameof(OffersMessagesChoice));
        Raise(nameof(ComputerAnswers));
        Raise(nameof(AstridAnswers));
        Raise(nameof(MessagesNoteKey));
        RaiseComputer();
    }

    private async Task<bool> ReadComputerAsync(CancellationToken cancellationToken)
    {
        if (!ComputerAnswers)
        {
            return true;
        }
        var response = await _session.Core.CallAsync(Commands.ChatComputer(), cancellationToken);
        if (!response.Ok)
        {
            return false;
        }
        _computer = response.Read<ChatComputerStatus>()?.Computer;
        RaiseComputer();
        return true;
    }

    private void RaiseComputer()
    {
        Raise(nameof(ComputerLastSeen));
        Raise(nameof(HasComputerLastSeen));
        Raise(nameof(ComputerTestKey));
    }

    /// <summary>Load the Agent Hub.</summary>
    /// <remarks>
    /// Separately from the account, because a deployment can be without agents entirely and a
    /// settings screen that failed for that reason would be a screen nobody could use.
    /// </remarks>
    public async Task LoadAgentsAsync(CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(Commands.Agents(), cancellationToken);
        if (!response.Ok)
        {
            return;
        }
        var hub = response.Read<AgentHub>();
        if (hub is null)
        {
            return;
        }
        Agents.Clear();
        foreach (var agent in hub.Agents)
        {
            // The core resolves each row's mode and which modes it may be offered, so no control
            // that shows an agent has to join the server's map or know which agents are locked.
            Agents.Add(agent);
        }
        CopilotConnected = hub.Copilot.Connected;
        Credentials.Clear();
        foreach (var credential in hub.Credentials)
        {
            Credentials.Add(credential);
        }
        _lastWorkedAt = hub.LastWorkedAt;
        RebuildRows();
        var messagesMode = hub.Modes.GetValueOrDefault(MessagesMailbox);
        if (messagesMode != _messagesMode)
        {
            ApplyMessagesMode(messagesMode);
        }
        await ReadComputerAsync(cancellationToken);
    }

    /// <summary>Whether Copilot is connected.</summary>
    public bool CopilotConnected
    {
        get => _copilotConnected;
        private set => Set(ref _copilotConnected, value);
    }

    /// <summary>Start connecting Copilot, or disconnect it.</summary>
    /// <remarks>
    /// Connecting answers with a URL for the browser — the same hand-off as signing in, and for
    /// the same reason. Disconnecting happens here and now.
    /// </remarks>
    public async Task<string?> SetCopilotAsync(bool connect,
        CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(
            connect ? Commands.ConnectCopilot() : Commands.DisconnectCopilot(), cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.Error?.Words;
            return null;
        }
        if (!connect)
        {
            await LoadAgentsAsync(cancellationToken);
            return null;
        }
        return response.Value.TryGetProperty("authorizeUrl", out var url) ? url.GetString() : null;
    }

    /// <summary>Change how one agent runs.</summary>
    public async Task<bool> SetAgentModeAsync(string agent, string mode,
        CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(
            Commands.SetAgentMode(agent, mode), cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.Error?.Words;
            return false;
        }
        await LoadAgentsAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Connect an agent's answer (task 864ff856): "I run it" or "Astrid runs it" is the row's
    /// stored mode, as web's dialog stores it. Nothing is sent when it is already that mode, or
    /// when the hub does not offer it for this row.
    /// </summary>
    public async Task StoreConnectChoiceAsync(AgentRowView row, string mode,
        CancellationToken cancellationToken = default)
    {
        if (row.Mode != mode && row.Modes.Contains(mode) && row.ModeMailbox.Length > 0)
        {
            await SetAgentModeAsync(row.ModeMailbox, mode, cancellationToken);
        }
    }

    /// <summary>Store a key for one service.</summary>
    public async Task<bool> SaveCredentialAsync(string serviceId, string key,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }
        var response = await _session.Core.CallAsync(
            Commands.SaveAgentCredential(serviceId, key.Trim()), cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.IsStillPending
                ? Messages.NeedsConnection
                : response.Error?.Words;
            return false;
        }
        await LoadAgentsAsync(cancellationToken);
        return true;
    }

    // ── The webhook, and the account's own agents ────────────────────────────────────────────

    /// <summary>Where this account's own agent is told about work.</summary>
    public WebhookSettings Webhook
    {
        get => _webhook;
        private set
        {
            Set(ref _webhook, value);
            Raise(nameof(WebhookUrl));
        }
    }

    /// <summary>The URL as it stands, edited before it is saved.</summary>
    public string WebhookUrl
    {
        get => _webhookUrl ?? Webhook.WebhookUrl;
        set => Set(ref _webhookUrl, value);
    }

    /// <summary>
    /// The signing secret, the once the server shows it.
    /// </summary>
    /// <remarks>
    /// It signs every delivery and is never readable again, so it is held here until the screen
    /// that shows it is closed — and never written to the cache, which is a file on disk.
    /// </remarks>
    public string? NewWebhookSecret
    {
        get => _newWebhookSecret;
        private set
        {
            Set(ref _newWebhookSecret, value);
            Raise(nameof(HasNewWebhookSecret));
        }
    }

    /// <summary>Whether there is a secret on screen to be copied.</summary>
    public bool HasNewWebhookSecret => !string.IsNullOrEmpty(NewWebhookSecret);

    /// <summary>What a test delivery did, in the server's own words.</summary>
    public string? WebhookTestResult
    {
        get => _webhookTestResult;
        private set => Set(ref _webhookTestResult, value);
    }

    /// <summary>
    /// The client-credentials pair the webhook server calls back with, the once the server shows
    /// it. In memory only, until the screen closes.
    /// </summary>
    public MintedClient? WebhookCredentials
    {
        get => _webhookCredentials;
        private set
        {
            if (Set(ref _webhookCredentials, value))
            {
                Raise(nameof(HasWebhookCredentials));
            }
        }
    }

    public bool HasWebhookCredentials => WebhookCredentials is not null;

    /// <summary>
    /// Mint the pair the webhook server needs as well as its signing secret. The preset is the
    /// server's: it decides the scopes and the grant, and the body names only the preset and the
    /// agent — the first agent the webhook delivers to, or Claude when none is chosen yet.
    /// </summary>
    public async Task<bool> MintWebhookCredentialsAsync(CancellationToken cancellationToken = default)
    {
        WebhookCredentials = await MintCredentialsAsync(
            "webhookServer", Webhook.Agents.FirstOrDefault() ?? "claude", cancellationToken);
        return HasWebhookCredentials;
    }

    /// <summary>
    /// Mint the access key a catalog entry asks for (task 864ff856): the entry's preset, for the
    /// agent it works as. Null on a failure, which is said on the session's error line.
    /// </summary>
    public async Task<MintedClient?> MintCredentialsAsync(string preset, string agent,
        CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(
            Commands.MintTransportCredentials(preset, agent), cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.IsStillPending
                ? Messages.NeedsConnection
                : response.Error?.Words;
            return null;
        }
        _session.ErrorMessage = null;
        return response.Read<MintedClient>();
    }

    /// <summary>Forget the pair on screen. Called when the settings close.</summary>
    public void ForgetWebhookCredentials() => WebhookCredentials = null;

    /// <summary>
    /// The Copilot cloud agent's access token, the once the server shows it. In memory only,
    /// until the screen closes.
    /// </summary>
    public MintedAccessToken? CopilotToken
    {
        get => _copilotToken;
        private set
        {
            if (Set(ref _copilotToken, value))
            {
                Raise(nameof(HasCopilotToken));
            }
        }
    }

    public bool HasCopilotToken => CopilotToken is not null;

    /// <summary>
    /// Mint the token the Copilot cloud agent acts as this account with.
    /// </summary>
    /// <remarks>
    /// Read and write, because an agent that cannot write cannot finish a task. No expiry, because
    /// nothing here renews one: an expiring token would stop the agent one day with no way back
    /// except minting another, and the token is revocable from the connections panel in the
    /// meantime. The description is sent unlocalised on purpose — it is the label every client
    /// shows for this credential, so a German reader and an English one should see the same row.
    /// </remarks>
    public async Task<bool> MintCopilotTokenAsync(CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(
            Commands.MintAccessToken(["read", "write"], description: "Copilot cloud agent",
                agent: "copilot"),
            cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.IsStillPending
                ? Messages.NeedsConnection
                : response.Error?.Words;
            return false;
        }
        CopilotToken = response.Read<MintedAccessToken>();
        _session.ErrorMessage = null;
        return HasCopilotToken;
    }

    /// <summary>Forget the token on screen. Called when the settings close.</summary>
    public void ForgetCopilotToken() => CopilotToken = null;

    /// <summary>The agents this account has registered of its own.</summary>
    public ObservableCollection<CustomAgent> CustomAgents { get; } = [];

    private bool _knowsCustomAgents;

    /// <summary>
    /// Whether "I run it" may be an agent of the user's own (task 72241d08): the core has a name for
    /// that kind, and the server said which ones they have. When it could not, the steps are shown as
    /// for the shared one rather than offering to make a second.
    /// </summary>
    public bool OffersOwnAgent(string mailbox) =>
        _knowsCustomAgents && AstridClient.IsPersonalAgentKind(mailbox);

    /// <summary>The user's own agent of this kind, when they have one.</summary>
    public CustomAgent? OwnAgent(string kind) => CustomAgents.FirstOrDefault(agent => agent.Kind == kind);

    /// <summary>
    /// "Just mine": register an agent of this kind. Its secret is not shown, because the steps sign
    /// the tool in as the user. Null on a failure, which is <see cref="ErrorMessage"/>.
    /// </summary>
    public async Task<CustomAgent?> CreateOwnAgentAsync(string kind, CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(Commands.RegisterPersonalAgent(kind), cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.IsStillPending
                ? Messages.NeedsConnection
                : response.Error?.Words;
            return null;
        }
        _session.ErrorMessage = null;
        var made = response.Value.TryGetProperty("agent", out var agent)
            ? System.Text.Json.JsonSerializer.Deserialize<CustomAgent>(agent)
            : null;
        await LoadWebhookAsync(cancellationToken);
        return made;
    }

    /// <summary>What the last change failed with, for a dialog that covers the page's own line.</summary>
    public string? ErrorMessage => _session.ErrorMessage;

    /// <summary>Load the webhook settings and the registered agents.</summary>
    /// <remarks>
    /// Both are things a deployment can be without, so a failure here leaves the rest of the hub
    /// drawn rather than turning the screen into an error.
    /// </remarks>
    public async Task LoadWebhookAsync(CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(Commands.WebhookSettings(), cancellationToken);
        if (response.Ok && response.Read<WebhookSettings>() is { } settings)
        {
            _webhookUrl = null;
            Webhook = settings;
        }

        var agents = await _session.Core.CallAsync(Commands.CustomAgents(), cancellationToken);
        _knowsCustomAgents = agents.Ok;
        if (agents.Ok)
        {
            CustomAgents.Clear();
            foreach (var agent in agents.ReadArray<CustomAgent>())
            {
                CustomAgents.Add(agent);
            }
        }
    }

    /// <summary>Save where deliveries go.</summary>
    public async Task<bool> SaveWebhookAsync(bool regenerateSecret = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(WebhookUrl))
        {
            return false;
        }
        var response = await _session.Core.CallAsync(
            Commands.SaveWebhook(WebhookUrl.Trim(), Webhook.Enabled, Webhook.Events,
                Webhook.Agents, regenerateSecret),
            cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.IsStillPending
                ? Messages.NeedsConnection
                : response.Error?.Words;
            return false;
        }
        // Shown once. Kept in memory only, and only until the screen goes.
        NewWebhookSecret = response.Value.TryGetProperty("secret", out var secret)
            ? secret.GetString()
            : null;
        await LoadWebhookAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteWebhookAsync(CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(Commands.DeleteWebhook(), cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.Error?.Words;
            return false;
        }
        NewWebhookSecret = null;
        await LoadWebhookAsync(cancellationToken);
        return true;
    }

    /// <summary>Fire a test delivery.</summary>
    public async Task TestWebhookAsync(CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(Commands.TestWebhook(), cancellationToken);
        WebhookTestResult = response.Ok
            ? Messages.WebhookSent
            : response.Error?.Words ?? Messages.WebhookNotSent;
    }

    /// <summary>
    /// Register an agent of this account's own, and hand back the pair it signs in with. Null on a
    /// failure, which is <see cref="ErrorMessage"/>.
    /// </summary>
    public async Task<MintedClient?> RegisterAgentAsync(string name,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }
        var response = await _session.Core.CallAsync(
            Commands.RegisterCustomAgent(name.Trim()), cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.Error?.Words;
            return null;
        }
        await LoadWebhookAsync(cancellationToken);
        // The credentials come back once, under `oauth` (task 2f501aa8). Handing them straight back
        // is the only chance anything has to show them.
        return response.Value.TryGetProperty("oauth", out var oauth)
            ? System.Text.Json.JsonSerializer.Deserialize<MintedClient>(oauth)
            : null;
    }

    public async Task<bool> DeleteAgentAsync(string agentId,
        CancellationToken cancellationToken = default)
    {
        var response = await _session.Core.CallAsync(
            Commands.DeleteCustomAgent(agentId), cancellationToken);
        if (!response.Ok)
        {
            _session.ErrorMessage = response.Error?.Words;
            return false;
        }
        await LoadWebhookAsync(cancellationToken);
        return true;
    }
}

/// <summary>
/// One agent row of Agents &amp; Connections (task b0693462), as the core answered for it. Words
/// are keys; the view says them in the reader's language.
/// </summary>
public sealed record AgentRowView
{
    public string Key { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    /// <summary>The address the row shows and answers as in its mode — the core's <c>agentIdentity</c>.</summary>
    public string Mailbox { get; init; } = string.Empty;

    /// <summary>The row's mode: <c>api</c>, <c>polling</c>, <c>webhook</c> or <c>off</c>.</summary>
    public string Mode { get; init; } = "off";

    /// <summary>The mailbox a mode change is sent for (Codex's is <c>openai</c>); empty for a custom agent.</summary>
    public string ModeMailbox { get; init; } = string.Empty;

    /// <summary>The modes the Manage view's chooser offers; empty when there is nothing to choose.</summary>
    public IReadOnlyList<string> Modes { get; init; } = [];

    public bool IsConnected { get; init; }

    /// <summary><c>agents.status.connected</c> or <c>agents.status.not_connected</c>, from the core.</summary>
    public string StatusKey { get; init; } = "agents.status.not_connected";

    /// <summary>ISO instant of the latest use, or null when never seen.</summary>
    public string? LastSeen { get; init; }

    /// <summary>The service a pasted key is saved for; null for Copilot (GitHub sign-in) and custom agents.</summary>
    public string? ServiceId { get; init; }

    public bool KeyConfigured { get; init; }

    /// <summary>The connections filed on this row by the core's <c>agentSection</c>.</summary>
    public IReadOnlyList<Connection> Attached { get; init; } = [];

    /// <summary>Whether the row's Manage view is open.</summary>
    public bool IsExpanded { get; init; }

    public bool TakesKey => ServiceId is not null;

    /// <summary>
    /// The key box is drawn in api mode only, where Astrid runs it on that key — as web's Manage
    /// view draws its editor (task f8dc67f2). Section 3 names the key and opens this row.
    /// </summary>
    public bool ShowsKeyBox => TakesKey && Mode == "api";

    /// <summary>
    /// The page's webhook settings, set only on a row in webhook mode, whose Manage view draws them
    /// (task f8dc67f2). A data template cannot reach the page, so the row carries it.
    /// </summary>
    public AgentSettingsViewModel? WebhookHost { get; init; }

    public bool ShowsWebhook => WebhookHost is not null;

    public bool HasModes => Modes.Count > 0;

    /// <summary>The identity the polling queue answers to: the one "I run it" connects (task 864ff856).</summary>
    public string PollMailbox { get; init; } = string.Empty;

    /// <summary>Whether "Astrid runs it" may be offered: the hub allows the row's api mode.</summary>
    public bool AstridCanRun => Modes.Contains("api");

    /// <summary>A built-in agent's row, which Connect opens the catalog flow for; a custom agent has none.</summary>
    public bool HasConnectFlow => PollMailbox.Length > 0;

    /// <summary>One action per row: Connect when not connected, Manage when connected.</summary>
    public string ActionKey => IsConnected ? "agents.manage" : "agents.connect";

    /// <summary>How it is connected, in words: who runs it.</summary>
    public string HowKey => $"agents.how.{Mode}";
}

/// <summary>One provider key under section 3 (task f8dc67f2). Never the key itself.</summary>
public sealed record ProviderKeyRow
{
    public string ServiceId { get; init; } = string.Empty;

    /// <summary>The service's name, as the hub gives it.</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>The agent row it runs, by label; null when no row runs on this service.</summary>
    public string? UsedBy { get; init; }

    /// <summary>The agent row Manage opens; null when there is none to open.</summary>
    public string? RowKey { get; init; }

    public bool HasAgent => RowKey is not null;
}
