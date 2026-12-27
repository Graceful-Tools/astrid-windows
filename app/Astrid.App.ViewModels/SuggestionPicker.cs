using System.Collections.ObjectModel;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// What a text box offers for <c>@person</c>, <c>#list</c> and <c>!task</c>, and which row is lit
/// (tasks 3271a0c5 and dd6a4d23).
/// </summary>
/// <remarks>
/// When it opens, what it offers and what a choice puts into the text are the core's rules,
/// mirrored from the web. The comment box and the chat box ask them in different ways, because a
/// comment is on a task and a message is not, so each hands its own two questions in and the rest
/// is this.
/// </remarks>
public sealed class SuggestionPicker : ObservableObject
{
    /// <summary>What to offer for this text and caret, or null for nothing.</summary>
    public delegate Task<IReadOnlyList<Suggestion>?> Offer(
        string text, int caret, CancellationToken cancellationToken);

    /// <summary>The text and caret with a row put in, or null when it could not be.</summary>
    public delegate Task<AppliedSuggestion?> Insert(
        Suggestion chosen, string text, int caret, CancellationToken cancellationToken);

    private readonly Offer _offer;
    private readonly Insert _insert;
    private int _index;

    /// <summary>Counts the questions, so an answer to an older one is known for what it is.</summary>
    private int _asked;

    public SuggestionPicker(Offer offer, Insert insert)
    {
        _offer = offer;
        _insert = insert;
    }

    /// <summary>The rows for the text as it stands. Empty means no picker.</summary>
    public ObservableCollection<Suggestion> Rows { get; } = [];

    public bool HasRows => Rows.Count > 0;

    /// <summary>Which row Return or Tab would take.</summary>
    public int Index
    {
        get => _index;
        private set => Set(ref _index, value);
    }

    /// <summary>
    /// Ask what the box should offer for this text and caret. Answers whether there is anything.
    /// </summary>
    /// <remarks>
    /// Every key asks, and an answer can arrive after the text has moved on. A late one is dropped:
    /// rows over a box that was just sent and emptied would take the next Return.
    /// </remarks>
    public async Task<bool> SuggestAsync(string text, int caret, CancellationToken cancellationToken = default)
    {
        var asked = ++_asked;
        var rows = await _offer(text, caret, cancellationToken);
        if (asked != _asked)
        {
            return HasRows;
        }
        Show(rows ?? []);
        return HasRows;
    }

    /// <summary>Move the lit row, wrapping at either end as the web's list does.</summary>
    public void Move(int delta)
    {
        if (Rows.Count == 0)
        {
            return;
        }
        Index = ((Index + delta) % Rows.Count + Rows.Count) % Rows.Count;
    }

    /// <summary>Close the picker, and drop any answer still on its way.</summary>
    public void Clear()
    {
        _asked++;
        Show([]);
    }

    /// <summary>
    /// Put a row into the text — the lit one when none is named. Answers the new text and caret,
    /// or null when there was nothing to put.
    /// </summary>
    public async Task<AppliedSuggestion?> ApplyAsync(Suggestion? chosen, string text, int caret,
        CancellationToken cancellationToken = default)
    {
        chosen ??= Index < Rows.Count ? Rows[Index] : null;
        if (chosen is null)
        {
            return null;
        }
        var applied = await _insert(chosen, text, caret, cancellationToken);
        Clear();
        return applied;
    }

    private void Show(IReadOnlyList<Suggestion> rows)
    {
        if (Rows.Count > 0 || rows.Count > 0)
        {
            Rows.Clear();
            foreach (var row in rows)
            {
                Rows.Add(row);
            }
            Raise(nameof(HasRows));
        }
        Index = 0;
    }
}
