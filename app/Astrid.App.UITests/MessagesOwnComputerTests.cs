using System.IO;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// Who answers Messages, in the running app: the choice on Astrid's row, and the line above the
/// chat box that says where the answer is (task b3ac35c9, ADEV-1288).
/// </summary>
public sealed class MessagesOwnComputerTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public MessagesOwnComputerTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private static string Computer(bool online, string status) => $$"""
        {"enabled":true,"computer":{"online":{{(online ? "true" : "false")}},
         "lastSeenAt":"2026-12-26T18:00:00.000Z","name":"PC"},"requests":[{{status}}]}
        """;

    private static string Request(string state) => $$"""
        {"messageId":"m1","channelId":"c1","state":"{{state}}","agentName":"Claude","createdAt":"2026-12-26T18:00:00.000Z"}
        """;

    [Fact]
    public void The_line_above_the_box_says_where_the_answer_is_task_b3ac35c9()
    {
        const string path = "/api/v1/chat/computer?channelId=c1";
        using var server = StubServer.Start().Route(path, Computer(true, Request("working")));
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ChatWithSomebodyToMention, server: server);
        app.Select(Seeds.PriorityListName);

        Says(app, server, "Claude is working…");
        Save(app, "chat-working");

        // Nothing says a computer went quiet or came back, so the app reads it again by itself.
        server.Route(path, Computer(true, Request("waiting")));
        Says(app, server, "Waiting for your computer…", 25_000);
        Save(app, "chat-waiting");
        // No picture of this one: a window nobody has touched for some 40 seconds was not repainted
        // here, whichever line changed, so the capture would show the line before it.
        server.Route(path, Computer(false, Request("offline")));
        Says(app, server, "Your computer looks offline. I'll answer when it's back.", 25_000);
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    [Fact]
    public void Astrids_row_offers_who_answers_messages_task_b3ac35c9()
    {
        const string modes = "/api/v1/users/me/agent-modes";
        using var server = StubServer.Start()
            .Route(modes, """{"agents":[],"modes":{"astrid":"api"}}""")
            .Route("/api/v1/chat/computer", Computer(true, string.Empty));
        using var app = AstridApp.Launch(signedIn: true, server: server);
        app.Invoke("Account");
        app.Select("Agents & Connections");
        Assert.True(app.Sees("Who answers Messages"), $"no choice; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees("Replies in seconds. Uses your API key."), "the note is not drawn");
        Save(app, "settings-astrid-runs");

        server.Route(modes, """{"agents":[],"modes":{"astrid":"polling"}}""");
        var own = app.FindById("MessagesSelfRuns") ?? throw new InvalidOperationException("no I run it");
        ((SelectionItemPattern)own.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Assert.True(app.Sees("Replies take longer, and only while your computer is on. Uses your own Claude plan."),
            "the note did not follow the choice");
        Save(app, "settings-i-run-top");
        Assert.True(app.Sees("2. Create credentials, then run this command on that computer and paste them when it asks."),
            "the setup steps are not drawn");

        app.InvokeById("TestComputerButton");
        Assert.True(app.Sees("Connected. Your computer answers Messages."), "Test said nothing");
        Save(app, "settings-i-run");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>Another agent, and everything below the picker that names one names it.</summary>
    [Fact]
    public void Choosing_an_agent_names_it_in_the_steps_task_fca90c96()
    {
        const string command = "npx --yes --package=@gracefultools/astrid-sdk@1.6 astrid-agent chat --install --harness ";
        using var server = StubServer.Start()
            .Route("/api/v1/users/me/agent-modes", """{"agents":[],"modes":{"astrid":"polling"}}""")
            .Route("/api/v1/chat/computer", Computer(true, string.Empty));
        using var app = AstridApp.Launch(signedIn: true, server: server);
        app.Invoke("Account");
        app.Select("Agents & Connections");
        Assert.True(app.Sees("1. On your computer, install Claude Code and sign in to it with your own plan."),
            $"no first step; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees("Uses Claude Opus. To use another model, add --model sonnet to the end of the command."),
            "the line about Claude's model is not drawn");
        Assert.Equal(command + "claude", Value(app, "ComputerCommandBox"));
        Save(app, "settings-agent-claude");

        var picker = app.FindById("MessagesAgentBox") ?? throw new InvalidOperationException("no agent picker");
        Assert.Equal("Which agent", picker.Current.Name);
        ((ExpandCollapsePattern)picker.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        Assert.True(app.Sees("GitHub Copilot"), "Copilot is not offered");
        Save(app, "settings-agent-choices");
        app.Select("GitHub Copilot");

        Assert.True(app.Sees("1. On your computer, install GitHub's command line (gh). Then run gh auth login and sign in with the account that has Copilot."),
            $"the first step did not follow; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees("Replies take longer, and only while your computer is on. Uses your own GitHub Copilot plan."),
            "the note did not follow");
        Assert.Equal(command + "copilot", Value(app, "ComputerCommandBox"));
        Save(app, "settings-agent-copilot");
        Assert.DoesNotContain(app.Names(), name => name.Contains("Claude Opus") || name.Contains("Claude plan"));

        // Task 65c53d9a: Codex, on the person's ChatGPT plan.
        ((ExpandCollapsePattern)picker.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        app.Select("Codex");
        Assert.True(app.Sees("1. On your computer, install Codex and sign in to it with your own plan."),
            $"the first step did not follow to Codex; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees("Replies take longer, and only while your computer is on. Uses your own ChatGPT plan."),
            "the note did not follow to Codex");
        Assert.Equal(command + "codex", Value(app, "ComputerCommandBox"));
        Assert.DoesNotContain(app.Names(), name => name.Contains("Claude Opus"));
        Save(app, "settings-agent-codex");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>The command asks for a client ID and secret, and step 2 makes them (ADEV-1318).</summary>
    [Fact]
    public void Step_two_creates_the_pair_and_shows_it_once_task_0d73634d()
    {
        using var server = StubServer.Start()
            .Route("/api/v1/users/me/agent-modes", """{"agents":[],"modes":{"astrid":"polling"}}""")
            .Route("/api/v1/chat/computer", Computer(true, string.Empty))
            .Route("/api/v1/oauth/clients",
                """{"client":{"clientId":"astrid_client_mine","clientSecret":"a-secret-shown-once","name":"Claude"}}""");
        using var app = AstridApp.Launch(signedIn: true, server: server);
        app.Invoke("Account");
        app.Select("Agents & Connections");
        Assert.True(app.Sees("2. Create credentials, then run this command on that computer and paste them when it asks."),
            $"no setup steps; saw: {string.Join(", ", app.Names())}");
        Save(app, "settings-create-credentials");

        app.InvokeById("CreateComputerCredentials");

        Assert.Equal("astrid_client_mine", Value(app, "ComputerClientId"));
        Assert.Equal("a-secret-shown-once", Value(app, "ComputerClientSecret"));
        Assert.Null(app.FindById("CreateComputerCredentials", 500));
        Assert.Equal("Copy, Client id", app.FindById("CopyComputerClientId")?.Current.Name);
        Assert.Equal("Copy, Client secret", app.FindById("CopyComputerClientSecret")?.Current.Name);
        Save(app, "settings-credentials-made");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    private static string Value(AstridApp app, string id)
    {
        var box = app.FindById(id) ?? throw new InvalidOperationException($"no {id}");
        return ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
    }

    private static void Says(AstridApp app, StubServer server, string line, int timeout = 6000) =>
        Assert.True(app.Sees(line, timeout),
            $"not said: {line}; unanswered: {string.Join(" ", server.Unanswered().Distinct())}; "
            + $"saw: {string.Join(", ", app.Names())}");

    private void Save(AstridApp app, string state)
    {
        // The words reach UI Automation before the frame that draws them.
        Thread.Sleep(700);
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(
            Path.Combine(AppContext.BaseDirectory, $"{state}-b3ac35c9.png")));
    }
}
