using System.IO;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// Agents of a person's own in the running app (task 72241d08, ADEV-1401): the pickers, Connect an
/// agent, and a list's Members tab.
/// </summary>
[Collection("ui")]
public sealed class PersonalAgentUiTests
{
    private const string Mine = "Smoke Tester's Claude";
    private const string Theirs = "Dana's Claude";
    private const string Refusal = "Only Dana can give work to this agent";
    private const string IconPath = "/api/v1/agent-icon/claude";
    private const string AgentsPath = "/api/v1/custom-agents/agents";

    /// <summary>A mark with no ground of its own, as the server's are.</summary>
    private const string Icon =
        """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24"><path d="M4 4h16v16H4z" fill="#D97757"/></svg>""";

    private const string Found = """
        {"users":[
         {"id":"a-mine","name":"Smoke Tester's Claude","email":"claude.1@example.com","isAIAgent":true,"isConnected":true,
          "image":"/api/v1/agent-icon/claude","agent":{"kind":"claude","isMine":true,"canAssign":true}},
         {"id":"a-theirs","name":"Dana's Claude","email":"claude.2@example.com","isAIAgent":true,"isConnected":true,
          "image":"/api/v1/agent-icon/claude","agent":{"kind":"claude","isMine":false,"canAssign":false,
          "reason":{"code":"AGENT_OWNER_ONLY","key":"agents.personal.only_owner","owner":"Dana"}}}]}
        """;

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public PersonalAgentUiTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private static string Agents(string lists) => $$"""
        {"agents":[{"id":"a-mine","name":"Smoke Tester's Claude","email":"claude.1@example.com","kind":"claude",
         "image":"/api/v1/agent-icon/claude","ownerId":"{{Seeds.OwnerId}}","lists":[{{lists}}]}]}
        """;

    [Theory]
    [InlineData("detail", "Assignee")]
    [InlineData("list-quick-add", "Task settings")]
    [InlineData("board-quick-add", "Card settings")]
    [InlineData("leading-mark", "Options for " + Seeds.TheirsCardTitle)]
    public void Every_picker_says_whose_agent_it_is_and_why_not_task_72241d08(string surface, string opener)
    {
        using var server = StubServer.Start().RouteAnyQuery("/api/v1/users/search", Found).Route(IconPath, Icon);
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.BoardWithEveryMark, server: server);
        Thread.Sleep(1200);
        if (surface.StartsWith("board", StringComparison.Ordinal))
        {
            BoardCardMarkTests.OpenTheBoard(app);
        }
        else
        {
            app.Select(Seeds.BoardListName);
            Thread.Sleep(900);
        }
        if (surface == "detail")
        {
            app.Select(Seeds.BoardCardTitle);
            Thread.Sleep(900);
        }

        app.Invoke(opener);
        Assert.True(app.Sees(Refusal), $"{surface} does not say why; unanswered: "
            + $"{string.Join(" ", server.Unanswered().Distinct())}; saw: {string.Join(", ", app.Names())}");
        Save(app, "picker-" + surface);
        Assert.True(Button(app, Mine).Current.IsEnabled, $"{surface}: my own agent cannot be picked");
        Assert.False(Button(app, Theirs).Current.IsEnabled, $"{surface}: Dana's agent can be picked");
        Assert.False(app.Sees("Connect to use", 300), $"{surface}: Dana's agent is offered for connecting");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    [Fact]
    public void I_run_it_offers_just_mine_and_goes_to_the_steps_task_72241d08()
    {
        using var server = StubServer.Start()
            .Route(AgentsPath, """{"agents":[]}""")
            .Route("/api/v1/custom-agents/register", """
                {"agent":{"id":"a-mine","name":"Smoke Tester's Claude","email":"claude.1@example.com","kind":"claude"},
                 "oauth":{"clientId":"c","clientSecret":"s"}}
                """);
        using var app = AstridApp.Launch(signedIn: true, server: server);
        app.Invoke("Account");
        app.Select("Agents & Connections");
        Thread.Sleep(1000);
        app.Invoke("Connect");
        app.Invoke("I run it");
        Assert.True(app.Sees("Just mine"), $"not asked whose; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees("Shared Claude"), "the shared agent is not offered beside it");
        Save(app, "connect-whose");
        app.Invoke("Just mine");
        Assert.True(app.Sees("Paste this"), $"no steps; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees("To use it on a list, add it in that list's settings, under Members."),
            "the steps do not say where to add it");
        Save(app, "connect-mine-steps");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>The server sends the pair once, so the dialog is the only place it can be read (ADEV-1429).</summary>
    [Fact]
    public void Registering_by_name_shows_the_id_and_secret_once_task_2f501aa8()
    {
        using var server = StubServer.Start()
            .Route(AgentsPath, """{"agents":[]}""")
            .Route("/api/v1/custom-agents/register", """
                {"agent":{"id":"a-builder","name":"builder (Custom Agent)","email":"builder.oc@example.com","kind":"custom"},
                 "oauth":{"clientId":"astrid_client_builder","clientSecret":"a-secret-shown-once","scopes":["tasks:read"]},
                 "config":{"apiBase":"https://example.com/api/v1"}}
                """);
        using var app = AstridApp.Launch(signedIn: true, server: server);
        app.Invoke("Account");
        app.Select("Agents & Connections");
        Thread.Sleep(1000);

        app.TypeById("NewAgentNameBox", "builder");
        app.InvokeById("RegisterAgentButton");

        Assert.Equal("astrid_client_builder", Value(app, "RegisteredClientId"));
        Assert.Equal("a-secret-shown-once", Value(app, "RegisteredClientSecret"));
        Assert.Equal("Copy, Client id", app.FindById("CopyRegisteredClientId")?.Current.Name);
        Assert.Equal("Copy, Client secret", app.FindById("CopyRegisteredClientSecret")?.Current.Name);
        Save(app, "registered-credentials");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    private static string Value(AstridApp app, string id)
    {
        var box = app.FindById(id) ?? throw new InvalidOperationException(
            $"no {id}; saw: {string.Join(", ", app.Names())}");
        return ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Members_adds_your_agent_and_says_who_can_give_it_work_task_72241d08(bool isOnList)
    {
        using var server = StubServer.Start().Route(IconPath, Icon)
            .Route(AgentsPath, Agents(isOnList ? """{"id":"l1","name":"Launch","workFrom":"onlyMe"}""" : string.Empty));
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.BoardWithEveryMark, server: server);
        app.Select(Seeds.BoardListName);
        app.Invoke("List settings");
        app.Select("Members");
        Assert.True(app.Sees("Your agents"), $"no section; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees(Mine), "the agent is not named");
        Save(app, isOnList ? "members-on-list" : "members-add");
        Assert.Equal(isOnList, app.Sees("Who can give it work", 1000));
        if (isOnList)
        {
            var choice = app.Window.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox),
                new PropertyCondition(AutomationElement.NameProperty, "Who can give it work")));
            Assert.NotNull(choice);
            ((ExpandCollapsePattern)choice.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
            Assert.True(app.Sees("Everyone on this list"), "the other choice is not offered");
            Save(app, "members-choices");
        }
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>The button a picker's row is, from the name drawn on it.</summary>
    private static AutomationElement Button(AstridApp app, string name)
    {
        var element = app.Require(name);
        while (element is not null && element.Current.ControlType != ControlType.Button)
        {
            element = TreeWalker.ControlViewWalker.GetParent(element);
        }
        Assert.NotNull(element);
        return element!;
    }

    private void Save(AstridApp app, string state)
    {
        // The words reach UI Automation before the frame that draws them, and the icon after both.
        Thread.Sleep(900);
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(
            Path.Combine(AppContext.BaseDirectory, $"{state}-72241d08.png")));
    }
}
