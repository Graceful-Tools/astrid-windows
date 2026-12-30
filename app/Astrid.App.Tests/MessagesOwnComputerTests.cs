using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// "I run it" or "Astrid runs it" for Messages, and the line that says where an answer is
/// (task b3ac35c9, ADEV-1288).
/// </summary>
public sealed class MessagesOwnComputerTests
{
    private const string Working = "chat.agent_working";
    private const string Waiting = "chat.computer.waiting";
    private const string Offline = "chat.computer.offline";

    /// <summary>A clock the test moves: every wait is held until it is let go.</summary>
    private sealed class Clock
    {
        private readonly List<(TimeSpan Length, TaskCompletionSource Done)> _waits = [];

        public Task Wait(TimeSpan length)
        {
            var done = new TaskCompletionSource();
            _waits.Add((length, done));
            return done.Task;
        }

        /// <summary>End every wait of this length that has begun.</summary>
        public void Pass(TimeSpan length)
        {
            var due = _waits.Where(wait => wait.Length == length).ToList();
            _waits.RemoveAll(wait => wait.Length == length);
            due.ForEach(wait => wait.Done.SetResult());
        }
    }

    private static object Panel(params (string Id, bool Mine)[] messages) => new
    {
        channelId = "c7",
        name = "My Tasks",
        messages = messages.Select(message => new
        {
            id = message.Id,
            content = message.Id,
            authorName = message.Mine ? "Jon" : "Astrid",
            isMine = message.Mine,
        }).ToArray(),
    };

    private static object Computer(string? state, string? agentName = null, bool online = true,
        string? lastSeenAt = "2026-12-27T00:00:00.000Z") => new
    {
        enabled = true,
        computer = new { online, lastSeenAt, name = "PC" },
        status = state is null ? null : new { state, agentName },
    };

    private static async Task<(FakeCore Core, ChatViewModel Chat, Clock Clock)> Open(
        string listId = "virtual:my-tasks", object? computer = null, bool offline = false)
    {
        var core = new FakeCore()
            .AnswerOk("chat", Panel(("m0", true)))
            .AnswerOk("refreshChat", Panel(("m0", true)))
            .AnswerOk("chatComputer", computer ?? Computer(null));
        var clock = new Clock();
        var chat = new ChatViewModel(core, clock.Wait, () => offline);
        await chat.OpenAsync(listId);
        return (core, chat, clock);
    }

    /// <summary>What a send answers, with the core's decision on who replies (task 5cfd0ede).</summary>
    private static object Sent(string responder) => new
    {
        id = "temp_1",
        astridReply = new { responder, prompt = "what is due?" },
    };

    [Fact]
    public async Task Working_shows_before_the_transcript_is_read_again_task_b3ac35c9()
    {
        var (core, chat, _) = await Open();
        Assert.False(chat.ReplyStatus.IsShown);
        core.AnswerOk("sendChatMessage", Sent("server")).AnswerOk("chat", Panel(("m0", true), ("temp_1", true)));
        core.Hold("chat");

        var sending = chat.SendAsync("what is due?");

        Assert.Equal(Working, chat.ReplyStatus.WordsKey);
        Assert.Equal(BrandDefaults.AgentName, chat.ReplyStatus.AgentName);
        core.Release("chat");
        Assert.True(await sending);
        // The person's own message coming back is not the answer.
        Assert.True(chat.ReplyStatus.IsWorking);
    }

    /// <summary>The decision is the core's, so the shell goes by it and asks nothing else.</summary>
    [Theory]
    [InlineData("nobody", false)]
    [InlineData("onDevice", false)]
    [InlineData("server", true)]
    public async Task Working_shows_when_the_send_says_the_server_answers_task_5cfd0ede(string responder, bool shown)
    {
        var (core, chat, _) = await Open("l1");
        core.AnswerOk("sendChatMessage", Sent(responder)).AnswerOk("chat", Panel(("m0", true)));
        var before = core.Sent.Count;

        await chat.SendAsync("what is due?");

        Assert.Equal(shown, chat.ReplyStatus.IsShown);
        Assert.Equal(["sendChatMessage", "chat"], core.SentKinds().Skip(before));
    }

    /// <summary>A list chosen while a message is being sent must not get the message, or the line.</summary>
    [Fact]
    public async Task A_message_goes_to_the_conversation_it_was_typed_in_task_9a89d113()
    {
        var (core, chat, _) = await Open();
        core.Hold("sendChatMessage")
            .AnswerOk("sendChatMessage", Sent("server"))
            .AnswerOk("chat", new { channelId = "c8", messages = Array.Empty<object>() })
            .AnswerOk("refreshChat", new { channelId = "c8", messages = Array.Empty<object>() })
            .AnswerOk("chatComputer", Computer(null));

        var sending = chat.SendAsync("what is due?");
        await chat.OpenAsync("l2");
        core.Release("sendChatMessage");
        Assert.True(await sending);

        var sent = Assert.Single(core.Sent, one => one.Contains("sendChatMessage"));
        Assert.Contains("\"channelId\":\"c7\"", sent);
        Assert.False(chat.ReplyStatus.IsShown);
    }

    [Fact]
    public async Task Nothing_is_working_on_a_message_that_has_not_left_task_b3ac35c9()
    {
        var (core, chat, _) = await Open(offline: true);
        core.AnswerOk("sendChatMessage", Sent("server")).AnswerOk("chat", Panel(("m0", true)));

        await chat.SendAsync("what is due?");

        Assert.False(chat.ReplyStatus.IsShown);
    }

    [Fact]
    public async Task A_refused_send_shows_no_line_task_b3ac35c9()
    {
        var (core, chat, _) = await Open();
        core.AnswerFailure("sendChatMessage", AstridFailureKind.BadRequest);

        Assert.False(await chat.SendAsync("what is due?"));

        Assert.False(chat.ReplyStatus.IsShown);
    }

    [Fact]
    public async Task The_answer_ends_the_line_task_b3ac35c9()
    {
        var (core, chat, _) = await Open();
        chat.AgentTyping("c7", "Astrid", true);
        core.AnswerOk("refreshChat", Panel(("m0", true), ("m1", false)));

        await chat.RefreshAsync();

        Assert.False(chat.ReplyStatus.IsShown);
    }

    [Fact]
    public async Task Typing_follows_the_events_for_this_conversation_only_task_b3ac35c9()
    {
        var (_, chat, clock) = await Open();

        chat.AgentTyping("c8", "Claude", true);
        chat.AgentTyping(null, "Claude", true);
        Assert.False(chat.ReplyStatus.IsShown);

        chat.AgentTyping("c7", "Claude", true);
        Assert.Equal("Claude", chat.ReplyStatus.AgentName);
        chat.AgentTyping("c7", null, false);
        Assert.False(chat.ReplyStatus.IsShown);

        // The first start's time running out does not end the second.
        chat.AgentTyping("c7", "Claude", true);
        clock.Pass(TimeSpan.FromHours(1));
        Assert.True(chat.ReplyStatus.IsWorking);
        clock.Pass(ChatReplyStatus.TypingLasts);
        Assert.False(chat.ReplyStatus.IsShown);
    }

    [Fact]
    public async Task A_renewal_keeps_the_line_past_the_first_starts_time_task_b3ac35c9()
    {
        var waits = new List<TaskCompletionSource>();
        var status = new ChatReplyStatus(_ =>
        {
            waits.Add(new TaskCompletionSource());
            return waits[^1].Task;
        });

        var first = status.StartedAsync("Astrid");
        var renewed = status.StartedAsync("Astrid");
        waits[0].SetResult();
        await first;
        Assert.True(status.IsWorking);

        waits[1].SetResult();
        await renewed;
        Assert.False(status.IsShown);
    }

    [Theory]
    [InlineData("waiting", Waiting, false)]
    [InlineData("offline", Offline, false)]
    [InlineData("working", Working, true)]
    public async Task Opening_a_conversation_shows_the_saved_state_task_b3ac35c9(
        string state, string words, bool working)
    {
        var (core, chat, _) = await Open(computer: Computer(state, "Claude"));

        Assert.Equal(words, chat.ReplyStatus.WordsKey);
        Assert.Equal(working, chat.ReplyStatus.IsWorking);
        Assert.Equal("Claude", chat.ReplyStatus.AgentName);
        Assert.Contains(core.Sent, sent => sent.Contains("chatComputer") && sent.Contains("\"channelId\":\"c7\""));
    }

    /// <summary>The saved state is the better answer, and once it is gone the dots do not come back.</summary>
    [Fact]
    public async Task The_computers_state_takes_over_from_working_task_b3ac35c9()
    {
        var (core, chat, _) = await Open();
        core.AnswerOk("sendChatMessage", Sent("server")).AnswerOk("chat", Panel(("m0", true)));
        await chat.SendAsync("what is due?");
        Assert.True(chat.ReplyStatus.IsWorking);
        core.AnswerOk("chatComputer", Computer("waiting", "Astrid"));

        await chat.ReadComputerAsync();
        Assert.Equal(Waiting, chat.ReplyStatus.WordsKey);

        core.AnswerOk("chatComputer", Computer(null));
        await chat.ReadComputerAsync();
        Assert.False(chat.ReplyStatus.IsShown);
    }

    /// <summary>A computer going quiet has no event, so an open message is read again.</summary>
    [Fact]
    public async Task A_waiting_message_is_read_again_until_it_is_answered_task_b3ac35c9()
    {
        var (core, chat, clock) = await Open(computer: Computer("working"));

        core.AnswerOk("chatComputer", Computer("offline", online: false));
        clock.Pass(ChatViewModel.ComputerReadEvery);
        Assert.Equal(Offline, chat.ReplyStatus.WordsKey);

        // A read that fails keeps what is drawn, and the next one tries again.
        core.AnswerFailure("chatComputer", AstridFailureKind.Offline);
        clock.Pass(ChatViewModel.ComputerReadEvery);
        Assert.Equal(Offline, chat.ReplyStatus.WordsKey);

        core.AnswerOk("chatComputer", Computer(null));
        clock.Pass(ChatViewModel.ComputerReadEvery);
        Assert.False(chat.ReplyStatus.IsShown);

        var reads = core.SentKinds().Count(kind => kind == "chatComputer");
        clock.Pass(ChatViewModel.ComputerReadEvery);
        Assert.Equal(reads, core.SentKinds().Count(kind => kind == "chatComputer"));
    }

    [Fact]
    public async Task A_shut_pane_reads_for_nobody_task_b3ac35c9()
    {
        var (core, chat, clock) = await Open(computer: Computer("waiting"));

        chat.Closed();
        clock.Pass(ChatViewModel.ComputerReadEvery);

        Assert.False(chat.ReplyStatus.IsShown);
        Assert.Single(core.SentKinds(), kind => kind == "chatComputer");
    }

    [Fact]
    public void A_typing_change_carries_who_and_where_task_b3ac35c9()
    {
        var began = ChangeNotification.Parse(
            """{"change":"agentTyping","channelId":"c7","taskId":null,"agentName":"Claude","active":true}""");
        Assert.Equal(("c7", "Claude", true), (began.ChannelId, began.AgentName, began.Active));

        var ended = ChangeNotification.Parse(
            """{"change":"agentTyping","channelId":"c7","taskId":null,"agentName":null,"active":false}""");
        Assert.Equal(("c7", null, false), (ended.ChannelId, ended.AgentName, ended.Active));
    }

    /// <summary>The window carries both changes to the pane, and catches up after a reconnect.</summary>
    [Fact]
    public async Task The_window_follows_live_changes_task_b3ac35c9()
    {
        var core = new FakeCore()
            .AnswerOk("chat", Panel(("m0", true)))
            .AnswerOk("refreshChat", Panel(("m0", true)))
            .AnswerOk("chatComputer", Computer(null));
        using var shell = new ShellViewModel(core, work => work().GetAwaiter().GetResult());
        await shell.ShowChatAsync(true);

        core.NotifyTyping("c7", "Claude", true);
        Assert.Equal(Working, shell.Chat.ReplyStatus.WordsKey);

        core.AnswerOk("chatComputer", Computer("waiting"));
        core.Notify("chatComputer", "c7");
        Assert.Equal(Waiting, shell.Chat.ReplyStatus.WordsKey);

        core.AnswerOk("chatComputer", Computer("offline"));
        core.NotifyStream(live: true);
        Assert.Equal(Offline, shell.Chat.ReplyStatus.WordsKey);

        await shell.ShowChatAsync(false);
        core.NotifyTyping("c7", "Claude", true);
        Assert.False(shell.Chat.ReplyStatus.IsShown);
    }

    // ── Settings ─────────────────────────────────────────────────────────────────────────────

    private static FakeCore Hub(string? messages, FakeCore? core = null) =>
        (core ?? new FakeCore()).AnswerOk("agents", new
        {
            agents = Array.Empty<object>(),
            modes = messages is null
                ? new Dictionary<string, string> { ["claude"] = "polling" }
                : new Dictionary<string, string> { ["claude"] = "polling", ["astrid"] = messages },
            credentials = Array.Empty<object>(),
            copilot = new { connected = false },
        });

    [Fact]
    public async Task The_choice_is_drawn_only_when_the_server_offers_it_task_b3ac35c9()
    {
        var core = Hub(null);
        var agents = new SettingsViewModel(core).Agents;

        await agents.LoadAgentsAsync();

        Assert.False(agents.OffersMessagesChoice);
        Assert.True(agents.AstridAnswers);
        Assert.DoesNotContain("chatComputer", core.SentKinds());
    }

    /// <summary>A choice made on another device is what the next load draws.</summary>
    [Fact]
    public async Task A_choice_made_elsewhere_shows_here_task_b3ac35c9()
    {
        var core = Hub("api");
        var agents = new SettingsViewModel(core).Agents;
        await agents.LoadAgentsAsync();
        Assert.True(agents.OffersMessagesChoice);
        Assert.Equal("chat.computer.server_note", agents.MessagesNoteKey);

        Hub("polling", core).AnswerOk("chatComputer", Computer(null));
        await agents.LoadAgentsAsync();

        Assert.True(agents.ComputerAnswers);
        Assert.False(agents.AstridAnswers);
        Assert.Equal("chat.computer.agent_note", agents.MessagesNoteKey);
        Assert.Equal("2026-12-27T00:00:00.000Z", agents.ComputerLastSeen);
        Assert.Null(agents.ComputerTestKey);
    }

    [Fact]
    public async Task Choosing_saves_Astrids_mode_and_a_refusal_puts_it_back_task_b3ac35c9()
    {
        var core = Hub("api");
        var agents = new SettingsViewModel(core).Agents;
        await agents.LoadAgentsAsync();

        core.AnswerOk("setAgentMode").AnswerOk("chatComputer", Computer(null, online: false, lastSeenAt: null));
        Assert.True(await agents.ChooseMessagesRunnerAsync(ownComputer: true));
        var sent = core.Sent.Single(command => command.Contains("setAgentMode"));
        Assert.Contains("\"agent\":\"astrid\"", sent);
        Assert.Contains("\"mode\":\"polling\"", sent);
        Assert.True(agents.ComputerAnswers);
        Assert.False(agents.HasComputerLastSeen);

        core.AnswerFailure("setAgentMode", AstridFailureKind.BadRequest);
        Assert.False(await agents.ChooseMessagesRunnerAsync(ownComputer: false));
        Assert.True(agents.ComputerAnswers);
    }

    /// <summary>
    /// The whole command, as web's <c>MessagesRunner.tsx</c> has it: web's copy once lost a space
    /// and could not run. 1.6 is the first version that can answer with Codex.
    /// </summary>
    [Theory]
    [InlineData("claude")]
    [InlineData("copilot")]
    [InlineData("codex")]
    public void The_setup_command_is_webs_word_for_word_task_7800b5ad(string harness)
    {
        var agents = new SettingsViewModel(new FakeCore()).Agents;
        agents.MessagesAgent = agents.MessagesAgents.Single(agent => agent.Harness == harness);

        Assert.Equal(
            $"npx --yes --package=@gracefultools/astrid-sdk@1.6 astrid-agent chat --install --harness {harness}",
            agents.ComputerCommand);
    }

    /// <summary>Those web's <c>CHAT_HARNESSES</c> accepts and no other, Claude Code first and chosen.</summary>
    [Fact]
    public void It_asks_which_agent_and_Claude_Code_is_chosen_task_fca90c96()
    {
        var agents = new SettingsViewModel(new FakeCore()).Agents;

        Assert.Equal(["Claude Code", "GitHub Copilot", "Codex"], agents.MessagesAgents.Select(agent => agent.Name));
        Assert.Same(agents.MessagesAgents[0], agents.MessagesAgent);
        Assert.Equal("chat.computer.install_agent", agents.MessagesAgent.InstallKey);
        Assert.Equal("Claude", agents.MessagesAgent.Plan);
        Assert.Equal("chat.computer.model_note", agents.MessagesAgent.ModelNoteKey);
    }

    /// <summary>
    /// Copilot's helper reads the sign-in of GitHub's command line, so its first step is its own,
    /// and the line about Claude's models is not said of it.
    /// </summary>
    [Fact]
    public void Another_agent_changes_every_step_that_names_one_task_fca90c96()
    {
        var agents = new SettingsViewModel(new FakeCore()).Agents;
        var raised = new List<string?>();
        agents.PropertyChanged += (_, change) => raised.Add(change.PropertyName);

        agents.MessagesAgent = agents.MessagesAgents[1];

        Assert.Equal("chat.computer.install_copilot", agents.MessagesAgent.InstallKey);
        Assert.Equal("GitHub Copilot", agents.MessagesAgent.Plan);
        Assert.Null(agents.MessagesAgent.ModelNoteKey);
        Assert.Contains(nameof(agents.MessagesAgent), raised);
        Assert.Contains(nameof(agents.ComputerCommand), raised);

        // A picker with nothing selected for a moment does not clear the choice.
        agents.MessagesAgent = null!;
        Assert.Equal("copilot", agents.MessagesAgent.Harness);
    }

    /// <summary>
    /// Codex takes the shared first step and the plan it is paid from, and says nothing of Claude's models.
    /// </summary>
    [Fact]
    public void Codex_is_installed_like_Claude_Code_and_paid_by_ChatGPT_task_65c53d9a()
    {
        var codex = MessagesAgent.All.Single(agent => agent.Harness == "codex");

        Assert.Equal("Codex", codex.Name);
        Assert.Equal("ChatGPT", codex.Plan);
        Assert.Equal("chat.computer.install_agent", codex.InstallKey);
        Assert.Null(codex.ModelNoteKey);
    }

    /// <summary>The pair is the chosen agent's, so one made for another agent does not stay on screen.</summary>
    [Fact]
    public async Task The_pair_is_made_for_the_chosen_agent_task_fca90c96()
    {
        var core = new FakeCore()
            .AnswerOk("mintTransportCredentials", new { clientId = "astrid_client_mine", clientSecret = "shh", name = "" })
            .AnswerOk("mintTransportCredentials", new { clientId = "astrid_client_mine", clientSecret = "shh", name = "" });
        var agents = new SettingsViewModel(core).Agents;
        Assert.True(await agents.MintComputerCredentialsAsync());

        agents.MessagesAgent = agents.MessagesAgents[1];
        Assert.True(agents.OffersComputerCredentials);

        Assert.True(await agents.MintComputerCredentialsAsync());
        Assert.Contains("\"agent\":\"copilot\"",
            core.Sent.Last(command => command.Contains("mintTransportCredentials")));
    }

    /// <summary>A pair the server was still making when the agent changed belongs to the other agent.</summary>
    [Fact]
    public async Task A_pair_that_arrives_after_the_agent_changed_is_not_shown_task_fca90c96()
    {
        var core = new FakeCore()
            .AnswerOk("mintTransportCredentials", new { clientId = "astrid_client_mine", clientSecret = "shh", name = "" });
        var agents = new SettingsViewModel(core).Agents;
        core.Hold("mintTransportCredentials");
        var minting = agents.MintComputerCredentialsAsync();

        agents.MessagesAgent = agents.MessagesAgents[1];
        core.Release("mintTransportCredentials");

        Assert.False(await minting);
        Assert.True(agents.OffersComputerCredentials);
        Assert.True(agents.CanCreateComputerCredentials);
    }

    /// <summary>
    /// The command asks for a client ID and secret, so the step above it makes them: web's
    /// <c>ownComputer</c> preset, shown once and forgotten when Settings closes.
    /// </summary>
    [Fact]
    public async Task The_setup_creates_the_pair_the_command_asks_for_task_0d73634d()
    {
        var core = new FakeCore()
            .AnswerOk("mintTransportCredentials", new { clientId = "astrid_client_mine", clientSecret = "shh", name = "" });
        var agents = new SettingsViewModel(core).Agents;
        Assert.True(agents.OffersComputerCredentials);
        Assert.True(agents.CanCreateComputerCredentials);

        Assert.True(await agents.MintComputerCredentialsAsync());

        var sent = core.Sent.Single(command => command.Contains("mintTransportCredentials"));
        Assert.Contains("\"preset\":\"ownComputer\"", sent);
        Assert.Contains("\"agent\":\"claude\"", sent);
        Assert.Equal("astrid_client_mine", agents.ComputerCredentials?.ClientId);
        Assert.Equal("shh", agents.ComputerCredentials?.ClientSecret);
        Assert.True(agents.HasComputerCredentials);
        Assert.False(agents.OffersComputerCredentials);

        agents.ForgetComputerCredentials();
        Assert.Null(agents.ComputerCredentials);
        Assert.True(agents.OffersComputerCredentials);
    }

    [Fact]
    public async Task A_refused_pair_leaves_the_button_to_press_again_task_0d73634d()
    {
        var core = new FakeCore().AnswerFailure("mintTransportCredentials", AstridFailureKind.BadRequest);
        var agents = new SettingsViewModel(core).Agents;

        Assert.False(await agents.MintComputerCredentialsAsync());

        Assert.False(agents.HasComputerCredentials);
        Assert.True(agents.OffersComputerCredentials);
        Assert.True(agents.CanCreateComputerCredentials);
    }

    [Theory]
    [InlineData(true, "chat.computer.connected")]
    [InlineData(false, "chat.computer.not_seen")]
    public async Task Test_says_whether_the_computer_has_checked_in_task_b3ac35c9(bool online, string words)
    {
        var core = Hub("polling").AnswerOk("chatComputer", Computer(null, online: false, lastSeenAt: null));
        var agents = new SettingsViewModel(core).Agents;
        await agents.LoadAgentsAsync();
        Assert.Null(agents.ComputerTestKey);

        core.AnswerOk("chatComputer", Computer(null, online: online));
        await agents.TestComputerAsync();

        Assert.Equal(words, agents.ComputerTestKey);
        Assert.True(agents.CanTestComputer);
    }
}
