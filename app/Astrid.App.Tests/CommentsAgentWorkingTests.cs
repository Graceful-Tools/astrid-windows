using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// A task's comments say that an agent is working on an answer (task 7ef844c8, ADEV-1309).
/// </summary>
public sealed class CommentsAgentWorkingTests
{
    private const string Working = "chat.agent_working";

    private static object[] Thread(params (string Id, bool Agent)[] comments) =>
        [.. comments.Select(comment => new
        {
            id = comment.Id,
            content = comment.Id,
            authorName = comment.Agent ? "Claude" : "Ada",
            authorIsAgent = comment.Agent,
        })];

    private static object Detail(string id, object[] comments) =>
        new { task = new { id, title = "Plan the trip" }, comments };

    private static async Task<(FakeCore Core, TaskDetailViewModel View, List<TaskCompletionSource> Waits)> Open(
        params (string Id, bool Agent)[] comments)
    {
        var core = new FakeCore()
            .AnswerOk("taskDetail", Detail("t1", Thread(comments)))
            .AnswerOk("refreshComments", Thread(comments));
        var waits = new List<TaskCompletionSource>();
        var view = new TaskDetailViewModel(core, _ =>
        {
            waits.Add(new TaskCompletionSource());
            return waits[^1].Task;
        });
        await view.OpenAsync("t1");
        return (core, view, waits);
    }

    [Fact]
    public async Task The_line_follows_the_events_for_the_open_task_only_task_7ef844c8()
    {
        var (_, view, _) = await Open(("k1", false));

        view.AgentTyping("t2", "Claude", true);
        view.AgentTyping(null, "Claude", true);
        Assert.False(view.ReplyStatus.IsShown);

        view.AgentTyping("t1", "Claude", true);
        Assert.Equal((Working, "Claude"), (view.ReplyStatus.WordsKey, view.ReplyStatus.AgentName));
        view.AgentTyping("t2", null, false);
        Assert.True(view.ReplyStatus.IsWorking);

        // It answered, or it failed: the server says the same thing.
        view.AgentTyping("t1", null, false);
        Assert.False(view.ReplyStatus.IsShown);
    }

    [Fact]
    public async Task An_agent_that_goes_quiet_ends_the_line_task_7ef844c8()
    {
        var (_, view, waits) = await Open(("k1", false));
        view.AgentTyping("t1", "Claude", true);

        waits[^1].SetResult();

        Assert.False(view.ReplyStatus.IsShown);
    }

    /// <summary>The answer ends it by itself, for when the stop never arrives. A person's comment does not.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Only_an_agents_new_comment_ends_the_line_task_7ef844c8(bool agent, bool stillShown)
    {
        // An agent has already spoken here, so its old comment must not count as the answer.
        var (core, view, _) = await Open(("k1", false), ("k2", true));
        view.AgentTyping("t1", "Claude", true);
        core.AnswerOk("taskDetail", Detail("t1", Thread(("k1", false), ("k2", true))));
        await view.ReloadAsync();
        Assert.True(view.ReplyStatus.IsWorking);

        core.AnswerOk("taskDetail", Detail("t1", Thread(("k1", false), ("k2", true), ("k3", agent))));
        await view.ReloadAsync();

        Assert.Equal(stillShown, view.ReplyStatus.IsShown);
    }

    /// <summary>The first fetch brings what was said before the pane opened, which answers nothing.</summary>
    [Fact]
    public async Task Old_comments_arriving_as_the_task_opens_are_not_the_answer_task_7ef844c8()
    {
        var core = new FakeCore()
            .AnswerOk("taskDetail", Detail("t1", Thread()))
            .AnswerOk("refreshComments", Thread(("k1", true)));
        core.Hold("refreshComments");
        var view = new TaskDetailViewModel(core, _ => new TaskCompletionSource().Task);
        var opening = view.OpenAsync("t1");

        view.AgentTyping("t1", "Claude", true);
        core.Release("refreshComments");
        await opening;

        Assert.Single(view.Comments);
        Assert.True(view.ReplyStatus.IsWorking);
    }

    [Fact]
    public async Task Another_task_or_a_shut_pane_starts_with_nothing_said_task_7ef844c8()
    {
        var (core, view, _) = await Open(("k1", false));
        view.AgentTyping("t1", "Claude", true);
        core.AnswerOk("taskDetail", Detail("t2", Thread())).AnswerOk("refreshComments", Thread());
        await view.OpenAsync("t2");
        Assert.False(view.ReplyStatus.IsShown);

        view.AgentTyping("t2", "Claude", true);
        await view.CloseAsync();
        Assert.False(view.ReplyStatus.IsShown);
    }

    [Fact]
    public void A_typing_change_names_its_task_task_7ef844c8()
    {
        var change = ChangeNotification.Parse(
            """{"change":"agentTyping","channelId":null,"taskId":"t1","agentName":"Claude","active":true}""");
        Assert.Equal((null, "t1", "Claude", true),
            (change.ChannelId, change.TaskId, change.AgentName, change.Active));
    }

    /// <summary>The window hands a task's event to the open task, with the chat shut, and not to the chat.</summary>
    [Fact]
    public async Task The_window_carries_the_event_to_the_open_task_task_7ef844c8()
    {
        var core = new FakeCore()
            .AnswerOk("taskDetail", Detail("t1", Thread()))
            .AnswerOk("refreshComments", Thread());
        using var shell = new ShellViewModel(core, work => work().GetAwaiter().GetResult());
        await shell.Detail.OpenAsync("t1");

        core.NotifyTaskTyping("t1", "Claude", true);
        Assert.Equal(Working, shell.Detail.ReplyStatus.WordsKey);
        Assert.False(shell.Chat.ReplyStatus.IsShown);

        core.NotifyTyping("c7", "Claude", false);
        Assert.True(shell.Detail.ReplyStatus.IsWorking);
        core.NotifyTaskTyping("t1", null, false);
        Assert.False(shell.Detail.ReplyStatus.IsShown);
    }
}
