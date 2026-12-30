using System.Text.Json;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// A message written to Astrid offline, delivered by a later launch (task a5044a6d, ADEV-1302).
/// </summary>
/// <remarks>
/// Over the real core, because the promise spans both halves: this shell has to say
/// <c>askAstrid</c>, and the core has to keep the question in its journal. Either alone passes its
/// own tests while nobody answers.
/// </remarks>
public sealed class AstridReplyAfterRestartTests
{
    [Fact]
    public async Task Astrid_is_asked_once_about_a_message_delivered_after_a_restart_task_a5044a6d()
    {
        var folder = Directory.CreateTempSubdirectory("astrid-reply-");
        var cache = Path.Combine(folder.FullName, "astrid.db");
        try
        {
            var port = ChatServer.FreePort();
            var origin = $"http://127.0.0.1:{port}";
            using (var client = AstridClient.Start(cache, origin))
            {
                var chat = new ChatViewModel(client);
                using (new ChatServer(port))
                {
                    await ChatServer.SignInAsync(client);
                    await chat.OpenAsync("virtual:my-tasks");
                    Assert.True(chat.HasChannel, chat.ErrorMessage);
                }

                Assert.True(await chat.SendAsync("what is due?"));
                await client.CallAsync(Commands.Drain());
                Assert.True(Assert.Single(chat.Messages).IsPending);
            }

            using var server = new ChatServer(port);
            using var restarted = AstridClient.Start(cache, origin);
            await restarted.CallAsync(Commands.NetworkRestored());
            for (var waited = 0; waited < 100 && server.Asked.IsEmpty; waited++)
            {
                await Task.Delay(100);
            }
            // Another pass, which must not ask again.
            await restarted.CallAsync(Commands.Drain());

            var asked = JsonDocument.Parse(Assert.Single(server.Asked)).RootElement;
            Assert.Equal("m1", asked.GetProperty("message_id").GetString());
            Assert.Equal("what is due?", asked.GetProperty("content").GetString());
            Assert.Equal(1, server.MessagesPosted);
        }
        finally
        {
            try
            {
                folder.Delete(recursive: true);
            }
            catch (IOException)
            {
                // The cache may still be closing. A temp folder is not worth failing a test over.
            }
        }
    }
}
