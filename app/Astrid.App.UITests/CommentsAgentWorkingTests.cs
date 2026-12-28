using System.IO;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// A task's comments say that an agent is working on an answer, in the running app and over a real
/// live stream (task 7ef844c8, ADEV-1309).
/// </summary>
[Collection("ui")]
public sealed class CommentsAgentWorkingTests
{
    private const string Line = "Claude is working…";
    private const string Began =
        """{"type":"agent_typing_start","data":{"taskId":"p0","agentId":"ai-agent-claude","agentName":"Claude"}}""";

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public CommentsAgentWorkingTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void The_line_shows_above_the_comment_box_until_the_agent_answers_task_7ef844c8()
    {
        using var server = StubServer.Start().Live();
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ChatWithSomebodyToMention, server: server);
        app.Select(Seeds.PriorityListName);
        Open(app, Seeds.PriorityTitles[0]);
        Assert.False(app.Sees(Line, 500), "the line was there before anybody began");

        server.Say(Began);
        Assert.True(app.Sees(Line, 8000), $"not said; saw: {string.Join(", ", app.Names())}");
        Save(app, "working");

        // A stop is what the server sends for an answer and for a failure alike.
        server.Say("""{"type":"agent_typing_stop","data":{"taskId":"p0","agentId":"ai-agent-claude"}}""");
        Assert.True(Gone(app), "the stop did not end the line");

        // The answer ends it by itself, for when the stop is lost.
        server.Say(Began);
        Assert.True(app.Sees(Line), "the second start was not drawn");
        server.Say("""
            {"type":"comment_created","data":{"taskId":"p0","commentId":"k3","comment":{"id":"k3","taskId":"p0",
             "content":"Window it is","authorId":"ai-agent-claude","createdAt":"2026-12-26T18:00:00.000Z","type":"TEXT",
             "author":{"id":"ai-agent-claude","name":"Claude","isAIAgent":true},"secureFiles":[]}}}
            """);
        Assert.True(Gone(app), "the agent's comment did not end the line");
        Save(app, "answered");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    private static bool Gone(AstridApp app)
    {
        for (var attempt = 0; attempt < 25; attempt++)
        {
            if (!app.Sees(Line, 0))
            {
                return true;
            }
            Thread.Sleep(200);
        }
        return false;
    }

    private static void Open(AstridApp app, string title)
    {
        var row = app.Require(title);
        while (row is not null && row.Current.ControlType != ControlType.ListItem)
        {
            row = TreeWalker.ControlViewWalker.GetParent(row);
        }
        ((SelectionItemPattern)row!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(1200);
    }

    private void Save(AstridApp app, string state)
    {
        // The words reach UI Automation before the frame that draws them.
        Thread.Sleep(700);
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(
            Path.Combine(AppContext.BaseDirectory, $"comments-{state}-7ef844c8.png")));
    }
}
