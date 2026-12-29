using System.Collections.ObjectModel;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>Where a connection flow stands.</summary>
public enum ConnectionFlowStage
{
    /// <summary>Connect an agent: "I run it" or "Astrid runs it".</summary>
    Choose,
    /// <summary>Connect an agent, I run it: just mine, or the one everyone shares (task 72241d08).</summary>
    Whose,
    /// <summary>Add: the flat, searchable list.</summary>
    Pick,
    /// <summary>Add, for a tool that can work as the user or an agent: which.</summary>
    WorksAs,
    /// <summary>One entry's steps, its snippet, and whatever it mints or stores.</summary>
    Steps,
    /// <summary>Connect an agent, Astrid runs it: the provider key.</summary>
    Key,
}

/// <summary>One step as drawn: its number, the core's text, and whether it is the test.</summary>
public sealed record ConnectionStepView(int Number, string Text, bool IsTest);

/// <summary>
/// Connect an agent and Add a connection (task 864ff856; astrid-web DESIGN_SYSTEM.md → Agents &amp;
/// Connections screen, and web's <c>ConnectionFlows.tsx</c>, which this follows). Both are drawn
/// from the core's <c>connectionCatalog</c>: which tools are offered, their steps, the test and the
/// snippet are the core's data, so a tool needs no code here. What is left here is which stage is
/// showing and rendering a snippet descriptor into text, which the core leaves to each platform.
/// </summary>
/// <remarks>
/// It sends nothing. The choice of mode, a key and a minted credential go through
/// <see cref="AgentSettingsViewModel"/>, which already owns those commands; this says which to send.
/// </remarks>
public sealed class ConnectionFlowViewModel : ObservableObject
{
    private readonly IReadOnlyList<ConnectionCatalogEntry> _catalog;
    private readonly string _origin;
    private readonly string _domain;
    private readonly string _wordmark;
    private readonly string? _direction;
    private readonly ConnectionFlowStage _firstStage;

    private ConnectionFlowStage _stage;
    private string _query = string.Empty;
    private ConnectionCatalogEntry? _current;
    private string? _worksAs;
    private string? _keyServiceId;
    private string? _chosenMode;
    private string? _ownAgentName;

    private ConnectionFlowViewModel(IReadOnlyList<ConnectionCatalogEntry> catalog, string origin, string domain,
        string wordmark, string? direction, ConnectionFlowStage firstStage)
    {
        _catalog = catalog;
        _origin = origin.TrimEnd('/');
        _domain = domain;
        _wordmark = wordmark;
        _direction = direction;
        _firstStage = firstStage;
        _stage = firstStage;
    }

    /// <summary>Connect an agent from its row.</summary>
    /// <param name="pollMailbox">The identity its queue answers to: the one "I run it" connects.</param>
    /// <param name="serviceId">The provider whose key backs "Astrid runs it"; null for a GitHub sign-in.</param>
    /// <param name="astridCanRun">False for a harness only the user runs: "Astrid runs it" is not offered.</param>
    /// <param name="offersOwn">Whether "I run it" may be the user's own agent (task 72241d08).</param>
    /// <param name="ownAgentName">Their own agent of this kind, when they have one: nothing is asked.</param>
    public static ConnectionFlowViewModel ForAgent(IReadOnlyList<ConnectionCatalogEntry> catalog, string label,
        string pollMailbox, string? serviceId, bool astridCanRun, string origin, string domain, string wordmark,
        bool offersOwn = false, string? ownAgentName = null) =>
        new(catalog, origin, domain, wordmark, null, ConnectionFlowStage.Choose)
        {
            AgentLabel = label,
            AgentMailbox = pollMailbox,
            AgentServiceId = serviceId,
            AstridCanRun = astridCanRun,
            OffersOwn = offersOwn,
            _ownAgentName = ownAgentName,
        };

    /// <summary>Add a connection under "Can access" (<c>inbound</c>) or "can access" (<c>outbound</c>).</summary>
    public static ConnectionFlowViewModel ForAdd(IReadOnlyList<ConnectionCatalogEntry> catalog, string direction,
        string origin, string domain, string wordmark)
    {
        var flow = new ConnectionFlowViewModel(catalog, origin, domain, wordmark, direction, ConnectionFlowStage.Pick);
        flow.Refilter();
        return flow;
    }

    public ConnectionFlowStage Stage
    {
        get => _stage;
        private set
        {
            if (Set(ref _stage, value))
            {
                Raise(nameof(IsChoose));
                Raise(nameof(IsWhose));
                Raise(nameof(IsPick));
                Raise(nameof(IsWorksAs));
                Raise(nameof(IsSteps));
                Raise(nameof(IsKey));
                Raise(nameof(CanGoBack));
            }
        }
    }

    public bool IsChoose => Stage == ConnectionFlowStage.Choose;
    public bool IsWhose => Stage == ConnectionFlowStage.Whose;
    public bool IsPick => Stage == ConnectionFlowStage.Pick;
    public bool IsWorksAs => Stage == ConnectionFlowStage.WorksAs;
    public bool IsSteps => Stage == ConnectionFlowStage.Steps;
    public bool IsKey => Stage == ConnectionFlowStage.Key;
    public bool CanGoBack => Stage != _firstStage;

    /// <summary>True for Add; false for Connect an agent.</summary>
    public bool IsAdd => _direction is not null;

    /// <summary><c>inbound</c> or <c>outbound</c> for Add; null for Connect an agent.</summary>
    public string? Direction => _direction;

    public string AgentLabel { get; private init; } = string.Empty;
    public string AgentMailbox { get; private init; } = string.Empty;
    public string AgentAddress => $"{AgentMailbox}@{_domain}";
    public string? AgentServiceId { get; private init; }
    public bool AstridCanRun { get; private init; }
    public bool OffersOwn { get; private init; }

    /// <summary>The user's own agent was made in this flow, so it is on no list yet.</summary>
    public bool IsNewOwnAgent { get; private set; }

    /// <summary>The mode the choice stores on the agent's row: <c>polling</c> or <c>api</c>; null until chosen.</summary>
    public string? ChosenMode
    {
        get => _chosenMode;
        private set => Set(ref _chosenMode, value);
    }

    // ── Pick ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>The search box. Matches the name and the description, as web's picker does.</summary>
    public string Query
    {
        get => _query;
        set
        {
            if (Set(ref _query, value ?? string.Empty))
            {
                Refilter();
            }
        }
    }

    /// <summary>The entries for this direction that match, in the core's order.</summary>
    public ObservableCollection<ConnectionCatalogEntry> Listed { get; } = [];

    /// <summary>"Something else", last: a script, a server, a custom agent or your own app. Inbound only.</summary>
    public ObservableCollection<ConnectionCatalogEntry> Elsewhere { get; } = [];

    public bool HasElsewhere => Elsewhere.Count > 0;

    /// <summary>Nothing matches the search: the empty-result line.</summary>
    public bool IsEmptyResult => Listed.Count == 0 && Elsewhere.Count == 0;

    private void Refilter()
    {
        if (_direction is null)
        {
            return;
        }
        var needle = _query.Trim();
        bool Matches(ConnectionCatalogEntry entry) =>
            needle.Length == 0
            || $"{entry.Name} {entry.Description}".Contains(needle, StringComparison.OrdinalIgnoreCase);
        var matching = _catalog.Where(entry => entry.Direction == _direction && Matches(entry)).ToList();
        Replace(Listed, matching.Where(entry => !entry.SomethingElse));
        Replace(Elsewhere, _direction == "inbound" ? matching.Where(entry => entry.SomethingElse) : []);
        Raise(nameof(HasElsewhere));
        Raise(nameof(IsEmptyResult));
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    /// <summary>Open one entry: its works-as question when it has one, else its steps.</summary>
    public void Pick(string entryId)
    {
        var entry = _catalog.FirstOrDefault(candidate => candidate.Id == entryId);
        if (entry is null)
        {
            return;
        }
        var agents = AgentsOf(entry);
        // Works as me or as an agent: asked only when the tool can be either, or one of several
        // agents. A single fixed identity needs no question.
        var asks = entry.Direction == "inbound" && (entry.WorksAs.User ? agents.Count > 0 : agents.Count > 1);
        Show(entry, entry.WorksAs.User ? null : agents.FirstOrDefault());
        if (asks)
        {
            Stage = ConnectionFlowStage.WorksAs;
        }
    }

    /// <summary>The agents the current entry can work as.</summary>
    public IReadOnlyList<string> WorksAsAgents => _current is null ? [] : AgentsOf(_current);

    /// <summary>Whether the current entry can work as the user.</summary>
    public bool WorksAsUser => _current?.WorksAs.User == true;

    /// <summary>The works-as answer: an agent's mailbox, or null for the user.</summary>
    public void ChooseWorksAs(string? mailbox)
    {
        if (_current is not null)
        {
            Show(_current, mailbox);
        }
    }

    /// <summary>The agent address shown for the works-as question.</summary>
    public string AddressOf(string mailbox) => $"{mailbox}@{_domain}";

    /// <summary><c>custom</c> stands for "an agent you build", not a mailbox.</summary>
    private static List<string> AgentsOf(ConnectionCatalogEntry entry) =>
        entry.WorksAs.Agents.Where(mailbox => mailbox != "custom").ToList();

    // ── Choose ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// "I run it": whose agent it is when that is still open, else the steps. One set of steps serves
    /// both, as on web: a tool that asks as <c>claude</c> gets its owner's own Claude's work first.
    /// </summary>
    public void ChooseSelf()
    {
        ChosenMode = "polling";
        if (OffersOwn && _ownAgentName is null)
        {
            Stage = ConnectionFlowStage.Whose;
        }
        else
        {
            ShowSelfSteps();
        }
    }

    /// <summary>"Just mine", once the agent is registered: the steps, working as it (task 72241d08).</summary>
    public void ChooseMine(string agentName)
    {
        _ownAgentName = agentName;
        IsNewOwnAgent = true;
        ShowSelfSteps();
    }

    /// <summary>The agent everyone shares: the steps, working as its address.</summary>
    public void ChooseShared() => ShowSelfSteps();

    /// <summary>The sign-in entry that works as this agent, and its steps.</summary>
    private void ShowSelfSteps()
    {
        var entry = _catalog.FirstOrDefault(candidate =>
            candidate.Direction == "inbound"
            && candidate.Method == "sign-in"
            && candidate.WorksAs.Agents.Contains(AgentMailbox));
        if (entry is null)
        {
            Show(null, AgentMailbox);
        }
        else
        {
            Show(entry, AgentMailbox);
        }
    }

    /// <summary>"Astrid runs it": the provider key, under that provider's catalog steps.</summary>
    public void ChooseAstrid()
    {
        if (!AstridCanRun)
        {
            return;
        }
        ChosenMode = "api";
        var entry = _catalog.FirstOrDefault(candidate =>
            candidate.Method == "provider-key" && (candidate.Service ?? candidate.Id) == AgentServiceId);
        Show(entry, null);
        KeyServiceId = AgentServiceId;
        Stage = ConnectionFlowStage.Key;
    }

    /// <summary>"I run it" for an agent the catalog has no entry for.</summary>
    public bool HasNoSteps => Stage == ConnectionFlowStage.Steps && _current is null;

    public void Back()
    {
        Show(null, null);
        ChosenMode = null;
        Stage = _firstStage;
    }

    // ── Steps ─────────────────────────────────────────────────────────────────────────────────

    public ConnectionCatalogEntry? Current
    {
        get => _current;
        private set
        {
            if (Set(ref _current, value))
            {
                Raise(nameof(Title));
                Raise(nameof(WorksAsAgents));
                Raise(nameof(WorksAsUser));
            }
        }
    }

    /// <summary>The open entry's name, or null when none is open.</summary>
    public string? Title => _current?.Name;

    public IReadOnlyList<ConnectionStepView> Steps { get; private set; } = [];

    /// <summary>
    /// The address the connection works as, or the name of the user's own agent; null when it works
    /// as the user.
    /// </summary>
    public string? WorksAsAddress => _worksAs is null ? null : _ownAgentName ?? AddressOf(_worksAs);

    /// <summary>The text to paste on the tool's side, or null when there is none to give here.</summary>
    public string? Snippet { get; private set; }

    public bool HasSnippet => Snippet is not null;

    /// <summary>The service a pasted key is saved under, or null when this entry takes none.</summary>
    public string? KeyServiceId
    {
        get => _keyServiceId;
        private set
        {
            if (Set(ref _keyServiceId, value))
            {
                Raise(nameof(TakesKey));
            }
        }
    }

    public bool TakesKey => KeyServiceId is not null;

    /// <summary>The <c>mintTransportCredentials</c> preset for an access-key entry, or null.</summary>
    /// <remarks>A custom agent mints its own pair when it is registered, so it has no button here.</remarks>
    public string? MintPreset =>
        _current is { Method: "access-key", Credential: { } credential } && _current.Id != "custom-agent"
            ? credential.Preset
            : null;

    public bool Mints => MintPreset is not null;

    /// <summary>The agent a minted key is for: the one chosen, else the entry's first, else Claude.</summary>
    public string MintMailbox =>
        _worksAs ?? (_current is null ? null : AgentsOf(_current).FirstOrDefault()) ?? "claude";

    private void Show(ConnectionCatalogEntry? entry, string? worksAs)
    {
        Current = entry;
        _worksAs = worksAs;
        Steps = entry?.Steps.Select((step, index) => new ConnectionStepView(index + 1, step.Text, step.Kind == "test"))
            .ToList() ?? [];
        Snippet = entry?.Snippet is { } snippet ? Render(snippet, worksAs) : null;
        KeyServiceId = entry?.Method == "provider-key" ? entry.Service ?? entry.Id : null;
        if (entry is not null || worksAs is not null)
        {
            Stage = ConnectionFlowStage.Steps;
        }
        Raise(nameof(Steps));
        Raise(nameof(Snippet));
        Raise(nameof(HasSnippet));
        Raise(nameof(WorksAsAddress));
        Raise(nameof(MintPreset));
        Raise(nameof(Mints));
        Raise(nameof(MintMailbox));
        Raise(nameof(HasNoSteps));
    }

    /// <summary>
    /// A snippet descriptor into text, as web's <c>renderSnippet</c> does — rendering is per
    /// platform by the core's design. The MCP server is named for the brand's wordmark.
    /// </summary>
    private string? Render(ConnectionSnippet snippet, string? mailbox)
    {
        var name = _wordmark.ToLowerInvariant();
        var mcp = $"{_origin}/mcp";
        return snippet.Kind switch
        {
            "mcpUrl" => mcp,
            "loopConnect" => snippet.Harness switch
            {
                "claude-code" => $"claude mcp add --transport http {name} {mcp}",
                "copilot" => $"copilot mcp add --transport http {name} {mcp}",
                "codex" => $"codex mcp add {name} --url {mcp}\ncodex mcp login {name}",
                "muse" => $"muse mcp add {name} --url {mcp}\nmuse mcp login {name}",
                _ => null,
            },
            // {mailbox} is the agent the snippet is for, Claude when none is chosen (the core's
            // catalog contract). The GitHub Actions queue-gate workflow is one (ADEV-465).
            "template" => snippet.Text?
                .Replace("{origin}", _origin, StringComparison.Ordinal)
                .Replace("{mailbox}", mailbox ?? "claude", StringComparison.Ordinal),
            "literal" => snippet.Text,
            _ => null,
        };
    }
}
