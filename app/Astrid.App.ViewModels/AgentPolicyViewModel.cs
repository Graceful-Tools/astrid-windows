using System.Text.Json;
using System.Text.Json.Nodes;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// A list's agent policy, as list settings draws it (task 995db69f): the core's <c>agentPolicy</c>
/// section, the list's own layer.
/// </summary>
/// <remarks>
/// <para>
/// Read with <c>getListOrchestrationPolicy</c> (cached, so it draws offline) and written with
/// <c>setListOrchestrationPolicy</c> (astrid-core ADEV-593; online only, and refused for an agent
/// or a reader). Which preset the effective values show is the core's answer (<c>preset_of</c>),
/// and what a preset sets the nine values to is applied by the core (<c>with_preset</c>), so this
/// side never knows what "ask first" means. What it does is edit one key of the list's override
/// and send the override back whole, the way the route takes it.
/// </para>
/// <para>
/// A field the list does not set shows what it inherits, which is the effective value. A field it
/// does set offers "Follows the project" without a value: what the field would fall back to is the
/// project's layer over the default, and resolving that is the core's rule, not this side's.
/// </para>
/// <para>
/// Task 67378cb6 adds the list layer's routing ("Unassigned Ready tasks go to", the core's
/// <c>agentRows</c> for the agents offered) and escalation ("Questions go to"), and the "In effect
/// on this list" summary of the effective policy. The project's own layer is not drawn: which
/// preset it shows and what its unset fields fall back to are core answers the read does not carry.
/// </para>
/// </remarks>
public sealed class AgentPolicyViewModel : ObservableObject
{
    /// <summary>
    /// The nine autonomy fields, in the order the editor draws them, each with its label's key:
    /// astrid-core's <c>rows::list_settings::AGENT_POLICY_ACTIONS</c>, held to it by
    /// <c>crates/astrid-ffi/tests/agent_policy_contract.rs</c>. The two migration halves are
    /// <c>autonomy.migrate.additive</c> and <c>.destructive</c> on the wire.
    /// </summary>
    public static readonly IReadOnlyList<(string Id, string LabelKey)> Actions =
    [
        ("merge", "list_settings.agent_policy.action.merge"),
        ("deploy", "list_settings.agent_policy.action.deploy"),
        ("migrateAdditive", "list_settings.agent_policy.action.migrate_additive"),
        ("migrateDestructive", "list_settings.agent_policy.action.migrate_destructive"),
        ("release", "list_settings.agent_policy.action.release"),
        ("spend", "list_settings.agent_policy.action.spend"),
        ("promoteIdea", "list_settings.agent_policy.action.promote_idea"),
        ("experimentStart", "list_settings.agent_policy.action.experiment_start"),
        ("experimentStop", "list_settings.agent_policy.action.experiment_stop"),
    ];

    /// <summary>The presets that can be picked, in web's order; <c>custom</c> is only ever an answer.</summary>
    private static readonly string[] Presets = ["person", "ask", "own"];

    /// <summary>The three answers an action can have (<c>astrid_rules::orchestration::Autonomy</c>).</summary>
    private static readonly string[] Answers = ["allowed", "ask", "never"];

    /// <summary>The <see cref="AgentPolicyChoice.Field"/> of the Autonomy picker's choices.</summary>
    public const string PresetField = "preset";

    /// <summary>The <see cref="AgentPolicyChoice.Field"/> of "Unassigned Ready tasks go to" (task 67378cb6).</summary>
    public const string RoutingField = "routing";

    /// <summary>The <see cref="AgentPolicyChoice.Field"/> of "Questions go to" (task 67378cb6).</summary>
    public const string EscalationField = "escalation";

    /// <summary>
    /// Routing's "Any agent": <c>assignTo: null</c> on the wire, a value that overrides what the
    /// project says. Only an absent key inherits, which is a choice's <c>null</c>.
    /// </summary>
    public const string AnyAgent = "*";

    /// <summary>
    /// An escalation to named people, which this side shows (by name) when the list stores one but
    /// does not offer: web offers each member, and the member list here does not say who is an agent.
    /// </summary>
    public const string People = "people";

    private readonly IAstridCore _core;
    private ListOrchestrationPolicy? _policy;
    private string? _listId;
    private string? _errorMessage;
    private bool _saving;

    public AgentPolicyViewModel(IAstridCore core) => _core = core;

    /// <summary>The policy as last read, which "How ideas are judged" draws too (task e45ff066).</summary>
    public ListOrchestrationPolicy? Policy => _policy;

    /// <summary>Whether there is a policy to draw: the server's, or the cache's offline.</summary>
    public bool IsLoaded => _policy is not null;

    /// <summary>The server's answer for the list's layer, and no save already on its way.</summary>
    public bool CanEdit => _policy?.CanEdit.List == true && !_saving;

    /// <summary>The Autonomy picker's choices; <c>custom</c> is there only when it is the answer.</summary>
    public IReadOnlyList<AgentPolicyChoice> PresetChoices { get; private set; } = [];

    public AgentPolicyChoice? SelectedPreset { get; private set; }

    /// <summary>The nine actions, each with its choices and the one showing.</summary>
    public IReadOnlyList<AgentPolicyRow> Rows { get; private set; } = [];

    /// <summary>"Unassigned Ready tasks go to": the list layer's <c>routing.assignTo</c> (task 67378cb6).</summary>
    public AgentPolicyRow? Routing { get; private set; }

    /// <summary>"Questions go to": the list layer's <c>escalation</c> (task 67378cb6).</summary>
    public AgentPolicyRow? Escalation { get; private set; }

    /// <summary>
    /// "In effect on this list" (task 67378cb6): routing, the nine actions and escalation, as the
    /// server resolved them, in web's order.
    /// </summary>
    public IReadOnlyList<AgentPolicyLine> EffectiveLines { get; private set; } = [];

    /// <summary>
    /// The list's members' names by user id, so a people escalation is said by name. Set by list
    /// settings before the policy is read.
    /// </summary>
    public IReadOnlyDictionary<string, string> MemberNames { get; set; } = new Dictionary<string, string>();

    /// <summary>Why the last save did not land, in the core's words; null when it did.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => Set(ref _errorMessage, value);
    }

    /// <summary>Read the list's policy. One that cannot be read draws nothing, and says nothing.</summary>
    public async Task LoadForListAsync(string listId, CancellationToken cancellationToken = default)
    {
        _listId = listId;
        ErrorMessage = null;
        var response = await _core.CallAsync(Commands.GetListOrchestrationPolicy(listId), cancellationToken);
        Show(response.Ok ? response.Read<ListOrchestrationPolicy>() : null);
    }

    /// <summary>
    /// Apply a preset: the list's override as it stands, with the preset's name for the core to
    /// write over its nine values. Choosing what already shows sends nothing.
    /// </summary>
    public Task<bool> ChoosePresetAsync(string preset, CancellationToken cancellationToken = default) =>
        _policy?.Preset == preset
            ? Task.FromResult(true)
            : SaveAsync(policy => Commands.SetListOrchestrationPolicy(policy.ListId, Override(policy.List), preset),
                cancellationToken);

    /// <summary>
    /// Set one field on the list's layer — an action, <see cref="RoutingField"/> or
    /// <see cref="EscalationField"/> — or (<paramref name="value"/> null) let it follow the project
    /// again. Every other key of the override goes back as it was.
    /// </summary>
    public Task<bool> ChooseAsync(string field, string? value, CancellationToken cancellationToken = default)
    {
        if (_policy is { } current && Current(current.List, field) == value)
        {
            return Task.FromResult(true);
        }
        return SaveAsync(policy => Commands.SetListOrchestrationPolicy(
            policy.ListId, Override(Edit(policy.List, field, value))), cancellationToken);
    }

    /// <summary>What a field's picker shows as chosen on a layer: null where the layer does not say.</summary>
    private static string? Current(JsonElement? layer, string field) => field switch
    {
        RoutingField => ReadRouting(layer) is (true, var assignTo) ? assignTo ?? AnyAgent : null,
        EscalationField => ReadEscalation(layer)?.To,
        _ => Read(layer, field),
    };

    /// <summary>The list's override with one field set, or removed when <paramref name="value"/> is null.</summary>
    private static JsonObject Edit(JsonElement? layer, string field, string? value) => field switch
    {
        RoutingField => Edited(layer, ["routing", "assignTo"], value is null,
            value is null or AnyAgent ? null : JsonValue.Create(value)),
        EscalationField => Edited(layer, ["escalation"], value is null,
            value is null ? null : new JsonObject { ["to"] = value }),
        _ => Edited(layer, ["autonomy", .. PathOf(field)], value is null,
            value is null ? null : JsonValue.Create(value)),
    };

    private async Task<bool> SaveAsync(Func<ListOrchestrationPolicy, object> command, CancellationToken cancellationToken)
    {
        if (_policy is not { } policy || !CanEdit)
        {
            return false;
        }
        _saving = true;
        Raise(nameof(CanEdit));
        try
        {
            var response = await _core.CallAsync(command(policy), cancellationToken);
            if (!response.Ok || response.Read<ListOrchestrationPolicy>() is not { } saved)
            {
                ErrorMessage = response.Error?.Message;
                // Redraw what was showing, so a picker the reader moved goes back.
                Show(policy);
                return false;
            }
            ErrorMessage = null;
            Show(saved);
            return true;
        }
        finally
        {
            _saving = false;
            Raise(nameof(CanEdit));
        }
    }

    private void Show(ListOrchestrationPolicy? policy)
    {
        _policy = policy;
        if (policy is null)
        {
            PresetChoices = [];
            SelectedPreset = null;
            Rows = [];
            Routing = null;
            Escalation = null;
            EffectiveLines = [];
        }
        else
        {
            var offered = Presets.Contains(policy.Preset) ? Presets : [.. Presets, policy.Preset];
            PresetChoices = offered
                .Select(preset => new AgentPolicyChoice(PresetField, preset,
                    $"list_settings.agent_policy.preset.{preset}", null, preset == policy.Preset))
                .ToList();
            SelectedPreset = PresetChoices.First(choice => choice.IsSelected);
            Rows = Actions.Select(action => RowFor(policy, action.Id, action.LabelKey)).ToList();
            var agents = AgentMailboxes();
            Routing = RoutingRow(policy, agents);
            Escalation = EscalationRow(policy);
            EffectiveLines = LinesFor(policy, agents);
        }
        Raise(nameof(IsLoaded));
        Raise(nameof(CanEdit));
        Raise(nameof(PresetChoices));
        Raise(nameof(SelectedPreset));
        Raise(nameof(Rows));
        Raise(nameof(Routing));
        Raise(nameof(Escalation));
        Raise(nameof(EffectiveLines));
    }

    private const string RoutingLabel = "list_settings.agent_policy.routing.label";
    private const string AnyAgentKey = "list_settings.agent_policy.routing.any_agent";
    private const string EscalationLabel = "list_settings.agent_policy.escalation.label";

    /// <summary>
    /// The account's agents, by the mailbox the queue answers to, with each one's name: the core's
    /// <c>agentRows</c> (the Agents &amp; Connections rows), so this side keeps no list of agents.
    /// </summary>
    private static IReadOnlyList<(string Mailbox, string Label)> AgentMailboxes() =>
        AstridClient.AgentRows()
            .Where(row => row.PollMailbox.Length > 0)
            .Select(row => (row.PollMailbox, row.Label.Length > 0 ? row.Label : row.PollMailbox))
            .DistinctBy(agent => agent.PollMailbox)
            .ToList();

    private static string AgentLabel(IReadOnlyList<(string Mailbox, string Label)> agents, string mailbox) =>
        agents.Where(agent => agent.Mailbox == mailbox).Select(agent => agent.Label).FirstOrDefault() ?? mailbox;

    private static AgentPolicyRow RoutingRow(ListOrchestrationPolicy policy,
        IReadOnlyList<(string Mailbox, string Label)> agents)
    {
        var own = Current(policy.List, RoutingField);
        var inherited = ReadRouting(policy.Effective).AssignTo;
        var choices = new List<AgentPolicyChoice>
        {
            own is null
                ? new AgentPolicyChoice(RoutingField, null, "list_settings.agent_policy.inherit",
                    inherited is null ? AnyAgentKey : null, true, inherited is null ? null : AgentLabel(agents, inherited))
                : new AgentPolicyChoice(RoutingField, null, "list_settings.agent_policy.follows_project", null, false),
            new AgentPolicyChoice(RoutingField, AnyAgent, AnyAgentKey, null, own == AnyAgent),
        };
        var offered = agents.Select(agent => agent.Mailbox).ToList();
        if (own is { } stored && stored != AnyAgent && !offered.Contains(stored))
        {
            offered.Add(stored);
        }
        choices.AddRange(offered.Select(mailbox =>
            new AgentPolicyChoice(RoutingField, mailbox, string.Empty, null, mailbox == own, AgentLabel(agents, mailbox))));
        return new AgentPolicyRow(RoutingField, RoutingLabel, choices, choices.First(choice => choice.IsSelected), policy.CanEdit.List);
    }

    private AgentPolicyRow EscalationRow(ListOrchestrationPolicy policy)
    {
        var own = ReadEscalation(policy.List);
        var inherited = ReadEscalation(policy.Effective);
        var choices = new List<AgentPolicyChoice>
        {
            own is null
                ? new AgentPolicyChoice(EscalationField, null, "list_settings.agent_policy.inherit",
                    EscalationKey(inherited?.To), true, PeopleText(inherited))
                : new AgentPolicyChoice(EscalationField, null, "list_settings.agent_policy.follows_project", null, false),
            new AgentPolicyChoice(EscalationField, "listOwner", EscalationKey("listOwner")!, null, own?.To == "listOwner"),
            new AgentPolicyChoice(EscalationField, "taskCreator", EscalationKey("taskCreator")!, null, own?.To == "taskCreator"),
        };
        if (own?.To == People)
        {
            choices.Add(new AgentPolicyChoice(EscalationField, People, string.Empty, null, true, PeopleText(own)));
        }
        var selected = choices.FirstOrDefault(choice => choice.IsSelected) ?? choices[0];
        return new AgentPolicyRow(EscalationField, EscalationLabel, choices, selected, policy.CanEdit.List);
    }

    private IReadOnlyList<AgentPolicyLine> LinesFor(ListOrchestrationPolicy policy,
        IReadOnlyList<(string Mailbox, string Label)> agents)
    {
        var assignTo = ReadRouting(policy.Effective).AssignTo;
        var escalation = ReadEscalation(policy.Effective);
        var lines = new List<AgentPolicyLine>
        {
            assignTo is null
                ? new AgentPolicyLine(RoutingLabel, AnyAgentKey, null)
                : new AgentPolicyLine(RoutingLabel, null, AgentLabel(agents, assignTo)),
        };
        lines.AddRange(Actions.Select(action =>
            new AgentPolicyLine(action.LabelKey, Read(policy.Effective, action.Id) is { } answer ? AnswerKey(answer) : null, null)));
        lines.Add(new AgentPolicyLine(EscalationLabel, EscalationKey(escalation?.To), PeopleText(escalation)));
        return lines;
    }

    /// <summary>A people escalation's names; null for any other, whose word is a key.</summary>
    private string? PeopleText((string To, IReadOnlyList<string> UserIds)? escalation) =>
        escalation is { To: People } people ? Names(people.UserIds) : null;

    private static string? EscalationKey(string? to) => to switch
    {
        "listOwner" => "list_settings.agent_policy.escalation.list_owner",
        "taskCreator" => "list_settings.agent_policy.escalation.task_creator",
        _ => null,
    };

    /// <summary>People by name, in their order; an id the member list does not hold is said as it is.</summary>
    private string Names(IReadOnlyList<string> userIds) =>
        string.Join(", ", userIds.Select(id => MemberNames.TryGetValue(id, out var name) ? name : id));

    /// <summary>
    /// A layer's <c>routing.assignTo</c>: whether the key is there at all (absent inherits), and
    /// its value (null is any agent).
    /// </summary>
    private static (bool Present, string? AssignTo) ReadRouting(JsonElement? layer)
    {
        if (layer is not { ValueKind: JsonValueKind.Object } node
            || !node.TryGetProperty("routing", out var routing)
            || routing.ValueKind != JsonValueKind.Object
            || !routing.TryGetProperty("assignTo", out var assignTo))
        {
            return (false, null);
        }
        return (true, assignTo.ValueKind == JsonValueKind.String ? assignTo.GetString() : null);
    }

    /// <summary>A layer's <c>escalation</c>: who, and for <c>people</c> their ids; null where it does not say.</summary>
    private static (string To, IReadOnlyList<string> UserIds)? ReadEscalation(JsonElement? layer)
    {
        if (layer is not { ValueKind: JsonValueKind.Object } node
            || !node.TryGetProperty("escalation", out var escalation)
            || escalation.ValueKind != JsonValueKind.Object
            || !escalation.TryGetProperty("to", out var to)
            || to.ValueKind != JsonValueKind.String)
        {
            return null;
        }
        var ids = escalation.TryGetProperty("userIds", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.String).Select(id => id.GetString()!).ToList()
            : [];
        return (to.GetString()!, ids);
    }

    private static AgentPolicyRow RowFor(ListOrchestrationPolicy policy, string id, string labelKey)
    {
        var own = Read(policy.List, id);
        var follow = own is null && Read(policy.Effective, id) is { } inherited
            ? new AgentPolicyChoice(id, null, "list_settings.agent_policy.inherit", AnswerKey(inherited), own is null)
            : new AgentPolicyChoice(id, null, "list_settings.agent_policy.follows_project", null, own is null);
        var choices = new List<AgentPolicyChoice> { follow };
        choices.AddRange(Answers.Select(answer => new AgentPolicyChoice(id, answer, AnswerKey(answer), null, answer == own)));
        return new AgentPolicyRow(id, labelKey, choices, choices.First(choice => choice.IsSelected), policy.CanEdit.List);
    }

    private static string AnswerKey(string answer) => $"list_settings.agent_policy.autonomy.{answer}";

    /// <summary>Where an action lives under <c>autonomy</c>: its own key, or a half of <c>migrate</c>.</summary>
    private static string[] PathOf(string actionId) => actionId switch
    {
        "migrateAdditive" => ["migrate", "additive"],
        "migrateDestructive" => ["migrate", "destructive"],
        _ => [actionId],
    };

    /// <summary>An action's value in a policy layer, or null where the layer does not say.</summary>
    private static string? Read(JsonElement? layer, string actionId)
    {
        if (layer is not { ValueKind: JsonValueKind.Object } node
            || !node.TryGetProperty("autonomy", out var at))
        {
            return null;
        }
        foreach (var step in PathOf(actionId))
        {
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(step, out at))
            {
                return null;
            }
        }
        return at.ValueKind == JsonValueKind.String ? at.GetString() : null;
    }

    /// <summary>
    /// The list's override with the key at <paramref name="path"/> set to <paramref name="value"/>
    /// (which may be JSON null: routing's "any agent"), or removed. An object left empty by a
    /// removal is dropped, so a field that follows is simply not there.
    /// </summary>
    private static JsonObject Edited(JsonElement? layer, string[] path, bool remove, JsonNode? value)
    {
        var root = layer is { ValueKind: JsonValueKind.Object } element
            ? JsonNode.Parse(element.GetRawText())!.AsObject()
            : new JsonObject();
        var parents = new List<JsonObject> { root };
        var at = root;
        var keys = path[..^1];
        foreach (var step in keys)
        {
            if (at[step] is not JsonObject next)
            {
                next = new JsonObject();
                at[step] = next;
            }
            at = next;
            parents.Add(at);
        }
        if (remove)
        {
            at.Remove(path[^1]);
        }
        else
        {
            at[path[^1]] = value;
        }
        for (var depth = keys.Length - 1; depth >= 0; depth--)
        {
            if (parents[depth + 1].Count == 0)
            {
                parents[depth].Remove(keys[depth]);
            }
        }
        return root;
    }

    /// <summary>What is sent as <c>policy</c>: null for an override with nothing in it, which clears it.</summary>
    private static JsonElement? Override(JsonElement? layer) =>
        layer is { ValueKind: JsonValueKind.Object } element && element.EnumerateObject().Any() ? element : null;

    private static JsonElement? Override(JsonObject edited) =>
        edited.Count == 0 ? null : JsonSerializer.SerializeToElement(edited);
}

/// <summary>
/// One choice in an agent-policy picker. <see cref="TitleKey"/> is the label's catalog key;
/// <see cref="ValueKey"/>, when present, is the key of the word that fills its placeholder
/// ("Inherited (Never)"). <see cref="Value"/> null is "follow the layer below". <see cref="ValueText"/>
/// is a name rather than a word — an agent, or people — said as it is, inside the label when there
/// is one ("Inherited (Claude)") and alone when <see cref="TitleKey"/> is empty (task 67378cb6).
/// </summary>
public sealed record AgentPolicyChoice(string Field, string? Value, string TitleKey, string? ValueKey, bool IsSelected,
    string? ValueText = null);

/// <summary>
/// One line of "In effect on this list" (task 67378cb6): a label's key and its value, as a key
/// (<see cref="ValueKey"/>) or a name (<see cref="ValueText"/>). Drawn as <c>line</c>, "{label}: {value}".
/// </summary>
public sealed record AgentPolicyLine(string LabelKey, string? ValueKey, string? ValueText);

/// <summary>
/// One of the nine actions, its choices, the one showing, and whether the list's layer may be
/// edited (carried on the row, because a row's template cannot reach the view model).
/// </summary>
public sealed record AgentPolicyRow(string Id, string LabelKey, IReadOnlyList<AgentPolicyChoice> Choices,
    AgentPolicyChoice Selected, bool CanEdit);
