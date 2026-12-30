using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// Astrid answers without a mention in a list of one, and straight after a question of hers (task
/// 9a89d113, ADEV-1564).
/// </summary>
/// <remarks>
/// Over the real core, because two halves have to agree: the core decides whether the server is
/// asked, and this shell says "Astrid is working…" by the decision the send brings back (task
/// 5cfd0ede, ADEV-1570). A line that disagrees either promises an answer that never comes or hides
/// one that is on its way.
/// </remarks>
public sealed class AstridReplyInListsTests
{
    private const string Agent = """{"userId":"ai-agent-claude","user":{"id":"ai-agent-claude","isAIAgent":true}}""";
    /// <summary>The same agent, on a list whose own copy does not say what kind of account it is.</summary>
    private const string AgentUnsaid = """{"userId":"ai-agent-claude"}""";
    private const string Ann = """{"userId":"ann","user":{"id":"ann","name":"Ann","isAIAgent":false}}""";

    private const string HerQuestion = """
        {"id":"a1","channelId":"c7","authorId":"astrid","content":"Want me to add **Plank**?",
         "createdAt":"2026-09-07T10:30:00Z",
         "author":{"id":"astrid","name":"Astrid","isAIAgent":true,"aiAgentType":"astrid_agent"}}
        """;

    private const string AnnSince = """
        {"id":"b1","channelId":"c7","authorId":"ann","content":"Noon?",
         "createdAt":"2026-09-07T11:00:00Z","author":{"id":"ann","name":"Ann","isAIAgent":false}}
        """;

    [Theory]
    [InlineData("a list of one", Agent, "", "what is due?", true)]
    [InlineData("a list of one, by the cached users alone (task 5cfd0ede)", AgentUnsaid, "", "what is due?", true)]
    [InlineData("a list of one, said to another agent", Agent, "", "@[Claude](ai-agent-claude) hi", false)]
    [InlineData("a shared list", Ann, "", "morning all", false)]
    [InlineData("her question in a shared list", Ann, HerQuestion, "Yes", true)]
    [InlineData("somebody spoke since her question", Ann, HerQuestion + "," + AnnSince, "morning all", false)]
    public async Task She_is_asked_and_shown_working_for_the_same_messages_task_9a89d113(
        string where, string members, string history, string content, bool hers)
    {
        var port = ChatServer.FreePort();
        using var server = new ChatServer(port, """{"id":"c7","listId":"l1"}""", $"[{history}]");
        using var client = AstridClient.Start(":memory:", $"http://127.0.0.1:{port}");
        await ChatServer.SignInAsync(client);
        var list = System.Text.Json.JsonDocument.Parse(
            $$"""{"id":"l1","name":"Health","ownerId":"me","listMembers":[{{members}}]}""").RootElement;
        var agent = new { id = "ai-agent-claude", name = "Claude", isAIAgent = true };
        var seeded = await client.CallAsync(
            new { kind = "seedCache", lists = new[] { list }, users = new[] { agent } });
        Assert.True(seeded.Ok, seeded.Error?.Message);
        // The clock never runs out, so the line is only ever ended by an answer.
        var chat = new ChatViewModel(client, _ => new TaskCompletionSource().Task);
        await chat.OpenAsync("l1");
        Assert.True(chat.HasChannel, chat.ErrorMessage);

        Assert.True(await chat.SendAsync(content), chat.ErrorMessage);
        Assert.True(hers == chat.ReplyStatus.IsWorking, $"{where}: the line");

        // Twice: the question is queued behind the message, and goes once that is delivered.
        await client.CallAsync(Commands.Drain());
        await client.CallAsync(Commands.Drain());
        for (var waited = 0; hers && waited < 100 && server.Asked.IsEmpty; waited++)
        {
            await Task.Delay(50);
        }
        Assert.Equal(1, server.MessagesPosted);
        Assert.True((hers ? 1 : 0) == server.Asked.Count, $"{where}: asked {server.Asked.Count} times");
    }
}
