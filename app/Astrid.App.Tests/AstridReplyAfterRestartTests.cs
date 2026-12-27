using System.Collections.Concurrent;
using System.Net;
using System.Text;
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
            var port = FreePort();
            var origin = $"http://127.0.0.1:{port}";
            using (var client = AstridClient.Start(cache, origin))
            {
                var chat = new ChatViewModel(client);
                using (new Server(port))
                {
                    await SignInAsync(client);
                    await chat.OpenAsync("virtual:my-tasks");
                    Assert.True(chat.HasChannel, chat.ErrorMessage);
                }

                Assert.True(await chat.SendAsync("what is due?"));
                await client.CallAsync(Commands.Drain());
                Assert.True(Assert.Single(chat.Messages).IsPending);
            }

            using var server = new Server(port);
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

    /// <summary>Signed in through the browser hand-off, which is who My Tasks belongs to.</summary>
    private static async Task SignInAsync(AstridClient client)
    {
        var begun = await client.CallAsync(Commands.BeginSignIn());
        var url = begun.Value.GetProperty("authorizeUrl").GetString()!;
        var state = url.Split("state=")[1].Split('&')[0];
        var signedIn = await client.CallAsync(
            Commands.CompleteSignIn($"astrid://auth/callback?code=abc&state={state}"));
        Assert.True(signedIn.Ok, signedIn.Error?.Message);
    }

    private static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    /// <summary>The few routes this conversation needs, while it exists. Disposed is offline.</summary>
    private sealed class Server : IDisposable
    {
        private const string Channel = "/api/v1/chat/channels/c7";
        private readonly HttpListener _listener = new();
        private int _messagesPosted;

        public Server(int port)
        {
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        /// <summary>The body of each request for Astrid's reply.</summary>
        public ConcurrentQueue<string> Asked { get; } = new();

        public int MessagesPosted => Volatile.Read(ref _messagesPosted);

        public void Dispose() => _listener.Close();

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    var context = await _listener.GetContextAsync();
                    using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                    var (status, answer) = Answer(
                        $"{context.Request.HttpMethod} {context.Request.Url?.AbsolutePath}",
                        await reader.ReadToEndAsync());
                    context.Response.StatusCode = status;
                    context.Response.ContentType = "application/json";
                    context.Response.Close(Encoding.UTF8.GetBytes(answer), willBlock: false);
                }
            }
            catch (Exception error) when (error is HttpListenerException or ObjectDisposedException)
            {
                // Closed, which is the network going away.
            }
        }

        private (int Status, string Body) Answer(string route, string body)
        {
            switch (route)
            {
                case "POST /api/v1/auth/desktop/exchange":
                    return (200, """
                        {"sessionToken":"not-a-real-session","expiresAt":"2099-01-01T00:00:00Z",
                         "sessionCookieName":"next-auth.session-token",
                         "user":{"id":"me","name":"Jon","email":"jon@x.io"}}
                        """);
                case "GET /api/v1/users/me":
                    return (200, """{"user":{"id":"me","name":"Jon","email":"jon@x.io"}}""");
                case "POST /api/v1/chat/channels":
                    return (200, """{"channel":{"id":"c7","virtualKey":"virtual-chat:me:my-tasks"}}""");
                case $"GET {Channel}/messages":
                    return (200, """{"messages":[],"hasMore":false}""");
                case $"POST {Channel}/messages":
                    Interlocked.Increment(ref _messagesPosted);
                    return (200, """{"message":{"id":"m1","channelId":"c7","content":"what is due?"}}""");
                case $"POST {Channel}/astrid-response":
                    Asked.Enqueue(body);
                    return (202, """{"accepted":true}""");
                default:
                    return (404, """{"error":"no such route in this test"}""");
            }
        }
    }
}
