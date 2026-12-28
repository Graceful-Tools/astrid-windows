using System.Xml.Linq;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The header draws the controls the core's <c>surfaceHeader</c> rule answers for what is on
/// screen, in its order (task 4bb4201f, astrid-core ADEV-945/997).
/// </summary>
/// <remarks>
/// The rule runs for real, through the stateless door; only the commands are faked. What Windows
/// draws differently is held here too: a named list keeps its funnel, because this shell's list
/// settings have no Filters section for the gear to open, and a project has no gear, because this
/// shell has no project settings.
/// </remarks>
public sealed class SurfaceHeaderTests
{
    private static readonly Action<Func<Task>> RunInline = work => work().GetAwaiter().GetResult();

    private static object NoRows(bool filtered = false) =>
        new { total = 0, offset = 0, isFiltered = filtered, rows = Array.Empty<object>() };

    private static object Members(string privacy, bool canManage, params string[] members) => new
    {
        listId = "l1",
        name = "Garden",
        ownerId = "sam",
        privacy,
        currentUserId = "me",
        canManageList = canManage,
        members = members.Select(id => new { userId = id, role = "member" }).ToArray(),
    };

    /// <summary>A shell with one list open: in a project or not, and as the roster describes it.</summary>
    private static async Task<ShellViewModel> Open(string? projectId = null, object? members = null,
        string listId = "l1", bool filtered = false)
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", new[] { new { id = "l1", name = "Garden", isFavorite = false, projectId } })
            .AnswerOk("rowsForList", NoRows(filtered))
            .AnswerOk("rowsForList", NoRows(filtered))
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false });
        var answer = members ?? Members("SHARED", canManage: true, "me");
        // Twice for opening, and once more for a test that opens the settings.
        core.AnswerOk("listMembers", answer).AnswerOk("listMembers", answer).AnswerOk("listMembers", answer);
        var shell = new ShellViewModel(core, RunInline);
        await shell.StartAsync();
        await shell.OpenListAsync(listId, "Garden");
        return shell;
    }

    [Fact]
    public async Task A_list_has_its_gear_and_keeps_the_funnel_the_gear_cannot_open_task_4bb4201f()
    {
        using var shell = await Open();

        Assert.True(shell.ShowsListSettings);
        Assert.True(shell.ShowsFilters);
    }

    /// <summary>
    /// Filters say nothing about who may configure a list: the gear stays while they are on, and
    /// opens the same tabs, Members and Admin among them (astrid-core ADEV-1191).
    /// </summary>
    [Theory]
    [InlineData(true, new[] { "members", "insights", "admin", "projectAgents" })]
    [InlineData(false, new[] { "members", "insights" })]
    public async Task Filters_change_neither_the_gear_nor_what_it_opens_task_47f9f122(
        bool canManage, string[] tabs)
    {
        foreach (var filtered in new[] { false, true })
        {
            using var shell = await Open(members: Members("SHARED", canManage, "me"), filtered: filtered);
            Assert.Equal(filtered, shell.Tasks.IsFiltered);

            Assert.True(shell.ShowsListSettings);
            await shell.LoadListSettingsAsync();
            Assert.Equal(tabs, shell.ListSettings.Tabs.Select(tab => tab.Id));
        }
    }

    /// <summary>The gear is drawn one way: only the funnel beside it is tinted by the filters.</summary>
    [Fact]
    public void The_gear_never_turns_into_a_funnel_task_47f9f122()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var gear = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", "ListHeaderView.xaml"))
            .Descendants()
            .Single(element => (string?)element.Attribute(x + "Name") == "ListSettingsButton");

        Assert.Equal("\uE713", (string?)gear.Attribute("Content"));
        Assert.DoesNotContain(gear.Attributes(), attribute => attribute.Value.Contains("Filter"));
    }

    /// <summary>My Tasks has no list to configure: its gear opened the settings of no list.</summary>
    [Fact]
    public async Task My_Tasks_has_the_funnel_and_no_gear_task_4bb4201f()
    {
        using var shell = await Open(listId: "virtual:my-tasks");

        Assert.True(shell.ShowsFilters);
        Assert.False(shell.ShowsListSettings);
    }

    [Fact]
    public async Task A_public_list_the_reader_has_no_role_on_cannot_be_configured_task_4bb4201f()
    {
        using var passerBy = await Open(members: Members("PUBLIC", canManage: false, "ali"));
        using var member = await Open(members: Members("PUBLIC", canManage: false, "ali", "me"));

        Assert.False(passerBy.ShowsListSettings);
        Assert.True(member.ShowsListSettings, "a member who does not administer it keeps the gear");
    }

    /// <summary>
    /// There is no chat toggle: the switch turns to messages that are not already beside the list,
    /// and the pane has its own way to close.
    /// </summary>
    [Fact]
    public async Task The_switch_turns_to_messages_only_while_they_are_hidden_task_4bb4201f()
    {
        using var shell = await Open();
        await shell.ShowChatAsync(true);
        Assert.False(shell.ShowsMessagesSwitch);

        var raised = new List<string?>();
        shell.PropertyChanged += (_, args) => raised.Add(args.PropertyName);
        await shell.ShowChatAsync(false);

        Assert.True(shell.ShowsMessagesSwitch);
        Assert.Contains(nameof(ShellViewModel.ShowsMessagesSwitch), raised);
        Assert.False(shell.ShowsBoardToggle, "a list with no board turns to its messages alone");
    }

    /// <summary>The gear in a project's view opened the settings of whichever list was open before.</summary>
    [Fact]
    public async Task A_project_has_the_switch_and_the_funnel_and_no_list_gear_task_4bb4201f()
    {
        using var shell = await Open(projectId: "proj-1");
        Assert.True(shell.ShowsBoardToggle);
        Assert.True(shell.ShowsListSettings);

        await shell.ShowChatAsync(false);
        await shell.ShowProjectBoardAsync(true);

        Assert.True(shell.ShowsBoardToggle);
        Assert.True(shell.ShowsProjectBoardToggle);
        Assert.True(shell.ShowsFilters);
        Assert.False(shell.ShowsListSettings);
        Assert.False(shell.ShowsMessagesSwitch, "a project has no messages of its own");
    }

    /// <summary>
    /// A board has its list's header and nothing more: the messages pane's own button hides it, so
    /// there is no full screen (core ADEV-1159, which came with task b21df69a's pin).
    /// </summary>
    [Theory]
    [InlineData("list")]
    [InlineData("project")]
    public void A_board_has_the_same_controls_as_its_list_task_b21df69a(string surface)
    {
        IEnumerable<string> Controls(string view) => AstridClient.SurfaceHeader(new SurfaceHeaderInput
        {
            Surface = surface,
            View = view,
            CanManage = true,
            HasBoard = true,
            ProjectModeOffered = true,
        }).Select(control => control.Id);

        Assert.Equal(Controls("list"), Controls("board"));
    }

    /// <summary>The header's buttons stand in the order the rule answers them.</summary>
    [Fact]
    public void The_controls_stand_in_the_rules_order_task_4bb4201f()
    {
        var answered = AstridClient.SurfaceHeader(new SurfaceHeaderInput
        {
            Surface = "project",
            View = "board",
        }).Select(control => control.Id).ToList();
        Assert.Equal(["title", "viewSwitch", "funnel", "gear"], answered);

        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var ids = new Dictionary<string, string>
        {
            ["ChatToggle"] = "viewSwitch",
            ["BoardToggle"] = "viewSwitch",
            ["ProjectBoardToggle"] = "viewSwitch",
            ["FilterButton"] = "funnel",
            ["ListSettingsButton"] = "gear",
        };
        var drawn = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", "ListHeaderView.xaml"))
            .Descendants()
            .Select(element => (string?)element.Attribute(x + "Name"))
            .Where(name => name is not null && ids.ContainsKey(name))
            .Select(name => ids[name!])
            .ToList();

        Assert.Equal(ids.Count, drawn.Count);
        Assert.Equal(drawn.OrderBy(answered.IndexOf), drawn);
    }
}
