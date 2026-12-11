using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// A key press, turned into something the app does.
/// </summary>
/// <remarks>
/// <para>
/// The <b>meaning</b> of a key is decided in <c>astrid_core::keyboard</c>, which is locked against
/// web's own table by a generated fixture — including the guard about when a key may fire at all,
/// which is the half that is easiest to get wrong and impossible to see in a list of shortcuts.
/// This class asks what the key means and then does it.
/// </para>
/// <para>
/// The scheme is bare-key and modifier-less, Gmail-style, so muscle memory transfers between web,
/// Mac and Windows unchanged. Ctrl chords are additive shell concerns and are handled separately —
/// a bare key from the shared table must never be shadowed by a Windows accelerator.
/// </para>
/// </remarks>
public sealed class ShortcutDispatcher
{
    private readonly IAstridCore _core;
    private readonly ShellViewModel _shell;

    public ShortcutDispatcher(IAstridCore core, ShellViewModel shell)
    {
        _core = core;
        _shell = shell;
    }

    /// <summary>Raised when an action needs the window rather than the view models.</summary>
    /// <remarks>
    /// Focusing a text box, opening a sheet: things a view model has no business doing. The window
    /// subscribes and does them.
    /// </remarks>
    public event Action<string>? ShellActionRequested;

    /// <summary>
    /// Handle a key press.
    /// </summary>
    /// <returns><c>true</c> when the key was used and the event should stop here.</returns>
    public async Task<bool> HandleAsync(string key, bool isTextFieldFocused, bool isModalPresented,
        CancellationToken cancellationToken = default)
    {
        var response = await _core.CallAsync(
            Commands.ResolveShortcut(key, _shell.Tasks.HasSelection || OnBoardSelection,
                isTextFieldFocused, isModalPresented, SelectionCount),
            cancellationToken);
        if (!response.Ok
            || !response.Value.TryGetProperty("action", out var element)
            || element.ValueKind == System.Text.Json.JsonValueKind.Null)
        {
            return false;
        }

        var action = element.GetString();
        if (action is null)
        {
            return false;
        }
        return await RunAsync(action, cancellationToken);
    }

    /// <summary>
    /// Carry out one action by name.
    /// </summary>
    /// <remarks>
    /// The names are the shared keyboard table's, and the command palette answers with the same
    /// ones — so choosing "New task" from the palette and pressing <c>n</c> run the same code
    /// rather than two implementations that drift.
    /// </remarks>
    public async Task<bool> RunAsync(string action, CancellationToken cancellationToken = default)
    {
        var selected = _shell.Tasks.Selected;
        if (SelectionCount > 1 && await RunOnSelectionAsync(action, cancellationToken))
        {
            return true;
        }
        switch (action)
        {
            case "selectNext":
                _shell.Tasks.MoveSelection(1);
                return true;
            case "selectPrevious":
                _shell.Tasks.MoveSelection(-1);
                return true;

            case "completeTask":
                if (selected is not null)
                {
                    // The complete command, never an update: a repeating task rolls forward.
                    await _shell.Tasks.SetCompletedAsync(selected.Id, !selected.Completed, cancellationToken);
                }
                return true;

            case "deleteTask":
                if (selected is not null)
                {
                    await _shell.Tasks.DeleteTaskAsync(selected.Id, cancellationToken);
                }
                return true;

            case "priorityNone":
            case "priorityLow":
            case "priorityMedium":
            case "priorityHigh":
                if (selected is not null)
                {
                    await _shell.Tasks.SetPriorityAsync(selected.Id, PriorityOf(action), cancellationToken);
                }
                return true;

            case "removeDueDate":
                if (selected is not null)
                {
                    await _shell.Tasks.ClearDueDateAsync(selected.Id, cancellationToken);
                }
                return true;

            case "newTask":
            case "showShortcuts":
            case "editTitle":
            case "editDescription":
            case "addComment":
            case "togglePanel":
                // The window's business: focus something, open something.
                ShellActionRequested?.Invoke(action);
                return true;

            default:
                // A shortcut this build has a name for but no behaviour yet. Swallowed rather than
                // passed on: letting it fall through to the ListView would make a bare key that is
                // *supposed* to do something instead do something else, which is worse than
                // nothing happening.
                return true;
        }
    }

    /// <summary>
    /// Asks the person to confirm deleting several tasks at once, given how many; the window sets
    /// it. Unset, nothing is deleted: a bulk delete never happens without the question.
    /// </summary>
    public Func<int, Task<bool>>? ConfirmDeleteMany { get; set; }

    /// <summary>
    /// The task-scoped actions, done to every selected task (task ea9b2075). False for an action
    /// that is not task-scoped, which then runs as it always did.
    /// </summary>
    /// <remarks>
    /// Completing follows the focused task, as one key press on it would: finished tasks come
    /// back, unfinished ones finish. Each task's own rules still apply in the core — a repeating
    /// one rolls forward — because <c>applySelection</c> runs the single-task command for each.
    /// </remarks>
    private async Task<bool> RunOnSelectionAsync(string action, CancellationToken cancellationToken)
    {
        SelectionAction? bulk = action switch
        {
            "completeTask" => FocusIsCompleted
                ? SelectionAction.Reopen()
                : SelectionAction.Complete(),
            "deleteTask" => SelectionAction.Delete(),
            "priorityNone" or "priorityLow" or "priorityMedium" or "priorityHigh" =>
                SelectionAction.SetPriority(PriorityOf(action)),
            "removeDueDate" => SelectionAction.RemoveDueDate(),
            _ => null,
        };
        if (bulk is null)
        {
            return false;
        }
        await ApplyAsync(bulk, cancellationToken);
        return true;
    }

    /// <summary>
    /// Do one action to the whole selection, asking first if it deletes. The row menu and the
    /// keyboard share it, so a delete asks once wherever it starts.
    /// </summary>
    public async Task ApplyAsync(SelectionAction action, CancellationToken cancellationToken = default)
    {
        if (action.Kind == "delete"
            && (ConfirmDeleteMany is null || !await ConfirmDeleteMany(SelectionCount)))
        {
            return;
        }
        if (OnBoardSelection)
        {
            await _shell.Board.ApplyToSelectionAsync(action, cancellationToken);
            return;
        }
        await _shell.Tasks.ApplyToSelectionAsync(action, cancellationToken);
    }

    /// <summary>
    /// Whether the keys act on the board's cards (task be3cfde9): the board is showing and
    /// several of its cards are selected. One selected card keeps the single-task path, which
    /// acts on the open task as it always did.
    /// </summary>
    private bool OnBoardSelection => _shell.IsBoardView && _shell.Board.SelectionCount > 1;

    /// <summary>How many tasks the keys act on: the board's selection or the list's.</summary>
    private int SelectionCount =>
        OnBoardSelection ? _shell.Board.SelectionCount : _shell.Tasks.SelectionCount;

    /// <summary>
    /// Whether the focused task is finished, so completing follows it as one key press on it would.
    /// </summary>
    private bool FocusIsCompleted => OnBoardSelection
        ? _shell.Board.Columns.SelectMany(column => column.Cards)
            .FirstOrDefault(card => card.Id == _shell.Board.FocusedCardId)?.Completed == true
        : _shell.Tasks.Selected is { Completed: true };

    private static int PriorityOf(string action) => action switch
    {
        "priorityHigh" => 3,
        "priorityMedium" => 2,
        "priorityLow" => 1,
        _ => 0,
    };
}
