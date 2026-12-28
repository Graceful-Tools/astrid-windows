using System.Text.Json;
using Astrid.Core.Bindings;

namespace Astrid.App.Tests;

/// <summary>
/// A core that answers from a script.
/// </summary>
/// <remarks>
/// The cases worth testing in a view model are the ones a real server will not produce on request:
/// a 401 in the middle of an edit, a list that comes back empty, a write that goes to the Outbox
/// because the network is gone. This makes each of them an ordinary test.
/// </remarks>
internal sealed class FakeCore : IAstridCore
{
    private readonly Dictionary<string, Queue<string>> _answers = new(StringComparer.Ordinal);
    private string? _fallback;

    public event Action<ChangeNotification>? Changed;

    /// <summary>Every command that was sent, in order, as JSON.</summary>
    public List<string> Sent { get; } = [];

    /// <summary>Queue an answer for the next command of this kind.</summary>
    public FakeCore Answer(string kind, object body)
    {
        var json = body as string ?? JsonSerializer.Serialize(body, CommandJson.Options);
        if (!_answers.TryGetValue(kind, out var queue))
        {
            queue = new Queue<string>();
            _answers[kind] = queue;
        }
        queue.Enqueue(json);
        return this;
    }

    /// <summary>Queue a successful answer carrying <paramref name="value"/>.</summary>
    public FakeCore AnswerOk(string kind, object? value = null)
    {
        var payload = value is null
            ? "{\"ok\":true}"
            : $"{{\"ok\":true,\"value\":{JsonSerializer.Serialize(value, CommandJson.Options)}}}";
        return Answer(kind, payload);
    }

    /// <summary>Queue a failure, with the <c>copyKey</c> the core gives one it worded itself.</summary>
    public FakeCore AnswerFailure(
        string kind, AstridFailureKind failure, string message = "no", string? copyKey = null)
    {
        var key = copyKey is null ? string.Empty : $",\"copyKey\":\"{copyKey}\"";
        var kindName = JsonSerializer.Serialize(failure, CommandJson.Options);
        return Answer(kind, $"{{\"ok\":false,\"error\":{{\"kind\":{kindName},\"message\":\"{message}\"{key}}}}}");
    }

    /// <summary>What to answer when nothing is queued for a kind.</summary>
    public FakeCore Fallback(string json)
    {
        _fallback = json;
        return this;
    }

    /// <summary>Deliver a change notification, as the live stream would.</summary>
    public void Notify(string change, string? id = null) =>
        Changed?.Invoke(new ChangeNotification(change, id));

    /// <summary>
    /// Deliver a <c>task</c> change naming the lists it is in, as the core sends it since task
    /// 05c95986. Pass no list to get the older "could not say" shape.
    /// </summary>
    public void NotifyTask(string taskId, params string[] listIds) =>
        Changed?.Invoke(new ChangeNotification("task", taskId, ListIds: listIds));

    /// <summary>Deliver a <c>synced</c> change naming the tasks a background pass moved.</summary>
    public void NotifySynced(params string[] taskIds) =>
        Changed?.Invoke(new ChangeNotification("synced", null, taskIds));

    /// <summary>
    /// Deliver a <c>delivered</c> change: the Outbox settled some writes (task 6ee938cc).
    /// </summary>
    /// <remarks>
    /// The core sends this in place of the empty <c>synced</c> it used to send after a delivery, so
    /// a shell that does not know the word redraws nothing once an offline edit reaches the server.
    /// </remarks>
    public void NotifyDelivered(params string[] taskIds) =>
        Changed?.Invoke(new ChangeNotification("delivered", null, taskIds));

    /// <summary>Deliver an <c>agentTyping</c> change for a conversation (task b3ac35c9).</summary>
    public void NotifyTyping(string channelId, string? agentName, bool active) =>
        Changed?.Invoke(new ChangeNotification("agentTyping", channelId)
        {
            ChannelId = channelId, AgentName = agentName, Active = active,
        });

    /// <summary>Deliver an <c>agentTyping</c> change for a task's comments (task 7ef844c8).</summary>
    public void NotifyTaskTyping(string taskId, string? agentName, bool active) =>
        Changed?.Invoke(new ChangeNotification("agentTyping", taskId)
        {
            TaskId = taskId, AgentName = agentName, Active = active,
        });

    /// <summary>Deliver a <c>stream</c> change: the live stream connected, or dropped.</summary>
    /// <remarks>The core says each edge once, never once per frame.</remarks>
    public void NotifyStream(bool live) =>
        Changed?.Invoke(new ChangeNotification("stream", null, Live: live));

    /// <summary>
    /// Hold the answer to one kind of command until the test lets it go.
    /// </summary>
    /// <remarks>
    /// A real core answers over a boundary and takes a moment. Without a way to hold one in flight
    /// every view-model test runs in a world where nothing overlaps — and the bugs worth finding
    /// here are the ones where two things overlap, like choosing a second list before the first
    /// has answered.
    /// </remarks>
    public FakeCore Hold(string kind)
    {
        _held[kind] = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        return this;
    }

    /// <summary>Let every held answer of this kind through.</summary>
    public void Release(string kind)
    {
        if (_held.Remove(kind, out var gate))
        {
            gate.SetResult(true);
        }
    }

    private readonly Dictionary<string, TaskCompletionSource<bool>> _held =
        new(StringComparer.Ordinal);

    public Task<AstridResponse> CallAsync(object command, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.Serialize(command, CommandJson.Options);
        Sent.Add(json);

        using var document = JsonDocument.Parse(json);
        var kind = document.RootElement.GetProperty("kind").GetString() ?? string.Empty;

        if (kind == "sidebar" && !Scripted("sidebar") && Scripted("lists"))
        {
            return Task.FromResult(AstridResponse.Parse(SidebarFromLists()));
        }

        if (_answers.TryGetValue(kind, out var queue) && queue.Count > 0)
        {
            var answer = AstridResponse.Parse(queue.Dequeue());
            // Held: the answer is decided now, as a real core would, and delivered when the test
            // says so. Dequeuing here keeps the script in the order it was written.
            return _held.TryGetValue(kind, out var gate)
                ? gate.Task.ContinueWith(_ => answer, TaskScheduler.Default)
                : Task.FromResult(answer);
        }

        // An unscripted command is a bug in the test, and it has to read as one. Answering "ok"
        // with nothing makes a test pass while proving nothing at all.
        return Task.FromResult(AstridResponse.Parse(
            _fallback ?? $"{{\"ok\":false,\"error\":{{\"kind\":\"badRequest\",\"message\":\"nothing scripted for {kind}\"}}}}"));
    }

    private bool Scripted(string kind) =>
        _answers.TryGetValue(kind, out var queue) && queue.Count > 0;

    /// <summary>
    /// The <c>sidebar</c> answer a scripted <c>lists</c> implies, for a test whose subject is not
    /// the sidebar (task e22621e2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// `sidebar` replaced the shell's `lists` + `myTasksList` + `listBadges`, and dozens of tests
    /// script a list or two only so that the shell has somewhere to open. Rather than rewrite each
    /// of those scripts, this splits the scripted lists into the sections the core would — and
    /// deliberately does no filtering or ordering, so nothing here can stand in for the rule.
    /// Which lists are places, in what order, with what badge, is tested where it is decided:
    /// astrid-core's `rows::sidebar` and its dispatch test. A test about the sidebar scripts
    /// <c>sidebar</c> itself, and this is then not used.
    /// </para>
    /// </remarks>
    private string SidebarFromLists()
    {
        var lists = JsonDocument.Parse(_answers["lists"].Dequeue()).RootElement;
        if (!lists.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return lists.GetRawText();
        }
        var badges = Scripted("listBadges")
            ? JsonDocument.Parse(_answers["listBadges"].Dequeue()).RootElement
            : default;
        var myTasks = Scripted("myTasksList")
            ? JsonDocument.Parse(_answers["myTasksList"].Dequeue()).RootElement
            : default;

        string Badged(JsonElement list)
        {
            var id = list.TryGetProperty("id", out var held) ? held.GetString() : null;
            if (id is null
                || badges.ValueKind != JsonValueKind.Object
                || !badges.TryGetProperty("value", out var counts)
                || !counts.TryGetProperty(id, out var count))
            {
                return list.GetRawText();
            }
            var fields = list.EnumerateObject()
                .Where(field => field.Name != "taskCount")
                .Select(field => $"{JsonSerializer.Serialize(field.Name)}:{field.Value.GetRawText()}");
            return $"{{{string.Join(",", fields.Append($"\"taskCount\":{count.GetRawText()}"))}}}";
        }

        bool IsFavorite(JsonElement list) =>
            list.TryGetProperty("isFavorite", out var held)
            && held.ValueKind == JsonValueKind.True;

        var favorites = value.EnumerateArray().Where(IsFavorite).Select(Badged);
        var rest = value.EnumerateArray().Where(list => !IsFavorite(list)).Select(Badged);
        var mine = myTasks.ValueKind == JsonValueKind.Object
            && myTasks.TryGetProperty("value", out var entry)
                ? Badged(entry)
                : "null";
        return $"{{\"ok\":true,\"value\":{{\"myTasks\":{mine},"
            + $"\"favorites\":[{string.Join(",", favorites)}],"
            + $"\"lists\":[{string.Join(",", rest)}]}}}}";
    }

    /// <summary>The commands that were sent, by kind, in order.</summary>
    public IReadOnlyList<string> SentKinds() => Sent
        .Select(json =>
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.GetProperty("kind").GetString() ?? string.Empty;
        })
        .ToList();
}

/// <summary>
/// What the core answers when asked what quick-add would make.
/// </summary>
/// <remarks>
/// Shared because two fields ask the question: a list's own quick-add (task 8aa5732c) and the
/// field at the bottom of a board column (task 71ad20a0). They ask it identically — same command,
/// same three leading states — so a second copy of this fixture would be two descriptions of one
/// contract, free to drift apart.
/// </remarks>
internal static class QuickAdd
{
    internal static object Defaults(string leading, int priority = 0, string? assigneeId = null) =>
        new
        {
            priority,
            assigneeId,
            leading = new { kind = leading, userId = assigneeId },
            options = new object[]
            {
                new { userId = (string?)null, initials = "", isCurrentUser = false, isAgent = false },
                new { userId = "me", name = "Jon", initials = "J", isCurrentUser = true, isAgent = false },
                new { userId = "dana", name = "Dana", initials = "D", isCurrentUser = false, isAgent = false },
            },
        };
}
