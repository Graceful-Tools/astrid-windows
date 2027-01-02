using System.Collections.ObjectModel;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// The people a list has through its project (task 4842c482, astrid-web's PROJECT_MEMBERSHIP.md).
/// </summary>
/// <remarks>
/// Who is in which group, every role, and what the reader may do to each person are the core's
/// <c>roster</c>. This holds the answer, sends what is chosen, and asks before a change that takes
/// access away. All of it is behind the server's <c>project_members</c> flag: until the server has
/// said the flag is on, the tab is the list's own members, as it always was.
/// </remarks>
public sealed partial class ListSettingsViewModel
{
    /// <summary>The flag as the core keeps it for the signed-in account, read with every load.</summary>
    private bool _projectPeopleOn;

    /// <summary>The core's last answer that was drawn, so one that says the same redraws nothing.</summary>
    private string? _drawnAnswer;
    private bool _invitesWholeProject;
    private ListRoster? _roster;

    /// <summary>Whether List settings is on screen, so a change made elsewhere is read into it.</summary>
    public bool IsOpen { get; set; }

    /// <summary>The people in the list's project, each once, whether or not they have a seat here too.</summary>
    public ObservableCollection<RosterRow> FromProject { get; } = [];

    /// <summary>The people on this list and not in its project.</summary>
    public ObservableCollection<RosterRow> OnlyOnList { get; } = [];

    /// <summary>Invitations to the project not accepted yet, for those who may manage it.</summary>
    public ObservableCollection<ProjectInvitationRow> ProjectInvitations { get; } = [];

    /// <summary>Whether the two groups are drawn, instead of the list's own members.</summary>
    public bool ShowsProjectPeople => _projectPeopleOn && _roster is { FromProject.Count: > 0 };

    public bool ShowsOnlyOnList => ShowsProjectPeople && OnlyOnList.Count > 0;

    /// <summary>Empty where the reader cannot see the project itself, being only on this list.</summary>
    public string ProjectName => _roster?.ProjectName ?? string.Empty;

    /// <summary>Whether adding somebody asks "Only this list" or "The whole project".</summary>
    public bool CanAddToProject => ShowsProjectPeople && _roster!.CanAddToProject;

    /// <summary>Whether Leave means leaving the project, because that is how the reader is here.</summary>
    public bool CanLeaveProject => ShowsProjectPeople && _roster!.Leave == "project";

    /// <summary>
    /// Whether the next invitation is to the whole project. Never on by itself: "Only this list" is
    /// chosen first, and again after each invitation.
    /// </summary>
    public bool InvitesWholeProject
    {
        get => _invitesWholeProject && CanAddToProject;
        set => Set(ref _invitesWholeProject, value);
    }

    /// <summary>
    /// Ask the reader to agree to a move that changes who can open the list. Set by the view; with
    /// none, such a move does not happen.
    /// </summary>
    public Func<AccessChange, Task<bool>>? ConfirmMove { get; set; }

    private void ApplyRoster(ListSettings settings)
    {
        _roster = settings.Roster;
        var name = ProjectName;
        Replace(FromProject, (_roster?.FromProject ?? []).Select(person => new RosterRow(person, name)).ToList());
        Replace(OnlyOnList, (_roster?.OnlyOnList ?? []).Select(person => new RosterRow(person, name)).ToList());
        RaiseProjectPeople();
    }

    private void RaiseProjectPeople()
    {
        Raise(nameof(ShowsProjectPeople));
        Raise(nameof(ShowsOnlyOnList));
        Raise(nameof(ProjectName));
        Raise(nameof(CanAddToProject));
        Raise(nameof(CanLeaveProject));
        Raise(nameof(InvitesWholeProject));
    }

    /// <summary>Whether the two groups may be drawn. The core keeps the flag, so this answers offline.</summary>
    private async Task ReadProjectPeopleFlagAsync(CancellationToken cancellationToken)
    {
        var response = await _core.CallAsync(Commands.Features(), cancellationToken);
        if (response.Ok && response.Read<Features>() is { } features)
        {
            var on = features.ProjectMembers == true;
            if (on != _projectPeopleOn)
            {
                _projectPeopleOn = on;
                RaiseProjectPeople();
            }
        }
    }

    /// <summary>The project's pending invitations: the server's, or without it the last ones known.</summary>
    private async Task LoadInvitationsAsync(bool ask, CancellationToken cancellationToken)
    {
        var projectId = ProjectId;
        if (string.IsNullOrEmpty(projectId) || !CanAddToProject)
        {
            ShowInvitations([]);
            return;
        }
        var people = ask ? await _core.CallAsync(Commands.RefreshProjectMembers(projectId), cancellationToken) : null;
        if (people is not { Ok: true })
        {
            people = await _core.CallAsync(Commands.ProjectMembers(projectId), cancellationToken);
        }
        if (people.Ok && ProjectId == projectId)
        {
            ShowInvitations(people.Read<ProjectPeople>()?.Invitations ?? []);
        }
    }

    private void ShowInvitations(IReadOnlyList<ProjectInvitation> invitations)
    {
        var rows = invitations.Select(invitation => new ProjectInvitationRow(invitation)).ToList();
        if (!rows.SequenceEqual(ProjectInvitations))
        {
            Replace(ProjectInvitations, rows);
        }
    }

    /// <summary>
    /// Read the people again after a change made elsewhere (task e46be642). The core has fetched them
    /// by the time it says so, so this reads the cache alone.
    /// </summary>
    /// <remarks>
    /// Only the people, and only when they moved: this can come at any moment, and drawing the rest
    /// again would put back a name being typed or close a menu somebody has open.
    /// </remarks>
    public async Task RereadPeopleAsync(CancellationToken cancellationToken = default)
    {
        var listId = ListId;
        if (!IsOpen || string.IsNullOrEmpty(listId))
        {
            return;
        }
        await ReadProjectPeopleFlagAsync(cancellationToken);
        var response = await _core.CallAsync(Commands.ListMembers(listId), cancellationToken);
        if (!IsOpen || ListId != listId)
        {
            return;
        }
        if (response.Error?.Kind == AstridFailureKind.NotFound)
        {
            _drawnAnswer = null;
            ApplyPeople(new ListSettings());
            ErrorMessage = response.Error.Words;
        }
        else if (response.Ok && response.Value.GetRawText() != _drawnAnswer
            && response.Read<ListSettings>() is { } settings)
        {
            _drawnAnswer = response.Value.GetRawText();
            ApplyPeople(settings);
        }
        await LoadInvitationsAsync(ask: false, cancellationToken);
    }

    /// <summary>Invite the address that was typed, to this list or to the whole project.</summary>
    public async Task<bool> InviteTypedAsync(string email, CancellationToken cancellationToken = default)
    {
        if (!InvitesWholeProject)
        {
            return await InviteAsync(email, cancellationToken: cancellationToken);
        }
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }
        var done = await ChangePeopleAsync(
            Commands.InviteToProject(ProjectId!, email.Trim(), "member"), Messages.InviteNeedsConnection, cancellationToken);
        if (done)
        {
            InvitesWholeProject = false;
        }
        return done;
    }

    public Task<bool> SetProjectRoleAsync(string userId, string role, CancellationToken cancellationToken = default) =>
        ChangePeopleAsync(Commands.SetProjectMemberRole(ProjectId!, userId, role), Messages.NeedsConnection, cancellationToken);

    /// <summary>
    /// Give somebody a role on this list. The core names the seat it needs; a project member set back
    /// to member needs none, so theirs is taken away.
    /// </summary>
    public Task<bool> ChooseListRoleAsync(string userId, ListRoleChoice choice, CancellationToken cancellationToken = default) =>
        choice.Seat is { } seat
            ? SetRoleAsync(userId, seat, cancellationToken)
            : RemoveAsync(userId, cancellationToken);

    public Task<bool> SetProjectInvitationRoleAsync(string invitationId, string role, CancellationToken cancellationToken = default) =>
        ChangePeopleAsync(
            Commands.SetProjectInvitationRole(ProjectId!, invitationId, role), Messages.NeedsConnection, cancellationToken);

    public Task<bool> CancelProjectInvitationAsync(string invitationId, CancellationToken cancellationToken = default) =>
        ChangePeopleAsync(
            Commands.CancelProjectInvitation(ProjectId!, invitationId), Messages.NeedsConnection, cancellationToken);

    /// <summary>
    /// What somebody loses and keeps if they go, to be shown before they do; with no person, what
    /// leaving means for the reader. Null when the core could not say, which is then the error shown.
    /// </summary>
    public async Task<ProjectDeparture?> PreviewDepartureAsync(string? userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(ProjectId))
        {
            return null;
        }
        var response = await _core.CallAsync(Commands.PreviewProjectDeparture(ProjectId, userId), cancellationToken);
        return HandlePeople(response, Messages.NeedsConnection) ? response.Read<ProjectDeparture>() : null;
    }

    public Task<bool> RemoveFromProjectAsync(string userId, bool alsoFromLists, CancellationToken cancellationToken = default) =>
        ChangePeopleAsync(
            Commands.RemoveProjectMember(ProjectId!, userId, alsoFromLists), Messages.NeedsConnection, cancellationToken);

    /// <summary>Leave the project. The list may be gone afterwards, so nothing is read again here.</summary>
    public async Task<bool> LeaveProjectAsync(CancellationToken cancellationToken = default) =>
        !string.IsNullOrEmpty(ProjectId)
        && HandlePeople(
            await _core.CallAsync(Commands.LeaveProject(ProjectId), cancellationToken), Messages.NeedsConnection);

    /// <summary>
    /// Whether a move may go ahead: at once when nobody's access changes, otherwise when the reader
    /// agrees. A move whose effect cannot be read is not made.
    /// </summary>
    private async Task<bool> MayMoveAsync(string? projectId, CancellationToken cancellationToken)
    {
        if (!_projectPeopleOn)
        {
            return true;
        }
        var response = await _core.CallAsync(Commands.PreviewListMove(ListId, projectId), cancellationToken);
        if (!HandlePeople(response, Messages.NeedsConnection) || response.Read<AccessChange>() is not { } change)
        {
            return false;
        }
        return change.Gains.Count + change.Loses.Count == 0
            || (ConfirmMove is { } confirm && await confirm(change));
    }

    /// <summary>
    /// Send one change, then read everybody again. Also after a refusal: it usually means somebody
    /// else changed the people first. The refusal stays on screen.
    /// </summary>
    private async Task<bool> ChangePeopleAsync(object command, string offline, CancellationToken cancellationToken)
    {
        var done = HandlePeople(await _core.CallAsync(command, cancellationToken), offline);
        var error = ErrorMessage;
        if (done || error != offline)
        {
            await LoadAsync(ListId, cancellationToken);
            ErrorMessage ??= error;
        }
        return done;
    }

    private bool HandlePeople(AstridResponse response, string offline)
    {
        if (!Handle(response) && !response.NeedsSignIn)
        {
            ErrorMessage = response.IsStillPending ? offline : RefusalKey(response.Error?.Code) ?? ErrorMessage;
        }
        return response.Ok;
    }

    /// <summary>The core's words for the API's refusals (astrid_rules::project_people).</summary>
    private static string? RefusalKey(string? code) => code switch
    {
        "PROJECT_MEMBERS_FORBIDDEN" => "project_people.refused.forbidden",
        "PROJECT_OWNER_FIXED" => "project_people.refused.owner_fixed",
        "AGENT_NOT_YOURS" => "agents.personal.not_your_agent",
        "AGENTS_ARE_MEMBERS" => "project_people.refused.agent_role",
        "PROJECT_MEMBERS_ON_GITHUB" => "project_people.refused.on_github",
        "PROJECT_IS_GOALS_ONLY" => "project_people.refused.goals_only",
        "MEMBER_VIA_PROJECT" => "project_people.here_through_project",
        _ => null,
    };
}

/// <summary>One person in the Membership tab's groups (task 4842c482).</summary>
public sealed record RosterRow(RosterPerson Person, string ProjectName)
{
    public string UserId => Person.UserId;

    /// <summary>
    /// Empty for somebody with no name whose address the reader may not see: an id is not a name, and
    /// their face still says somebody is there.
    /// </summary>
    public string DisplayName => Person.User?.DisplayName is { } name && name != Person.UserId ? name : string.Empty;

    public string Initials => Person.Initials;

    public string? Image => Person.User?.Image;

    public bool IsFromProject => Person.ProjectRole is not null;

    /// <summary>
    /// The project's role in the project's group. Somebody who owns this list is its owner, whatever
    /// the project says; a seat that gives more is said beside it, by <see cref="IsAdminOnList"/>.
    /// </summary>
    public string RoleKey =>
        (Person.ListRole == "owner" ? "owner" : Person.ProjectRole ?? Person.Role) is { Length: > 0 } role
            ? $"role.{role}"
            : string.Empty;

    public bool IsAdminOnList => Person.AdminOnList;

    /// <summary>Taken off this list. Somebody here through the project is taken out of that instead.</summary>
    public bool CanRemove => Person.CanRemove;

    /// <summary>Whether there is a role to change or a project to be taken out of.</summary>
    public bool HasOptions =>
        Person.ProjectRoleChoices.Count > 0 || Person.ListRoleChoices.Count > 0 || Person.CanRemoveFromProject;
}

/// <summary>An invitation to the project, waiting to be accepted.</summary>
public sealed record ProjectInvitationRow(ProjectInvitation Invitation)
{
    public string Id => Invitation.Id;

    public string Email => Invitation.Email;

    public string RoleKey => $"role.{Invitation.Role}";
}
