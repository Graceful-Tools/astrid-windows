using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// Several selected tasks, as the core keeps them — shared by the list and the board (tasks
/// ea9b2075, be3cfde9; astrid-core ADEV-696).
/// </summary>
/// <remarks>
/// <para>
/// The selection is the core's <c>{ ids, anchor, focus }</c>, and every gesture is a question to
/// its <c>selection</c> rule. What differs between the surfaces is only what they pass as
/// <c>displayed</c> and <c>visible</c>: the list's rows are both, a board column's cards are
/// <c>displayed</c> and the whole board is <c>visible</c>. So this holds the state and asks the
/// questions, and the owner says which tasks are on screen and draws the answer.
/// </para>
/// <para>
/// Lifted out of <see cref="TaskListViewModel"/> rather than copied into the board, so the two
/// surfaces cannot drift on what a gesture or a bulk action sends.
/// </para>
/// </remarks>
public sealed class TaskSelection
{
    private readonly IAstridCore _core;

    public TaskSelection(IAstridCore core) => _core = core;

    /// <summary>The selection as the core last answered it.</summary>
    public SelectionState State { get; private set; } = new();

    /// <summary>The selected task ids, in the order the selection holds them.</summary>
    public IReadOnlyList<string> Ids => State.Ids;

    public int Count => State.Ids.Count;

    /// <summary>The task last selected: the one the detail shows.</summary>
    public string? Focus => State.Focus;

    public bool Contains(string taskId) => State.Ids.Contains(taskId);

    /// <summary>Shift+click: the range from the anchor to <paramref name="taskId"/>.</summary>
    public static object Extend(string taskId) => new { kind = "extend", id = taskId };

    /// <summary>Ctrl+click: add <paramref name="taskId"/>, or take it out.</summary>
    public static object Toggle(string taskId) => new { kind = "toggle", id = taskId };

    /// <summary>Shift+arrow: extend to the focused task's neighbour.</summary>
    public static object Step(bool down) => new { kind = "step", direction = down ? "down" : "up" };

    /// <summary>Escape: back to the focused task alone.</summary>
    public static object Clear() => new { kind = "clear" };

    /// <summary>What is on screen changed: drop the ids that are no longer there.</summary>
    public static object Refresh() => new { kind = "refresh" };

    /// <summary>
    /// Ask the rule for the selection after <paramref name="gesture"/>. True when it changed.
    /// </summary>
    public bool Steer(object gesture, IReadOnlyList<string> displayed,
        IReadOnlyList<string>? visible = null) =>
        Adopt(AstridClient.SelectionStep(State, gesture, displayed, visible));

    /// <summary>Take <paramref name="next"/> as the selection. True when it changed.</summary>
    public bool Adopt(SelectionState next)
    {
        var changed = !next.Ids.SequenceEqual(State.Ids) || next.Focus != State.Focus;
        State = next;
        return changed;
    }

    /// <summary>
    /// Do <paramref name="action"/> to every selected task, through the one command that expands
    /// into each task's own write in the core. Null when nothing is selected.
    /// </summary>
    public async Task<AstridResponse?> ApplyAsync(SelectionAction action,
        CancellationToken cancellationToken = default)
    {
        var ids = State.Ids.ToList();
        if (ids.Count == 0)
        {
            return null;
        }
        return await _core.CallAsync(Commands.ApplySelection(ids, action), cancellationToken);
    }
}
