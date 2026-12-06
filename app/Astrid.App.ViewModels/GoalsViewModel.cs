using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// An enforced guardrail's limit as the goals editor holds it (task c77aec67): where the number is
/// read from, <c>&lt;=</c> (at most) or <c>&gt;=</c> (at least), and the threshold.
/// </summary>
public sealed record MetricLimit(MetricSource? Source, string Op, double? Threshold);

/// <summary>
/// A board's goals and guardrails, for the compact control above a board (task ec11e539).
/// </summary>
/// <remarks>
/// <para>
/// Web ADEV-179 and core ADEV-187: what a project is for and what it must not do, read by every
/// person and agent working on it. The core caches the answer and journals the write through the
/// Outbox when offline; this holds what it answered and nothing it worked out itself.
/// </para>
/// <para>
/// One class for both boards, because they show the same thing: a list's board asks
/// <c>getListGoals</c> (the board that list is on), a project board asks <c>getProjectGoals</c>.
/// Editing is offered on the server's <see cref="CanEdit"/> and writes the whole value, the way
/// the route takes it.
/// </para>
/// </remarks>
public sealed class GoalsViewModel : ObservableObject
{
    private readonly IAstridCore _core;
    private ProjectGoals _value = new();
    private string? _errorMessage;

    /// <summary>The list these were opened from, which a save then writes through; null for a project.</summary>
    private string? _listId;

    public GoalsViewModel(IAstridCore core) => _core = core;

    /// <summary>The board these belong to; null for a list on no board, or before a load.</summary>
    public string? ProjectId => _value.ProjectId;

    /// <summary>The list these were opened from; null when opened on a project.</summary>
    public string? ListId => _listId;

    public IReadOnlyList<Goal> Goals => _value.Goals;

    public IReadOnlyList<Guardrail> Guardrails => _value.Guardrails;

    /// <summary>Whether there is anything to draw. Both lists empty draws nothing at all.</summary>
    public bool HasAny => Goals.Count > 0 || Guardrails.Count > 0;

    /// <summary>
    /// The server's answer: an owner or admin, and not an agent. Opened from a list, that is enough
    /// even for a list in no project — the server makes its goals-only project on the first save
    /// (web ADEV-476, task a2174b80). Opened on a project, there has to be one.
    /// </summary>
    public bool CanEdit => _value.CanEdit && (_listId is not null || _value.ProjectId is not null);

    /// <summary>Whether the control is drawn: something to read, or an owner who can add the first.</summary>
    public bool IsShown => HasAny || CanEdit;

    /// <summary>Why the last save did not land, in the core's words; null when it did.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => Set(ref _errorMessage, value);
    }

    /// <summary>The goals of the board a list is on. A save then writes through the list.</summary>
    public Task LoadForListAsync(string listId, CancellationToken cancellationToken = default)
    {
        _listId = listId;
        return LoadAsync(Commands.GetListGoals(listId), cancellationToken);
    }

    /// <summary>A board's own goals.</summary>
    public Task LoadForProjectAsync(string projectId, CancellationToken cancellationToken = default)
    {
        _listId = null;
        return LoadAsync(Commands.GetProjectGoals(projectId), cancellationToken);
    }

    /// <summary>Forget the last board, for a list that has none.</summary>
    public void Clear()
    {
        _listId = null;
        Show(new ProjectGoals());
    }

    /// <summary>
    /// A goal as the editor sends it: what was typed, plus what the editor does not show carried
    /// over from the goal it edits (task a2174b80). The write replaces goals whole, so a target date
    /// left out is a target date erased. A new row (<paramref name="from"/> null) carries nothing.
    /// </summary>
    public static GoalDraft Draft(Goal? from, string statement, string? measure, string? target, string? current) =>
        Draft(from, statement, measure, target, current, from?.TargetDate, from?.Metric?.Source);

    /// <summary>
    /// A goal as the editor sends it once it draws the target date and the metric source too (task
    /// c77aec67, core ADEV-595 — web's <c>ProjectGoalsEditor</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A plain-number target also sets the metric's target, and which way is better is the core's
    /// answer from the target against the reading — never asked, never worked out here. Words stay
    /// prose. A target left as it arrived leaves the metric as the server sent it, so a number set on
    /// web is not cleared by a save from here.
    /// </para>
    /// <para>
    /// A source with only one half typed is left out until both are there, as web's editor does.
    /// </para>
    /// </remarks>
    public static GoalDraft Draft(Goal? from, string statement, string? measure, string? target, string? current,
        string? targetDate, MetricSource? source)
    {
        var metric = from?.Metric;
        if (target != from?.Target)
        {
            if (Number(target) is { } number)
            {
                metric = (metric ?? new GoalMetric()) with
                {
                    Target = number,
                    Direction = AstridClient.GoalDirection(number, metric?.Current, metric?.Direction),
                };
            }
            else if (metric?.Target is not null)
            {
                metric = metric with { Target = null };
            }
        }
        var complete = Complete(source);
        if (complete != metric?.Source)
        {
            metric = complete is not null
                ? (metric ?? new GoalMetric()) with { Source = complete }
                : metric is null ? null : metric with { Source = null };
        }
        return new GoalDraft(from?.Id, statement, measure, target, current,
            string.IsNullOrWhiteSpace(targetDate) ? null : targetDate, metric);
    }

    /// <summary>
    /// A guardrail as the editor sends it, keeping the program check it does not show while the
    /// guardrail stays enforced (task a2174b80). Turned back to stated, the check goes, as on web.
    /// </summary>
    public static GuardrailDraft Draft(Guardrail? from, string statement, string kind) =>
        new(from?.Id, statement, kind, kind == "enforced" ? from?.Check : null);

    /// <summary>
    /// A guardrail with its limit drawn (task c77aec67): enforced and linked to a source, its check
    /// is a metric check — the source, at most or at least, and the threshold. What the editor does
    /// not show of an existing metric check (its unit, the server's reading) rides along.
    /// </summary>
    /// <remarks>
    /// A limit is both halves or neither, as web's parser has it: no threshold sends no operator, for
    /// a source that answers a state. With no complete source a policy check is kept, and a metric
    /// check goes, since a metric check with no source is one the server refuses.
    /// </remarks>
    public static GuardrailDraft Draft(Guardrail? from, string statement, string kind, MetricLimit limit)
    {
        if (kind != "enforced")
        {
            return Draft(from, statement, kind);
        }
        var existing = from?.Check is { ValueKind: JsonValueKind.Object } check ? check : (JsonElement?)null;
        var isMetric = existing is { } value && TypeOf(value) == "metric";
        if (Complete(limit.Source) is not { } source)
        {
            return new(from?.Id, statement, kind, isMetric ? null : existing);
        }
        var node = isMetric && JsonNode.Parse(existing!.Value.GetRawText()) is JsonObject kept ? kept : new JsonObject();
        node["type"] = "metric";
        node["source"] = new JsonObject { ["connectorId"] = source.ConnectorId, ["metricKey"] = source.MetricKey };
        if (limit.Threshold is { } threshold)
        {
            node["op"] = limit.Op;
            node["threshold"] = threshold;
        }
        else
        {
            node.Remove("op");
            node.Remove("threshold");
        }
        return new(from?.Id, statement, kind, JsonSerializer.SerializeToElement(node));
    }

    /// <summary>An enforced guardrail's metric limit as the editor draws it; null for any other check.</summary>
    public static MetricLimit? LimitOf(Guardrail guardrail)
    {
        if (guardrail.Check is not { ValueKind: JsonValueKind.Object } check || TypeOf(check) != "metric")
        {
            return null;
        }
        MetricSource? source = null;
        if (check.TryGetProperty("source", out var raw) && raw.ValueKind == JsonValueKind.Object)
        {
            source = new MetricSource(Text(raw, "connectorId") ?? string.Empty, Text(raw, "metricKey") ?? string.Empty);
        }
        double? threshold = check.TryGetProperty("threshold", out var t) && t.ValueKind == JsonValueKind.Number
            ? t.GetDouble()
            : null;
        return new MetricLimit(source, Text(check, "op") ?? "<=", threshold);
    }

    /// <summary>The target-date picker's value for a stored <c>YYYY-MM-DD</c>; null for none or anything else.</summary>
    public static DateTimeOffset? DateOf(string? targetDate) =>
        DateOnly.TryParseExact(targetDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
            : null;

    /// <summary>The picked day as the server stores it, <c>YYYY-MM-DD</c>, in the day the person picked.</summary>
    public static string? DateText(DateTimeOffset? picked) =>
        picked?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The project's metric connectors, which a goal or a guardrail limit is read from.</summary>
    public IReadOnlyList<Connector> MetricConnectors
    {
        get => _metricConnectors;
        private set => Set(ref _metricConnectors, value);
    }

    private IReadOnlyList<Connector> _metricConnectors = [];

    /// <summary>
    /// Read what a source can be picked from, when the editor opens (task c77aec67). A list in no
    /// project has nothing to read; a refused read offers nothing. Connecting a new service is list
    /// settings' Connected services, not this editor.
    /// </summary>
    public async Task LoadSourcesAsync(CancellationToken cancellationToken = default)
    {
        if (_value.ProjectId is not { } projectId)
        {
            MetricConnectors = [];
            return;
        }
        var response = await _core.CallAsync(Commands.GetProjectConnectors(projectId), cancellationToken);
        MetricConnectors = (response.Ok ? response.Read<ProjectConnectors>()?.Connectors : null)?
            .Where(connector => connector.Kind == "metric")
            .ToList() ?? [];
    }

    /// <summary>A plain number, as web's <c>Number(raw)</c> reads one; null for words or nothing.</summary>
    private static double? Number(string? raw) =>
        !string.IsNullOrWhiteSpace(raw)
        && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
        && double.IsFinite(n)
            ? n
            : null;

    /// <summary>A source with both halves typed, trimmed; null otherwise.</summary>
    private static MetricSource? Complete(MetricSource? source) =>
        source is { } s && !string.IsNullOrWhiteSpace(s.ConnectorId) && !string.IsNullOrWhiteSpace(s.MetricKey)
            ? new MetricSource(s.ConnectorId.Trim(), s.MetricKey.Trim())
            : null;

    private static string? TypeOf(JsonElement check) => Text(check, "type");

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>
    /// Replace the board's goals and guardrails with these, and draw what the server echoes.
    /// </summary>
    /// <remarks>
    /// A refusal (not an owner, a limit, a duplicate id) leaves what was on screen and says why;
    /// nothing is drawn as saved that the server did not take.
    /// </remarks>
    public async Task<bool> SaveAsync(IReadOnlyList<GoalDraft> goals, IReadOnlyList<GuardrailDraft> guardrails,
        CancellationToken cancellationToken = default)
    {
        object command;
        if (_listId is { } listId)
        {
            // From a list the server edits whichever project the list is in, or makes one.
            command = Commands.SetListGoals(listId, goals, guardrails);
        }
        else if (_value.ProjectId is { } projectId)
        {
            command = Commands.SetProjectGoals(projectId, goals, guardrails);
        }
        else
        {
            return false;
        }
        var response = await _core.CallAsync(command, cancellationToken);
        if (!response.Ok)
        {
            ErrorMessage = response.Error?.Message;
            return false;
        }
        ErrorMessage = null;
        // A project's echo carries no list id; keep the one this was opened on.
        Show((response.Read<ProjectGoals>() ?? new ProjectGoals()) with { ListId = _value.ListId ?? _listId });
        return true;
    }

    private async Task LoadAsync(object command, CancellationToken cancellationToken)
    {
        var response = await _core.CallAsync(command, cancellationToken);
        // A list on no board, or a board this reader cannot see, is nothing to show — not an error.
        Show((response.Ok ? response.Read<ProjectGoals>() : null) ?? new ProjectGoals());
    }

    private void Show(ProjectGoals value)
    {
        _value = value;
        Raise(nameof(ProjectId));
        Raise(nameof(Goals));
        Raise(nameof(Guardrails));
        Raise(nameof(HasAny));
        Raise(nameof(CanEdit));
        Raise(nameof(IsShown));
    }
}
