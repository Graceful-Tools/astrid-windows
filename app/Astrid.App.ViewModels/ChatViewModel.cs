using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// One list's conversation.
/// </summary>
/// <remarks>
/// <para>
/// Drawn from the cache first and caught up afterwards, the same order the task list uses: opening
/// a conversation onto a spinner, when every message in it is already on this machine, is the
/// difference between an app that feels local and one that does not.
/// </para>
/// <para>
/// A message typed offline is in the transcript at the moment it was typed, marked as still going.
/// Whose message it is, whether it has been delivered, and whether anybody said it at all are all
/// decided in <c>astrid_core::rows::chat</c>.
/// </para>
/// </remarks>
public sealed class ChatViewModel : ObservableObject
{
    private readonly IAstridCore _core;
    private string _listId = string.Empty;
    private string? _channelId;
    private bool _isLoading;
    private string? _errorMessage;

    public ChatViewModel(IAstridCore core)
    {
        _core = core;
        Suggestions = new SuggestionPicker(OfferAsync, (chosen, text, caret, _) =>
            Task.FromResult(AstridClient.MentionInsert(text, caret, chosen)));
    }

    /// <summary>What the box offers for <c>@</c>, <c>#</c> and <c>!</c> (task dd6a4d23).</summary>
    public SuggestionPicker Suggestions { get; }

    /// <summary>The transcript, oldest first.</summary>
    public ObservableCollection<MessageRow> Messages { get; } = [];

    /// <summary>Whether this list has a conversation at all.</summary>
    public bool HasChannel => _channelId is not null;

    /// <summary>Nothing said yet — as opposed to nothing loaded.</summary>
    public bool IsEmpty => Messages.Count == 0 && !IsLoading;

    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => Set(ref _errorMessage, value);
    }

    /// <summary>Open a list's conversation: the cache now, the server next.</summary>
    public async Task OpenAsync(string listId, CancellationToken cancellationToken = default)
    {
        if (_listId != listId)
        {
            // Its rows are the other list's people.
            _choices = null;
            Suggestions.Clear();
        }
        _listId = listId;
        await ReadAsync(Commands.Chat(listId), cancellationToken);
        await RefreshAsync(cancellationToken);
    }

    /// <summary>Catch up with the server.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_listId))
        {
            return;
        }
        IsLoading = true;
        try
        {
            await ReadAsync(Commands.RefreshChat(_listId), cancellationToken);
        }
        finally
        {
            IsLoading = false;
            Raise(nameof(IsEmpty));
        }
    }

    /// <summary>Say something.</summary>
    public async Task<bool> SendAsync(string content, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(content) || _channelId is null)
        {
            return false;
        }
        var response = await _core.CallAsync(
            Commands.SendChatMessage(_channelId, content.Trim()), cancellationToken);
        if (!response.Ok && !response.IsStillPending)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        // Straight back to the cache: the message is already in it, at the moment it was typed.
        await ReadAsync(Commands.Chat(_listId), cancellationToken);
        return true;
    }

    /// <summary>What the open picker chooses from, or null while none is open.</summary>
    private Choices? _choices;

    /// <summary>
    /// What to offer for this text and caret. The rules are the core's; this hands them the cache.
    /// </summary>
    /// <remarks>
    /// Read once when a picker opens and kept until it closes. Each letter only narrows the rows,
    /// and the cache can hold thousands of tasks.
    /// </remarks>
    private async Task<IReadOnlyList<Suggestion>?> OfferAsync(
        string text, int caret, CancellationToken cancellationToken)
    {
        if (AstridClient.MentionTrigger(text, caret) is not { } trigger)
        {
            _choices = null;
            return null;
        }
        var listId = _listId;
        if (_choices is not { } choices || choices.Kind != trigger.Kind || choices.Start != trigger.Start)
        {
            choices = await ChoicesAsync(trigger, cancellationToken);
            if (listId != _listId)
            {
                return null;
            }
            _choices = choices;
        }
        // Off the window's thread: the rule is handed every task there is.
        return await Task.Run(
            () => AstridClient.MentionCandidates(
                trigger, listId, choices.Lists, choices.Tasks, choices.Users, choices.Me),
            cancellationToken);
    }

    /// <summary>Read what one kind of picker chooses from, and nothing it does not need.</summary>
    private async Task<Choices> ChoicesAsync(SuggestionTrigger trigger, CancellationToken cancellationToken)
    {
        var lists = await _core.CallAsync(Commands.Lists(), cancellationToken);
        IReadOnlyList<JsonElement> tasks = [];
        IReadOnlyList<Person> people = [];
        switch (trigger.Kind)
        {
            case "task":
                tasks = (await _core.CallAsync(Commands.Tasks(), cancellationToken))
                    .Read<List<JsonElement>>() ?? [];
                break;
            case "mention":
                // Asked about no list, so it answers the account's agents and the reader. The
                // people are in the lists.
                var options = await _core.CallAsync(Commands.AssigneeOptions(Array.Empty<string>()), cancellationToken);
                people = options.Read<People>()?.Options ?? [];
                break;
        }
        return new Choices(
            trigger.Kind,
            trigger.Start,
            lists.Read<List<JsonElement>>() ?? [],
            tasks,
            [.. people.Where(person => person.User is not null).Select(person => person.User!.Value)],
            people.FirstOrDefault(person => person.IsCurrentUser)?.UserId);
    }

    private async Task ReadAsync(object command, CancellationToken cancellationToken)
    {
        var response = await _core.CallAsync(command, cancellationToken);
        if (!response.Ok)
        {
            // A conversation that could not be caught up is not an error worth a red line: what is
            // already on screen is still true, and the next refresh will carry the rest.
            ErrorMessage = response.IsStillPending ? null : response.Error?.Words;
            return;
        }
        ErrorMessage = null;
        var panel = response.Read<ChatPanel>();
        if (panel is null)
        {
            return;
        }
        _channelId = panel.ChannelId;
        Replace(Messages, panel.Messages);
        Raise(nameof(HasChannel));
        Raise(nameof(IsEmpty));
    }

    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }

    /// <summary>What one picker chooses from, and the sigil it was opened by.</summary>
    private sealed record Choices(
        string Kind,
        int Start,
        IReadOnlyList<JsonElement> Lists,
        IReadOnlyList<JsonElement> Tasks,
        IReadOnlyList<JsonElement> Users,
        string? Me);

    /// <summary>The part of <c>assigneeOptions</c> this needs: each person's own record.</summary>
    private sealed record People([property: JsonPropertyName("options")] IReadOnlyList<Person>? Options);

    private sealed record Person(
        [property: JsonPropertyName("userId")] string? UserId,
        [property: JsonPropertyName("isCurrentUser")] bool IsCurrentUser,
        [property: JsonPropertyName("user")] JsonElement? User);
}
