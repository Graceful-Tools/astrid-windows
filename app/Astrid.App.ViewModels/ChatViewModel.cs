using System.Collections.ObjectModel;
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

    /// <summary>
    /// What Astrid is still to be asked, by the temporary id its message was sent under.
    /// </summary>
    /// <remarks>
    /// Held by this window and not saved: a message typed offline and delivered after the app was
    /// closed is delivered without her being asked.
    /// </remarks>
    private readonly Dictionary<string, Question> _questions = new(StringComparer.Ordinal);

    public ChatViewModel(IAstridCore core)
    {
        _core = core;
    }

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
        // Both read now: another list may be opened while the message is on its way.
        var (channelId, listId, message) = (_channelId, _listId, content.Trim());
        var response = await _core.CallAsync(
            Commands.SendChatMessage(channelId, message), cancellationToken);
        if (!response.Ok && !response.IsStillPending)
        {
            ErrorMessage = response.Error?.Words;
            return false;
        }
        if (response.Read<SentMessage>() is { Id.Length: > 0 } sent
            && AstridClient.AstridReply(message, listId) is { Responder: "server" } reply)
        {
            _questions[sent.Id] = new Question(channelId, reply.Prompt);
        }
        // Straight back to the cache: the message is already in it, at the moment it was typed.
        await ReadAsync(Commands.Chat(_listId), cancellationToken);
        // Not waited for: the box is cleared when this returns, and the message is already sent.
        _ = AskAstridAsync(CancellationToken.None);
        return true;
    }

    /// <summary>
    /// Ask the server for Astrid's reply to each message of hers that has been delivered
    /// (task cc6c4aaa).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The server leaves her reply to the client that sent the message. It knows the message only
    /// by its own id, which exists once the Outbox has delivered it, so this runs after a send and
    /// again whenever the core says something was delivered. One still waiting stays held.
    /// </para>
    /// <para>
    /// A refusal is not shown and not repeated: the message itself was sent. A request that never
    /// left is kept for the next delivery, and the server ignores a repeat for the same message.
    /// </para>
    /// </remarks>
    public async Task AskAstridAsync(CancellationToken cancellationToken = default)
    {
        if (_questions.Count == 0)
        {
            return;
        }
        var response = await _core.CallAsync(Commands.ResolveIds([.. _questions.Keys]), cancellationToken);
        foreach (var (sentAs, messageId) in response.Read<Dictionary<string, string>>() ?? [])
        {
            // Taken out before it is asked, so a delivery announced meanwhile does not ask twice.
            if (!_questions.Remove(sentAs, out var question))
            {
                continue;
            }
            var asked = await _core.CallAsync(
                Commands.RequestAstridResponse(question.ChannelId, messageId, question.Prompt),
                cancellationToken);
            if (asked.IsStillPending)
            {
                _questions[sentAs] = question;
            }
        }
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

    /// <summary>One thing to ask Astrid: whose conversation it is in, and what was said.</summary>
    private sealed record Question(string ChannelId, string Prompt);

    /// <summary>The part of a sent message this needs: the id it was sent under.</summary>
    private sealed record SentMessage([property: JsonPropertyName("id")] string? Id);
}
