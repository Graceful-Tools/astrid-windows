using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>The few routes this conversation needs, while it exists. Disposed is offline.</summary>
internal sealed class ChatServer : IDisposable
{
    private const string Channel = "/api/v1/chat/channels/c7";
    private readonly HttpListener _listener = new();
    private readonly string _channel;
    private readonly string _messages;
    private int _messagesPosted;

    /// <param name="channel">The conversation, as the server sends it. My Tasks when left out.</param>
    /// <param name="messages">What was said in it already, as a JSON array.</param>
    public ChatServer(
        int port,
        string channel = """{"id":"c7","virtualKey":"virtual-chat:me:my-tasks"}""",
        string messages = "[]")
    {
        _channel = channel;
        _messages = messages;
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
                return (200, $$"""{"channel":{{_channel}}}""");
            case $"GET {Channel}/messages":
                return (200, $$"""{"messages":{{_messages}},"hasMore":false}""");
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

    /// <summary>Signed in through the browser hand-off, which is who My Tasks belongs to.</summary>
    public static async Task SignInAsync(AstridClient client)
    {
        var begun = await client.CallAsync(Commands.BeginSignIn());
        var url = begun.Value.GetProperty("authorizeUrl").GetString()!;
        var state = url.Split("state=")[1].Split('&')[0];
        var signedIn = await client.CallAsync(
            Commands.CompleteSignIn($"astrid://auth/callback?code=abc&state={state}"));
        Assert.True(signedIn.Ok, signedIn.Error?.Message);
    }

    public static int FreePort()
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}
