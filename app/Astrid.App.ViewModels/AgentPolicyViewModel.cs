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
    /// Set one action on the list's layer, or (<paramref name="value"/> null) let it follow the
    /// project again. Every other key of the override goes back as it was.
    /// </summary>
    public Task<bool> ChooseAsync(string actionId, string? value, CancellationToken cancellationToken = default)
    {
        if (_policy is { } current && Read(current.List, actionId) == value)
        {
            return Task.FromResult(true);
        }
        return SaveAsync(policy => Commands.SetListOrchestrationPolicy(
            policy.ListId, Override(Edited(policy.List, actionId, value))), cancellationToken);
    }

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
        }
        Raise(nameof(IsLoaded));
        Raise(nameof(CanEdit));
        Raise(nameof(PresetChoices));
        Raise(nameof(SelectedPreset));
        Raise(nameof(Rows));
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
    /// The list's override with one action set, or removed when <paramref name="value"/> is null.
    /// An object left empty by a removal is dropped, so a field that follows is simply not there.
    /// </summary>
    private static JsonObject Edited(JsonElement? layer, string actionId, string? value)
    {
        var root = layer is { ValueKind: JsonValueKind.Object } element
            ? JsonNode.Parse(element.GetRawText())!.AsObject()
            : new JsonObject();
        var path = PathOf(actionId);
        var parents = new List<JsonObject> { root };
        var at = root;
        foreach (var step in new[] { "autonomy" }.Concat(path[..^1]))
        {
            if (at[step] is not JsonObject next)
            {
                next = new JsonObject();
                at[step] = next;
            }
            at = next;
            parents.Add(at);
        }
        if (value is null)
        {
            at.Remove(path[^1]);
        }
        else
        {
            at[path[^1]] = value;
        }
        var keys = new[] { "autonomy" }.Concat(path[..^1]).ToArray();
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
/// ("Inherited (Never)"). <see cref="Value"/> null is "follow the layer below".
/// </summary>
public sealed record AgentPolicyChoice(string Field, string? Value, string TitleKey, string? ValueKey, bool IsSelected);

/// <summary>
/// One of the nine actions, its choices, the one showing, and whether the list's layer may be
/// edited (carried on the row, because a row's template cannot reach the view model).
/// </summary>
public sealed record AgentPolicyRow(string Id, string LabelKey, IReadOnlyList<AgentPolicyChoice> Choices,
    AgentPolicyChoice Selected, bool CanEdit);
