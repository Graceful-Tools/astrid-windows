using System.IO;
using System.Threading;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The app, end to end: a real window, the real boundary, the real core, a real SQLite file.
/// </summary>
/// <remarks>
/// <para>
/// These are the tests the unit tests cannot be. Everything below the window is covered by 500-odd
/// Rust tests and 113 view-model tests against a fake core; what none of them can catch is the
/// class of failure this project exists for — a converter the XAML cannot resolve, a collection
/// mutated off the UI thread, a stale native library answering "unknown command", a control with
/// no accessible name. Every one of those has happened here, and every one of them looked like a
/// blank screen rather than a failing test.
/// </para>
/// <para>
/// Offline throughout: the session is a fake one and nothing reaches a server. That is not a
/// limitation, it is the app's normal state — every write goes to the Outbox first.
/// </para>
/// </remarks>
[Collection("ui")]
public sealed class ShellSmokeTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public ShellSmokeTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Why the shell's picker is an accepted answer, and how to get a single claimant back.
    /// </summary>
    private const string PickerIsAccepted =
        "the shell's picker, which is accepted: a packaged Astrid and a dev build claim astrid:// "
        + "through mechanisms that cannot see each other, so a machine with both has two claimants "
        + "and no recorded default (task 02a8b67e, decided 2026-11-14). Uninstall the test package "
        + "with Remove-AppxPackage to get a single claimant back.";

    /// <summary>
    /// What the shell resolves <c>astrid://</c> to, without starting anything.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The other test here launches the app first, and an unpackaged build registers the scheme as
    /// it starts — so it can only ever report the association *after* a dev build has claimed it.
    /// The state that matters for a machine with the Store build installed is the one nothing has
    /// just rewritten, and only a probe that starts nothing can see it (task 02a8b67e).
    /// </para>
    /// <para>
    /// The picker is one of the two accepted answers — see the remarks on the other test for the
    /// decision — so what is left to assert is that *something* claims the scheme, and that a
    /// claimant which is not the picker is a file that still exists. A registration left behind by
    /// a build that has since been deleted is the shape of the 2026-09-13 failure, and is still a
    /// failure.
    /// </para>
    /// <para>
    /// It reports the command as well as asserting on it, because "which of the claimants won" is
    /// the question every failure in this area has turned out to be, and it is invisible in a
    /// passing run otherwise.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_scheme_resolves_before_anything_is_launched()
    {
        var command = RegisteredProtocolCommand();
        _output.WriteLine($"astrid:// resolves to: {command ?? "(nothing)"}");

        Assert.False(string.IsNullOrWhiteSpace(command), "astrid:// resolves to nothing");

        if (IsShellPicker(command!))
        {
            _output.WriteLine($"That is {PickerIsAccepted}");
            return;
        }

        var executable = FirstQuoted(command!);
        Assert.True(File.Exists(executable), $"astrid:// points at a missing file: {executable}");
    }

    /// <summary>
    /// The sign-in callback can find the app, and finds one that can start.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Signing in hands off to the browser and comes back as <c>astrid://auth/callback?…</c>.
    /// Whatever Windows has registered for that scheme is what gets launched — and on a machine
    /// with several build flavours that is simply whichever ran last, because the registration is
    /// derived from the executable's path.
    /// </para>
    /// <para>
    /// That is how this broke: an x86 build had claimed the scheme, and an x86 build could not
    /// start, because the shell was carrying a core of the host's architecture. The browser
    /// completed the sign-in, Windows launched the app, and the app died loading its own core
    /// before drawing anything. From the outside it looked like the sign-in simply did nothing.
    /// </para>
    /// <para>
    /// So the assertion is not "a key exists" — the key existed the whole time. It is that the
    /// command Windows will run names a real executable, carries the URL, and is the same
    /// architecture as the process that will host it.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_sign_in_callback_reaches_an_app_that_can_start()
    {
        using var app = AstridApp.Launch(signedIn: false);

        var command = RegisteredProtocolCommand();
        Assert.False(string.IsNullOrWhiteSpace(command), "astrid:// resolves to nothing");

        // Without a placeholder the app is launched with no URL, so the callback arrives empty and
        // the sign-in it was carrying is lost.
        Assert.Contains("%1", command!, System.StringComparison.Ordinal);

        // Several claimants and no default recorded, which is what a packaged build installed
        // beside an unpackaged one produces: the shell hands the URL to its picker instead of to
        // an app, and whatever is chosen there becomes the default. That is accepted as of
        // 2026-11-14 (task 02a8b67e): a user has one Astrid, from the Store, so one claimant and
        // no dialog, and it is only developer machines that meet the prompt. The alternative —
        // having the unpackaged build stand aside while a packaged Astrid is installed — would
        // mean packaging a build to test its sign-in, which costs more than the prompt does.
        // So the picker is reported rather than failed, and the assertions below are about a
        // claimant that really is an app: they say nothing either way about the picker, which is
        // a real executable of the host's architecture whose command carries the URL.
        if (IsShellPicker(command!))
        {
            _output.WriteLine($"astrid:// resolves to {PickerIsAccepted}");
            return;
        }

        var executable = FirstQuoted(command!);
        Assert.True(File.Exists(executable), $"astrid:// points at a missing file: {executable}");
        Assert.Equal(
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture,
            ArchitectureOf(executable));
    }

    /// <summary>
    /// Whether the shell answered with its "How do you want to open this?" picker rather than with
    /// an app.
    /// </summary>
    /// <remarks>
    /// The rule itself is stated and tested as <c>ProtocolRegistrations.IsShellPicker</c>, which
    /// runs in the standard gate. This project takes no project references, because it tests the
    /// built app rather than the source, so it is spelt out again here.
    /// </remarks>
    private static bool IsShellPicker(string command) =>
        string.Equals(
            Path.GetFileName(FirstQuoted(command)),
            "OpenWith.exe",
            System.StringComparison.OrdinalIgnoreCase);

    /// <summary>The command Windows will actually run for <c>astrid://</c>.</summary>
    /// <remarks>
    /// Asked of the shell itself (<c>AssocQueryString</c>) rather than reconstructed from registry
    /// keys. The reconstruction read the user's choice and then the scheme's own key, and on
    /// 2026-09-13 (task 64c02099) both said the right thing while the shell — with several builds
    /// registered as claimants and no choice made — was answering <c>OpenWith.exe</c>, and after
    /// one wrong pick in that dialog, a September build. Only the shell knows what the shell runs.
    /// </remarks>
    private static string? RegisteredProtocolCommand()
    {
        var length = 2048u;
        var buffer = new System.Text.StringBuilder((int)length);
        // ASSOCSTR_COMMAND is 1; "open" is the verb; no flags.
        var result = AssocQueryString(0, 1, "astrid", "open", buffer, ref length);
        return result == 0 ? buffer.ToString() : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, EntryPoint = "AssocQueryStringW")]
    private static extern int AssocQueryString(
        uint flags, int str, string assoc, string? extra, System.Text.StringBuilder output, ref uint length);

    /// <summary>The executable out of a <c>"path" args</c> command line.</summary>
    private static string FirstQuoted(string command)
    {
        var trimmed = command.Trim();
        if (!trimmed.StartsWith('"'))
        {
            // The App SDK writes the path bare and quotes only the argument:
            // C:\...\Astrid.App.exe "----ms-protocol:%1".
            var argument = trimmed.IndexOf(" \"", System.StringComparison.Ordinal);
            return argument > 0 ? trimmed[..argument] : trimmed.Split(' ')[0];
        }
        var closing = trimmed.IndexOf('"', 1);
        return closing < 0 ? trimmed : trimmed[1..closing];
    }

    /// <summary>What a PE file was built for, read out of its COFF header.</summary>
    private static System.Runtime.InteropServices.Architecture ArchitectureOf(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var header = System.BitConverter.ToInt32(bytes, 0x3C);
        return System.BitConverter.ToUInt16(bytes, header + 4) switch
        {
            0xAA64 => System.Runtime.InteropServices.Architecture.Arm64,
            0x8664 => System.Runtime.InteropServices.Architecture.X64,
            0x014C => System.Runtime.InteropServices.Architecture.X86,
            var other => throw new System.InvalidOperationException($"unknown machine 0x{other:X4}"),
        };
    }

    /// <summary>A startup warning is not a crash: it goes to the log, not to <c>crash.log</c>.</summary>
    /// <remarks>
    /// Task 46c3fdfd. <c>App.Log</c> and the unhandled-exception handler shared one file called
    /// <c>crash.log</c>, so the nine <c>Assert.False(File.Exists(CrashLogPath))</c> checks in this
    /// file were really asking "did the app log anything at all". On a machine where another Astrid
    /// is installed two ordinary warnings fire on every launch — the global hotkey is already held,
    /// and a stale <c>astrid://</c> registration is tidied away — so every one of them failed,
    /// quoting two lines that say nothing fell over. <c>predeploy:full</c> could not pass here for
    /// any change at all.
    /// <para>
    /// This asserts the distinction directly rather than relying on the other nine to notice: the
    /// app starts, writes its general log, and leaves no crash log. It is deliberately the
    /// signed-out launch, which is the cheapest start this suite has.
    /// </para>
    /// </remarks>
    [Fact]
    public void A_startup_warning_is_not_a_crash_46c3fdfd()
    {
        using var app = AstridApp.Launch(signedIn: false);

        Assert.False(
            File.Exists(app.CrashLogPath),
            $"nothing crashed, so there should be no crash log. It says:\n{Tail(app.CrashLogPath)}");

        // Whether a warning fires at all depends on what else is installed on this machine — a
        // clean one logs nothing, which is correct. So the claim is the other way round: anything
        // that WAS logged went to the general log, and a general log with content in it is
        // therefore the proof that the two files are no longer one.
        if (File.Exists(app.LogPath))
        {
            Assert.NotEmpty(File.ReadAllText(app.LogPath));
        }
    }

    /// <summary>With no session, the first thing on screen is the way to get one.</summary>
    [Fact]
    public void Signed_out_it_offers_the_browser_sign_in()
    {
        using var app = AstridApp.Launch(signedIn: false);

        Assert.True(
            app.Sees("Sign in with your browser"),
            $"expected a sign-in button; saw: {string.Join(", ", app.Names())}");
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// The whole loop, offline: make a list, add a task to it, finish it.
    /// </summary>
    /// <remarks>
    /// Three writes through the Outbox and three reads back out of SQLite, across the C ABI both
    /// ways, drawn by the real XAML. If this passes, the app works.
    /// </remarks>
    [Fact]
    public void A_list_a_task_and_a_completion_all_work_offline()
    {
        using var app = AstridApp.Launch(signedIn: true);

        app.Type("New list", "Shopping");
        app.InvokeById("AddListButton");
        Assert.True(
            app.Sees("Shopping"),
            $"the new list never appeared; saw: {string.Join(", ", app.Names())}");

        app.TypeById("QuickAddBox", "Buy oat milk");
        // Two buttons are called Add — the list's and the task's. The task one is the second.
        InvokeSecondAdd(app);
        Assert.True(
            app.Sees("Buy oat milk"),
            $"the new task never appeared; saw: {string.Join(", ", app.Names())}");
        // The box's prompt and the new task opened beside it are the core composer's (task
        // 1c84c554): the by-eye half.
        Shoot(app, "composer-1c84c554");

        // The box's settings carry the composer's due row, arranged and asked for as they open
        // (task 20517fb3). Picking a day closes them; the next task is born with it.
        app.Invoke("Task settings");
        Assert.True(
            app.Sees("When"),
            $"the settings have no due row; saw: {string.Join(", ", app.Names())}");
        Shoot(app, "composer-due-20517fb3");
        app.Invoke("Tomorrow");

        // Quick add leaves the task UNASSIGNED, and since task 3c0dfb73 an unassigned row's mark
        // opens the picker rather than completing: a row nobody owns asks whose it is first
        // (AITD-382, astrid-core CONTRACTS D62). So the accessibility name is "Options for …"
        // rather than "Complete …", and finishing it takes the two steps a person now takes.
        //
        // This test used to invoke "Complete Buy oat milk" directly. That stopped existing when
        // the picker landed, and nothing caught it: the UI suite is `predeploy:full`, not
        // `predeploy`, so the gate on that change was green with this test broken.
        //
        // And since task d02d76e4 the picker asks before completing a task that is not the
        // reader's (the core's completionNeedsConfirmation, web ADEV-71), so an unassigned task's
        // completion row is "Not assigned to anyone" with Cancel / Complete, not "Mark as done".
        app.Invoke("Options for Buy oat milk");
        app.Invoke("Complete");

        // The list hides finished tasks after a moment; what matters is that nothing fell over.
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// The app's words in a second language, end to end (task b9dd4a25).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three things meet in the last row: the German folder beside en-US, read from the built
    /// <c>.pri</c>; the core's German keyword table, chosen from the UI culture the quick-add
    /// box sends, which reads "morgen"; and the German word for the key the core answers with.
    /// Launched with the language hook the tests have, so nobody's Windows display language
    /// changes.
    /// </para>
    /// <para>
    /// The controls keep their English names here: in an unpackaged build WinUI resolves the
    /// x:Uid literals in the user's Windows language and a process cannot say otherwise (see
    /// <c>App.PrepareResources</c>). That every x:Uid has a German resource is
    /// <c>LocalisationTests</c>' job; this proves the folder is built in and reached.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_apps_words_come_in_German_end_to_end_task_b9dd4a25()
    {
        using var app = AstridApp.Launch(signedIn: true, language: "de-DE");

        app.Type("New list", "Einkauf");
        app.InvokeById("AddListButton");
        Assert.True(
            app.Sees("Einkauf"),
            $"the new list never appeared; saw: {string.Join(", ", app.Names())}");

        app.TypeById("QuickAddBox", "Milch kaufen morgen");
        InvokeSecondAdd(app);
        Assert.True(
            app.Sees("Milch kaufen"),
            $"the new task never appeared; saw: {string.Join(", ", app.Names())}");
        Assert.True(
            app.Sees("Morgen"),
            $"\"morgen\" was not read as a date, or not answered in German; saw: {string.Join(", ", app.Names())}");
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// What the app says when something cannot be done, and what a screen reader calls a task's
    /// mark, in German (tasks 56baf980 and 9d68d1aa). Both were typed English.
    /// </summary>
    [Fact]
    public void Failures_and_action_names_come_in_German_task_56baf980_9d68d1aa()
    {
        using var server = StubServer.Start();
        using var app = AstridApp.Launch(signedIn: true, language: "de-DE", server: server);

        app.Type("New list", "Einkauf");
        app.InvokeById("AddListButton");
        Assert.True(app.Sees("Einkauf"));
        app.TypeById("QuickAddBox", "Milch kaufen");
        InvokeSecondAdd(app);
        Assert.True(
            app.Sees("Optionen für Milch kaufen"),
            $"the mark's name is not German; saw: {string.Join(", ", app.Names())}");

        // The connection goes, which is what the message is about.
        server.Dispose();
        app.Invoke("Public lists");
        Assert.True(
            app.Sees("Dafür ist eine Verbindung nötig. Versuche es erneut, wenn du online bist."),
            $"the failure is not German; saw: {string.Join(", ", app.Names())}");
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(Path.Combine(
            Path.GetTempPath(), $"astrid-german-failure-{Environment.ProcessId}.png")));
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// The same, for one CJK and one Cyrillic language (task b63d8679): the folders copied from
    /// the core are built into the <c>.pri</c> and reached, and a non-Latin script survives the
    /// round trip from the quick-add box through the core and back.
    /// </summary>
    /// <remarks>
    /// <c>word</c> is one the app draws from that language's folder. In Japanese it is the date
    /// chip, so it also proves the core read 明日. In Russian it is the unassigned mark, because
    /// the shared parser does not read завтра: astrid-core's <c>smart.json</c> locks
    /// <c>"Task завтра"</c> as a plain title for <c>ru</c>, the same as web.
    /// </remarks>
    [Theory]
    [InlineData("ja-JP", "牛乳を買う 明日", "牛乳を買う", "明日")]
    [InlineData("ru-RU", "Купить молоко", "Купить молоко", "Н")]
    public void The_apps_words_come_in_a_non_latin_script_task_b63d8679(
        string language, string typed, string title, string word)
    {
        using var app = AstridApp.Launch(signedIn: true, language: language);

        app.Type("New list", "Liste");
        app.InvokeById("AddListButton");
        Assert.True(
            app.Sees("Liste"),
            $"the new list never appeared; saw: {string.Join(", ", app.Names())}");

        app.TypeById("QuickAddBox", typed);
        InvokeSecondAdd(app);
        Assert.True(
            app.Sees(title),
            $"the new task never appeared; saw: {string.Join(", ", app.Names())}");
        Assert.True(
            app.Sees(word),
            $"\"{word}\" was not drawn, so the {language} folder was not reached; saw: {string.Join(", ", app.Names())}");
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// Opening a task shows the panes and the pickers behind them.
    /// </summary>
    /// <remarks>
    /// Every one of these buttons opens a flyout whose contents are built from a command answer,
    /// and a converter a flyout's template cannot resolve crashes the app at the moment it opens —
    /// 0xC000027B, no message, nothing on screen. That is what this is watching for.
    /// </remarks>
    [Fact]
    public void A_task_opens_with_its_fields_and_its_pickers()
    {
        using var app = AstridApp.Launch(signedIn: true);
        app.Type("New list", "Work");
        app.InvokeById("AddListButton");
        app.TypeById("QuickAddBox", "Book flights");
        InvokeSecondAdd(app);
        Assert.True(app.Sees("Book flights"));

        // Selecting a task opens it — the same gesture as web, and the only one a keyboard has.
        Select(app, "Book flights");

        foreach (var field in new[] { "Assignee", "Due date", "Reminder", "Repeat" })
        {
            Assert.True(app.Sees(field), $"the detail pane has no {field} row");
            app.Invoke(field);
            Assert.False(File.Exists(app.CrashLogPath), Crash(app));
            // Escape shuts the flyout so the next one can be reached.
            Dismiss(app);
        }
    }

    /// <summary>
    /// A task's comments draw, each author's face beside their bubble (DS38, task 4b6c8b95).
    /// </summary>
    /// <remarks>
    /// The face is a style and a converter inside the comment row's template, and a resource that
    /// template cannot resolve compiles and then throws when the first comment is drawn. No other
    /// UI test draws one. The picture is for the by-eye check: the face is hidden from UI
    /// Automation, since the name is already in the bubble.
    /// </remarks>
    [Fact]
    public void A_tasks_comments_draw_with_their_authors_task_4b6c8b95()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ListWithEveryPriority("light"));
        Select(app, Seeds.PriorityListName);
        Select(app, Seeds.PriorityTitles[0]);

        Thread.Sleep(1500);
        if (app.Require("Reply to comment").TryGetCurrentPattern(ScrollItemPattern.Pattern, out var scroll))
        {
            ((ScrollItemPattern)scroll).ScrollIntoView();
            Thread.Sleep(600);
        }

        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        var png = shot.SavePng(Path.Combine(AppContext.BaseDirectory, "comment-face-4b6c8b95.png"));

        // The bubble's words are a markdown view UI Automation does not read; the Reply under it
        // is drawn only with the bubble, so it is the bubble's witness.
        Assert.True(app.Sees("Reply to comment"), $"the posted comment never drew. Picture: {png}");
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// Settings opens and every section loads (task 737b31a8).
    /// </summary>
    /// <remarks>
    /// No UI test reached the settings page before, and a <c>{StaticResource}</c> that does not
    /// resolve compiles and then throws when the page loads — the type-scale sweep put one in nine
    /// of these sections. So each section is selected and must draw without a crash log.
    /// </remarks>
    [Fact]
    public void Settings_opens_and_every_section_loads()
    {
        using var app = AstridApp.Launch(signedIn: true);
        app.Invoke("Account");
        Assert.True(app.Sees("Settings"), "the settings page did not open");
        foreach (var section in new[]
                 {
                     "Account", "Reminders", "Tasks", "Agents & Connections", "Contacts",
                     "Appearance", "Integrations", "Your data",
                 })
        {
            app.Select(section);
            Assert.False(File.Exists(app.CrashLogPath), $"{section}: {Crash(app)}");
        }
        Shoot(app, "settings-your-data");
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// Task f8dc67f2: section 3 draws its Provider keys group (empty offline, so it says so), and
    /// the webhook settings no longer stand on the page by themselves — offline no agent row is in
    /// webhook mode, so no webhook URL box may be found anywhere.
    /// </summary>
    [Fact]
    public void Provider_keys_are_in_section_3_and_the_webhook_is_on_its_agent_task_f8dc67f2()
    {
        using var app = AstridApp.Launch(signedIn: true);
        app.Invoke("Account");
        app.Select("Agents & Connections");

        Assert.True(app.Sees("Provider keys"), "section 3 does not draw its Provider keys group");
        Assert.True(app.Sees("No provider keys stored."), "the empty Provider keys line is not drawn");
        Assert.False(app.Sees("Webhook URL", timeoutMilliseconds: 500), "a webhook box stands outside an agent's Manage view");
        Shoot(app, "provider-keys");
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// Add a connection and Connect an agent open from the core's catalog and walk to a tool's
    /// steps (task 864ff856). Offline, every agent row is Not connected, so each offers Connect.
    /// </summary>
    [Fact]
    public void Add_and_connect_walk_the_core_catalog_task_864ff856()
    {
        using var app = AstridApp.Launch(signedIn: true);
        app.Invoke("Account");
        app.Select("Agents & Connections");

        app.Invoke("Add");
        Assert.True(app.Sees("Something else"), "Add did not list the catalog with Something else");
        Assert.True(app.Sees("Cursor"), "Add did not list the catalog's inbound tools");
        Shoot(app, "add-pick");
        app.Type("Search tools", "nothing could match this");
        Assert.True(app.Sees("Nothing matches. Try \"Something else\"."), "the empty-result line is not drawn");
        app.Type("Search tools", "REST");
        app.Invoke("REST API");
        Assert.True(app.Sees("Paste this"), "the REST API entry's snippet is not drawn");
        Shoot(app, "add-steps");
        app.Invoke("Done");

        app.Invoke("Connect");
        Assert.True(app.Sees("I run it"), "Connect did not ask who runs it");
        Shoot(app, "connect-choose");
        app.Invoke("I run it");
        Assert.True(app.Sees("Paste this"), "I run it did not show the catalog's steps and snippet");
        Shoot(app, "connect-steps");
        app.Invoke("Done");
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>The screens reached from the header: filters, chat, the list's own settings.</summary>
    [Fact]
    public void The_header_panels_all_open()
    {
        using var app = AstridApp.Launch(signedIn: true);
        app.Type("New list", "Work");
        app.InvokeById("AddListButton");

        app.Invoke("Filters");
        // iOS's headings since the core's `filter_picks` asked for them (ADEV-1053; task 931b3d6d).
        Assert.True(app.Sees("Sort By"), "the filter sheet did not open");
        // Two tiers (task fdd8ef7f): the frequent groups open, the rest behind All filters.
        Assert.True(app.Sees("All filters"), "the second tier's expander is not drawn");
        Assert.False(app.Sees("Assigned By", 500), "a rare filter is showing before All filters is opened");
        app.Expand("All filters");
        Assert.True(app.Sees("Assigned By"), "All filters did not open the rest");
        using (var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle)))
        {
            Console.WriteLine("screenshot: " + shot.SavePng(Path.Combine(
                Path.GetTempPath(), $"astrid-filters-{Environment.ProcessId}.png")));
        }
        Dismiss(app);

        app.Invoke("List settings");
        Assert.True(app.Sees("List settings"), "the list settings did not open");
        // The core's tabs, one drawn at a time (task 79a79fa2, astrid-core ADEV-528): Members
        // opens first, and each other tab replaces it rather than adding to one long scroll. The
        // favourite is the reader's own, so it is above the tabs for everyone.
        Assert.True(app.Sees("Shared with"), "Members is not what opens first");
        Assert.True(app.Sees("Favourite"), "the favourite switch is not offered above the tabs");
        Assert.False(app.Sees("List name", 500), "Admin's name box is drawn on the Members tab");
        Shoot(app, "list-settings-members");
        app.Select("Insights");
        Assert.True(app.Sees("30 days"), "the Insights tab did not draw its window picker");
        Assert.False(app.Sees("Shared with", 500), "the Members section is still drawn on Insights");
        Shoot(app, "list-settings-insights");
        // Admin and Project & Agents are for editors only, and whether this offline session's
        // list is one is the core's permission answer (it said no on 2026-12-05). When it is:
        if (app.Sees("Admin", 500))
        {
            app.Select("Admin");
            Assert.True(app.Sees("List name"), "the Admin tab did not show the list's name");
            Assert.True(app.Sees("External sync"), "the Admin tab did not show where the list is mirrored");
            // The description row and the list id (task 2f92f769), labelled from the core's catalog.
            Assert.True(app.Sees("Description"), "the Admin tab did not show the list's description");
            Assert.True(app.Sees("List ID"), "the Admin tab did not show the list id");
            Assert.True(app.Sees("Copy"), "the list id has no Copy button");
            Shoot(app, "list-settings-admin");
            app.Select("Project & Agents");
            Assert.True(app.Sees("AI agent"), "the Project & Agents tab did not show the coding agent");
            Shoot(app, "list-settings-project-agents");
        }
        Dismiss(app);

        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// The bell opens, offline, and says there is nothing new. Its flyout is built from a command
    /// answer and a template with a converter in it — the shape of thing that crashes the app at
    /// the moment it opens rather than at build time.
    /// </summary>
    [Fact]
    public void The_bell_opens_and_says_nothing_is_new()
    {
        using var app = AstridApp.Launch(signedIn: true);

        app.Invoke("Notifications");
        Assert.True(app.Sees("Nothing new."), $"the bell did not open; saw: {string.Join(", ", app.Names())}");
        Dismiss(app);

        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// The settings open over the window, offline, and the arrow brings the list back
    /// (task 3f5834ed). They reach the server for four of their pages and must draw the first
    /// from the cache regardless; and the photo binding is the one that threw on every fresh
    /// launch until 2026-09-11.
    /// </summary>
    [Fact]
    public void The_settings_open_over_the_window_offline_task_3f5834ed()
    {
        using var app = AstridApp.Launch(signedIn: true);

        app.Invoke("Account");
        Assert.True(app.Sees("Display name"), $"the settings did not open; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees("Reminders"), "the hub's cards are missing");

        app.Invoke("Back");
        Assert.Null(app.Find("Back", 1500));
        Assert.True(app.FindById("QuickAddBox") is not null, "the list did not come back");

        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }


    /// <summary>
    /// A card dragged onto a column lands in it (task b8e42e70).
    /// </summary>
    /// <remarks>
    /// <para>
    /// With a real mouse, because that is the only way this can fail the way it did: the drop
    /// target, the payload and the move were all there and wired, and the card was a WinUI
    /// Button — which the framework, by design, never starts a drag from. Every unit test of the
    /// board passed for the fortnight in which nobody could drag a card.
    /// </para>
    /// <para>
    /// The board is seeded rather than made through the window: offline, the app can create a
    /// list but not a project, and only a list on a project has a board. Where the card sits
    /// afterwards is read from the accessibility tree's order — a column's header comes before
    /// its cards, and the next column's header after them.
    /// </para>
    /// </remarks>
    [Fact]
    public void A_card_dragged_onto_a_column_lands_in_it_task_b8e42e70()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ListWithBoard);

        Select(app, Seeds.BoardListName);
        app.Toggle("Board view");
        Assert.True(app.Sees("Ideas/Inbox"), $"the board did not open; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees(Seeds.BoardCardTitle), "the seeded card is not on the board");

        // A real mouse reaches only the window in front, and UIA gave no sign that it was not.
        app.Activate();
        var card = app.Require(Seeds.BoardCardTitle).Current.BoundingRectangle;
        var ready = app.Require("Ready").Current.BoundingRectangle;
        Native.Drag(
            (int)(card.Left + card.Width / 2), (int)(card.Top + card.Height / 2),
            (int)(ready.Left + ready.Width / 2), (int)(ready.Bottom + 90));
        Thread.Sleep(1500);

        var names = app.Names().ToList();
        var position = names.IndexOf(Seeds.BoardCardTitle);
        var readyHeader = names.IndexOf("Ready");
        var doingHeader = names.IndexOf("Doing");
        Assert.True(readyHeader >= 0 && doingHeader > readyHeader, "the Ready and Doing columns are not both on screen");
        Assert.True(
            position > readyHeader && position < doingHeader,
            $"the card did not move to Ready; the tree reads: {string.Join(", ", names)}");
        // A press that becomes a drag is not also a click: the detail must not have opened.
        Assert.DoesNotContain("Due date", names);
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    /// <summary>
    /// A row dragged below another stays there (task 7883f710).
    /// </summary>
    /// <remarks>
    /// With a real mouse, on a list sorted by hand: the list control does the moving and the
    /// view model writes where the rows came to rest, and neither half can be seen working from
    /// a unit test. The order afterwards is read from the accessibility tree, where the rows
    /// appear in the order they are drawn.
    /// </remarks>
    [Fact]
    public void A_row_dragged_below_another_stays_there_task_7883f710()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ListSortedByHand);

        Select(app, Seeds.HandSortedListName);
        Assert.True(app.Sees(Seeds.FirstErrand), $"the seeded rows are not on screen; saw: {string.Join(", ", app.Names())}");
        var before = app.Names().ToList();
        Assert.True(
            before.IndexOf(Seeds.SecondErrand) < before.IndexOf(Seeds.FirstErrand),
            "with nothing arranged the newer errand should draw first");

        // A real mouse reaches only the window in front, and UIA gave no sign that it was not.
        app.Activate();
        var upper = app.Require(Seeds.SecondErrand).Current.BoundingRectangle;
        var lower = app.Require(Seeds.FirstErrand).Current.BoundingRectangle;
        Native.Drag(
            (int)(upper.Left + upper.Width / 2), (int)(upper.Top + upper.Height / 2),
            (int)(lower.Left + lower.Width / 2), (int)(lower.Bottom + lower.Height / 2));
        Thread.Sleep(1500);

        var after = app.Names().ToList();
        Assert.True(
            after.IndexOf(Seeds.FirstErrand) < after.IndexOf(Seeds.SecondErrand),
            $"the row did not stay where it was dropped; {Native.LastDrag}; the tree reads: {string.Join(", ", after)}");
        Assert.False(File.Exists(app.CrashLogPath), Crash(app));
    }

    private static void Select(AstridApp app, string name)
    {
        var row = app.Require(name);
        // The row's own element is a text block; its list item is what carries selection.
        var walker = System.Windows.Automation.TreeWalker.ControlViewWalker;
        var element = row;
        while (element is not null
            && element.Current.ControlType != System.Windows.Automation.ControlType.ListItem)
        {
            element = walker.GetParent(element);
        }
        Assert.NotNull(element);
        var pattern = (System.Windows.Automation.SelectionItemPattern)element!.GetCurrentPattern(
            System.Windows.Automation.SelectionItemPattern.Pattern);
        pattern.Select();
        Thread.Sleep(800);
    }

    /// <summary>
    /// Press the Add button under the task box (task e785bbf3).
    /// </summary>
    /// <remarks>
    /// <para>
    /// By <c>AutomationId</c>, not by name. Both Add buttons are called "Add" — right on screen,
    /// where each sits under its own box, and ambiguous to anything that finds a control by name.
    /// This used to take the LAST of the two, which made the test depend on tree order, so a new
    /// control named "Add" anywhere in the window would silently have changed which button was
    /// pressed; and it depended on the name being "Add" at all, which in German it is not.
    /// </para>
    /// <para>
    /// And it waits. The old lookup was a single synchronous <c>FindAll</c> immediately after
    /// typing, which failed about one run in three with <c>found 0</c> while printing two Add
    /// buttons in the very same message: the count came from the instant query and the names from
    /// <c>Names()</c> a moment later. A UIA tree mid-update answers with nothing rather than with a
    /// partial list, so the fix is to poll for the condition, the way everything else in this suite
    /// waits around an interaction.
    /// </para>
    /// </remarks>
    private static void InvokeSecondAdd(AstridApp app)
    {
        var add = app.FindById("AddTaskButton")
            ?? throw new InvalidOperationException(
                "no control with AutomationId 'AddTaskButton' on screen. Saw: "
                + string.Join(", ", app.Names()));
        var pattern = (System.Windows.Automation.InvokePattern)add.GetCurrentPattern(
            System.Windows.Automation.InvokePattern.Pattern);
        pattern.Invoke();
        Thread.Sleep(800);
    }

    /// <summary>Close whatever flyout is open.</summary>
    /// <summary>Save the window to a temp PNG and print where, for the by-eye half of a check.</summary>
    private static void Shoot(AstridApp app, string what)
    {
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        Console.WriteLine("screenshot: " + shot.SavePng(Path.Combine(
            Path.GetTempPath(), $"astrid-{what}-{Environment.ProcessId}.png")));
    }

    private static void Dismiss(AstridApp app)
    {
        // A real click only reaches the window in front, same as a drag — but best-effort here, so
        // that a machine where nothing can be activated still gets what these tests do cover.
        app.TryActivate();
        // A flyout is light-dismissed by a click elsewhere; the window's own title is a safe
        // target that does nothing when it is pressed.
        var title = app.Find("Astrid", 500);
        if (title is not null)
        {
            try
            {
                var point = title.GetClickablePoint();
                Native.Click((int)point.X, (int)point.Y);
            }
            catch (System.Windows.Automation.NoClickablePointException)
            {
                // Off screen. The next Find will simply look past the flyout.
            }
        }
        Thread.Sleep(500);
    }

    /// <summary>
    /// What to say when the crash log exists: the crash, and the general log for the run-up to it.
    /// </summary>
    private static string Crash(AstridApp app) =>
        File.Exists(app.CrashLogPath)
            ? $"the app crashed:\n{Tail(app.CrashLogPath)}\n\nthe log before it:\n{Tail(app.LogPath)}"
            : string.Empty;

    private static string Tail(string path) =>
        File.Exists(path) ? File.ReadAllText(path) : "(no such file)";
}

/// <summary>
/// One at a time.
/// </summary>
/// <remarks>
/// Each test drives a real window with a real mouse. Two at once would fight over the foreground,
/// and the loser would fail for reasons nothing to do with the code.
/// </remarks>
[CollectionDefinition("ui", DisableParallelization = true)]
public sealed class UiCollection;
