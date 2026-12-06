using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// "How ideas are judged", as list settings draws it (task e45ff066): the core's <c>ideas</c>
/// section, the project's <c>tradeoff</c> layer.
/// </summary>
/// <remarks>
/// <para>
/// Read from <c>getListOrchestrationPolicy</c> — the same answer the agent policy draws, so it is
/// handed over rather than asked for twice — and written with <c>setProjectTradeoff</c> (astrid-core
/// ADEV-590; online only, refused for an agent or a reader). The core writes only the
/// <c>tradeoff</c> key, so this side sends the trade-off override whole and nothing else.
/// </para>
/// <para>
/// What an unset field falls back to is the server's resolved policy (<c>effective.tradeoff</c>),
/// never a default held here. The switch states an empty policy, and the server's answer then
/// carries every default. Where the list states a trade-off of its own, the list's effective policy
/// is not the project's fallback, so no value is claimed for Default.
/// </para>
/// </remarks>
public sealed class IdeasViewModel : ObservableObject
{
    /// <summary>
    /// The seven thresholds, in the order astrid-core's <c>rows::list_settings::IDEAS_KEYS</c> lists
    /// their words (the order <c>TradeoffOverride</c> declares them), each with where it lives in
    /// the override and whether it is a probability (0–1) rather than a level.
    /// </summary>
    public static readonly IReadOnlyList<(string Id, string[] Path, string LabelKey, bool IsProbability)> Fields =
    [
        ("riskReviewAt", ["risk", "reviewAt"], "list_settings.ideas.risk_review_at", false),
        ("riskRefuseAt", ["risk", "refuseAt"], "list_settings.ideas.risk_refuse_at", false),
        ("guardrailReview", ["guardrail", "reviewAtBreachProbability"], "list_settings.ideas.guardrail_review_at", true),
        ("guardrailRefuse", ["guardrail", "refuseAtBreachProbability"], "list_settings.ideas.guardrail_refuse_at", true),
        ("confidenceBelow", ["experimentFirst", "confidenceBelow"], "list_settings.ideas.confidence_below", false),
        ("experimentRiskAtLeast", ["experimentFirst", "riskAtLeast"], "list_settings.ideas.experiment_risk_at_least", false),
        ("minConfidenceToAct", ["minConfidenceToAct"], "list_settings.ideas.min_confidence_to_act", false),
    ];

    /// <summary><c>astrid_rules::tradeoff::Level</c>; each word is the catalog's key of the same name.</summary>
    private static readonly string[] Levels = ["low", "medium", "high"];

    /// <summary>The breach probabilities offered, web's <c>PROBABILITY_CHOICES</c>; a stored other value joins them.</summary>
    private static readonly double[] Probabilities = [0.05, 0.1, 0.25, 0.5, 0.75, 0.9];

    private readonly IAstridCore _core;
    private string? _projectId;
    private JsonElement? _override;
    private JsonElement? _resolved;
    private bool _canEditProject;
    private bool _loaded;
    private bool _saving;
    private IReadOnlyList<Goal> _goals = [];
    private string? _errorMessage;

    public IdeasViewModel(IAstridCore core) => _core = core;

    /// <summary>Whether there is a project's policy to draw.</summary>
    public bool IsLoaded => _loaded;

    /// <summary>Whether the project states a trade-off policy: the switch.</summary>
    public bool IsStated => _override is not null;

    /// <summary>The server's answer for the project's layer, and no save already on its way.</summary>
    public bool CanEdit => _loaded && _canEditProject && !_saving;

    /// <summary>The seven thresholds while a policy is stated; none otherwise.</summary>
    public IReadOnlyList<IdeasRow> Rows { get; private set; } = [];

    /// <summary>The project's goals in priority order, while a policy is stated and there are two to order.</summary>
    public IReadOnlyList<IdeasGoal> Goals { get; private set; } = [];

    /// <summary>Whether the goal order is drawn: a policy is stated and there are goals to order.</summary>
    public bool ShowsGoalOrder => Goals.Count > 0;

    /// <summary>Whether the project ranks its goals itself, so Use the default order has something to undo.</summary>
    public bool IsGoalOrderRanked => GoalOrder(_override) is not null;

    /// <summary>Why the last save did not land, in the core's words; null when it did.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => Set(ref _errorMessage, value);
    }

    /// <summary>A probability as the reader's culture writes a percentage.</summary>
    public static string Percent(double value) => value.ToString("P0", CultureInfo.CurrentCulture);

    /// <summary>
    /// Draw from the list's policy and the project's goals. A list in no project, or a policy that
    /// could not be read, draws nothing.
    /// </summary>
    public void Adopt(ListOrchestrationPolicy? policy, IReadOnlyList<Goal> goals)
    {
        _goals = goals;
        ErrorMessage = null;
        if (policy is not { ProjectId: { Length: > 0 } projectId })
        {
            _loaded = false;
            _projectId = null;
            _override = null;
            _resolved = null;
            _canEditProject = false;
        }
        else
        {
            _loaded = true;
            _projectId = projectId;
            _canEditProject = policy.CanEdit.Project;
            _override = policy.ProjectTradeoff;
            _resolved = Tradeoff(policy.List) is null ? Tradeoff(policy.Effective) : null;
        }
        Redraw();
    }

    /// <summary>State a policy (an empty one, which takes every default), or switch it off.</summary>
    public Task<bool> SetStatedAsync(bool stated, CancellationToken cancellationToken = default) =>
        stated == IsStated && CanEdit
            ? Task.FromResult(true)
            : SaveAsync(stated ? (_override ?? JsonSerializer.SerializeToElement(new JsonObject())) : null,
                cancellationToken);

    /// <summary>
    /// Set one threshold, or (<paramref name="value"/> null) let it take the default again. A level
    /// is its name; a probability is written in invariant digits.
    /// </summary>
    public Task<bool> ChooseAsync(string fieldId, string? value, CancellationToken cancellationToken = default)
    {
        var field = Fields.FirstOrDefault(f => f.Id == fieldId);
        if (field.Id is null || !IsStated)
        {
            return Task.FromResult(false);
        }
        if (Read(_override, field.Path) == value)
        {
            return Task.FromResult(true);
        }
        JsonNode? node = value is null ? null
            : field.IsProbability ? JsonValue.Create(double.Parse(value, CultureInfo.InvariantCulture))
            : JsonValue.Create(value);
        return SaveAsync(Edited(_override, field.Path, node), cancellationToken);
    }

    /// <summary>Move a goal one place up (<c>-1</c>) or down (<c>1</c>), writing the whole order.</summary>
    public Task<bool> MoveGoalAsync(string goalId, int by, CancellationToken cancellationToken = default)
    {
        var ids = Goals.Select(goal => goal.Id).ToList();
        var index = ids.IndexOf(goalId);
        var target = index + by;
        if (index < 0 || target < 0 || target >= ids.Count)
        {
            return Task.FromResult(false);
        }
        (ids[index], ids[target]) = (ids[target], ids[index]);
        return SaveAsync(Edited(_override, ["goalOrder"], new JsonArray([.. ids.Select(id => JsonValue.Create(id))])),
            cancellationToken);
    }

    /// <summary>Use the default order: the project no longer ranks its goals itself.</summary>
    public Task<bool> ResetGoalOrderAsync(CancellationToken cancellationToken = default) =>
        IsGoalOrderRanked ? SaveAsync(Edited(_override, ["goalOrder"], null), cancellationToken) : Task.FromResult(true);

    private async Task<bool> SaveAsync(JsonElement? tradeoff, CancellationToken cancellationToken)
    {
        if (_projectId is not { } projectId || !CanEdit)
        {
            return false;
        }
        _saving = true;
        Raise(nameof(CanEdit));
        try
        {
            var response = await _core.CallAsync(Commands.SetProjectTradeoff(projectId, tradeoff), cancellationToken);
            if (!response.Ok || response.Read<ProjectOrchestrationPolicy>() is not { } saved)
            {
                ErrorMessage = response.Error?.Message;
                // Redraw what was showing, so a picker the reader moved goes back.
                Redraw();
                return false;
            }
            ErrorMessage = null;
            _override = Tradeoff(saved.Project);
            _resolved = Tradeoff(saved.Effective);
            _canEditProject = saved.CanEdit;
            Redraw();
            return true;
        }
        finally
        {
            _saving = false;
            Raise(nameof(CanEdit));
            RedrawRowsEnabled();
        }
    }

    private void Redraw()
    {
        Rows = IsStated ? Fields.Select(RowFor).ToList() : [];
        Goals = IsStated ? OrderedGoals() : [];
        Raise(nameof(IsLoaded));
        Raise(nameof(IsStated));
        Raise(nameof(CanEdit));
        Raise(nameof(Rows));
        Raise(nameof(Goals));
        Raise(nameof(ShowsGoalOrder));
        Raise(nameof(IsGoalOrderRanked));
    }

    /// <summary>A row carries CanEdit for its template, so it is redrawn when a save starts or ends.</summary>
    private void RedrawRowsEnabled()
    {
        if (Rows.Count > 0 && Rows[0].CanEdit != CanEdit)
        {
            Redraw();
        }
    }

    private IdeasRow RowFor((string Id, string[] Path, string LabelKey, bool IsProbability) field)
    {
        var own = Read(_override, field.Path);
        var fallback = Read(_resolved, field.Path);
        var choices = new List<IdeasChoice>
        {
            field.IsProbability
                ? new IdeasChoice(field.Id, null, "list_settings.ideas.default", null,
                    fallback is null ? null : Percent(Number(fallback)), own is null)
                : new IdeasChoice(field.Id, null, "list_settings.ideas.default", fallback, null, own is null),
        };
        if (field.IsProbability)
        {
            var offered = Probabilities.ToList();
            if (own is not null && !offered.Contains(Number(own)))
            {
                offered.Add(Number(own));
                offered.Sort();
            }
            choices.AddRange(offered.Select(p =>
            {
                var value = p.ToString(CultureInfo.InvariantCulture);
                return new IdeasChoice(field.Id, value, null, null, Percent(p), own is not null && Number(own) == p);
            }));
        }
        else
        {
            choices.AddRange(Levels.Select(level => new IdeasChoice(field.Id, level, level, null, null, level == own)));
        }
        return new IdeasRow(field.Id, field.LabelKey, choices, choices.First(choice => choice.IsSelected), CanEdit);
    }

    private IReadOnlyList<IdeasGoal> OrderedGoals()
    {
        if (_goals.Count < 2)
        {
            return [];
        }
        var ranked = GoalOrder(_override) ?? GoalOrder(_resolved) ?? [];
        var ordered = ranked.SelectMany(id => _goals.Where(goal => goal.Id == id))
            .Concat(_goals.Where(goal => !ranked.Contains(goal.Id)))
            .ToList();
        return ordered
            .Select((goal, index) => new IdeasGoal(goal.Id, goal.Statement, index + 1,
                CanEdit && index > 0, CanEdit && index < ordered.Count - 1))
            .ToList();
    }

    private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);

    /// <summary>A layer's <c>tradeoff</c> key, when it is an object.</summary>
    private static JsonElement? Tradeoff(JsonElement? layer) =>
        layer is { ValueKind: JsonValueKind.Object } node
        && node.TryGetProperty("tradeoff", out var tradeoff)
        && tradeoff.ValueKind == JsonValueKind.Object
            ? tradeoff
            : null;

    private static IReadOnlyList<string>? GoalOrder(JsonElement? tradeoff) =>
        tradeoff is { ValueKind: JsonValueKind.Object } node
        && node.TryGetProperty("goalOrder", out var order)
        && order.ValueKind == JsonValueKind.Array
            ? order.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.String).Select(id => id.GetString()!).ToList()
            : null;

    /// <summary>A field's value in a trade-off object, as a level's name or a probability's invariant digits.</summary>
    private static string? Read(JsonElement? tradeoff, string[] path)
    {
        if (tradeoff is not { ValueKind: JsonValueKind.Object } at)
        {
            return null;
        }
        foreach (var step in path)
        {
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(step, out at))
            {
                return null;
            }
        }
        return at.ValueKind switch
        {
            JsonValueKind.String => at.GetString(),
            JsonValueKind.Number => at.GetDouble().ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    /// <summary>
    /// The trade-off override with one field set, or removed when <paramref name="value"/> is null.
    /// A group left empty by a removal is dropped. The override itself stays, even empty: an empty
    /// trade-off is a stated one.
    /// </summary>
    private static JsonElement Edited(JsonElement? tradeoff, string[] path, JsonNode? value)
    {
        var root = tradeoff is { ValueKind: JsonValueKind.Object } element
            ? JsonNode.Parse(element.GetRawText())!.AsObject()
            : new JsonObject();
        var parent = root;
        foreach (var step in path[..^1])
        {
            if (parent[step] is not JsonObject next)
            {
                next = new JsonObject();
                parent[step] = next;
            }
            parent = next;
        }
        if (value is null)
        {
            parent.Remove(path[^1]);
            if (path.Length > 1 && parent.Count == 0)
            {
                root.Remove(path[0]);
            }
        }
        else
        {
            parent[path[^1]] = value;
        }
        return JsonSerializer.SerializeToElement(root);
    }
}

/// <summary>
/// One choice in a threshold picker. <see cref="TitleKey"/> is the label's catalog key ("Default
/// ({0})", or a level's own word); the placeholder, or a label with no key, is filled by
/// <see cref="ValueKey"/>'s word or <see cref="ValueText"/>. <see cref="Value"/> null is "take the default".
/// </summary>
public sealed record IdeasChoice(string Field, string? Value, string? TitleKey, string? ValueKey, string? ValueText,
    bool IsSelected);

/// <summary>One threshold, its choices, the one showing, and whether the project's layer may be edited.</summary>
public sealed record IdeasRow(string Id, string LabelKey, IReadOnlyList<IdeasChoice> Choices, IdeasChoice Selected,
    bool CanEdit);

/// <summary>One goal in the priority order: its place (from 1) and whether it can move.</summary>
public sealed record IdeasGoal(string Id, string Statement, int Position, bool CanMoveUp, bool CanMoveDown);
