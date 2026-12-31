using System.Text.Json;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The people a list has through its project (task 4842c482, astrid-web's PROJECT_MEMBERSHIP.md).
/// Which group somebody is in and what may be done to them are the core's; these pin that the shell
/// draws that answer, sends what was chosen, and asks before it takes access away.
/// </summary>
public class ProjectPeopleTests
{
    private static object Person(
        string id, string? projectRole = null, string? listRole = null, bool adminOnList = false,
        object[]? listChoices = null, string[]? projectChoices = null, bool canRemove = false, bool canRemoveFromProject = false) =>
        new
        {
            userId = id, role = adminOnList ? "admin" : projectRole ?? listRole, projectRole, listRole, adminOnList,
            listRoleChoices = listChoices ?? [], projectRoleChoices = projectChoices ?? [], canRemove, canRemoveFromProject,
            initials = id[..1].ToUpperInvariant(), user = new { id, name = Name(id) },
        };

    private static string Name(string id) => char.ToUpperInvariant(id[0]) + id[1..];

    private static readonly object[] SeatChoices =
        [new { role = "member", seat = (string?)null }, new { role = "admin", seat = "admin" }];

    private static object Settings(
        bool canAddToProject = true, string? leave = null, string user = "ann", params string[] joined) => new
    {
        listId = "l1", name = "Design", projectId = "p1", canManageMembers = true, canManageList = true,
        currentUserId = user,
        members = new[] { new { userId = "ann", role = "owner" }, new { userId = "sam", role = "member" } },
        roster = new
        {
            projectName = "Apollo",
            fromProject = new[]
            {
                Person("ann", "owner", "owner"),
                Person("cathy", "member", "admin", adminOnList: true, listChoices: SeatChoices,
                    projectChoices: ["member", "admin"], canRemoveFromProject: true),
            }.Concat(joined.Select(id => Person(id, "member"))),
            onlyOnList = new[] { Person("sam", listRole: "member", canRemove: true) },
            canAddToList = true, canAddToProject, leave,
        },
    };

    private static object Flags(bool? on) => new { projectMembers = on };

    private static readonly object People = new
    {
        projectId = "p1", canManage = true, members = Array.Empty<object>(),
        invitations = new[] { new { id = "i1", email = "new@example.com", role = "admin" } },
    };

    private static async Task<(ListSettingsViewModel View, FakeCore Core)> Open(object? settings = null, bool? on = true)
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", settings ?? Settings())
            .AnswerOk("features", Flags(on))
            .AnswerOk("refreshProjectMembers", People);
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");
        return (view, core);
    }

    private static JsonElement Last(FakeCore core, string kind) =>
        JsonDocument.Parse(core.Sent.Last(json => json.Contains($"\"kind\":\"{kind}\""))).RootElement;

    private static string Refusal(string code) =>
        $$$"""{"ok":false,"error":{"kind":"refused","message":"English","status":409,"code":"{{{code}}}"}}""";

    [Fact]
    public async Task Each_person_is_drawn_once_in_the_cores_two_groups_task_4842c482()
    {
        var (view, _) = await Open();

        Assert.True(view.ShowsProjectPeople);
        Assert.Equal("Apollo", view.ProjectName);
        Assert.Equal(["Ann", "Cathy"], view.FromProject.Select(row => row.DisplayName));
        Assert.Equal(["Sam"], view.OnlyOnList.Select(row => row.DisplayName));
        Assert.Equal(["role.owner", "role.member"], view.FromProject.Select(row => row.RoleKey));
        Assert.Equal([false, true], view.FromProject.Select(row => row.IsAdminOnList));
        Assert.Equal([false, true], view.FromProject.Select(row => row.HasOptions));
        Assert.True(view.OnlyOnList[0].CanRemove);
        Assert.Equal("new@example.com", view.ProjectInvitations.Single().Email);
    }

    /// <summary>With the server's flag off the tab is as it was, and nothing about a project is asked.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task Without_the_flag_nothing_changes_task_4842c482(bool? flag)
    {
        var (view, core) = await Open(Settings(leave: "project"), on: flag);

        Assert.False(view.ShowsProjectPeople);
        Assert.False(view.CanAddToProject);
        Assert.False(view.CanLeaveProject);
        Assert.Equal(["ann", "sam"], view.Members.Select(row => row.UserId));
        Assert.DoesNotContain("refreshProjectMembers", core.SentKinds());

        core.AnswerOk("setListProject", new { id = "l1" });
        Assert.True(await view.MoveToProjectAsync("p2"));
        Assert.DoesNotContain("previewListMove", core.SentKinds());
    }

    /// <summary>
    /// The flag is the one the core keeps, so a start with no connection knows it, and the last
    /// invitations known are still drawn. The server is not asked for its flags from here.
    /// </summary>
    [Fact]
    public async Task Started_offline_the_groups_are_drawn_task_e46be642()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerFailure("refreshListMembers", AstridFailureKind.Offline)
            .AnswerOk("features", Flags(true))
            .AnswerFailure("refreshProjectMembers", AstridFailureKind.Offline)
            .AnswerOk("projectMembers", People);
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.True(view.ShowsProjectPeople);
        Assert.Equal("new@example.com", view.ProjectInvitations.Single().Email);
        Assert.DoesNotContain("featureFlags", core.SentKinds());
    }

    /// <summary>The kept flag is the signed-in account's, so it is read each time and never remembered here.</summary>
    [Fact]
    public async Task The_flag_is_read_again_each_time_task_e46be642()
    {
        var (view, core) = await Open();
        core.AnswerOk("features", Flags(null)).AnswerOk("listMembers", Settings(user: "sam"));

        await view.LoadAsync("l1");

        Assert.False(view.ShowsProjectPeople);
    }

    private static async Task<(ShellViewModel Shell, FakeCore Core)> OpenInShell()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", new[] { new { id = "l1", name = "Design" } })
            .AnswerOk("rowsForList", new { total = 0, offset = 0, rows = Array.Empty<object>() })
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("notifications", new { unreadCount = 0, notifications = Array.Empty<object>() })
            .AnswerOk("features", Flags(true))
            .AnswerOk("sync", new { fetched = false });
        var shell = new ShellViewModel(core, work => work().GetAwaiter().GetResult());
        await shell.StartAsync();
        core.AnswerOk("features", Flags(true))
            .AnswerOk("listMembers", Settings())
            .AnswerOk("refreshProjectMembers", People);
        await shell.LoadListSettingsAsync();
        Assert.Equal(["Ann", "Cathy"], shell.ListSettings.FromProject.Select(row => row.DisplayName));
        core.Sent.Clear();
        return (shell, core);
    }

    /// <summary>
    /// Somebody joined, left or changed role on another device: the core fetched the people and says
    /// "synced", or "list" to a guest on one list. The open tab is read again, from the cache alone.
    /// </summary>
    [Theory]
    [InlineData("synced", null)]
    [InlineData("list", "l1")]
    [InlineData("list", null)]
    public async Task A_change_made_elsewhere_reaches_the_open_tab_task_e46be642(string change, string? id)
    {
        var (shell, core) = await OpenInShell();
        using var _ = shell;
        core.AnswerOk("listMembers", Settings(joined: "dana"))
            .AnswerOk("projectMembers", new { projectId = "p1", invitations = Array.Empty<object>() });

        core.Notify(change, id);

        Assert.Equal(["Ann", "Cathy", "Dana"], shell.ListSettings.FromProject.Select(row => row.DisplayName));
        Assert.Empty(shell.ListSettings.ProjectInvitations);
        Assert.DoesNotContain("refreshListMembers", core.SentKinds());
        Assert.DoesNotContain("refreshProjectMembers", core.SentKinds());
    }

    /// <summary>
    /// A pass runs every minute and most bring nobody: the rows are left alone then, so a menu open
    /// on one stays. What was refused stays said, and a name being typed is not put back.
    /// </summary>
    [Fact]
    public async Task A_change_that_moved_nobody_redraws_nothing_task_e46be642()
    {
        var (shell, core) = await OpenInShell();
        using var _ = shell;
        core.AnswerFailure("removeProjectMember", AstridFailureKind.Offline);
        await shell.ListSettings.RemoveFromProjectAsync("cathy", alsoFromLists: false);
        var before = shell.ListSettings.FromProject.ToList();
        var named = 0;
        shell.ListSettings.PropertyChanged += (_, args) =>
            named += args.PropertyName == nameof(ListSettingsViewModel.Name) ? 1 : 0;
        core.AnswerOk("listMembers", Settings()).AnswerOk("projectMembers", People);

        core.NotifySynced();

        Assert.Contains("listMembers", core.SentKinds());
        Assert.All(before.Zip(shell.ListSettings.FromProject), pair => Assert.Same(pair.First, pair.Second));
        Assert.Equal(Messages.NeedsConnection, shell.ListSettings.ErrorMessage);
        Assert.Equal(0, named);
    }

    /// <summary>Closed, or about another list, there is nothing on screen to read again.</summary>
    [Fact]
    public async Task Nothing_is_read_for_a_closed_tab_or_another_list_task_e46be642()
    {
        var (shell, core) = await OpenInShell();
        using var _ = shell;

        core.Notify("list", "l2");
        Assert.DoesNotContain("listMembers", core.SentKinds());

        shell.ListSettings.IsOpen = false;
        core.NotifySynced();
        Assert.DoesNotContain("listMembers", core.SentKinds());
    }

    /// <summary>A list this device no longer has shows nobody, and says why.</summary>
    [Fact]
    public async Task A_list_that_is_gone_shows_nobody_task_e46be642()
    {
        var (shell, core) = await OpenInShell();
        using var _ = shell;
        core.AnswerFailure("listMembers", AstridFailureKind.NotFound, "gone");

        core.NotifySynced();

        Assert.False(shell.ListSettings.ShowsProjectPeople);
        Assert.Empty(shell.ListSettings.Members);
        Assert.Empty(shell.ListSettings.ProjectInvitations);
        Assert.Equal("gone", shell.ListSettings.ErrorMessage);
    }

    /// <summary>"Only this list" first; the whole project when chosen, and this list again after.</summary>
    [Fact]
    public async Task Adding_somebody_asks_where_and_starts_with_this_list_task_4842c482()
    {
        var (view, core) = await Open();
        Assert.True(view.CanAddToProject);
        Assert.False(view.InvitesWholeProject);

        core.AnswerOk("inviteToList").AnswerOk("listMembers", Settings()).AnswerOk("refreshProjectMembers", People);
        Assert.True(await view.InviteTypedAsync("a@example.com"));
        Assert.Contains("inviteToList", core.SentKinds());
        Assert.DoesNotContain("inviteToProject", core.SentKinds());

        view.InvitesWholeProject = true;
        core.AnswerOk("inviteToProject", People).AnswerOk("listMembers", Settings());
        Assert.True(await view.InviteTypedAsync(" b@example.com "));
        var sent = Last(core, "inviteToProject");
        Assert.Equal("p1", sent.GetProperty("projectId").GetString());
        Assert.Equal("b@example.com", sent.GetProperty("email").GetString());
        Assert.False(view.InvitesWholeProject);
    }

    [Fact]
    public async Task Somebody_who_may_not_add_to_the_project_is_not_offered_it_task_4842c482()
    {
        var (view, core) = await Open(Settings(canAddToProject: false));

        view.InvitesWholeProject = true;

        Assert.False(view.CanAddToProject);
        Assert.False(view.InvitesWholeProject);
        Assert.Empty(view.ProjectInvitations);
        Assert.DoesNotContain("refreshProjectMembers", core.SentKinds());
    }

    /// <summary>Admin of one list is a seat there; back to member takes the seat away (rule R4).</summary>
    [Fact]
    public async Task A_role_on_one_list_is_the_seat_the_core_names_task_4842c482()
    {
        var (view, core) = await Open();
        var choices = view.FromProject[1].Person.ListRoleChoices;

        core.AnswerOk("setMemberRole").AnswerOk("listMembers", Settings());
        Assert.True(await view.ChooseListRoleAsync("cathy", choices[1]));
        Assert.Equal("admin", Last(core, "setMemberRole").GetProperty("role").GetString());

        core.AnswerOk("removeMember").AnswerOk("listMembers", Settings());
        Assert.True(await view.ChooseListRoleAsync("cathy", choices[0]));
        Assert.Equal("cathy", Last(core, "removeMember").GetProperty("userId").GetString());
    }

    [Fact]
    public async Task Removing_from_the_project_says_what_is_lost_and_sends_the_choice_task_4842c482()
    {
        var (view, core) = await Open();
        core.AnswerOk("previewProjectDeparture", new
        {
            loses = new[] { new { id = "l2", name = "Launch" } },
            stillOnLists = new[] { new { id = "l1", name = "Design" } },
            alsoRemovable = new[] { new { id = "l1", name = "Design" } },
            notRemovable = Array.Empty<object>(),
        });

        var departure = await view.PreviewDepartureAsync("cathy");
        Assert.Equal("Launch", departure!.Loses.Single().Name);
        Assert.Equal("Design", departure.AlsoRemovable.Single().Name);
        Assert.DoesNotContain("removeProjectMember", core.SentKinds());

        core.AnswerOk("removeProjectMember", People).AnswerOk("listMembers", Settings());
        Assert.True(await view.RemoveFromProjectAsync("cathy", alsoFromLists: true));
        Assert.True(Last(core, "removeProjectMember").GetProperty("alsoFromLists").GetBoolean());
    }

    /// <summary>The API's refusal is said in the core's words, and survives the people being read again.</summary>
    [Fact]
    public async Task A_refusal_is_said_in_the_cores_words_task_4842c482()
    {
        var (view, core) = await Open();
        core.Answer("setProjectMemberRole", Refusal("PROJECT_OWNER_FIXED")).AnswerOk("listMembers", Settings());

        Assert.False(await view.SetProjectRoleAsync("ann", "member"));

        Assert.Equal("project_people.refused.owner_fixed", view.ErrorMessage);
        Assert.True(Messages.IsKey(view.ErrorMessage!));
    }

    /// <summary>These changes never wait in the Outbox, so offline they did not happen, and that is said.</summary>
    [Fact]
    public async Task Offline_a_change_to_the_project_is_said_not_to_have_happened_task_4842c482()
    {
        var (view, core) = await Open();
        core.AnswerFailure("removeProjectMember", AstridFailureKind.Offline);

        Assert.False(await view.RemoveFromProjectAsync("cathy", alsoFromLists: false));

        Assert.Equal(Messages.NeedsConnection, view.ErrorMessage);
    }

    [Fact]
    public async Task Somebody_here_through_the_project_leaves_the_project_task_4842c482()
    {
        var (view, core) = await Open(Settings(canAddToProject: false, leave: "project"));
        Assert.True(view.CanLeaveProject);

        core.AnswerOk("leaveProject", new { stillOnLists = Array.Empty<object>() });
        Assert.True(await view.LeaveProjectAsync());

        Assert.Equal("p1", Last(core, "leaveProject").GetProperty("projectId").GetString());
        Assert.DoesNotContain("leaveList", core.SentKinds());
    }

    private static object Change(params string[] loses) => new
    {
        gains = Array.Empty<object>(), roleChanges = Array.Empty<object>(), namesShown = 3,
        loses = loses.Select(id => new { userId = id, user = new { id, name = id } }).ToArray(),
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_move_that_changes_access_happens_only_when_agreed_task_4842c482(bool agrees)
    {
        var (view, core) = await Open();
        AccessChange? asked = null;
        view.ConfirmMove = change =>
        {
            asked = change;
            return Task.FromResult(agrees);
        };
        core.AnswerOk("previewListMove", Change("cathy")).AnswerOk("setListProject", new { id = "l1" })
            .AnswerOk("listMembers", Settings());

        Assert.Equal(agrees, await view.MoveToProjectAsync(null));

        Assert.Equal("cathy", asked!.Loses.Single().User!.Name);
        Assert.Equal(agrees, core.SentKinds().Contains("setListProject"));
    }

    [Fact]
    public async Task A_move_that_changes_nobodys_access_is_not_asked_about_task_4842c482()
    {
        var (view, core) = await Open();
        view.ConfirmMove = _ => throw new InvalidOperationException("nothing to ask");
        core.AnswerOk("previewListMove", Change()).AnswerOk("setListProject", new { id = "l1" });

        Assert.True(await view.MoveToProjectAsync("p2"));
    }

    /// <summary>A move whose effect cannot be read is not made, and with nobody to ask it is not either.</summary>
    [Fact]
    public async Task A_move_nobody_could_agree_to_is_not_made_task_4842c482()
    {
        var (view, core) = await Open();
        core.AnswerFailure("previewListMove", AstridFailureKind.Cache, "unreadable");
        Assert.False(await view.MoveToProjectAsync("p2"));
        Assert.Equal("unreadable", view.ErrorMessage);

        core.AnswerOk("previewListMove", Change("cathy"));
        Assert.False(await view.MoveToProjectAsync("p2"));
        Assert.DoesNotContain("setListProject", core.SentKinds());
    }

    /// <summary>A guest is sent no address for project people, and an id is never drawn as a name.</summary>
    [Fact]
    public void Somebody_without_a_name_is_not_drawn_as_an_id_task_4842c482()
    {
        var row = new RosterRow(new RosterPerson { UserId = "u-1", User = new UserSummary { Id = "u-1" } }, "Apollo");
        Assert.Equal(string.Empty, row.DisplayName);
    }
}
