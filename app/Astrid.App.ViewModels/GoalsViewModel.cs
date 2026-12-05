using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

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
        new(from?.Id, statement, measure, target, current, from?.TargetDate);

    /// <summary>
    /// A guardrail as the editor sends it, keeping the program check it does not show while the
    /// guardrail stays enforced (task a2174b80). Turned back to stated, the check goes, as on web.
    /// </summary>
    public static GuardrailDraft Draft(Guardrail? from, string statement, string kind) =>
        new(from?.Id, statement, kind, kind == "enforced" ? from?.Check : null);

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
