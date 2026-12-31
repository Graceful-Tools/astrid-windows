using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// Somebody on one private list, who is not in its project, sees the board's own columns
/// (task feec1551, ADEV-1645). The server never sends them the project, and only the read of the
/// one list names its columns; the core makes that read when the list is drawn.
/// </summary>
[Collection("ui")]
public sealed class PrivateListBoardColumnsUITests
{
    private const string OneList = "/api/v1/lists/l1";
    private const string Column = "Triage";
    private const string RenamedList = "Sprint plan, week two";

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public PrivateListBoardColumnsUITests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void The_custom_column_shows_and_outlives_a_sync_and_a_restart_task_feec1551()
    {
        // The core asks who is signed in before it reads anything for them.
        using var server = StubServer.Start()
            .Route("/api/v1/users/me", """{"user":{"id":"u-smoke","name":"Smoke Tester","email":"smoke@example.com"}}""")
            .RouteAnyQuery("/api/v1/lists", Lists(Seeds.PrivateBoardListName, "2026-12-31T12:00:00Z"))
            .RouteAnyQuery("/api/v1/projects", """{"projects":[]}""")
            .RouteAnyQuery("/api/v1/tasks", """{"tasks":[],"meta":{"total":0}}""")
            .RouteAnyQuery(OneList, "{\"list\":" + Seeds.PrivateBoardList(Seeds.PrivateBoardListName,
                ""","boardStates":[{"role":"custom-triage","name":"Triage","order":0}]""") + "}");
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.PrivateListOnABoard, server: server);

        OpenTheBoard(app, Seeds.PrivateBoardListName);
        Sees(app, server, Column);
        ScrollToTheColumn(app);
        Picture(app, "opened");

        // From here nothing names the columns: the read of the one list is refused, and the lists a
        // sync reads never have them. The new name is how it shows that a sync was applied.
        server.RouteAnyQuery("/api/v1/lists", Lists(RenamedList, "2026-12-31T13:00:00Z"))
            .Route(OneList, """{"error":"gone"}""", 500);
        app.Restart(server);
        Sees(app, server, RenamedList);
        OpenTheBoard(app, RenamedList);
        Sees(app, server, Column);
        ScrollToTheColumn(app);
        Picture(app, "synced");

        server.Dispose();
        app.Restart(server);
        OpenTheBoard(app, RenamedList);
        Sees(app, server, Column);
        ScrollToTheColumn(app);
        Picture(app, "offline");
        Assert.False(app.Names().Any(name => name.StartsWith("Turn one on for this list", StringComparison.Ordinal)),
            "the board is drawn over the notice that there is none");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    private static string Lists(string name, string updatedAt) =>
        "{\"lists\":[" + Seeds.PrivateBoardList(name, $",\"updatedAt\":\"{updatedAt}\"") + "]}";

    /// <summary>The app may start on the list it was left on, already as a board.</summary>
    private static void OpenTheBoard(AstridApp app, string list)
    {
        app.Select(list);
        Thread.Sleep(900);
        if (!app.Sees("Ready", 1000))
        {
            app.Toggle("Board view");
        }
        Assert.True(app.Sees("Ready"), $"the board is not open. Saw: {string.Join(", ", app.Names())}");
    }

    private static void Sees(AstridApp app, StubServer server, string words) =>
        Assert.True(app.Sees(words, 10000), $"no '{words}'. Saw: {string.Join(", ", app.Names())}. "
            + $"Not answered: {string.Join(", ", server.Unanswered())}");

    /// <summary>In the tree is not on the screen: bring the column into the window, where its name has a place.</summary>
    private static void ScrollToTheColumn(AstridApp app)
    {
        var board = app.Window.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true))
            .Cast<AutomationElement>()
            .First(element => Scroll(element).Current.HorizontallyScrollable);
        for (var percent = 0; percent <= 100; percent += 10)
        {
            Scroll(board).SetScrollPercent(percent, ScrollPattern.NoScroll);
            Thread.Sleep(300);
            if (app.Find(Column, 0) is { } column && column.Current.BoundingRectangle is { IsEmpty: false } place
                && board.Current.BoundingRectangle.Contains(place))
            {
                return;
            }
        }
        Assert.Fail("the custom column is never on screen");
    }

    private static ScrollPattern Scroll(AutomationElement element) =>
        (ScrollPattern)element.GetCurrentPattern(ScrollPattern.Pattern);

    private void Picture(AstridApp app, string name)
    {
        Thread.Sleep(700);
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(
            Path.Combine(AppContext.BaseDirectory, $"private-board-{name}-feec1551.png")));
    }
}
