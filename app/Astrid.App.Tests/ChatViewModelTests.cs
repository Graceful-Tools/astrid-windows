using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

public sealed class ChatViewModelTests
{
    private static object Panel(params (string Content, bool Mine, bool Pending, string? Author)[] messages) => new
    {
        channelId = "c1",
        name = "Work",
        messages = messages.Select((message, index) => new
        {
            id = $"m{index}",
            content = message.Content,
            authorName = message.Author,
            initials = message.Author is null ? "" : message.Author[..2].ToUpperInvariant(),
            isMine = message.Mine,
            isPending = message.Pending,
            isSystem = message.Author is null,
        }).ToArray(),
    };

    /// <summary>
    /// The cache first, the server second. Opening a conversation onto a spinner when every
    /// message in it is already on this machine is the difference between an app that feels local
    /// and one that does not.
    /// </summary>
    [Fact]
    public async Task Opening_reads_the_cache_before_it_asks_the_server()
    {
        var core = new FakeCore()
            .AnswerOk("chat", Panel(("morning", true, false, "Jon")))
            .AnswerOk("refreshChat", Panel(("morning", true, false, "Jon"), ("hello", false, false, "Dana")));
        var view = new ChatViewModel(core);

        await view.OpenAsync("l1");

        Assert.Equal(["chat", "refreshChat"], core.SentKinds());
        Assert.Equal(2, view.Messages.Count);
        Assert.True(view.HasChannel);
    }

    /// <summary>A message still in the Outbox says so, in the byline rather than as an error.</summary>
    [Fact]
    public async Task A_message_that_has_not_been_delivered_says_sending()
    {
        var core = new FakeCore()
            .AnswerOk("chat", Panel(("on my way", true, true, "Jon")))
            .AnswerOk("refreshChat", Panel(("on my way", true, true, "Jon")));
        var view = new ChatViewModel(core);

        await view.OpenAsync("l1");

        // "sending" is a word, so it lives in the shell; the model carries the fact.
        Assert.True(view.Messages[0].IsPending);
        Assert.Equal("Jon", view.Messages[0].AuthorName);
    }

    /// <summary>"Dana joined the list" is nobody's message and gets no byline.</summary>
    [Fact]
    public async Task A_message_the_server_wrote_has_no_byline()
    {
        var core = new FakeCore()
            .AnswerOk("chat", Panel(("Dana joined the list", false, false, null)))
            .AnswerOk("refreshChat", Panel(("Dana joined the list", false, false, null)));
        var view = new ChatViewModel(core);

        await view.OpenAsync("l1");

        Assert.True(view.Messages[0].IsSystem);
        Assert.Null(view.Messages[0].AuthorName);
    }

    /// <summary>
    /// Chat is a feature a deployment can be without: no channel means an empty panel with the box
    /// disabled, not an error.
    /// </summary>
    [Fact]
    public async Task A_list_with_no_conversation_shows_an_empty_panel()
    {
        var core = new FakeCore()
            .AnswerOk("chat", new { channelId = (string?)null, messages = Array.Empty<object>() })
            .AnswerOk("refreshChat", new { channelId = (string?)null, messages = Array.Empty<object>() });
        var view = new ChatViewModel(core);

        await view.OpenAsync("l1");

        Assert.False(view.HasChannel);
        Assert.True(view.IsEmpty);
        Assert.Null(view.ErrorMessage);
    }

    [Fact]
    public async Task Sending_puts_the_message_in_the_transcript()
    {
        var core = new FakeCore()
            .AnswerOk("chat", Panel())
            .AnswerOk("refreshChat", Panel())
            .AnswerOk("sendChatMessage")
            .AnswerOk("chat", Panel(("on my way", true, true, "Jon")));
        var view = new ChatViewModel(core);
        await view.OpenAsync("l1");

        Assert.True(await view.SendAsync("on my way"));

        Assert.Single(view.Messages);
        Assert.Contains("\"content\":\"on my way\"", core.Sent.First(sent => sent.Contains("sendChatMessage")));
    }

    /// <summary>A stray Enter is not a message.</summary>
    [Fact]
    public async Task An_empty_message_is_not_sent()
    {
        var core = new FakeCore()
            .AnswerOk("chat", Panel())
            .AnswerOk("refreshChat", Panel());
        var view = new ChatViewModel(core);
        await view.OpenAsync("l1");

        Assert.False(await view.SendAsync("   "));

        Assert.DoesNotContain("sendChatMessage", core.SentKinds());
    }

    /// <summary>My Tasks' conversation open, with one message about to be sent in it.</summary>
    private static async Task<(FakeCore Core, ChatViewModel View)> Talking(string listId = "virtual:my-tasks")
    {
        var core = new FakeCore()
            .AnswerOk("chat", Panel())
            .AnswerOk("refreshChat", Panel())
            .AnswerOk("sendChatMessage", new { id = "temp_1" })
            .AnswerOk("chat", Panel(("what is due?", true, true, "Jon")));
        var view = new ChatViewModel(core);
        await view.OpenAsync(listId);
        return (core, view);
    }

    private static List<string> Asked(FakeCore core) =>
        core.Sent.Where(sent => sent.Contains("\"requestAstridResponse\"")).ToList();

    /// <summary>
    /// The server leaves Astrid's reply to the client that sent the message, and this one never
    /// asked, so she never answered (task cc6c4aaa, ADEV-1299).
    /// </summary>
    [Fact]
    public async Task A_message_to_Astrid_asks_the_server_for_her_reply_task_cc6c4aaa()
    {
        var (core, view) = await Talking();
        core.AnswerOk("resolveIds", new { temp_1 = "m1" }).AnswerOk("requestAstridResponse");

        Assert.True(await view.SendAsync("what is due?"));

        var asked = Assert.Single(Asked(core));
        Assert.Contains("\"channelId\":\"c1\"", asked);
        Assert.Contains("\"messageId\":\"m1\"", asked);
        Assert.Contains("\"content\":\"what is due?\"", asked);
    }

    /// <summary>In a list she is asked when she is mentioned, and the mention is not her question.</summary>
    [Fact]
    public async Task A_mention_in_a_list_asks_without_the_mention_task_cc6c4aaa()
    {
        var (core, view) = await Talking("l1");
        core.AnswerOk("resolveIds", new { temp_1 = "m1" }).AnswerOk("requestAstridResponse");

        await view.SendAsync("@[Astrid](ai-agent-astrid) what is due?");

        Assert.Contains("\"content\":\"what is due?\"", Assert.Single(Asked(core)));
    }

    [Fact]
    public async Task A_message_to_somebody_else_asks_nobody_task_cc6c4aaa()
    {
        var (core, view) = await Talking("l1");

        await view.SendAsync("on my way");
        await view.AskAstridAsync();

        Assert.DoesNotContain("resolveIds", core.SentKinds());
        Assert.Empty(Asked(core));
    }

    /// <summary>
    /// The server knows nothing of a temporary id, so she is asked once the message is delivered,
    /// and once only.
    /// </summary>
    [Fact]
    public async Task A_message_still_waiting_to_be_sent_is_not_asked_about_until_it_is_task_cc6c4aaa()
    {
        var (core, view) = await Talking();
        core.AnswerOk("resolveIds", new { });

        Assert.True(await view.SendAsync("what is due?"));
        Assert.Empty(Asked(core));

        core.AnswerOk("resolveIds", new { temp_1 = "m1" }).AnswerOk("requestAstridResponse");
        await view.AskAstridAsync();
        await view.AskAstridAsync();

        Assert.Contains("\"messageId\":\"m1\"", Assert.Single(Asked(core)));
    }

    /// <summary>The message is already sent. What became of the request is not its failure.</summary>
    [Fact]
    public async Task A_refused_request_does_not_fail_the_message_task_cc6c4aaa()
    {
        var (core, view) = await Talking();
        core.AnswerOk("resolveIds", new { temp_1 = "m1" })
            .AnswerFailure("requestAstridResponse", AstridFailureKind.Refused, "no");

        Assert.True(await view.SendAsync("what is due?"));
        await view.AskAstridAsync();

        Assert.Null(view.ErrorMessage);
        Assert.Single(view.Messages);
        Assert.Single(Asked(core));
    }

    /// <summary>The network went between the delivery and the request: she is asked again later.</summary>
    [Fact]
    public async Task A_request_that_could_not_leave_is_made_again_task_cc6c4aaa()
    {
        var (core, view) = await Talking();
        core.AnswerOk("resolveIds", new { temp_1 = "m1" })
            .AnswerFailure("requestAstridResponse", AstridFailureKind.Offline, "no network");
        Assert.True(await view.SendAsync("what is due?"));

        core.AnswerOk("resolveIds", new { temp_1 = "m1" }).AnswerOk("requestAstridResponse");
        await view.AskAstridAsync();

        Assert.Equal(2, Asked(core).Count);
        Assert.Null(view.ErrorMessage);
    }

    /// <summary>
    /// A list with Dana on it, two tasks, and Astrid among the account's agents, as the cache
    /// answers them. Astrid is on no list, which is why she is not in the list's members.
    /// </summary>
    private static FakeCore WithSomebodyToMention(FakeCore core, int times = 1)
    {
        for (var turn = 0; turn < times; turn++)
        {
            core.AnswerOk("lists", new object[]
                {
                    new
                    {
                        id = "l1",
                        name = "Work",
                        owner = new { id = "me", name = "Jon", email = "jon@x.io" },
                        listMembers = new[]
                        {
                            new
                            {
                                userId = "dana",
                                role = "member",
                                user = new { id = "dana", name = "Dana", email = "dana@x.io" },
                            },
                        },
                    },
                    new
                    {
                        id = "l2",
                        name = "Home",
                        owner = new { id = "sam", name = "Sam", email = "sam@x.io" },
                    },
                })
                .AnswerOk("assigneeOptions", new
                {
                    options = new object[]
                    {
                        new { userId = (string?)null },
                        new
                        {
                            userId = "ai-agent-astrid",
                            isAgent = true,
                            user = new
                            {
                                id = "ai-agent-astrid",
                                name = "Astrid",
                                email = "astrid@astrid.cc",
                                isAIAgent = true,
                            },
                        },
                        new
                        {
                            userId = "me",
                            isCurrentUser = true,
                            user = new { id = "me", name = "Jon", email = "jon@x.io" },
                        },
                    },
                })
                .AnswerOk("tasks", new object[]
                {
                    new { id = "t2", title = "Paint the fence", listIds = new[] { "l2" } },
                    new { id = "t1", title = "Push the release", listIds = new[] { "l1" } },
                });
        }
        return core;
    }

    /// <summary>
    /// The chat box had no picker, so "@Astrid" went out as those letters and nobody was mentioned
    /// (task dd6a4d23, ADEV-1300). Picked, she is mentioned, and so she is asked.
    /// </summary>
    [Fact]
    public async Task Picking_Astrid_in_a_lists_chat_and_sending_asks_her_task_dd6a4d23()
    {
        var (core, view) = await Talking("l1");
        WithSomebodyToMention(core)
            .AnswerOk("resolveIds", new { temp_1 = "m1" })
            .AnswerOk("requestAstridResponse");

        Assert.True(await view.Suggestions.SuggestAsync("@as", 3));
        var applied = await view.Suggestions.ApplyAsync(null, "@as", 3);
        Assert.Equal("@[Astrid](ai-agent-astrid) ", applied?.Text);
        Assert.Equal(applied?.Text.Length, applied?.Caret);
        Assert.False(view.Suggestions.HasRows, "the picker closes on a choice");

        Assert.True(await view.SendAsync(applied!.Text + "what is due?"));

        var asked = Assert.Single(Asked(core));
        Assert.Contains("\"messageId\":\"m1\"", asked);
        Assert.Contains("\"content\":\"what is due?\"", asked);
    }

    /// <summary>The agents and the people on this list: not the reader, and not another list's.</summary>
    [Fact]
    public async Task The_chat_box_offers_the_people_and_agents_on_the_list_task_dd6a4d23()
    {
        var (core, view) = await Talking("l1");
        WithSomebodyToMention(core);

        Assert.True(await view.Suggestions.SuggestAsync("hey @", 5));

        Assert.Equal(["Astrid", "Dana"], view.Suggestions.Rows.Select(row => row.Label));
        Assert.True(view.Suggestions.Rows[0].IsAgent);
    }

    /// <summary>Lists on "#", and tasks on "!" with the open list's first.</summary>
    [Fact]
    public async Task The_chat_box_offers_lists_and_tasks_task_dd6a4d23()
    {
        var (core, view) = await Talking("l1");
        WithSomebodyToMention(core, times: 2);

        Assert.True(await view.Suggestions.SuggestAsync("#", 1));
        Assert.Equal(["Work", "Home"], view.Suggestions.Rows.Select(row => row.Label));
        var applied = await view.Suggestions.ApplyAsync(view.Suggestions.Rows[1], "#", 1);
        Assert.Equal("#[Home](l2) ", applied?.Text);

        Assert.True(await view.Suggestions.SuggestAsync("!p", 2));
        Assert.Equal(["Push the release", "Paint the fence"], view.Suggestions.Rows.Select(row => row.Label));
    }

    /// <summary>
    /// The cache is read when a picker opens and not again for each letter, and plain words read
    /// nothing at all.
    /// </summary>
    [Fact]
    public async Task Typing_on_does_not_read_the_cache_again_task_dd6a4d23()
    {
        var (core, view) = await Talking("l1");
        WithSomebodyToMention(core);

        Assert.False(await view.Suggestions.SuggestAsync("on my way", 9));
        Assert.DoesNotContain("lists", core.SentKinds());

        Assert.True(await view.Suggestions.SuggestAsync("@", 1));
        Assert.True(await view.Suggestions.SuggestAsync("@da", 3));

        Assert.Equal("Dana", Assert.Single(view.Suggestions.Rows).Label);
        Assert.Single(core.SentKinds(), kind => kind == "lists");
    }

    /// <summary>Another list's people are not offered from the one that was open.</summary>
    [Fact]
    public async Task Opening_another_list_closes_the_picker_task_dd6a4d23()
    {
        var (core, view) = await Talking("l1");
        WithSomebodyToMention(core, times: 2);
        Assert.True(await view.Suggestions.SuggestAsync("@", 1));

        core.AnswerOk("chat", Panel()).AnswerOk("refreshChat", Panel());
        await view.OpenAsync("l2");
        Assert.False(view.Suggestions.HasRows);

        Assert.True(await view.Suggestions.SuggestAsync("@", 1));
        Assert.Equal(["Astrid", "Sam"], view.Suggestions.Rows.Select(row => row.Label));
    }

    /// <summary>
    /// An answer that arrives after the text moved on is dropped: the message was sent, and a
    /// picker over the empty box would take the next Return.
    /// </summary>
    [Fact]
    public async Task A_late_answer_does_not_open_the_picker_task_dd6a4d23()
    {
        var (core, view) = await Talking("l1");
        WithSomebodyToMention(core).Hold("lists");

        var late = view.Suggestions.SuggestAsync("@", 1);
        Assert.False(await view.Suggestions.SuggestAsync(string.Empty, 0));
        core.Release("lists");

        Assert.False(await late);
        Assert.False(view.Suggestions.HasRows);
    }

    /// <summary>
    /// A conversation that could not be caught up is not a red line: what is on screen is still
    /// true, and the next refresh carries the rest.
    /// </summary>
    [Fact]
    public async Task Failing_to_catch_up_while_offline_says_nothing()
    {
        var core = new FakeCore()
            .AnswerOk("chat", Panel(("morning", true, false, "Jon")))
            .AnswerFailure("refreshChat", AstridFailureKind.Offline, "no network");
        var view = new ChatViewModel(core);

        await view.OpenAsync("l1");

        Assert.Null(view.ErrorMessage);
        Assert.Single(view.Messages);
    }

    /// <summary>
    /// The bubble draws what the core drew, not the raw text (task 5f3453e2). A task id quoted in a
    /// conversation arrives as a run carrying its address, so the shell has only to draw it — which
    /// ids link at all is a rule about what the reader can see, and it lives in the core.
    /// </summary>
    [Fact]
    public async Task A_message_carries_the_drawn_blocks_and_a_linked_task_id_task_5f3453e2()
    {
        var panel = new
        {
            channelId = "c1",
            name = "Work",
            messages = new[]
            {
                new
                {
                    id = "m1",
                    content = "see AWTD-1007",
                    authorName = "Dana",
                    initials = "DA",
                    isMine = false,
                    isPending = false,
                    isSystem = false,
                    blocks = new object[]
                    {
                        new
                        {
                            kind = "paragraph",
                            inlines = new object[]
                            {
                                new { kind = "text", text = "see " },
                                new { kind = "text", text = "AWTD-1007", link = "https://astrid.cc/t/AWTD-1007" },
                            },
                        },
                    },
                },
            },
        };
        var core = new FakeCore().AnswerOk("chat", panel).AnswerOk("refreshChat", panel);
        var view = new ChatViewModel(core);

        await view.OpenAsync("l1");

        var message = Assert.Single(view.Messages);
        var paragraph = Assert.Single(message.Blocks);
        Assert.Contains(
            paragraph.Inlines,
            inline => inline.Text == "AWTD-1007" && inline.Link == "https://astrid.cc/t/AWTD-1007");
        Assert.Equal(
            "see AWTD-1007",
            message.Content);
    }
}
