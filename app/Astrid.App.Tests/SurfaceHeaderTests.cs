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

    private static object NoRows() => new { total = 0, offset = 0, rows = Array.Empty<object>() };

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
        string listId = "l1")
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", new[] { new { id = "l1", name = "Garden", isFavorite = false, projectId } })
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("rowsForList", NoRows())
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false });
        var answer = members ?? Members("SHARED", canManage: true, "me");
        core.AnswerOk("listMembers", answer).AnswerOk("listMembers", answer);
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

    /// <summary>The header's buttons stand in the order the rule answers them.</summary>
    [Fact]
    public void The_controls_stand_in_the_rules_order_task_4bb4201f()
    {
        var answered = AstridClient.SurfaceHeader(new SurfaceHeaderInput
        {
            Surface = "project",
            View = "board",
        }).Select(control => control.Id).ToList();
        Assert.Equal(["title", "viewSwitch", "fullScreen", "funnel", "gear"], answered);

        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var ids = new Dictionary<string, string>
        {
            ["ChatToggle"] = "viewSwitch",
            ["BoardToggle"] = "viewSwitch",
            ["ProjectBoardToggle"] = "viewSwitch",
            ["BoardFullScreenButton"] = "fullScreen",
            ["BoardExitFullScreenButton"] = "fullScreen",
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
