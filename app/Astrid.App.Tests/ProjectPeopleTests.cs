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

    private static object Settings(bool canAddToProject = true, string? leave = null, string user = "ann") => new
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
            },
            onlyOnList = new[] { Person("sam", listRole: "member", canRemove: true) },
            canAddToList = true, canAddToProject, leave,
        },
    };

    private static object Flags(bool on) =>
        new { version = 1, features = new Dictionary<string, bool> { ["project_members"] = on } };

    private static readonly object People = new
    {
        projectId = "p1", canManage = true, members = Array.Empty<object>(),
        invitations = new[] { new { id = "i1", email = "new@example.com", role = "admin" } },
    };

    private static async Task<(ListSettingsViewModel View, FakeCore Core)> Open(object? settings = null, bool on = true)
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", settings ?? Settings())
            .AnswerOk("featureFlags", Flags(on))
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
    [Fact]
    public async Task Without_the_flag_nothing_changes_task_4842c482()
    {
        var (view, core) = await Open(Settings(leave: "project"), on: false);

        Assert.False(view.ShowsProjectPeople);
        Assert.False(view.CanAddToProject);
        Assert.False(view.CanLeaveProject);
        Assert.Equal(["ann", "sam"], view.Members.Select(row => row.UserId));
        Assert.DoesNotContain("refreshProjectMembers", core.SentKinds());

        core.AnswerOk("setListProject", new { id = "l1" });
        Assert.True(await view.MoveToProjectAsync("p2"));
        Assert.DoesNotContain("previewListMove", core.SentKinds());
    }

    /// <summary>A flag that was on for one account says nothing about the next one to sign in.</summary>
    [Fact]
    public async Task The_flag_is_remembered_for_one_account_only_task_4842c482()
    {
        var (view, core) = await Open();
        core.AnswerFailure("featureFlags", AstridFailureKind.Offline).AnswerOk("listMembers", Settings());
        await view.LoadAsync("l1");
        Assert.True(view.ShowsProjectPeople, "still drawn with no connection");

        core.AnswerFailure("featureFlags", AstridFailureKind.Offline).AnswerOk("listMembers", Settings(user: "sam"));
        await view.LoadAsync("l1");
        Assert.False(view.ShowsProjectPeople);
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
