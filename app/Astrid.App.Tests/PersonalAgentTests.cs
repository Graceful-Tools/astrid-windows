using System.Text.Json;
using System.Xml.Linq;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;
using static Astrid.App.Tests.BoardBadgeStyleTests;

namespace Astrid.App.Tests;

/// <summary>
/// Personal agents, "Jon's Claude" (task <c>72241d08</c>, ADEV-1401): the pickers say why one cannot
/// be given work, Connect an agent offers "just mine", and a list's settings hold your own agents and
/// who may give them work. Every rule asked here is the core's, through the real FFI.
/// </summary>
public sealed class PersonalAgentTests
{
    private const string Refused =
        """
        {"userId":"a","name":"Cathy's Claude","initials":"C","isAgent":true,"isAssignable":false,
         "image":"/api/v1/agent-icon/claude",
         "user":{"id":"a","agent":{"kind":"claude","owner":{"id":"cathy","name":"Cathy"},"isMine":false,"canAssign":false,
           "reason":{"code":"ownerOnly","key":"agents.personal.only_owner","owner":"Cathy"}}}}
        """;

    // ── The pickers ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Task72241d08_an_agent_its_owner_keeps_says_why_and_offers_no_connection()
    {
        var option = JsonSerializer.Deserialize<AssigneeOption>(Refused)!;

        Assert.False(option.IsAssignable);
        Assert.Equal("agents.personal.only_owner", option.Refusal?.Key);
        Assert.Equal(["Cathy"], option.Refusal!.Arguments);
        // Connecting it is its owner's business.
        Assert.False(option.NeedsConnection);
        Assert.Equal("/api/v1/agent-icon/claude", option.AgentImage);
    }

    [Theory]
    // An agent with no connection: the link, and no reason.
    [InlineData("""{"userId":"a","isAgent":true,"isAssignable":false}""", true, null)]
    // Your own agent, not connected yet.
    [InlineData("""{"userId":"a","isAgent":true,"isAssignable":false,"user":{"id":"a","agent":{"isMine":true,"canAssign":true}}}""", true, null)]
    // Refused by a server that gave no reason: the core's word for that.
    [InlineData("""{"userId":"a","isAgent":true,"isAssignable":false,"user":{"id":"a","agent":{"canAssign":false}}}""", false, "agents.personal.only_owner_no_name")]
    [InlineData("""{"userId":"a","isAgent":true,"isAssignable":true,"user":{"id":"a","agent":{"canAssign":true}}}""", false, null)]
    public void Task72241d08_a_row_says_one_thing_or_nothing(string json, bool connects, string? reason)
    {
        var option = JsonSerializer.Deserialize<AssigneeOption>(json)!;

        Assert.Equal(connects, option.NeedsConnection);
        Assert.Equal(reason, option.Refusal?.Key);
    }

    /// <summary>
    /// Only the search says whether an agent may be given work, and this shell never asked it. The
    /// cached rows are drawn at once, then drawn again with the answer.
    /// </summary>
    [Fact]
    public async Task Task72241d08_the_detail_picker_asks_the_server_who_may_be_given_the_task()
    {
        var core = new FakeCore()
            .AnswerOk("taskDetail", new { id = "t1", title = "Plan" })
            .AnswerOk("assigneeOptions", Options(assignable: true))
            .AnswerOk("searchUsers", Array.Empty<object>())
            .AnswerOk("assigneeOptions", Options(assignable: false));
        var view = new TaskDetailViewModel(core);
        await view.OpenAsync("t1");

        await view.LoadAssigneesAsync();

        Assert.False(Assert.Single(view.Assignees).IsAssignable);
        AssertSearched(core, "\"taskId\":\"t1\"");
    }

    [Fact]
    public async Task Task72241d08_with_no_connection_the_cached_rows_stand()
    {
        var core = new FakeCore()
            .AnswerOk("taskDetail", new { id = "t1", title = "Plan" })
            .AnswerOk("assigneeOptions", Options(assignable: true))
            .AnswerFailure("searchUsers", AstridFailureKind.Offline);
        var view = new TaskDetailViewModel(core);
        await view.OpenAsync("t1");

        await view.LoadAssigneesAsync();

        Assert.True(Assert.Single(view.Assignees).IsAssignable);
        Assert.Null(view.ErrorMessage);
    }

    [Fact]
    public async Task Task72241d08_the_leading_popover_opens_on_the_cache_and_then_asks()
    {
        var core = new FakeCore()
            .AnswerOk("assigneeOptions", Options(assignable: true))
            .AnswerOk("searchUsers", Array.Empty<object>())
            .AnswerOk("assigneeOptions", Options(assignable: false));
        var picker = new LeadingPickerViewModel(core, _ => Task.CompletedTask);
        await picker.OpenAsync(new TaskRow { Id = "t1", Title = "Plan" });
        Assert.DoesNotContain("searchUsers", core.SentKinds());

        Assert.True(await picker.RefreshAssigneesAsync());

        Assert.False(Assert.Single(picker.Assignees).IsAssignable);
        AssertSearched(core, "\"taskId\":\"t1\"");
    }

    [Fact]
    public async Task Task72241d08_quick_add_asks_for_its_list()
    {
        var core = new FakeCore()
            .AnswerOk("rowsForList", new { total = 0, offset = 0, rows = Array.Empty<object>() })
            .AnswerOk("quickAddDefaults", Defaults(assignable: true))
            .AnswerOk("searchUsers", Array.Empty<object>())
            .AnswerOk("quickAddDefaults", Defaults(assignable: false));
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Work");

        await view.RefreshQuickAddAssigneesAsync();

        Assert.False(Assert.Single(view.QuickAddAssignees).IsAssignable);
        AssertSearched(core, "\"listIds\":[\"l1\"]");
    }

    [Theory]
    [InlineData("TaskDetailPane.xaml")]
    [InlineData("TaskRowsView.xaml")]
    [InlineData("BoardView.xaml")]
    public void Task72241d08_every_picker_draws_the_reason_under_the_row(string view)
    {
        var template = XDocument.Load(AppPath("Views", view)).Descendants()
            .Single(element => element.Name.LocalName == "DataTemplate"
                && element.Attributes().Any(attribute => attribute.Value == "bindings:AssigneeOption"))
            .Elements().Single();

        var reason = template.Elements().Single(element => element.Name.LocalName == "TextBlock");
        Assert.StartsWith("{x:Bind Refusal,", (string?)reason.Attribute("Text"), StringComparison.Ordinal);
        Assert.Contains(template.Descendants(), element => element.Name.LocalName == "Image"
            && ((string?)element.Attribute("Source"))!.StartsWith("{x:Bind AgentImage,", StringComparison.Ordinal));
    }

    // ── The kind's icon ──────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("/api/v1/agent-icon/claude", "https://astrid.cc/api/v1/agent-icon/claude", true)]
    [InlineData("https://astrid.cc/api/v1/agent-icon/claude", "https://astrid.cc/api/v1/agent-icon/claude", true)]
    [InlineData("/images/agent.png", "https://astrid.cc/images/agent.png", false)]
    [InlineData("https://pictures.example/api/v1/agent-icon/x", "https://pictures.example/api/v1/agent-icon/x", false)]
    [InlineData("//elsewhere/share", null, false)]
    [InlineData("not an address", null, false)]
    [InlineData("", null, false)]
    [InlineData(null, null, false)]
    public void Task72241d08_a_path_on_the_server_is_a_picture_too(string? address, string? expected, bool icon)
    {
        var resolved = RemotePicture.Address(address, "https://astrid.cc/");

        Assert.Equal(expected, resolved?.AbsoluteUri);
        Assert.Equal(icon, resolved is not null && RemotePicture.IsAgentIcon(resolved, "https://astrid.cc/"));
    }

    /// <summary>The marks have no background, and the letters under the picture would show through.</summary>
    [Fact]
    public void Task72241d08_an_icon_is_drawn_on_white()
    {
        Assert.Equal(
            """<svg viewBox="-3 -3 30 30" role="img"><rect x="-3" y="-3" width="30" height="30" fill="#FFFFFF"/><path d="M0 0"/></svg>""",
            RemotePicture.OnWhite("""<svg viewBox="-3 -3 30 30" role="img"><path d="M0 0"/></svg>"""));
        Assert.Equal("<svg><g/></svg>", RemotePicture.OnWhite("<svg><g/></svg>"));
    }

    // ── Connect an agent ─────────────────────────────────────────────────────────────────────

    private static ConnectionFlowViewModel Connect(bool offersOwn, string? own = null) =>
        ConnectionFlowViewModel.ForAgent(AstridClient.ConnectionCatalog("Astrid", "astrid.cc"), "Claude", "claude",
            "claude", true, "https://astrid.cc", "astrid.cc", "Astrid", offersOwn, own);

    [Fact]
    public void Task72241d08_I_run_it_asks_just_mine_or_shared_then_shows_the_steps()
    {
        var flow = Connect(offersOwn: true);

        flow.ChooseSelf();
        Assert.Equal(ConnectionFlowStage.Whose, flow.Stage);
        Assert.Equal("polling", flow.ChosenMode);
        Assert.Empty(flow.Steps);

        flow.ChooseMine("Jon's Claude");
        Assert.Equal(ConnectionFlowStage.Steps, flow.Stage);
        Assert.Equal("Jon's Claude", flow.WorksAsAddress);
        Assert.True(flow.IsNewOwnAgent);
        // The same steps and command as the shared one: `claude` is asked its owner's work first.
        Assert.Equal("claude-code", flow.Current?.Id);

        flow.Back();
        flow.ChooseSelf();
        Assert.Equal(ConnectionFlowStage.Steps, flow.Stage);
        Assert.Equal("Jon's Claude", flow.WorksAsAddress);
    }

    [Fact]
    public void Task72241d08_the_shared_agent_keeps_its_address()
    {
        var flow = Connect(offersOwn: true);
        flow.ChooseSelf();

        flow.ChooseShared();

        Assert.Equal(ConnectionFlowStage.Steps, flow.Stage);
        Assert.Equal("claude@astrid.cc", flow.WorksAsAddress);
        Assert.False(flow.IsNewOwnAgent);
    }

    [Fact]
    public void Task72241d08_somebody_with_their_own_goes_straight_to_the_steps()
    {
        var flow = Connect(offersOwn: true, own: "Jon's Claude");

        flow.ChooseSelf();

        Assert.Equal(ConnectionFlowStage.Steps, flow.Stage);
        Assert.Equal("Jon's Claude", flow.WorksAsAddress);
        Assert.False(flow.IsNewOwnAgent);
    }

    [Theory]
    [InlineData("claude", true)]
    [InlineData("copilot", true)]
    [InlineData("codex", true)]
    [InlineData("gemini", true)]
    [InlineData("muse", true)]
    [InlineData("astrid", false)]
    [InlineData("custom", false)]
    [InlineData("", false)]
    public void Task72241d08_which_tools_can_be_your_own_is_the_cores_answer(string mailbox, bool expected) =>
        Assert.Equal(expected, AstridClient.IsPersonalAgentKind(mailbox));

    [Fact]
    public async Task Task72241d08_just_mine_registers_the_kind_and_no_name()
    {
        var core = new FakeCore()
            .AnswerOk("customAgents", Array.Empty<object>())
            .AnswerOk("registerCustomAgent", new { agent = new { id = "a1", name = "Jon's Claude", kind = "claude" }, oauth = new { clientSecret = "s" } })
            .AnswerOk("customAgents", new[] { new { id = "a1", name = "Jon's Claude", kind = "claude" } });
        var agents = new SettingsViewModel(core).Agents;
        Assert.False(agents.OffersOwnAgent("claude"));
        await agents.LoadWebhookAsync();
        Assert.True(agents.OffersOwnAgent("claude"));
        Assert.Null(agents.OwnAgent("claude"));

        var made = await agents.CreateOwnAgentAsync("claude");

        Assert.Equal("Jon's Claude", made?.Name);
        Assert.Equal("Jon's Claude", agents.OwnAgent("claude")?.Name);
        var sent = core.Sent.Single(json => json.Contains("registerCustomAgent"));
        Assert.Contains("\"agentKind\":\"claude\"", sent);
        Assert.DoesNotContain("\"listIds\"", sent);
    }

    // ── A list's settings ────────────────────────────────────────────────────────────────────

    private static object Settings(string role) => new
    {
        listId = "l1",
        name = "Work",
        ownerId = "cathy",
        currentUserId = "me",
        members = new[] { new { userId = "me", role, user = new { id = "me", name = "Jon" } } },
    };

    private static object Mine(params object[] lists) =>
        new[] { new { id = "a1", name = "Jon's Claude", email = "x1@agents", kind = "claude", ownerId = "me", lists } };

    private static async Task<ListSettingsViewModel> OpenAsync(FakeCore core)
    {
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");
        return view;
    }

    [Fact]
    public async Task Task72241d08_a_member_adds_their_own_agent_to_a_list_they_can_edit()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings("member"))
            .AnswerOk("customAgents", Mine());
        var view = await OpenAsync(core);

        var row = Assert.Single(view.OwnAgents);
        Assert.True(view.HasOwnAgents);
        Assert.False(row.IsOnList);
        core.AnswerOk("inviteToList").AnswerOk("listMembers", Settings("member"))
            .AnswerOk("customAgents", Mine(new { id = "l1", name = "Work", workFrom = "onlyMe" }));

        Assert.True(await view.AddOwnAgentAsync("a1"));

        var sent = core.Sent.Single(json => json.Contains("inviteToList"));
        Assert.Contains("x1@agents", sent);
        Assert.Contains("\"role\":\"member\"", sent);
        Assert.True(Assert.Single(view.OwnAgents).IsOnList);
    }

    [Fact]
    public async Task Task72241d08_a_viewer_is_offered_no_agent_to_add()
    {
        var view = await OpenAsync(new FakeCore()
            .AnswerOk("listMembers", Settings("viewer")).AnswerOk("customAgents", Mine()));

        Assert.False(view.HasOwnAgents);
    }

    [Fact]
    public async Task Task72241d08_who_can_give_it_work_is_chosen_for_this_list()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings("member"))
            .AnswerOk("customAgents", Mine(
                new { id = "l2", name = "Home", workFrom = "everyoneOnList" },
                new { id = "l1", name = "Work", workFrom = "onlyMe" }));
        var view = await OpenAsync(core);

        var row = Assert.Single(view.OwnAgents);
        Assert.Equal("agents.personal.work_from.title", row.WorkFromTitleKey);
        Assert.Equal(["agents.personal.work_from.only_me", "agents.personal.work_from.everyone_on_list"],
            row.WorkFrom.Select(choice => choice.TitleKey));
        Assert.Equal("onlyMe", row.SelectedWorkFrom?.Value);

        core.AnswerOk("updateCustomAgent")
            .AnswerOk("customAgents", Mine(new { id = "l1", name = "Work", workFrom = "everyoneOnList" }));
        Assert.True(await view.ChooseWorkFromAsync(row.WorkFrom[1]));

        Assert.Contains("\"workFrom\":{\"l1\":\"everyoneOnList\"}", core.Sent.Single(json => json.Contains("updateCustomAgent")));
        Assert.Equal("everyoneOnList", Assert.Single(view.OwnAgents).SelectedWorkFrom?.Value);
    }

    [Fact]
    public async Task Task72241d08_a_change_the_server_refuses_is_said_and_put_back()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings("member"))
            .AnswerOk("customAgents", Mine(new { id = "l1", name = "Work", workFrom = "onlyMe" }));
        var view = await OpenAsync(core);
        var before = Assert.Single(view.OwnAgents);
        core.AnswerFailure("updateCustomAgent", AstridFailureKind.BadRequest, "Not yours")
            .AnswerOk("customAgents", Mine(new { id = "l1", name = "Work", workFrom = "onlyMe" }));

        Assert.False(await view.ChooseWorkFromAsync(before.WorkFrom[1]));

        Assert.Equal("Not yours", view.ErrorMessage);
        // A new row, so the box is drawn again on what the server holds.
        Assert.NotSame(before, Assert.Single(view.OwnAgents));
        Assert.Equal("onlyMe", view.OwnAgents[0].SelectedWorkFrom?.Value);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────

    private static object[] Rows(bool assignable) =>
        [new { userId = "a", name = "Cathy's Claude", initials = "C", isAgent = true, isAssignable = assignable }];

    private static object Options(bool assignable) => new { assigneeId = (string?)null, options = Rows(assignable) };

    private static object Defaults(bool assignable) => new
    {
        priority = 0, assigneeId = (string?)null, leading = new { kind = "unassigned" }, options = Rows(assignable),
    };

    private static void AssertSearched(FakeCore core, string scope)
    {
        var sent = core.Sent.Single(json => json.Contains("\"kind\":\"searchUsers\""));
        Assert.Contains(scope, sent);
        Assert.Contains("\"includeAgents\":true", sent);
    }
}
