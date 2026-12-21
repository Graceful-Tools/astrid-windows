using System.Text.Json;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>The rebindable chord, and the flags that gate the board and Google.</summary>
public sealed class HotkeyAndFeaturesTests
{
    private static readonly Action<Func<Task>> RunInline = work => work().GetAwaiter().GetResult();

    [Fact]
    public async Task The_chord_is_read_from_the_core_and_a_change_is_announced()
    {
        var core = new FakeCore()
            .AnswerOk("hotkey", new { chord = "Ctrl+Shift+A", ctrl = true, shift = true, key = "A" })
            .AnswerOk("setHotkey", new { chord = "Ctrl+Alt+Q", ctrl = true, alt = true, key = "Q" });
        var view = new SettingsViewModel(core).Appearance;
        Hotkey? announced = null;
        view.HotkeyChanged += chord => announced = chord;

        await view.LoadHotkeyAsync();
        Assert.Equal("Ctrl+Shift+A", view.HotkeyChord);

        Assert.True(await view.SetHotkeyAsync("ctrl+alt+q"));
        Assert.Equal("Ctrl+Alt+Q", view.HotkeyChord);
        Assert.Equal("Q", announced?.Key);
        Assert.True(announced?.Alt);
        using var sent = JsonDocument.Parse(core.Sent.Last());
        Assert.Equal("ctrl+alt+q", sent.RootElement.GetProperty("chord").GetString());
    }

    /// <summary>The core judges the chord; its reason reaches the screen and nothing changes.</summary>
    [Fact]
    public async Task A_chord_the_core_refuses_is_reported_and_kept_out()
    {
        var core = new FakeCore()
            .AnswerOk("hotkey", new { chord = "Ctrl+Shift+A", ctrl = true, shift = true, key = "A" })
            .AnswerFailure("setHotkey", AstridFailureKind.BadRequest, "a global shortcut needs Ctrl, Alt or Win");
        var settings = new SettingsViewModel(core);
        var view = settings.Appearance;
        await view.LoadHotkeyAsync();
        var announced = false;
        view.HotkeyChanged += _ => announced = true;

        Assert.False(await view.SetHotkeyAsync("Shift+A"));

        Assert.Equal("a global shortcut needs Ctrl, Alt or Win", settings.ErrorMessage);
        Assert.Equal("Ctrl+Shift+A", view.HotkeyChord);
        Assert.False(announced);
    }

    private static FakeCore StartedCore() => new FakeCore()
        .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
        .AnswerOk("lists", new[] { new { id = "l1", name = "Home" } })
        .AnswerOk("rowsForList", new { total = 0, offset = 0, rows = Array.Empty<object>() })
        .AnswerOk("outboxStats", new { hasUnsentWork = false })
        .AnswerOk("notifications", new { unreadCount = 0, notifications = Array.Empty<object>() })
        .AnswerOk("sync", new { fetched = false });

    /// <summary>
    /// A flag the server has not been asked about is not "off": the web only hides what it has
    /// been told to hide, and a board that vanished on every fresh install would be a bug report.
    /// </summary>
    [Fact]
    public async Task Flags_never_fetched_hide_nothing()
    {
        var core = StartedCore().AnswerOk("features", new { projectMode = (bool?)null, googleTasks = (bool?)null });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.True(shell.ProjectModeEnabled);
        Assert.True(shell.GoogleTasksEnabled);
    }

    [Fact]
    public async Task Flags_the_server_answered_gate_the_board_and_google()
    {
        var core = StartedCore().AnswerOk("features", new { projectMode = false, googleTasks = true });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.False(shell.ProjectModeEnabled);
        Assert.True(shell.GoogleTasksEnabled);
    }

    /// <summary>
    /// The server's <c>public_lists</c> flag (web ADEV-884), read as <c>publicLists</c>. Off, the
    /// public list browser is gone: the globe that opens it, and copying from it.
    /// </summary>
    [Fact]
    public async Task Public_lists_off_hides_the_browser_task_01666956()
    {
        var core = StartedCore()
            .AnswerOk("features", new { publicLists = false })
            .AnswerOk("copyList", new { id = "copy", name = "Copied" });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.False(shell.PublicListsEnabled);
        Assert.False(await shell.CopyPublicListAsync("p1"));
        Assert.DoesNotContain(core.Sent, sent => sent.Contains("\"copyList\""));
    }

    /// <summary>
    /// On, and missing, both show it. A missing flag is an older server or a core that does not
    /// pass it yet, and the server itself reads a missing row as on.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public async Task Public_lists_on_or_unknown_shows_the_browser_task_01666956(bool? flag)
    {
        var core = StartedCore().AnswerOk("features", new { publicLists = flag });
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.True(shell.PublicListsEnabled);
    }

    private static FakeCore SyncingCore(bool? publicLists) => new FakeCore()
        .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
        .AnswerOk("rowsForList", new { total = 0, offset = 0, rows = Array.Empty<object>() })
        .AnswerOk("outboxStats", new { hasUnsentWork = false })
        .AnswerOk("notifications", new { unreadCount = 0, notifications = Array.Empty<object>() })
        .AnswerOk("features", new { publicLists })
        .AnswerOk("publicLists", Array.Empty<object>())
        .AnswerOk("sync", new { fetched = true });

    /// <summary>
    /// Regression, task cba2b772 (core ADEV-1076, D80): the sidebar's public sections come from
    /// the last catalogue the core fetched, so the shell asks for it once, after the first sync
    /// that reached the server. It is not asked again on every pass, which is a network call the
    /// sidebar does not need several times a minute.
    /// </summary>
    [Fact]
    public async Task The_public_catalogue_is_fetched_once_for_the_sidebar_task_cba2b772()
    {
        var core = SyncingCore(publicLists: true);
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();
        await shell.SyncAsync();

        Assert.Equal(1, core.SentKinds().Count(kind => kind == "publicLists"));
        // And the sidebar is read again after it, so the sections appear without waiting a pass.
        var kinds = core.SentKinds().ToList();
        Assert.Contains("sidebar", kinds.Skip(kinds.IndexOf("publicLists")));
    }

    /// <summary>Task cba2b772: with the server's flag off there is no catalogue to ask for.</summary>
    [Fact]
    public async Task No_public_catalogue_is_fetched_with_the_flag_off_task_cba2b772()
    {
        var core = SyncingCore(publicLists: false);
        using var shell = new ShellViewModel(core, RunInline);

        await shell.StartAsync();

        Assert.DoesNotContain("publicLists", core.SentKinds());
        Assert.False(shell.Sidebar.PublicSectionsAllowed);
    }

    /// <summary>The three answers to "whose task is this?", as the row draws them.</summary>
    [Fact]
    public void A_row_says_which_leading_control_it_wears()
    {
        var yours = new TaskRow { Leading = new LeadingControl { Kind = "checkbox" } };
        var theirs = new TaskRow { Leading = new LeadingControl { Kind = "avatar", UserId = "u2" }, Assignee = new UserSummary { Id = "u2", Name = "dana" } };
        var nobody = new TaskRow { Leading = new LeadingControl { Kind = "unassigned" } };

        Assert.True(yours.LeadingIsCheckbox);
        Assert.False(yours.LeadingIsSquare);
        Assert.True(theirs.LeadingIsSquare);
        Assert.True(theirs.LeadingIsAvatar);
        Assert.True(nobody.LeadingIsSquare);
    }

    /// <summary>
    /// DS38 (task 5375ed43): somebody else's square is their initials on the accent, and the
    /// initials are the core's — read off the leading control, not worked out here. Nobody's square
    /// stays the unassigned mark with no fill (DS31).
    /// </summary>
    [Fact]
    public void Somebody_elses_square_draws_the_cores_initials_on_the_accent_task_5375ed43()
    {
        var theirs = JsonSerializer.Deserialize<TaskRow>(
            """{"id":"t1","title":"t","leading":{"kind":"avatar","userId":"u2","initials":"DA"},"assignee":{"id":"u2","name":"Dana Ames"}}""")!;
        var nobody = JsonSerializer.Deserialize<TaskRow>(
            """{"id":"t2","title":"t","leading":{"kind":"unassigned"}}""")!;

        Assert.Equal("DA", theirs.Leading.Initials);
        Assert.True(theirs.LeadingIsAvatar);
        Assert.Equal("DA", theirs.AvatarInitials);
        Assert.False(nobody.LeadingIsAvatar);
    }

    /// <summary>
    /// DS38 (task 5375ed43), after the pin reached astrid-core #206: the shell no longer guesses a
    /// first letter from the assignee's name while the core's field is missing. The initials are
    /// the core's or nothing — the core already sends its neutral mark for an unknown person.
    /// </summary>
    [Fact]
    public void Somebody_elses_square_never_guesses_a_letter_from_the_name_task_5375ed43()
    {
        var theirs = JsonSerializer.Deserialize<TaskRow>(
            """{"id":"t1","title":"t","leading":{"kind":"avatar","userId":"u2"},"assignee":{"id":"u2","name":"dana"}}""")!;

        Assert.Equal(string.Empty, theirs.AvatarInitials);
    }
}
