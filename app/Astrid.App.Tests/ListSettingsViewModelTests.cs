using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// Sharing a list: who is on it, and what this account may do about it.
/// </summary>
public sealed class ListSettingsViewModelTests
{
    private static object Settings(bool canManage = true, bool canLeave = false,
        bool canDelete = true, bool canTransfer = true) => new
    {
        listId = "l1",
        name = "Work",
        ownerId = "me",
        canManageMembers = canManage,
        canManageList = canManage,
        canDeleteList = canDelete,
        canLeave,
        canTransferOwnership = canTransfer,
        currentUserId = "me",
        members = new[]
        {
            new { userId = "me", role = "owner", user = new { id = "me", name = "Jon" } },
            new { userId = "dana", role = "member", user = new { id = "dana", name = "Dana" } },
        },
    };

    /// <summary>
    /// The defaults section offers a default only for a field the list actually has (task
    /// 897e25c5): a default priority for a board with no Priority field mapped is a setting that
    /// can never apply. Absent is classic, so a list the server says nothing about keeps all five
    /// choices it has always had.
    /// </summary>
    [Fact]
    public async Task A_board_offers_no_default_for_a_field_it_does_not_have_task_897e25c5()
    {
        var board = new FakeCore().AnswerOk("listMembers", new
        {
            listId = "l1",
            name = "Roadmap",
            canManageList = true,
            supports = new { priority = false, dueDate = false },
            members = Array.Empty<object>(),
        });
        var view = new ListSettingsViewModel(board);
        await view.LoadAsync("l1");
        Assert.False(view.ShowsDefaultPriority);
        Assert.False(view.ShowsDefaultDueDate);

        var classic = new ListSettingsViewModel(new FakeCore().AnswerOk("listMembers", Settings()));
        await classic.LoadAsync("l1");
        Assert.True(classic.ShowsDefaultPriority);
        Assert.True(classic.ShowsDefaultDueDate);

        // And a reader who cannot manage the list is offered no default either way — the two
        // answers are both needed, which is why they are ANDed rather than one standing in for
        // the other.
        var reader = new ListSettingsViewModel(
            new FakeCore().AnswerOk("listMembers", Settings(canManage: false)));
        await reader.LoadAsync("l1");
        Assert.False(reader.ShowsDefaultPriority);
        Assert.False(reader.ShowsDefaultDueDate);
    }

    /// <summary>
    /// A member with no photo is drawn as their initials on the accent, with the photo on top when
    /// there is one (DS38, task 5cc5862a). Both come from the core (<c>User::initials</c>, ADEV-626):
    /// the row passes them through and decides nothing.
    /// </summary>
    [Fact]
    public async Task A_member_row_carries_the_cores_initials_and_photo_task_5cc5862a()
    {
        var core = new FakeCore().AnswerOk("listMembers", new
        {
            listId = "l1",
            name = "Work",
            members = new object[]
            {
                new { userId = "me", role = "owner", initials = "JP",
                      user = new { id = "me", name = "Jon Paris", image = "https://example.com/jon.png" } },
                new { userId = "ada", role = "member", initials = "AL",
                      user = new { id = "ada", name = "Ada Lovelace" } },
            },
        });
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.Equal(2, view.Members.Count);
        Assert.Equal("JP", view.Members[0].Initials);
        Assert.Equal("https://example.com/jon.png", view.Members[0].Image);
        Assert.Equal("AL", view.Members[1].Initials);
        Assert.Null(view.Members[1].Image);
    }

    /// <summary>
    /// The flyout opens from the cache and then catches up: the roster the server answers with
    /// replaces the one the cache had, in one open.
    /// </summary>
    [Fact]
    public async Task The_flyout_opens_from_the_cache_and_then_catches_up_with_the_server()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", new
            {
                listId = "l1",
                name = "Work",
                canManageMembers = true,
                members = new[] { new { userId = "me", role = "owner", user = new { id = "me", name = "Jon" } } },
            })
            .AnswerOk("refreshListMembers", Settings());
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.Equal(["features", "listMembers", "refreshListMembers", "customAgents", "getListGoals", "getListOrchestrationPolicy"], core.SentKinds());
        Assert.Equal(2, view.Members.Count);
        Assert.Null(view.ErrorMessage);
    }

    /// <summary>
    /// The goals section reads the list's goals and saves through the list (task a2174b80), so a
    /// list in no project is offered the editor and the server makes the project on the first save.
    /// </summary>
    [Fact]
    public async Task The_goals_section_reads_and_writes_through_the_list_task_a2174b80()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerOk("getListGoals", new
            {
                listId = "l1", projectId = (string?)null, projectName = (string?)null,
                goals = Array.Empty<object>(), guardrails = Array.Empty<object>(), canEdit = true,
            })
            .AnswerOk("setListGoals", new
            {
                listId = "l1", projectId = "p9", projectName = "Work", canEdit = true,
                goals = new object[] { new { id = "g1", statement = "Ship it" } },
                guardrails = Array.Empty<object>(),
            });
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.True(view.Goals.CanEdit);
        Assert.False(view.Goals.HasAny);

        Assert.True(await view.Goals.SaveAsync([GoalsViewModel.Draft((Goal?)null, "Ship it", null, null, null)], []));
        Assert.Contains(core.Sent, json => json.Contains("\"kind\":\"setListGoals\"") && json.Contains("\"listId\":\"l1\""));
        Assert.Equal("g1", Assert.Single(view.Goals.Goals).Id);
    }

    /// <summary>
    /// Offline, the flyout shows what the cache had — the list's name, colour and the roster as
    /// of the last pass — and says nothing about the refresh it could not make. It used to refuse
    /// to open at all.
    /// </summary>
    [Fact]
    public async Task Offline_the_flyout_shows_the_cache_and_does_not_complain()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerFailure("refreshListMembers", AstridFailureKind.Offline);
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.Equal("Work", view.Name);
        Assert.Equal(2, view.Members.Count);
        Assert.Null(view.ErrorMessage);
        Assert.False(view.NeedsSignIn);
    }

    /// <summary>The refresh is the first thing to notice a session has gone.</summary>
    [Fact]
    public async Task A_refresh_that_finds_the_session_gone_says_to_sign_in()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerFailure("refreshListMembers", AstridFailureKind.Unauthorized);
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.True(view.NeedsSignIn);
    }

    /// <summary>
    /// Colour, favourite and privacy have controls (task 53780e75): each is read from the
    /// settings and each writes through the core, the colour and privacy as list edits and the
    /// favourite as its own command, since it is this account's rather than the list's.
    /// </summary>
    /// <summary>
    /// The list's picture (task 3a913e52): read with the settings and drawn from wherever the
    /// core says; a file from disk goes through the core, which answers the address it stored;
    /// removing it is an ordinary edit that clears <c>imageUrl</c>.
    /// </summary>
    [Fact]
    public async Task The_list_image_is_read_set_from_disk_and_removed_task_3a913e52()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", new
            {
                listId = "l1",
                name = "Garden",
                color = "#ef4444",
                colorChoices = new[] { "#ef4444" },
                imageUrl = "/api/v1/secure-files/f1",
                canManageList = true,
                members = Array.Empty<object>(),
            })
            .AnswerOk("listImage", new { source = @"C:\cache\list-images\f1.png", isLocal = true })
            .AnswerOk("setListImage", new { id = "l1", imageUrl = "/api/v1/secure-files/f2" })
            .AnswerOk("listImage", new { source = @"C:\cache\list-images\f2.png", isLocal = true })
            .AnswerOk("updateList");
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");
        Assert.Equal("/api/v1/secure-files/f1", view.ImageUrl);
        Assert.True(view.HasImage);
        Assert.Equal(@"C:\cache\list-images\f1.png", view.ImageSource);

        Assert.True(await view.SetImageAsync(@"C:\Pictures\garden.png"));
        var sent = core.Sent.First(json => json.Contains("setListImage"));
        Assert.Contains("\"listId\":\"l1\"", sent);
        Assert.Contains("garden.png", sent);
        Assert.Equal("/api/v1/secure-files/f2", view.ImageUrl);
        Assert.Equal(@"C:\cache\list-images\f2.png", view.ImageSource);

        Assert.True(await view.ClearImageAsync());
        Assert.Contains("\"imageUrl\":null", core.Sent.Last(json => json.Contains("updateList")));
        Assert.Null(view.ImageUrl);
        Assert.False(view.HasImage);
        Assert.Null(view.ImageSource);
    }

    [Fact]
    public async Task Colour_favourite_and_privacy_are_read_and_written_task_53780e75()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", new
            {
                listId = "l1",
                name = "Work",
                color = "#ef4444",
                colorChoices = new[] { "#ef4444", "#22c55e", "#3b82f6" },
                privacy = "SHARED",
                isFavorite = false,
                canManageList = true,
                members = Array.Empty<object>(),
            })
            .AnswerOk("updateList")
            .AnswerOk("setListFavorite")
            .AnswerOk("updateList");
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");
        Assert.Equal("#ef4444", view.Color);
        Assert.Equal(3, view.ColorChoices.Count);
        Assert.True(view.ColorChoices[0].IsSelected);
        Assert.False(view.ColorChoices[1].IsSelected);
        Assert.True(view.IsShared);
        Assert.False(view.IsFavorite);

        Assert.True(await view.SetColorAsync("#22c55e"));
        Assert.Contains("\"color\":\"#22c55e\"", core.Sent.First(sent => sent.Contains("updateList")));
        Assert.Equal("#22c55e", view.Color);
        Assert.True(view.ColorChoices[1].IsSelected, "the swatch follows the colour");
        Assert.False(view.ColorChoices[0].IsSelected);

        Assert.True(await view.SetFavoriteAsync(true));
        var favourite = core.Sent.First(sent => sent.Contains("setListFavorite"));
        Assert.Contains("\"favorite\":true", favourite);
        Assert.True(view.IsFavorite);

        Assert.True(await view.SetPrivacyAsync("PUBLIC"));
        Assert.Contains("\"privacy\":\"PUBLIC\"", core.Sent.Last(sent => sent.Contains("updateList")));
        Assert.True(view.IsPublic);
        Assert.False(view.IsShared);
    }

    /// <summary>
    /// The agent that picks up a list's tasks and the repository it commits to are offered from
    /// what the account can use, and each choice writes its own field (task f44b4a0c).
    /// </summary>
    [Fact]
    public async Task The_list_s_agent_and_repository_are_offered_and_written_task_f44b4a0c()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", new
            {
                listId = "l1",
                name = "Work",
                canManageList = true,
                defaultAgentId = (string?)null,
                githubRepositoryId = (string?)null,
                members = Array.Empty<object>(),
            })
            .AnswerOk("listAgentOptions", new
            {
                defaultAgentId = (string?)null,
                githubRepositoryId = (string?)null,
                agents = new[] { new { id = "ai-agent-claude", name = "Claude Agent" } },
                repositories = new[] { new { fullName = "Graceful-Tools/astrid-windows", name = "astrid-windows" } },
                githubConnected = true,
            })
            .AnswerOk("updateList")
            .AnswerOk("updateList");
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        await view.LoadAgentOptionsAsync();

        Assert.Equal(2, view.AgentChoices.Count);
        Assert.Equal("defaults.account_agent", view.SelectedAgent?.TitleKey);
        Assert.Equal("Claude Agent", view.AgentChoices[1].Text);
        Assert.Equal(2, view.RepositoryChoices.Count);
        Assert.Equal("defaults.no_repository", view.SelectedRepository?.TitleKey);
        Assert.False(view.NeedsGithub);

        Assert.True(await view.ChooseDefaultAsync(view.AgentChoices[1]));
        Assert.Contains("\"defaultAgentId\":\"ai-agent-claude\"", core.Sent.First(sent => sent.Contains("updateList")));
        Assert.Equal("ai-agent-claude", view.DefaultAgentId);
        Assert.Equal("ai-agent-claude", view.SelectedAgent?.Value);

        Assert.True(await view.ChooseDefaultAsync(view.RepositoryChoices[1]));
        Assert.Contains("\"githubRepositoryId\":\"Graceful-Tools/astrid-windows\"", core.Sent.Last(sent => sent.Contains("updateList")));
        Assert.Equal("Graceful-Tools/astrid-windows", view.SelectedRepository?.Value);
    }

    /// <summary>Without GitHub there are no repositories to offer, and the screen can say why.</summary>
    [Fact]
    public async Task Without_github_the_repository_choice_says_to_connect_it()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerOk("listAgentOptions", new
            {
                defaultAgentId = (string?)null,
                githubRepositoryId = "Graceful-Tools/astrid-web",
                agents = Array.Empty<object>(),
                repositories = Array.Empty<object>(),
                githubConnected = false,
            });
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        await view.LoadAgentOptionsAsync();

        Assert.True(view.NeedsGithub);
        // The repository set on the web is still shown as set, not silently read as none.
        Assert.Equal("Graceful-Tools/astrid-web", view.SelectedRepository?.Value);
    }

    /// <summary>
    /// A list with a board offers its columns, and each change goes through the core and comes
    /// back re-read (task e5214fba).
    /// </summary>
    [Fact]
    public async Task Board_columns_are_listed_and_changed_from_the_settings_task_e5214fba()
    {
        object Settings(params object[] statuses) => new
        {
            listId = "l1",
            name = "Work",
            projectId = "p1",
            canManageList = true,
            statuses,
            members = Array.Empty<object>(),
        };
        var ready = new { id = "ready", name = "Ready", isDefault = true };
        var review = new { id = "custom-review", name = "Review", isDefault = false };
        var renamed = new { id = "custom-review", name = "In review", isDefault = false };
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings(ready))
            .AnswerOk("addBoardStatus", new { state = review })
            .AnswerOk("listMembers", Settings(ready, review))
            .AnswerOk("renameBoardStatus", new { state = renamed })
            .AnswerOk("listMembers", Settings(ready, renamed))
            .AnswerOk("reorderBoardStatus", new { state = renamed })
            .AnswerOk("listMembers", Settings(ready, renamed))
            .AnswerOk("removeBoardStatus", new { state = renamed })
            .AnswerOk("listMembers", Settings(ready));
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");
        Assert.True(view.HasBoard);
        Assert.Single(view.Statuses);
        Assert.True(view.Statuses[0].IsDefault);

        Assert.True(await view.AddStatusAsync(" Review "));
        Assert.Contains("\"name\":\"Review\"", core.Sent.First(sent => sent.Contains("addBoardStatus")));
        Assert.Equal(2, view.Statuses.Count);
        Assert.True(view.Statuses[1].IsCustom);

        Assert.True(await view.RenameStatusAsync("custom-review", "In review"));
        Assert.Contains("\"role\":\"custom-review\"", core.Sent.First(sent => sent.Contains("renameBoardStatus")));
        Assert.Equal("In review", view.Statuses[1].Name);

        Assert.True(await view.MoveStatusAsync("custom-review", "up"));
        Assert.Contains("\"direction\":\"up\"", core.Sent.First(sent => sent.Contains("reorderBoardStatus")));

        Assert.True(await view.RemoveStatusAsync("custom-review"));
        Assert.Single(view.Statuses);

        // The same name again is not a rename, and an empty one is not an add.
        Assert.False(await view.RenameStatusAsync("ready", "Ready"));
        Assert.False(await view.AddStatusAsync("   "));
    }

    /// <summary>A refusal from the core — the web's own message — is shown, not swallowed.</summary>
    [Fact]
    public async Task A_refused_column_name_is_reported_in_the_web_s_words()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", new { listId = "l1", name = "Work", projectId = "p1", statuses = Array.Empty<object>(), members = Array.Empty<object>() })
            .AnswerFailure("addBoardStatus", AstridFailureKind.BadRequest, "A status with that name already exists");
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.False(await view.AddStatusAsync("Review"));

        Assert.Equal("A status with that name already exists", view.ErrorMessage);
    }

    /// <summary>A list with no board offers no columns.</summary>
    [Fact]
    public async Task A_list_without_a_board_has_no_columns_to_manage()
    {
        var core = new FakeCore().AnswerOk("listMembers", Settings());
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.False(view.HasBoard);
        Assert.Empty(view.Statuses);
    }

    /// <summary>
    /// The defaults for new tasks are read from the settings and each choice writes its own field
    /// (task c4102c67); choosing no When also resets the repeat, as the web does.
    /// </summary>
    [Fact]
    public async Task Defaults_for_new_tasks_are_offered_and_written_task_c4102c67()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", new
            {
                listId = "l1",
                name = "Work",
                canManageList = true,
                defaults = new { assigneeId = "dana", priority = 3, repeating = "weekly", dueDate = "tomorrow", dueTime = "17:00" },
                members = new[]
                {
                    new { userId = "me", role = "owner", user = new { id = "me", name = "Jon" } },
                    new { userId = "dana", role = "member", user = new { id = "dana", name = "Dana" } },
                },
            })
            .AnswerOk("updateList")
            .AnswerOk("updateList")
            .AnswerOk("updateList");
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.Equal("3", view.SelectedDefaultPriority?.Value);
        Assert.Equal("Dana", view.SelectedDefaultAssignee?.Text);
        Assert.Equal(4, view.DefaultAssigneeChoices.Count); // creator, unassigned, and the two members
        Assert.Equal("defaults.task_creator", view.DefaultAssigneeChoices[0].TitleKey);
        Assert.Equal("weekly", view.SelectedDefaultRepeat?.Value);
        Assert.Equal("tomorrow", view.SelectedDefaultWhen?.Value);
        Assert.Equal("17:00", view.SelectedDefaultTime?.Value);
        Assert.Equal("defaults.all_day", view.DefaultTimeChoices[0].TitleKey);

        Assert.True(await view.ChooseDefaultAsync(view.DefaultPriorityChoices[1]));
        Assert.Contains("\"defaultPriority\":1", core.Sent.First(sent => sent.Contains("updateList")));
        Assert.Equal("1", view.SelectedDefaultPriority?.Value);

        var unassigned = view.DefaultAssigneeChoices.First(choice => choice.Value == "unassigned");
        Assert.True(await view.ChooseDefaultAsync(unassigned));
        var updates = core.Sent.Where(sent => sent.Contains("updateList")).ToList();
        Assert.Contains("\"defaultAssigneeId\":\"unassigned\"", updates[1]);

        var none = view.DefaultWhenChoices.First(choice => choice.Value == "none");
        Assert.True(await view.ChooseDefaultAsync(none));
        updates = core.Sent.Where(sent => sent.Contains("updateList")).ToList();
        Assert.Contains("\"defaultDueDate\":\"none\"", updates[2]);
        Assert.Contains("\"defaultRepeating\":\"never\"", updates[2]);
        Assert.Equal("never", view.SelectedDefaultRepeat?.Value);

        // The chosen one writes nothing.
        Assert.False(await view.ChooseDefaultAsync(view.SelectedDefaultWhen!));
        Assert.Equal(3, core.Sent.Count(sent => sent.Contains("updateList")));
    }

    /// <summary>A time set on the web that is not on the hour is still shown, not rounded away.</summary>
    [Fact]
    public async Task A_stored_time_off_the_hour_is_still_offered()
    {
        var core = new FakeCore().AnswerOk("listMembers", new
        {
            listId = "l1",
            name = "Work",
            defaults = new { assigneeId = (string?)null, priority = 0, repeating = "never", dueDate = "today", dueTime = "09:15" },
            members = Array.Empty<object>(),
        });
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.Equal("09:15", view.SelectedDefaultTime?.Value);
        Assert.Equal("defaults.task_creator", view.SelectedDefaultAssignee?.TitleKey);
    }

    /// <summary>Choosing what is already chosen writes nothing.</summary>
    [Fact]
    public async Task Re_choosing_the_current_colour_favourite_or_privacy_writes_nothing()
    {
        var core = new FakeCore().AnswerOk("listMembers", new
        {
            listId = "l1",
            name = "Work",
            color = "#ef4444",
            colorChoices = new[] { "#ef4444" },
            privacy = "PRIVATE",
            isFavorite = true,
            members = Array.Empty<object>(),
        });
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.False(await view.SetColorAsync("#ef4444"));
        Assert.False(await view.SetFavoriteAsync(true));
        Assert.False(await view.SetPrivacyAsync("PRIVATE"));

        Assert.Equal(["features", "listMembers", "refreshListMembers", "customAgents", "getListGoals", "getListOrchestrationPolicy"], core.SentKinds());
    }

    [Fact]
    public async Task Loading_shows_the_members_and_what_this_account_may_do()
    {
        var core = new FakeCore().AnswerOk("listMembers", Settings());
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.Equal("Work", view.Name);
        Assert.Equal(2, view.Members.Count);
        Assert.Equal("Dana", view.Members[1].DisplayName);
        Assert.Equal("role.member", view.Members[1].RoleKey);
        Assert.True(view.CanManageMembers);
    }

    /// <summary>
    /// Every member row carries whether this account may take that person off the list, so the
    /// Remove button is drawn per row rather than on every roster regardless. It used to be on
    /// every roster regardless — a viewer on somebody else's list, and now a GitHub-backed board
    /// whose roster is the project's (<c>supports.membership: false</c>), were both offered a
    /// Remove that 403s. The row carries the core's answer; it does not work one out
    /// (task 93ffa9ea).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Remove_is_offered_per_member_only_where_the_core_says_the_roster_can_change(bool canManage)
    {
        var core = new FakeCore().AnswerOk("listMembers", Settings(canManage: canManage));
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.Equal(2, view.Members.Count);
        Assert.All(view.Members, row => Assert.Equal(canManage, row.CanRemove));
        Assert.Equal(canManage, view.CanManageMembers);
        // The roster itself is still shown either way: who is on the list is worth seeing even
        // where it cannot be changed from here.
        Assert.Equal("Dana", view.Members[1].DisplayName);
    }

    /// <summary>
    /// A member whose user record never arrived is still a person on screen. The Mac put a raw
    /// UUID where a name goes, which reads as a bug because it is one.
    /// </summary>
    [Fact]
    public async Task A_member_with_no_profile_still_shows_something()
    {
        var core = new FakeCore().AnswerOk("listMembers", new
        {
            listId = "l1",
            name = "Work",
            members = new[] { new { userId = "u1", role = "member" } },
        });
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.Equal("u1", view.Members[0].DisplayName);
    }

    private static object External(bool googleConnected, string? linkedTo = null) => new
    {
        listId = "l1",
        providers = new object[]
        {
            new
            {
                provider = "google_tasks",
                connected = googleConnected,
                containers = googleConnected
                    ? new object[] { new { id = "g1", name = "Groceries" } }
                    : Array.Empty<object>(),
                link = linkedTo is null
                    ? null
                    : (object)new { id = "link-1", astridListId = "l1", remoteContainerId = linkedTo },
            },
            new { provider = "git_hub", connected = false, containers = Array.Empty<object>(), link = (object?)null },
        },
    };

    /// <summary>
    /// A provider that is not connected offers nothing to mirror to — asking for somebody's task
    /// lists before they have said yes can only 401.
    /// </summary>
    [Fact]
    public async Task An_unconnected_provider_offers_no_containers()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerOk("externalSync", External(googleConnected: false));
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        await view.LoadExternalAsync();

        Assert.Equal(2, view.Providers.Count);
        Assert.False(view.Providers[0].Connected);
        Assert.Empty(view.Providers[0].Containers);
        Assert.False(view.Providers[0].IsLinked);
        Assert.Equal("Google Tasks", view.Providers[0].Name);
        Assert.Equal("GitHub", view.Providers[1].Name);
    }

    [Fact]
    public async Task Mirroring_a_list_links_it_and_reloads()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerOk("externalSync", External(googleConnected: true))
            .AnswerOk("linkList")
            .AnswerOk("externalSync", External(googleConnected: true, linkedTo: "g1"));
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");
        await view.LoadExternalAsync();

        Assert.True(await view.SetLinkAsync("google_tasks", "g1", null));

        var link = core.Sent.First(sent => sent.Contains("linkList"));
        Assert.Contains("\"containerId\":\"g1\"", link);
        Assert.True(view.Providers[0].IsLinked);
    }

    /// <summary>Choosing nothing unlinks, which is a different command.</summary>
    [Fact]
    public async Task Clearing_the_mirror_unlinks()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerOk("externalSync", External(googleConnected: true, linkedTo: "g1"))
            .AnswerOk("unlinkList")
            .AnswerOk("externalSync", External(googleConnected: true));
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");
        await view.LoadExternalAsync();

        await view.SetLinkAsync("google_tasks", null, "link-1");

        Assert.Contains("unlinkList", core.SentKinds());
        Assert.False(view.Providers[0].IsLinked);
    }

    [Fact]
    public async Task Inviting_reloads_who_is_on_the_list()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerOk("inviteToList")
            .AnswerOk("listMembers", Settings());
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.True(await view.InviteAsync("sam@example.test"));

        var invite = core.Sent.First(sent => sent.Contains("inviteToList"));
        Assert.Contains("sam@example.test", invite);
        Assert.Equal(["features", "listMembers", "refreshListMembers", "customAgents", "getListGoals", "getListOrchestrationPolicy", "inviteToList", "features", "listMembers",
            "refreshListMembers", "customAgents", "getListGoals", "getListOrchestrationPolicy"], core.SentKinds());
    }

    /// <summary>A blank box is not an invitation.</summary>
    [Fact]
    public async Task An_empty_email_invites_nobody()
    {
        var core = new FakeCore();
        var view = new ListSettingsViewModel(core);

        Assert.False(await view.InviteAsync("   "));
        Assert.Empty(core.Sent);
    }

    /// <summary>
    /// Membership does not go through the Outbox — an optimistic member row would be
    /// indistinguishable from a real one to every permission check that read it — so an offline
    /// invitation genuinely did not happen, and says so rather than looking sent.
    /// </summary>
    [Fact]
    public async Task An_offline_invitation_says_it_did_not_happen()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerFailure("inviteToList", AstridFailureKind.Offline, "no network");
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.False(await view.InviteAsync("sam@example.test"));

        Assert.NotNull(view.ErrorMessage);
    }

    /// <summary>
    /// An expired session belongs on the sign-in screen, not in a red line beside an empty member
    /// list. Membership is usually the first thing to notice, being the only screen that reaches
    /// the network on its own.
    /// </summary>
    [Fact]
    public async Task An_expired_session_asks_for_a_sign_in_rather_than_showing_an_error()
    {
        var core = new FakeCore().AnswerFailure("listMembers", AstridFailureKind.Unauthorized);
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.True(view.NeedsSignIn);
        Assert.Null(view.ErrorMessage);
    }

    [Fact]
    public async Task Removing_somebody_reloads_the_list()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerOk("removeMember")
            .AnswerOk("listMembers", Settings());
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.True(await view.RemoveAsync("dana"));

        Assert.Contains("removeMember", core.SentKinds());
    }

    /// <summary>Renaming is an ordinary edit, so it goes through the Outbox and works offline.</summary>
    [Fact]
    public async Task Renaming_writes_the_new_name()
    {
        var core = new FakeCore().AnswerOk("listMembers", Settings()).AnswerOk("updateList");
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.True(await view.RenameAsync("Work things"));

        Assert.Contains("\"name\":\"Work things\"", core.Sent.First(sent => sent.Contains("updateList")));
        Assert.Equal("Work things", view.Name);
    }

    /// <summary>The same name is not a change, and a blank one is not a name.</summary>
    [Fact]
    public async Task A_rename_that_changes_nothing_writes_nothing()
    {
        var core = new FakeCore().AnswerOk("listMembers", Settings());
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.False(await view.RenameAsync("Work"));
        Assert.False(await view.RenameAsync("  "));

        Assert.DoesNotContain("updateList", core.SentKinds());
    }

    // ── The description and the list id (task 2f92f769, astrid-core ADEV-528) ────────────────

    /// <summary>
    /// The core's layout puts a description row under the name, moved from web's Agents tab. The
    /// core's <c>listMembers</c> already carries it, so the row reads it from there.
    /// </summary>
    [Fact]
    public async Task The_description_is_read_from_the_list_task_2f92f769()
    {
        var core = new FakeCore().AnswerOk("listMembers", new
        {
            listId = "l1",
            name = "Work",
            description = "What the agents should know",
            canManageList = true,
            members = Array.Empty<object>(),
        });
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.Equal("What the agents should know", view.Description);
    }

    /// <summary>A changed description is an ordinary list edit, through the Outbox.</summary>
    [Fact]
    public async Task A_changed_description_is_written_task_2f92f769()
    {
        var core = new FakeCore().AnswerOk("listMembers", Settings()).AnswerOk("updateList");
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.True(await view.SetDescriptionAsync("  Ship the Windows app  "));

        Assert.Contains("\"description\":\"Ship the Windows app\"",
            core.Sent.First(sent => sent.Contains("updateList")));
        Assert.Equal("Ship the Windows app", view.Description);
    }

    /// <summary>
    /// Leaving the box unchanged writes nothing — it commits on losing focus, which happens every
    /// time somebody tabs through — but emptying it is a change: a description may be cleared.
    /// </summary>
    [Fact]
    public async Task An_unchanged_description_writes_nothing_and_a_cleared_one_writes_empty_task_2f92f769()
    {
        var core = new FakeCore().AnswerOk("listMembers", new
        {
            listId = "l1",
            name = "Work",
            description = "Old",
            canManageList = true,
            members = Array.Empty<object>(),
        }).AnswerOk("updateList");
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.False(await view.SetDescriptionAsync("Old"));
        Assert.DoesNotContain("updateList", core.SentKinds());

        Assert.True(await view.SetDescriptionAsync("   "));
        Assert.Contains("\"description\":\"\"", core.Sent.First(sent => sent.Contains("updateList")));
        Assert.Equal(string.Empty, view.Description);
    }

    /// <summary>A list with no description reads as empty, and an empty box is then no change.</summary>
    [Fact]
    public async Task No_description_is_empty_and_an_empty_box_is_no_change_task_2f92f769()
    {
        var core = new FakeCore().AnswerOk("listMembers", Settings());
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.Equal(string.Empty, view.Description);
        Assert.False(await view.SetDescriptionAsync(""));
        Assert.DoesNotContain("updateList", core.SentKinds());
    }

    // ── Handing a list over (web tasks f4b40af3, 359ca48f; Apple AITD-392) ──────────────────

    /// <summary>
    /// The owner is offered a handover where a member is offered Leave; opening the control asks
    /// the server who is eligible, and the four answers stay four.
    /// </summary>
    [Fact]
    public async Task The_owner_is_offered_a_handover_and_the_probe_lists_who_may_take_it()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerOk("refreshListMembers", Settings())
            .AnswerOk("eligibleNewOwners", new
            {
                availability = "available",
                owners = new[] { new { id = "dana", name = "Dana", email = "dana@x.io" } },
            })
            .AnswerOk("eligibleNewOwners", new { availability = "noEligibleOwners", owners = Array.Empty<object>() })
            .AnswerOk("eligibleNewOwners", new { availability = "unavailable", owners = Array.Empty<object>() });
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.True(view.CanTransferOwnership);
        Assert.False(view.CanLeave, "an owner is not offered a plain Leave");

        await view.ProbeTransferAsync();
        Assert.True(view.HasEligibleOwners);
        Assert.Equal(["Dana"], view.EligibleOwners.Select(owner => owner.DisplayName));

        await view.ProbeTransferAsync();
        Assert.True(view.NoEligibleOwners, "an empty roster is a state, not an error");
        Assert.Empty(view.EligibleOwners);

        await view.ProbeTransferAsync();
        Assert.True(view.TransferUnavailable, "a route the server has not deployed reads as not from here");
    }

    /// <summary>The handover is one call, by the new owner's id, and its failure is reported like any other.</summary>
    [Fact]
    public async Task Handing_the_list_over_sends_the_new_owner_in_one_call()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", Settings())
            .AnswerOk("refreshListMembers", Settings())
            .AnswerOk("transferListOwnership");
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.True(await view.TransferOwnershipAsync("dana"));

        Assert.Contains(core.Sent, json =>
            json.Contains("\"kind\":\"transferListOwnership\"")
            && json.Contains("\"listId\":\"l1\"")
            && json.Contains("\"newOwnerId\":\"dana\""));
        Assert.DoesNotContain("leaveList", core.SentKinds());
    }

    // ── Recently completed (task abacbc78, astrid-core ADEV-577) ────────────────────────────

    private static object WithWindow(object? window) => new
    {
        listId = "l1",
        name = "Work",
        canManageList = true,
        recentlyCompletedWindow = window,
        members = Array.Empty<object>(),
    };

    private const string Default = "recently_completed.preset.default_24h";
    private const string Last7Days = "recently_completed.preset.last_7_days";
    private const string SinceMonday = "recently_completed.preset.since_last_monday";
    private const string SpecificDate = "recently_completed.preset.since_specific_date";

    /// <summary>
    /// The picker's rows are the core's — web's nine presets, in web's order — with the list's own
    /// window ticked. No table of them lives in this shell.
    /// </summary>
    [Fact]
    public async Task The_recently_completed_rows_are_the_core_s_with_the_list_s_window_ticked_task_abacbc78()
    {
        var view = new ListSettingsViewModel(new FakeCore().AnswerOk("listMembers",
            WithWindow(new { kind = "since-weekday", weekday = 1 })));

        await view.LoadAsync("l1");

        Assert.Equal(9, view.RecentlyCompletedChoices.Count);
        Assert.Equal(Default, view.RecentlyCompletedChoices[0].TitleKey);
        Assert.Equal(SpecificDate, view.RecentlyCompletedChoices[^1].TitleKey);
        Assert.Equal(SinceMonday, view.SelectedRecentlyCompleted?.TitleKey);
        Assert.False(view.HasRecentlyCompletedDate);

        // No window at all is the legacy 24-hour default.
        var legacy = new ListSettingsViewModel(new FakeCore().AnswerOk("listMembers", WithWindow(null)));
        await legacy.LoadAsync("l1");
        Assert.Equal(Default, legacy.SelectedRecentlyCompleted?.TitleKey);
    }

    /// <summary>
    /// A window no row offers — a 3-day one written by an older client — ticks nothing, and loading
    /// it writes nothing, so opening the flyout cannot quietly move the list to the default.
    /// </summary>
    [Fact]
    public async Task A_window_no_row_offers_ticks_nothing_and_writes_nothing_task_abacbc78()
    {
        var core = new FakeCore().AnswerOk("listMembers",
            WithWindow(new { kind = "duration", amount = 3, unit = "day" }));
        var view = new ListSettingsViewModel(core);

        await view.LoadAsync("l1");

        Assert.Null(view.SelectedRecentlyCompleted);
        Assert.DoesNotContain("updateList", core.SentKinds());
    }

    /// <summary>Choosing a row writes the window it carries, and the default writes none.</summary>
    [Fact]
    public async Task Choosing_a_row_writes_its_window_through_the_list_task_abacbc78()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", WithWindow(null))
            .AnswerOk("updateList")
            .AnswerOk("updateList");
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        // The row already ticked is what the ComboBox's binding sets on load: no write.
        Assert.False(await view.ChooseDefaultAsync(view.SelectedRecentlyCompleted!));

        Assert.True(await view.ChooseDefaultAsync(
            view.RecentlyCompletedChoices.Single(choice => choice.TitleKey == Last7Days)));
        Assert.Contains("\"recentlyCompletedWindow\":{\"kind\":\"duration\",\"amount\":7,\"unit\":\"day\"}",
            core.Sent.Last(sent => sent.Contains("updateList")));
        Assert.Equal(Last7Days, view.SelectedRecentlyCompleted?.TitleKey);

        Assert.True(await view.ChooseDefaultAsync(
            view.RecentlyCompletedChoices.Single(choice => choice.TitleKey == Default)));
        Assert.Contains("\"recentlyCompletedWindow\":null", core.Sent.Last(sent => sent.Contains("updateList")));
        Assert.Equal(Default, view.SelectedRecentlyCompleted?.TitleKey);
    }

    /// <summary>
    /// "Since a specific date" has no window of its own: the shell collects the date. Chosen from
    /// another row it starts at today, as web does; a date already stored is shown and kept, and
    /// changing it writes the new one.
    /// </summary>
    [Fact]
    public async Task A_specific_date_starts_today_and_writes_the_date_chosen_task_abacbc78()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", WithWindow(null))
            .AnswerOk("updateList")
            .AnswerOk("updateList");
        var view = new ListSettingsViewModel(core) { Today = () => new DateOnly(2026, 12, 5) };
        await view.LoadAsync("l1");
        Assert.False(view.HasRecentlyCompletedDate);

        Assert.True(await view.ChooseDefaultAsync(
            view.RecentlyCompletedChoices.Single(choice => choice.TitleKey == SpecificDate)));
        Assert.Contains("\"recentlyCompletedWindow\":{\"kind\":\"since-date\",\"date\":\"2026-12-05\"}",
            core.Sent.Last(sent => sent.Contains("updateList")));
        Assert.True(view.HasRecentlyCompletedDate);
        Assert.Equal(new DateOnly(2026, 12, 5), view.RecentlyCompletedDate);
        Assert.Equal(SpecificDate, view.SelectedRecentlyCompleted?.TitleKey);

        // The same date is no change; the picker reports its value back on every open.
        Assert.False(await view.SetRecentlyCompletedDateAsync(new DateOnly(2026, 12, 5)));
        Assert.True(await view.SetRecentlyCompletedDateAsync(new DateOnly(2026, 11, 1)));
        Assert.Contains("\"recentlyCompletedWindow\":{\"kind\":\"since-date\",\"date\":\"2026-11-01\"}",
            core.Sent.Last(sent => sent.Contains("updateList")));
        Assert.Equal(new DateOnly(2026, 11, 1), view.RecentlyCompletedDate);
        Assert.Equal(2, core.Sent.Count(sent => sent.Contains("updateList")));
    }

    [Fact]
    public async Task A_stored_date_is_shown_and_ticks_the_specific_date_row_task_abacbc78()
    {
        var view = new ListSettingsViewModel(new FakeCore().AnswerOk("listMembers",
            WithWindow(new { kind = "since-date", date = "2026-11-01" })));

        await view.LoadAsync("l1");

        Assert.Equal(SpecificDate, view.SelectedRecentlyCompleted?.TitleKey);
        Assert.True(view.HasRecentlyCompletedDate);
        Assert.Equal(new DateOnly(2026, 11, 1), view.RecentlyCompletedDate);
    }

    // ── The project section (task 1b37ff8d) ──────────────────────────────────────────────────

    private static object[] CachedProjects() =>
    [
        new { id = "p1", name = "Alpha", key = "ALP" },
        new { id = "p2", name = "Beta" },
        new { id = "p3", name = "Gamma", key = "GAM" },
    ];

    private static object Moves(bool canLeave, params string[] destinations) =>
        new { canLeave, destinations, creatableIn = destinations };

    private static async Task<(ListSettingsViewModel View, FakeCore Core)> ProjectView(
        bool canLeave = true, params string[] destinations)
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", BoardSettings())
            .AnswerOk("projects", CachedProjects())
            .AnswerOk("listProjectMoves", Moves(canLeave, destinations));
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("web");
        return (view, core);
    }

    /// <summary>
    /// In a project the picker offers the project it is in, where the core says it may move, and
    /// None when it may leave — named from the cached projects, and nothing decided here.
    /// </summary>
    [Fact]
    public async Task A_list_in_a_project_offers_the_cores_moves_task_1b37ff8d()
    {
        var (view, core) = await ProjectView(true, "p2");

        Assert.Contains(core.Sent, json => json.Contains("\"listProjectMoves\"") && json.Contains("\"web\""));
        Assert.Equal(["Alpha", "Beta", null], view.ProjectChoices.Select(choice => choice.Text));
        Assert.Equal(["p1", "p2", null], view.ProjectChoices.Select(choice => choice.Value));
        Assert.Equal("p1", view.SelectedProject?.Value);
        Assert.True(view.ProjectChoices[0].IsSelected);
        Assert.Equal("defaults.no_repository", view.ProjectChoices[2].TitleKey);
        Assert.Equal("ALP", view.ProjectKey);
        Assert.False(view.CanCreateProject);
    }

    /// <summary>A list that may not leave is offered no None, and the core's order is kept.</summary>
    [Fact]
    public async Task A_list_that_may_not_leave_is_offered_no_none_task_1b37ff8d()
    {
        var (view, _) = await ProjectView(false, "p3", "p2");

        Assert.Equal(["p1", "p3", "p2"], view.ProjectChoices.Select(choice => choice.Value));
    }

    /// <summary>Choosing a project sends setListProject; choosing None sends no project at all.</summary>
    [Fact]
    public async Task Choosing_a_project_moves_the_list_through_the_core_task_1b37ff8d()
    {
        var (view, core) = await ProjectView(true, "p2");
        core.AnswerOk("setListProject", new { id = "web", name = "Web", projectId = "p2" });

        Assert.True(await view.ChooseDefaultAsync(view.ProjectChoices[1]));
        var moved = core.Sent.Last(json => json.Contains("\"setListProject\""));
        Assert.Contains("\"listId\":\"web\"", moved);
        Assert.Contains("\"projectId\":\"p2\"", moved);
        Assert.Contains("listMembers", core.SentKinds().Skip(3));

        core.AnswerOk("setListProject", new { id = "web", name = "Web" });
        var none = view.ProjectChoices.Last();
        Assert.True(await view.ChooseDefaultAsync(none with { IsSelected = false }));
        var left = core.Sent.Last(json => json.Contains("\"setListProject\""));
        Assert.DoesNotContain("projectId", left);
    }

    /// <summary>The project already showing sends nothing.</summary>
    [Fact]
    public async Task Choosing_the_current_project_sends_nothing_task_1b37ff8d()
    {
        var (view, core) = await ProjectView(true, "p2");

        Assert.False(await view.ChooseDefaultAsync(view.ProjectChoices[0]));
        Assert.DoesNotContain(core.Sent, json => json.Contains("\"setListProject\""));
    }

    /// <summary>A move D68 refuses is said, and the list stays in its project.</summary>
    [Fact]
    public async Task A_refused_move_is_said_and_the_list_stays_task_1b37ff8d()
    {
        var (view, core) = await ProjectView(true, "p2");
        core.AnswerFailure("setListProject", AstridFailureKind.Refused, "not yours");

        Assert.False(await view.ChooseDefaultAsync(view.ProjectChoices[1]));
        Assert.Equal("not yours", view.ErrorMessage);
        Assert.Equal("p1", view.ProjectId);
        Assert.Equal("p1", view.SelectedProject?.Value);
    }

    /// <summary>In no project, Create a project turns the list into a board in one request.</summary>
    [Fact]
    public async Task A_list_in_no_project_creates_one_through_the_core_task_1b37ff8d()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", new { listId = "l1", name = "Loose", canManageList = true, members = Array.Empty<object>() })
            .AnswerOk("createBoardForList", new { id = "p9", name = "Loose" });
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.True(view.CanCreateProject);
        Assert.DoesNotContain(core.Sent, json => json.Contains("\"listProjectMoves\""));
        Assert.True(await view.CreateProjectAsync());
        Assert.Contains(core.Sent, json => json.Contains("\"createBoardForList\"") && json.Contains("\"l1\""));
    }

    /// <summary>Creating offline fails in the core; that is said, not swallowed.</summary>
    [Fact]
    public async Task Creating_a_project_offline_is_said_task_1b37ff8d()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", new { listId = "l1", name = "Loose", canManageList = true, members = Array.Empty<object>() })
            .AnswerFailure("createBoardForList", AstridFailureKind.Offline, "no network");
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.False(await view.CreateProjectAsync());
        Assert.Equal("no network", view.ErrorMessage);
    }

    /// <summary>The key is written alone through updateProject; a refusal puts the old key back.</summary>
    [Fact]
    public async Task The_project_key_is_written_through_the_core_task_1b37ff8d()
    {
        var (view, core) = await ProjectView(true, "p2");
        core.AnswerOk("updateProject", new { id = "p1", name = "Alpha", key = "NEW" });

        Assert.True(await view.SetProjectKeyAsync(" NEW "));
        var sent = core.Sent.Last(json => json.Contains("\"updateProject\""));
        Assert.Contains("\"projectId\":\"p1\"", sent);
        Assert.Contains("\"key\":\"NEW\"", sent);
        Assert.DoesNotContain("\"name\"", sent);
        Assert.Equal("NEW", view.ProjectKey);

        Assert.False(await view.SetProjectKeyAsync("NEW"));

        core.AnswerFailure("updateProject", AstridFailureKind.Refused, "taken");
        Assert.False(await view.SetProjectKeyAsync("GAM"));
        Assert.Equal("taken", view.ErrorMessage);
        Assert.Equal("NEW", view.ProjectKey);
    }

    // ── The board's rows (task 44e3c6b7) ─────────────────────────────────────────────────────

    private static object BoardSettings() => new
    {
        listId = "web",
        name = "Web",
        projectId = "p1",
        canManageList = true,
        members = Array.Empty<object>(),
    };

    private static object RowsAnswer(string[] rows, string[] candidates, bool canAddRow = true) => new
    {
        projectId = "p1",
        savedListIds = rows,
        rowListIds = rows,
        candidateListIds = candidates,
        canAddRow,
        fromCache = false,
    };

    private static object[] CachedLists() =>
    [
        new { id = "web", name = "Web", color = "#ff0000", projectId = "p1" },
        new { id = "ios", name = "iOS", color = "#00ff00", projectId = "p1" },
        new { id = "home", name = "Home", color = "#0000ff" },
    ];

    private static async Task<(ListSettingsViewModel View, FakeCore Core)> BoardView(
        string[] rows, string[] candidates)
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", BoardSettings())
            .AnswerOk("lists", CachedLists())
            .AnswerOk("projectBoardRows", RowsAnswer(rows, candidates));
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("web");
        return (view, core);
    }

    /// <summary>
    /// The rows editor draws what the core answers for the list's project — its rows in its order
    /// and what Add offers — named from the cached lists. Nothing is resolved here.
    /// </summary>
    [Fact]
    public async Task A_list_on_a_board_reads_its_board_rows_from_the_core_task_44e3c6b7()
    {
        var (view, core) = await BoardView(["web", "ios"], ["home"]);

        Assert.Contains(core.Sent, json => json.Contains("\"projectBoardRows\"") && json.Contains("\"p1\""));
        Assert.Equal(["web", "ios"], view.BoardRows.Select(row => row.ListId));
        Assert.Equal(["Web", "iOS"], view.BoardRows.Select(row => row.Name));
        Assert.Equal("#ff0000", view.BoardRows[0].Color);
        Assert.Equal(["Home"], view.BoardRowCandidates.Select(list => list.Name));
        Assert.True(view.CanAddBoardRow);
    }

    /// <summary>A list in no project has no board, so there are no rows to ask about.</summary>
    [Fact]
    public async Task A_list_in_no_project_asks_for_no_board_rows_task_44e3c6b7()
    {
        var core = new FakeCore().AnswerOk("listMembers", Settings());
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.DoesNotContain(core.Sent, json => json.Contains("\"projectBoardRows\""));
        Assert.Empty(view.BoardRows);
        Assert.False(view.CanAddBoardRow);
    }

    /// <summary>
    /// Add and remove name one list and let the core do the arithmetic, then draw what it answers.
    /// </summary>
    [Fact]
    public async Task Adding_and_removing_a_board_row_names_one_list_task_44e3c6b7()
    {
        var (view, core) = await BoardView(["web"], ["ios", "home"]);

        core.AnswerOk("saveProjectBoardRows", RowsAnswer(["web", "home"], ["ios"]));
        Assert.True(await view.AddBoardRowAsync("home"));
        var add = core.Sent.Last(json => json.Contains("\"saveProjectBoardRows\""));
        Assert.Contains("\"addListId\":\"home\"", add, StringComparison.Ordinal);
        Assert.Equal(["web", "home"], view.BoardRows.Select(row => row.ListId));
        Assert.Equal(["iOS"], view.BoardRowCandidates.Select(list => list.Name));

        core.AnswerOk("saveProjectBoardRows", RowsAnswer(["home"], ["ios", "web"]));
        Assert.True(await view.RemoveBoardRowAsync("web"));
        var remove = core.Sent.Last(json => json.Contains("\"saveProjectBoardRows\""));
        Assert.Contains("\"removeListId\":\"web\"", remove, StringComparison.Ordinal);
        Assert.Equal(["home"], view.BoardRows.Select(row => row.ListId));
    }

    /// <summary>
    /// A reorder saves the whole ordered set with the row swapped one place, and a row already at
    /// the edge does not move.
    /// </summary>
    [Fact]
    public async Task Moving_a_board_row_saves_the_whole_order_task_44e3c6b7()
    {
        var (view, core) = await BoardView(["web", "ios", "home"], []);

        core.AnswerOk("saveProjectBoardRows", RowsAnswer(["web", "home", "ios"], []));
        Assert.True(await view.MoveBoardRowAsync("home", -1));
        var save = core.Sent.Last(json => json.Contains("\"saveProjectBoardRows\""));
        Assert.Contains("\"listIds\":[\"web\",\"home\",\"ios\"]", save, StringComparison.Ordinal);
        Assert.Equal(["web", "home", "ios"], view.BoardRows.Select(row => row.ListId));

        var sent = core.Sent.Count;
        Assert.False(await view.MoveBoardRowAsync("web", -1));
        Assert.Equal(sent, core.Sent.Count);
    }

    /// <summary>
    /// A drag saves the order it left on screen; dropping a row where it was sends nothing, and a
    /// refused save puts the rows back in the order the core holds.
    /// </summary>
    [Fact]
    public async Task Dragging_board_rows_saves_the_new_order_or_puts_them_back_task_44e3c6b7()
    {
        var (view, core) = await BoardView(["web", "ios"], []);

        var sent = core.Sent.Count;
        Assert.False(await view.ReorderBoardRowsAsync(["web", "ios"]));
        Assert.Equal(sent, core.Sent.Count);

        core.AnswerFailure("saveProjectBoardRows", AstridFailureKind.Offline, "no network");
        view.BoardRows.Move(1, 0); // what the ListView does to the collection while dragging
        Assert.False(await view.ReorderBoardRowsAsync(["ios", "web"]));
        Assert.Equal(["web", "ios"], view.BoardRows.Select(row => row.ListId));

        core.AnswerOk("saveProjectBoardRows", RowsAnswer(["ios", "web"], []));
        Assert.True(await view.ReorderBoardRowsAsync(["ios", "web"]));
        var save = core.Sent.Last(json => json.Contains("\"saveProjectBoardRows\""));
        Assert.Contains("\"listIds\":[\"ios\",\"web\"]", save, StringComparison.Ordinal);
    }

    /// <summary>
    /// The write is online-only in the core, as on the web, so a refusal is said and the rows stay
    /// as they were rather than drawing a set that was never saved.
    /// </summary>
    [Fact]
    public async Task A_refused_board_rows_save_is_reported_and_changes_nothing_task_44e3c6b7()
    {
        var (view, core) = await BoardView(["web"], ["home"]);

        core.AnswerFailure("saveProjectBoardRows", AstridFailureKind.Offline, "no network");
        Assert.False(await view.AddBoardRowAsync("home"));
        Assert.Equal("no network", view.ErrorMessage);
        Assert.Equal(["web"], view.BoardRows.Select(row => row.ListId));
    }

    // ── Connected services (task 39457485) ───────────────────────────────────────────────────

    private static object ConnectorJson(string id, string name, string state = "", string? lastError = null) => new
    {
        id, projectId = "p1", kind = "metric", serviceKey = name.ToLowerInvariant(), name,
        hasCredential = false, state, lastError,
    };

    private static object CapabilitiesWithSignals() => new
    {
        goalSignals = new
        {
            metricSources = new[] { new { key = "posthog", name = "PostHog" } },
            experimentSources = new[] { new { key = "growthbook", name = "GrowthBook" } },
            estimators = new[] { new { key = "builtin", name = "Built-in" }, new { key = "lab", name = "Lab" } },
            customEndpoints = true,
        },
    };

    private static async Task<(ListSettingsViewModel View, FakeCore Core)> ConnectorsView(params object[] connectors)
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", BoardSettings())
            .AnswerOk("refreshCapabilities", CapabilitiesWithSignals())
            .AnswerOk("getProjectConnectors", new { projectId = "p1", connectors });
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("web");
        return (view, core);
    }

    /// <summary>
    /// A list in a project reads the project's connectors, and what Connect offers is the rules
    /// door's answer over the capabilities' goal signals: the built-in estimator is never offered,
    /// and that decision is the core's, not this shell's.
    /// </summary>
    [Fact]
    public async Task A_list_in_a_project_reads_its_connectors_and_what_it_may_connect_task_39457485()
    {
        var (view, core) = await ConnectorsView(ConnectorJson("c1", "PostHog", state: "ok"));

        Assert.Contains(core.Sent, json => json.Contains("\"getProjectConnectors\"") && json.Contains("\"p1\""));
        var connector = Assert.Single(view.Connectors);
        Assert.Equal("PostHog", connector.Name);
        Assert.True(connector.IsOk);
        Assert.Equal(
            [("metric", "posthog"), ("experiment", "growthbook"), ("estimator", "lab")],
            view.ConnectChoices.Where(choice => !choice.IsCustom).Select(choice => (choice.Kind, choice.ServiceKey)));
        Assert.Equal(["PostHog", "GrowthBook", "Lab"],
            view.ConnectChoices.Where(choice => !choice.IsCustom).Select(choice => choice.Name));
        Assert.True(view.CanConnect);
    }

    /// <summary>
    /// Where the server allows custom endpoints, Connect offers one after each kind's services for
    /// metrics and experiments, as web's metric picker and judging sources do. Choosing it asks for
    /// what the rules door's <c>projectSourceConnectFields</c> says: a URL that must be filled, and
    /// a key that may be left empty and is sent once.
    /// </summary>
    [Fact]
    public async Task Connect_offers_a_custom_endpoint_and_sends_its_url_and_key_task_e45ff066()
    {
        var (view, core) = await ConnectorsView();

        Assert.Equal(
            [("metric", "posthog"), ("metric", "custom"), ("experiment", "growthbook"), ("experiment", "custom"),
             ("estimator", "lab")],
            view.ConnectChoices.Select(choice => (choice.Kind, choice.ServiceKey)));
        var custom = view.ConnectChoices[3];
        Assert.True(custom.IsCustom);
        Assert.False(view.ConnectChoices[2].IsCustom);

        view.BeginCustomEndpoint(custom);
        Assert.True(view.ShowsCustomEndpoint);
        Assert.True(view.CustomEndpointTakesCredential);

        var before = core.Sent.Count;
        Assert.False(await view.ConnectCustomEndpointAsync("   ", "secret"));
        Assert.Equal(before, core.Sent.Count);
        Assert.True(view.ShowsCustomEndpoint);

        core.AnswerOk("connectProjectSource", ConnectorJson("c9", "Lab endpoint"));
        Assert.True(await view.ConnectCustomEndpointAsync(" https://lab.example/estimate ", ""));
        var sent = core.Sent.Last(json => json.Contains("\"connectProjectSource\""));
        Assert.Contains("\"sourceKind\":\"experiment\"", sent, StringComparison.Ordinal);
        Assert.Contains("\"serviceKey\":\"custom\"", sent, StringComparison.Ordinal);
        Assert.Contains("\"endpointUrl\":\"https://lab.example/estimate\"", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("\"credential\"", sent, StringComparison.Ordinal);
        Assert.False(view.ShowsCustomEndpoint);
        Assert.Equal("c9", Assert.Single(view.Connectors).Id);
    }

    /// <summary>A refused custom connect is said, and the fields stay open to try again.</summary>
    [Fact]
    public async Task A_refused_custom_endpoint_keeps_its_fields_open_task_e45ff066()
    {
        var (view, core) = await ConnectorsView();
        view.BeginCustomEndpoint(view.ConnectChoices.First(choice => choice.IsCustom));
        core.AnswerFailure("connectProjectSource", AstridFailureKind.Offline, "no network");

        Assert.False(await view.ConnectCustomEndpointAsync("https://x.example", "k"));
        Assert.Equal("no network", view.ErrorMessage);
        Assert.True(view.ShowsCustomEndpoint);
        var sent = core.Sent.Last(json => json.Contains("\"connectProjectSource\""));
        Assert.Contains("\"credential\":\"k\"", sent, StringComparison.Ordinal);

        view.CancelCustomEndpoint();
        Assert.False(view.ShowsCustomEndpoint);
    }

    /// <summary>A list in no project has no connectors to read, and nothing is asked.</summary>
    [Fact]
    public async Task A_list_in_no_project_asks_for_no_connectors_task_39457485()
    {
        var core = new FakeCore().AnswerOk("listMembers", Settings());
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("l1");

        Assert.DoesNotContain(core.Sent, json => json.Contains("\"getProjectConnectors\""));
        Assert.DoesNotContain(core.Sent, json => json.Contains("\"refreshCapabilities\""));
        Assert.Empty(view.Connectors);
        Assert.False(view.CanConnect);
    }

    /// <summary>
    /// Offline the capabilities cannot be asked, so nothing is offered — but the connectors the
    /// cache had still draw.
    /// </summary>
    [Fact]
    public async Task Offline_the_cached_connectors_draw_and_nothing_is_offered_task_39457485()
    {
        var core = new FakeCore()
            .AnswerOk("listMembers", BoardSettings())
            .AnswerFailure("refreshCapabilities", AstridFailureKind.Offline, "no network")
            .AnswerOk("getProjectConnectors", new { projectId = "p1", connectors = new[] { ConnectorJson("c1", "PostHog") } });
        var view = new ListSettingsViewModel(core);
        await view.LoadAsync("web");

        Assert.Single(view.Connectors);
        Assert.Empty(view.ConnectChoices);
        Assert.False(view.CanConnect);
        Assert.Null(view.ErrorMessage);
    }

    /// <summary>
    /// Connect sends the kind as <c>sourceKind</c> (<c>kind</c> names the command) and adds what
    /// the server answers; test redraws the connector with the call recorded on it; remove draws
    /// the connectors the server says are left.
    /// </summary>
    [Fact]
    public async Task Connect_test_and_remove_go_through_the_core_task_39457485()
    {
        var (view, core) = await ConnectorsView();

        core.AnswerOk("connectProjectSource", ConnectorJson("c2", "GrowthBook"));
        Assert.True(await view.ConnectSourceAsync(view.ConnectChoices.First(choice => choice.ServiceKey == "growthbook")));
        var connect = core.Sent.Last(json => json.Contains("\"connectProjectSource\""));
        Assert.Contains("\"sourceKind\":\"experiment\"", connect, StringComparison.Ordinal);
        Assert.Contains("\"serviceKey\":\"growthbook\"", connect, StringComparison.Ordinal);
        Assert.DoesNotContain("credential", connect, StringComparison.Ordinal);
        Assert.Equal(["c2"], view.Connectors.Select(connector => connector.Id));

        core.AnswerOk("testProjectConnector", new
        {
            ok = false, error = "401 from GrowthBook",
            connector = ConnectorJson("c2", "GrowthBook", state: "error", lastError: "401 from GrowthBook"),
        });
        Assert.False(await view.TestConnectorAsync("c2"));
        Assert.Contains(core.Sent, json => json.Contains("\"testProjectConnector\"") && json.Contains("\"connectorId\":\"c2\""));
        var tested = Assert.Single(view.Connectors);
        Assert.True(tested.IsFailing);
        Assert.Equal("401 from GrowthBook", tested.LastError);
        Assert.Null(view.ErrorMessage);

        core.AnswerOk("removeProjectConnector", new { projectId = "p1", connectors = Array.Empty<object>() });
        Assert.True(await view.RemoveConnectorAsync("c2"));
        Assert.Contains(core.Sent, json => json.Contains("\"removeProjectConnector\"") && json.Contains("\"connectorId\":\"c2\""));
        Assert.Empty(view.Connectors);
    }

    /// <summary>
    /// The writes are online-only in the core — a credential is never journalled — so a refusal is
    /// said and the connectors stay as they were.
    /// </summary>
    [Fact]
    public async Task A_refused_connector_write_is_reported_and_changes_nothing_task_39457485()
    {
        var (view, core) = await ConnectorsView(ConnectorJson("c1", "PostHog"));

        core.AnswerFailure("removeProjectConnector", AstridFailureKind.Offline, "no network");
        Assert.False(await view.RemoveConnectorAsync("c1"));
        Assert.Equal("no network", view.ErrorMessage);
        Assert.Single(view.Connectors);

        core.AnswerFailure("connectProjectSource", AstridFailureKind.Offline, "no network");
        Assert.False(await view.ConnectSourceAsync(view.ConnectChoices[0]));
        Assert.Single(view.Connectors);
    }
}
