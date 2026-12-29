using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The project board: its swimlanes, how it takes the window from the list, and what it says
/// when it cannot be read (task f8b844dd).
/// </summary>
/// <remarks>
/// <para>
/// The swimlanes need <c>GET /api/v1/projects/{id}/board-rows</c>, which is a network read with
/// no cache fallback by design: the core falls back to the last answer only for a RETRYABLE
/// failure and treats a refusal as an error, because "the cache is for a missing network, not for
/// a server that said no". So these drive a <see cref="StubServer"/> (task 68b00422) — the first
/// tests here to need one. The two that do not, below, are the ones about what happens when the
/// read fails, and they run without it.
/// </para>
/// <para>
/// The layout is what the built app is for. <see cref="Astrid.App.Tests.ProjectBoardViewModelTests"/>
/// has nineteen assertions over a scripted core and not one of them can see where anything lands:
/// a view that put every cell in one column, or drew the second row's cells under the first
/// row's, or let the column strip and the cells drift to different widths, passes all nineteen.
/// </para>
/// <para>
/// Both halves earned their place on their first run, each finding a bug the 685 unit tests had
/// walked past:
/// </para>
/// <para>
/// 1. A card 974 pixels wide where a swimlane cell is 264 — the LIST's row, still drawn on top of
/// the board, because <c>TaskRowsView</c>'s visibility was bound to <c>IsBoardView</c> and knew
/// nothing about a third view.
/// </para>
/// <para>
/// 2. The cross that removes a row was OFFSCREEN. The row head stretched the width of every
/// column together — the board scrolls horizontally, so a star column is measured against
/// infinity — putting it a thousand pixels right of the window. UIA reported both buttons and the
/// count was right; their <c>BoundingRectangle</c> was <c>Rect.Empty</c>. **Count a control and
/// then measure it**: one that exists and cannot be seen passes every test that only counts.
/// </para>
/// <para>
/// <b>UI Automation names and bounds, not pixels</b> — the trade
/// <see cref="BoardCalloutTests"/> documents. No colour arithmetic and no window focus, so these
/// run in a locked session. The two screenshots are a record to look at, not an assertion; only
/// that the window drew something at all is asserted.
/// </para>
/// </remarks>
[Collection("ui")]
public sealed class ProjectBoardTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public ProjectBoardTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    /// <summary>
    /// The toggle is offered on a list that belongs to a project, and turning it on replaces the
    /// list's rows with the board rather than drawing over them.
    /// </summary>
    [Fact]
    public void The_project_board_replaces_the_list_it_was_opened_from_task_f8b844dd()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ProjectWithTwoLists);
        Thread.Sleep(1200);
        SelectAProjectList(app);

        // Before: the list's rows are what is drawn, and both toggles are offered because this
        // list belongs to a project.
        var rowBefore = Bounds(app, Seeds.FirstRowCardTitle);
        _output.WriteLine($"the list's row: {rowBefore}");
        Assert.True(rowBefore.Width > 0, "the list's own row is on screen to begin with");
        Assert.True(app.Sees("Board view"), "the list's own board is offered");
        Assert.True(app.Sees("Project board"), "and so is the project's");

        app.Toggle("Project board");
        Thread.Sleep(1800);

        // After: the board has the window. This is the assertion that was red — the list's rows
        // were still there, underneath, because their visibility knew only two views.
        Assert.True(app.Sees("Drag a list from the sidebar to add a row"),
            "the project board is drawn");
        var rowAfter = Bounds(app, Seeds.FirstRowCardTitle);
        _output.WriteLine($"the list's row after: {rowAfter}");
        // IsEmpty, not Width == 0: WPF's Rect.Empty carries NEGATIVE infinity extents, so a
        // "width is zero" check passes for a rectangle that exists and fails for one that does
        // not — the exact wrong way round.
        Assert.True(rowAfter.IsEmpty,
            $"the list's rows are gone, not drawn under the board (found {rowAfter})");
    }

    /// <summary>
    /// The header's controls are the core's surfaceHeader answer for each view (task 4bb4201f): the
    /// list's gear is not drawn on its project, and the messages switch only while they are hidden.
    /// </summary>
    [Fact]
    public void The_header_changes_with_what_is_open_task_4bb4201f()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ProjectWithTwoLists);
        Thread.Sleep(1200);
        SelectAProjectList(app);
        Assert.True(app.Sees("Filters"), "a list keeps its funnel");
        Assert.False(Bounds(app, "List settings").IsEmpty, "a list has its gear");
        Assert.False(HeaderHas(app, "ChatToggle"),
            "the messages are beside the list, so there is nothing to turn to");
        Shoot(app, "header-list");

        app.InvokeById("HideMessagesButton");
        Thread.Sleep(600);
        Assert.True(HeaderHas(app, "ChatToggle"), "hidden messages are one press away");
        Shoot(app, "header-messages-hidden");

        app.Toggle("Project board");
        Thread.Sleep(1800);
        Assert.True(HeaderHas(app, "FilterButton"), "a project has its funnel");
        Assert.False(HeaderHas(app, "ListSettingsButton"), "and not the settings of the list behind it");
        Assert.False(HeaderHas(app, "ChatToggle"), "nor messages of its own");
        Shoot(app, "header-project");
    }

    /// <summary>
    /// Done's head on the project board names its period and opens the core's six, on the lanes
    /// (task e68cd584) and on the flat board, which is what one row list draws (task 53f29b58).
    /// </summary>
    [Theory]
    [InlineData("lanes", """{"listIds":["lios","lweb"]}""")]
    [InlineData("flat", """{"listIds":["lweb"]}""")]
    public void The_project_boards_done_head_opens_its_period_menu_task_e68cd584(
        string board, string rows)
    {
        using var server = StubServer.Start()
            .Route("/api/v1/projects/p1/board-rows", rows);
        using var app = AstridApp.Launch(
            signedIn: true, seed: Seeds.ProjectWithTwoLists, server: server);
        Thread.Sleep(1200);
        SelectAProjectList(app);
        app.Toggle("Project board");
        Thread.Sleep(2000);

        app.InvokeById("HideMessagesButton");
        Assert.Equal("This week", app.Require("Show Done since").Current.ItemStatus);
        app.Invoke("Show Done since");
        Assert.True(app.Sees("This month"), "the period menu did not open");
        Assert.True(app.Sees("All time"));
        Shoot(app, $"project-done-since-{board}");
        app.Toggle("All time");
        Thread.Sleep(1500);
        Assert.Equal("All time", app.Require("Show Done since").Current.ItemStatus);
        Shoot(app, $"project-done-all-time-{board}");
    }

    /// <summary>
    /// "Board state" in Sort &amp; Filters is a check box per state, on a list and on its project:
    /// clearing one hides its tasks, and "Show all states" brings them back (task d5c40949).
    /// </summary>
    [Theory]
    [InlineData("list")]
    [InlineData("project")]
    public void Board_state_hides_a_state_and_shows_all_again_task_d5c40949(string surface)
    {
        const string rows = "/api/v1/projects/p1/board-rows";
        using var server = StubServer.Start().Route(rows, """{"listIds":["lios","lweb"]}""");
        using var app = AstridApp.Launch(
            signedIn: true, seed: Seeds.ProjectWithTwoLists, server: server);
        Thread.Sleep(1200);
        SelectAProjectList(app);
        if (surface == "project")
        {
            app.Toggle("Project board");
            Thread.Sleep(2000);
        }
        Assert.False(Bounds(app, Seeds.FirstRowCardTitle).IsEmpty, "the task is drawn to begin with");

        app.Invoke("Filters");
        app.Expand("All filters");
        Assert.True(app.Sees("Board state filter"), "the group is not on the sheet");
        Assert.False(app.Sees("Show all states", 300), "nothing is hidden, so there is nothing to show again");
        Assert.Equal(ToggleState.On, State(app, "Doing"));

        // What the server answers the project's save with; a list's goes through the Outbox.
        server.Route(rows, """{"listIds":["lios","lweb"],"view":{"filterHiddenStatuses":"doing"}}""");
        Press(app, "Doing");
        Assert.Equal(ToggleState.Off, State(app, "Doing"));
        Shoot(app, $"board-state-one-off-{surface}");

        server.Route(rows, """{"listIds":["lios","lweb"],"view":{"filterHiddenStatuses":"doing,__inbox__"}}""");
        Press(app, "Ideas/Inbox");
        Assert.Equal(ToggleState.Off, State(app, "Ideas/Inbox"));
        Assert.True(app.Sees("Show all states"), "there is no way back to everything");
        Shoot(app, $"board-state-hidden-{surface}");
        Assert.True(Bounds(app, Seeds.FirstRowCardTitle).IsEmpty, "a task in the hidden state is still drawn");

        server.Route(rows, """{"listIds":["lios","lweb"]}""");
        app.Invoke("Show all states");
        Thread.Sleep(1200);
        Assert.Equal(ToggleState.On, State(app, "Doing"));
        Assert.Equal(ToggleState.On, State(app, "Ideas/Inbox"));
        Assert.False(Bounds(app, Seeds.FirstRowCardTitle).IsEmpty, "the task did not come back");
        Assert.False(File.Exists(app.CrashLogPath), "the app crashed");
    }

    /// <summary>The filter sheet's check box, not the board column of the same name.</summary>
    private static AutomationElement Box(AstridApp app, string name) =>
        app.Window.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox),
                new PropertyCondition(AutomationElement.NameProperty, name)))
            ?? throw new InvalidOperationException(
                $"no check box named '{name}'. Saw: {string.Join(", ", app.Names())}");

    private static TogglePattern Toggling(AstridApp app, string name) =>
        (TogglePattern)Box(app, name).GetCurrentPattern(TogglePattern.Pattern);

    private static ToggleState State(AstridApp app, string name) => Toggling(app, name).Current.ToggleState;

    /// <summary>
    /// Press a box where a person would see it. It has to be there still when the sheet has
    /// redrawn, or the next one cannot be pressed.
    /// </summary>
    private static void Press(AstridApp app, string name)
    {
        ScrollTo(app, name);
        Box(app, name).SetFocus();
        Thread.Sleep(300);
        var before = Box(app, name).Current.BoundingRectangle;
        var focused = Box(app, name).Current.HasKeyboardFocus;
        Toggling(app, name).Toggle();
        Thread.Sleep(1200);
        Assert.Equal(before, Box(app, name).Current.BoundingRectangle);
        Assert.Equal(focused, Box(app, name).Current.HasKeyboardFocus);
    }

    /// <summary>Scroll the sheet until this box is drawn whole.</summary>
    private static void ScrollTo(AstridApp app, string name)
    {
        var sheet = Box(app, name);
        object? pattern = null;
        while (sheet is not null && !(sheet.TryGetCurrentPattern(ScrollPattern.Pattern, out pattern)
            && ((ScrollPattern)pattern).Current.VerticallyScrollable))
        {
            sheet = TreeWalker.RawViewWalker.GetParent(sheet);
        }
        Assert.NotNull(sheet);
        for (var percent = 0; percent <= 100; percent += 5)
        {
            ((ScrollPattern)pattern!).SetScrollPercent(ScrollPattern.NoScroll, percent);
            Thread.Sleep(120);
            var box = Box(app, name).Current;
            if (!box.IsOffscreen && box.BoundingRectangle.Height >= 30
                && box.BoundingRectangle.Bottom < sheet!.Current.BoundingRectangle.Bottom - 60)
            {
                return;
            }
        }
        Assert.Fail($"{name} could not be scrolled into view");
    }

    private static bool HeaderHas(AstridApp app, string automationId) =>
        app.FindById(automationId, 500) is { } found && !found.Current.IsOffscreen;

    private void Shoot(AstridApp app, string name)
    {
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), $"astrid-{name}-{Environment.ProcessId}.png")));
    }

    /// <summary>
    /// A board whose rows could not be read says why, and draws no grid.
    /// </summary>
    /// <remarks>
    /// The core refuses rather than falling back when the server says no, so this is the ordinary
    /// shape of the failure rather than an exotic one: an expired session on a machine that has
    /// the project cached. An empty grid with no explanation would read as a project somebody had
    /// emptied — which is a state this board has, and a different one.
    /// </remarks>
    [Fact]
    public void A_board_that_cannot_be_read_says_so_rather_than_drawing_nothing_task_f8b844dd()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ProjectWithTwoLists);
        Thread.Sleep(1200);
        SelectAProjectList(app);
        app.Toggle("Project board");
        Thread.Sleep(1800);

        var names = app.Names();
        _output.WriteLine("on screen: " + string.Join(" | ", names));

        // The refusal is on screen, as the word for the core's copyKey, failure.unauthorized
        // (task 367f6a97), and not as the core's own English message.
        Assert.Contains("Your session has expired. Sign in again.", names);

        // And neither empty-board notice is: those are answers about a board that WAS read, and
        // saying "this project has no lists yet" about a board nobody could read would be a
        // sentence the app made up.
        Assert.DoesNotContain("This project has no lists yet", names);
        Assert.DoesNotContain("This board has no rows", names);

        // No rows, and so no row headers to remove.
        Assert.Empty(app.Window
            .FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, "Remove this row"))
            .Cast<AutomationElement>());
    }

    /// <summary>
    /// The sidebar draws the two public sections from the core's answer (task cba2b772, core
    /// ADEV-1076): two shared rows of three with "See all", the reader's own public list left out,
    /// and the suggested one, under Lists.
    /// </summary>
    [Fact]
    public void The_sidebar_draws_the_public_sections_task_cba2b772()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.PublicCatalogue);
        Thread.Sleep(1500);

        Assert.True(app.Sees("Public Shared Lists"), "the shared section's heading is drawn");
        Assert.True(app.Sees("Public Lists"), "the suggested section's heading is drawn");
        Assert.True(app.Sees(Seeds.SharedPublicFirst), "the first shared list has a row");
        Assert.True(app.Sees(Seeds.SharedPublicSecond), "the second shared list has a row");
        Assert.False(app.Sees(Seeds.SharedPublicThird), "the third is behind See all (the cap is 2)");
        Assert.False(app.Sees(Seeds.SharedPublicMine), "the reader's own public list is not offered");
        Assert.True(app.Sees(Seeds.SuggestedPublic), "the suggested list has a row");
        Assert.True(app.Sees("See all collaborative lists →"), "See all follows the capped section");
        Assert.False(app.Sees("See all suggested lists →"), "and not the one that fits");

        var lists = Bounds(app, "Lists");
        var shared = Bounds(app, "Public Shared Lists");
        var suggested = Bounds(app, "Public Lists");
        _output.WriteLine($"Lists {lists}, Public Shared Lists {shared}, Public Lists {suggested}");
        Assert.True(lists.Y < shared.Y && shared.Y < suggested.Y,
            "Lists, then the shared section, then the suggested one, in the core's order");

        // The by-eye half, left in the system temp directory as the Projects test leaves its own.
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        var path = shot.SavePng(Path.Combine(
            Path.GetTempPath(), $"astrid-public-sidebar-{Environment.ProcessId}.png"));
        _output.WriteLine($"screenshot: {path}");
        Assert.False(shot.IsBlank(), "the window actually drew something");
    }

    /// <summary>
    /// A public section's heading hides its rows and "See all" and shows them again, through the
    /// pattern a screen reader uses, and says which it will do (task b1e3c144, core D79).
    /// </summary>
    [Fact]
    public void A_public_section_hides_and_shows_from_its_heading_task_b1e3c144()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.PublicCatalogue);
        Thread.Sleep(1500);

        var toggle = app.Require("Hide Public Shared Lists");
        Assert.Equal(ControlType.Button, toggle.Current.ControlType);
        var section = (ExpandCollapsePattern)toggle.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        Assert.Equal(ExpandCollapseState.Expanded, section.Current.ExpandCollapseState);
        Assert.True(app.Sees(Seeds.SharedPublicFirst), "shown to begin with");
        SaveShot(app, "shown");

        section.Collapse();
        Thread.Sleep(900);

        Assert.Equal(ExpandCollapseState.Collapsed, section.Current.ExpandCollapseState);
        Assert.Equal("Show Public Shared Lists", toggle.Current.Name);
        Assert.False(app.Sees(Seeds.SharedPublicFirst, 500), "the first row is hidden");
        Assert.False(app.Sees(Seeds.SharedPublicSecond, 500), "the second row is hidden");
        Assert.False(app.Sees("See all collaborative lists →", 500), "and so is See all");
        Assert.True(app.Sees(Seeds.SuggestedPublic), "the other section is left alone");
        SaveShot(app, "hidden");

        section.Expand();
        Thread.Sleep(900);

        Assert.Equal(ExpandCollapseState.Expanded, section.Current.ExpandCollapseState);
        Assert.Equal("Hide Public Shared Lists", toggle.Current.Name);
        Assert.True(app.Sees(Seeds.SharedPublicFirst), "the rows are back");
        Assert.True(app.Sees("See all collaborative lists →"), "and so is See all");
        Assert.False(File.Exists(app.CrashLogPath), "nothing crashed");
    }

    /// <summary>The by-eye half: a picture of the window, left beside the test binary.</summary>
    private void SaveShot(AstridApp app, string state)
    {
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        var path = shot.SavePng(Path.Combine(
            AppContext.BaseDirectory, $"astrid-public-sections-{state}.png"));
        _output.WriteLine($"screenshot: {path}");
        Assert.False(shot.IsBlank(), "the window actually drew something");
    }

    /// <summary>
    /// The sidebar draws a Projects section, and a project expands to its lists (task f8b844dd).
    /// </summary>
    /// <remarks>
    /// Reachable here where the board itself is not, because the sidebar is a projection over the
    /// cache: no server is involved, so the whole section — the heading, the project rows, the
    /// chevron and the lists under it — is real in this window. The flag that gates it is a
    /// metadata row the seed writes, which is where the core reads it from.
    /// </remarks>
    [Fact]
    public void The_sidebar_draws_a_projects_section_that_expands_task_f8b844dd()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ProjectWithTwoLists);
        Thread.Sleep(1500);

        Assert.True(app.Sees("Projects"), "the section's heading is drawn");
        var project = Bounds(app, Seeds.ProjectName);
        _output.WriteLine($"the project row: {project}");
        Assert.True(project.Width > 0, "the project has a row");

        // Task cba2b772 (core ADEV-1042): Projects above Lists, in the order the core sends, as
        // web draws them. This sidebar used to draw Lists first.
        var projectsHeading = Bounds(app, "Projects");
        var listsHeading = Bounds(app, "Lists");
        _output.WriteLine($"Projects heading {projectsHeading}, Lists heading {listsHeading}");
        Assert.True(projectsHeading.Y < listsHeading.Y,
            $"Projects ({projectsHeading.Y}) is drawn above Lists ({listsHeading.Y})");

        // Shut to begin with: the chevron is there, and the lists are not under it yet.
        var chevron = app.Require("Show the project's lists");
        var listsBefore = ListRowsUnder(app, project);
        _output.WriteLine($"{listsBefore} list rows under the project before");

        ((InvokePattern)chevron.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        Thread.Sleep(900);

        var listsAfter = ListRowsUnder(app, project);
        _output.WriteLine($"{listsAfter} after");
        Assert.True(listsAfter > listsBefore,
            $"expanding put the project's lists under it ({listsBefore} -> {listsAfter})");

        // And a picture of it, for the by-eye half. The assertions above say the rows are there
        // and in the right order; whether the indent, the dot and the chevron READ as a section is
        // not a rectangle, and the only way to answer it is to look. It is left in the system
        // temp directory, named by this run, so whoever ran the suite can open it afterwards —
        // the app's own data directory would not do, since Dispose takes that away with the app.
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        var path = shot.SavePng(Path.Combine(
            Path.GetTempPath(), $"astrid-projects-sidebar-{Environment.ProcessId}.png"));
        _output.WriteLine($"screenshot: {path}");
        Assert.False(shot.IsBlank(), "the window actually drew something");
    }

    /// <summary>
    /// How many rows named after one of the project's lists sit BELOW the project's own row.
    /// </summary>
    /// <remarks>
    /// Each of those lists also has a row in the Lists section, because the core puts a project's
    /// lists in both sections on purpose. Since task cba2b772 that section is drawn below
    /// Projects, so its rows are counted both before and after. What expanding adds is the rows
    /// under the project, so the count still rises by exactly those.
    /// </remarks>
    private static int ListRowsUnder(AstridApp app, System.Windows.Rect project) =>
        new[] { Seeds.FirstRowName, Seeds.SecondRowName }
            .SelectMany(name => app.Window
                .FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.NameProperty, name))
                .Cast<AutomationElement>())
            .Select(element => element.Current.BoundingRectangle)
            .Count(bounds => bounds.Width > 0 && bounds.Y > project.Y);

    /// <summary>
    /// The board draws a row per list, in the order the SERVER saved, and the rows line up with
    /// the one column strip above them (task f8b844dd; the harness is task 68b00422).
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the assertion set that could not run until the harness had a server. It is the one
    /// a view-model test cannot stand in for: a view that put every cell in one column, or drew
    /// the second row's cells under the first row's, or let the strip and the cells drift to
    /// different widths, passes all 19 of those and is obviously wrong to look at.
    /// </para>
    /// <para>
    /// The saved order is <c>iOS, Web</c> — the reverse of both the lists' name order and the
    /// order the cache holds them in. A board that drew its rows from the cache rather than from
    /// the core's answer would therefore draw them the other way round, and this would say so.
    /// </para>
    /// </remarks>
    [Fact]
    public void A_project_board_draws_its_rows_in_the_saved_order_and_in_line_task_f8b844dd()
    {
        using var server = StubServer.Start()
            .Route("/api/v1/projects/p1/board-rows", """{"listIds":["lios","lweb"]}""");
        using var app = AstridApp.Launch(
            signedIn: true, seed: Seeds.ProjectWithTwoLists, server: server);
        Thread.Sleep(1200);
        SelectAProjectList(app);
        app.Toggle("Project board");
        Thread.Sleep(2000);

        var ios = CardBounds(app, Seeds.SecondRowCardTitle);
        var web = CardBounds(app, Seeds.FirstRowCardTitle);
        _output.WriteLine($"iOS card {ios}, Web card {web}");
        _output.WriteLine("unanswered: " + string.Join(", ", server.Unanswered()));

        // 1. Both rows are drawn at all, which is what the stub server bought.
        Assert.False(ios.IsEmpty, $"the {Seeds.SecondRowName} row's card is on the board");
        Assert.False(web.IsEmpty, $"the {Seeds.FirstRowName} row's card is on the board");

        // 2. They are ROWS, in the SERVER's order: iOS was saved first, so it is the top swimlane
        //    even though Web sorts first by name and is first in the cache.
        Assert.True(web.Y > ios.Bottom,
            $"Web ({web.Y}) is a row below iOS, whose card ends at {ios.Bottom}");

        // 3. Each row starts in the same column as the other — the Inbox, since neither card has
        //    a status. Rows that did not share a left edge would not be a grid.
        Assert.Equal(ios.X, web.X);

        // 4. And the cells sit under the one header strip: the first column's name is above the
        //    first row and spans the column its cards are in. This is what fails if the strip and
        //    the cells ever stop sharing a width.
        var inbox = HeaderBounds(app, "Ideas/Inbox");
        _output.WriteLine($"Inbox header {inbox}");
        Assert.False(inbox.IsEmpty, "the column header strip is drawn");
        Assert.True(inbox.Y < ios.Y, "the strip is above the first row");
        // By the card's CENTRE and by its width, not by its left edge: the edge differs from the
        // header's by the cell's padding and by however the machine's scaling rounds it, and an
        // exact-edge assertion would fail on a 2-pixel difference that nobody can see. What
        // actually has to hold is that these cards are under this column, and that the strip and
        // the cells are the same width — the second is what drifts.
        var middle = ios.X + (ios.Width / 2);
        Assert.InRange(middle, inbox.X, inbox.Right);
        Assert.True(Math.Abs(ios.Width - inbox.Width) <= 8,
            $"a cell ({ios.Width}) and a column name ({inbox.Width}) are the same width");

        // And one row header per row, each with its cross.
        Assert.Equal(2, app.Window
            .FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, "Remove this row"))
            .Count);

        // Each cross is ON SCREEN, beside its row name. Counting them is not enough: the row
        // head used to stretch the width of every column together — the board scrolls
        // horizontally, so a star column is measured against infinity — which put the cross a
        // thousand pixels off the right of the window. UIA reported both buttons and the count
        // passed; their BoundingRectangle was Empty, which is what offscreen looks like, and
        // the only way to remove a row with a mouse was invisible.
        //
        // Waiting leads the board since core ADEV-128, but at this window's size not every column
        // fits, so the board OPENS at the inbox, as the list board does (task 7d1436a5): Waiting
        // is a scroll back, not half the board. Scrolled out of view it is either not reported or
        // reported to the left of the inbox — never on screen beside it.
        var waiting = HeaderBounds(app, "Waiting");
        _output.WriteLine($"Waiting header {waiting}");
        Assert.True(waiting.IsEmpty || waiting.Right <= inbox.X,
            "Waiting leads the board, ahead of the inbox");
        var board = BoardBounds(app);
        _output.WriteLine($"board {board}");
        Assert.False(board.IsEmpty, "the board surface is on screen");
        Assert.True(inbox.X - board.X <= 24,
            $"the board opens at its inbox column: the inbox ({inbox.X}) starts at the board's left edge ({board.X}) - task 7d1436a5");
        // The row heads are PINNED to the board's left edge, so scrolling past Waiting does not
        // take the crosses with it: each is on screen, over the first column in view.
        foreach (var cross in app.Window
            .FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, "Remove this row"))
            .Cast<AutomationElement>())
        {
            var at = cross.Current.BoundingRectangle;
            _output.WriteLine("cross: " + at);
            Assert.False(at.IsEmpty, "a row cross is offscreen, so nothing can click it");
            Assert.InRange(at.X, inbox.X - 24, inbox.Right);
        }
        // A picture of the board, for the half of "does this look right" that is not a rectangle.
        // Left in the system temp directory, named by this run, as the sidebar's one is.
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(Path.Combine(
            Path.GetTempPath(), $"astrid-project-board-{Environment.ProcessId}.png")));
    }

    /// <summary>
    /// The widest on-screen rectangle of the elements carrying this title, or empty for none.
    /// </summary>
    /// <remarks>
    /// The widest, because the card and the TextBlock inside it share a name and only the card
    /// moves with its cell — measuring the text would make the alignment assertions pass whatever
    /// the cell did.
    /// </remarks>
    private static System.Windows.Rect CardBounds(AstridApp app, string title) =>
        Bounds(app, title);

    /// <summary>The project board's scrolling surface, by its automation id.</summary>
    private static System.Windows.Rect BoardBounds(AstridApp app) =>
        app.FindById("ProjectBoardSurface")?.Current.BoundingRectangle ?? System.Windows.Rect.Empty;

    /// <summary>A column name on the strip above the rows.</summary>
    private static System.Windows.Rect HeaderBounds(AstridApp app, string name)
    {
        var found = app.Find(name);
        return found?.Current.BoundingRectangle ?? System.Windows.Rect.Empty;
    }

    /// <summary>Open a list that belongs to the seeded project, which is what offers the toggle.</summary>
    /// <summary>
    /// A project board shows "Goals: 2 · Guardrails: 1", and opening it shows each goal with its
    /// measure, target and current value, and the guardrail a program checks as Enforced (task
    /// ec11e539, following web ADEV-179).
    /// </summary>
    [Fact]
    public void A_project_boards_goals_open_to_their_lists_task_ec11e539()
    {
        using var server = StubServer.Start()
            .Route("/api/v1/projects/p1/board-rows", """{"listIds":["lios","lweb"]}""")
            .Route("/api/v1/projects/p1/goals", """
                {"projectId":"p1","projectName":"Launch",
                 "goals":[{"id":"g1","statement":"Ship by spring","measure":"Release","target":"March","current":"Beta"},
                          {"id":"g2","statement":"Keep the store rating high"}],
                 "guardrails":[{"id":"r1","statement":"Break no applicable laws","kind":"enforced"}],
                 "canEdit":true}
                """);
        using var app = AstridApp.Launch(
            signedIn: true, seed: Seeds.ProjectWithTwoLists, server: server);
        Thread.Sleep(1200);
        SelectAProjectList(app);
        app.Toggle("Project board");
        Thread.Sleep(2000);
        _output.WriteLine("unanswered: " + string.Join(", ", server.Unanswered()));

        const string counts = "Goals: 2 · Guardrails: 1";
        Assert.True(app.Sees(counts), $"no goals control; saw: {string.Join(", ", app.Names())}");
        app.Invoke(counts);
        Thread.Sleep(600);

        Assert.True(app.Sees("Ship by spring"), "the first goal is listed");
        Assert.True(app.Sees("Release · Target: March · Now: Beta"), "its measure, target and now");
        Assert.True(app.Sees("Break no applicable laws"), "the guardrail is listed");
        Assert.True(app.Sees("Enforced"), "an enforced guardrail says so");
        Assert.True(app.Sees("Edit"), "an owner is offered the editor");

        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(Path.Combine(
            Path.GetTempPath(), $"astrid-project-goals-{Environment.ProcessId}.png")));
    }

    private static void SelectAProjectList(AstridApp app)
    {
        var walker = TreeWalker.ControlViewWalker;
        var element = app.Require(Seeds.FirstRowName);
        while (element is not null && element.Current.ControlType != ControlType.ListItem)
        {
            element = walker.GetParent(element);
        }
        ((SelectionItemPattern)element!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(900);
    }

    /// <summary>
    /// The widest on-screen rectangle of the elements carrying this name, or empty for none.
    /// </summary>
    /// <remarks>
    /// The widest, because a row and the TextBlock inside it share a name and the text is the
    /// narrower of the two — and it is the row that goes away when the board takes over.
    /// </remarks>
    private static System.Windows.Rect Bounds(AstridApp app, string name)
    {
        var matches = app.Window
            .FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, name))
            .Cast<AutomationElement>()
            .Select(element => element.Current.BoundingRectangle)
            .Where(bounds => bounds.Width > 0)
            .ToList();
        return matches.Count == 0
            ? System.Windows.Rect.Empty
            : matches.OrderByDescending(bounds => bounds.Width).First();
    }
}
