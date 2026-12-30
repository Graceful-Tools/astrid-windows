using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// A list whose tasks a filter hides says so on screen, and a list with no tasks keeps its own
/// words under the same filter (task e0bf2e65, ADEV-1522).
/// </summary>
/// <remarks>
/// <c>EmptyStateTests</c> holds the question the shell asks; this is the check that the answer
/// reaches the bubble in the built app, My Tasks' account-wide priority filter included.
/// </remarks>
[Collection("ui")]
public sealed class EmptyListUITests
{
    private const string NoMatches = "No matching tasks! Try changing your filters or search.";
    private const string Personal = "Ready to capture your thoughts? Tap add a task to create your first task!";

    private const string EmptyProject = "Nothing in this project yet! Add a task to get it going.";

    private const string ReadOnly = "No tasks here yet! When someone adds one, it will show up here.";

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public EmptyListUITests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public void Hidden_tasks_say_no_matching_tasks_and_an_empty_list_keeps_its_words_task_e0bf2e65()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.FiltersThatMatchNothing);

        // The app opens on My Tasks.
        Assert.True(app.Find(NoMatches) is not null,
            $"My Tasks did not say its tasks are hidden. Saw: {string.Join(", ", app.Names())}");
        Picture(app, "empty-my-tasks-e0bf2e65.png");

        Open(app, Seeds.EmptyFilteredListName);
        Assert.True(app.Find(Personal) is not null,
            $"the empty list lost its own words. Saw: {string.Join(", ", app.Names())}");
        Assert.Null(app.Find(NoMatches, 500));

        Open(app, Seeds.PriorityListName);
        Assert.True(app.Find(NoMatches) is not null,
            $"the filtered list did not say its tasks are hidden. Saw: {string.Join(", ", app.Names())}");
        Picture(app, "empty-filtered-list-e0bf2e65.png");

        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>
    /// My Tasks opens with its Filters button tinted when only a priority filter is on, and a list
    /// with no filter leaves it plain (task 6facfcbf, core ADEV-1523).
    /// </summary>
    /// <remarks>The sheet is never opened: opening it is what used to correct the tint.</remarks>
    [Fact]
    public void My_tasks_tints_its_filters_button_for_a_priority_filter_alone_task_6facfcbf()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.FiltersThatMatchNothing);

        app.Require(NoMatches);
        Picture(app, "filters-tint-my-tasks-6facfcbf.png");
        Assert.True(AccentPixels(app) > 0, "My Tasks has a priority filter and its Filters button is plain");

        Open(app, Seeds.UnfilteredListName);
        Picture(app, "filters-tint-unfiltered-6facfcbf.png");
        Assert.Equal(0, AccentPixels(app));

        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>
    /// An empty list the reader may only read does not ask them for a task, and one they may add to
    /// still does (task 17b42e24, core ADEV-1533).
    /// </summary>
    [Fact]
    public void A_read_only_list_does_not_ask_for_a_task_task_17b42e24()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ListsThroughAProject);

        Open(app, Seeds.ReadOnlySeatListName);
        Assert.True(app.Find(ReadOnly) is not null,
            $"the read-only list did not say so. Saw: {string.Join(", ", app.Names())}");
        Assert.Null(app.FindById("QuickAddBox", 500));
        Picture(app, "empty-read-only-17b42e24.png");

        Open(app, Seeds.ProjectMemberListName);
        Assert.NotNull(app.FindById("QuickAddBox"));
        Assert.Null(app.Find(ReadOnly, 500));
        Picture(app, "empty-may-add-17b42e24.png");

        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>
    /// A project's list view with no tasks says what the core says (task 2a34590c): it asks for one
    /// where the reader may add it, says its tasks are hidden when a filter hides them, and asks
    /// nothing of somebody who may only read.
    /// </summary>
    [Fact]
    public void An_empty_project_says_what_the_core_says_task_2a34590c()
    {
        using var server = StubServer.Start()
            .Route("/api/v1/projects/p1/board-rows", """{"listIds":["l1"],"view":{"viewMode":"list"}}""")
            .Route("/api/v1/projects/p2/board-rows", """{"listIds":["l2"],"view":{"viewMode":"list","filterDueDate":"today"}}""")
            .Route("/api/v1/projects/p3/board-rows", """{"listIds":["l3"],"view":{"viewMode":"list"}}""");
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.EmptyProjects, server: server);
        Thread.Sleep(1200);

        foreach (var (list, words, mayAdd) in new[]
        {
            (Seeds.EmptyProjectListName, EmptyProject, true),
            (Seeds.HiddenProjectListName, NoMatches, true),
            (Seeds.ReadOnlyProjectListName, ReadOnly, false),
        })
        {
            Open(app, list);
            ToggleProjectView(app);
            Thread.Sleep(1500);
            Picture(app, $"empty-project-{list.Replace(" ", "-").Replace("'", string.Empty)}-2a34590c.png");
            Assert.True(app.Find(words) is { Current.IsOffscreen: false },
                $"the project of '{list}' did not say '{words}'. Saw: {string.Join(", ", app.Names())}");
            Assert.Equal(mayAdd, app.FindById("ProjectComposer", 500) is not null);
            // The switch stays on from one list to the next, so it goes back off for the next project.
            ToggleProjectView(app);
        }

        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>Press the header switch, found by its id: once pressed, its tooltip shares its name.</summary>
    private static void ToggleProjectView(AstridApp app) =>
        ((TogglePattern)app.FindById("ProjectBoardToggle")!.GetCurrentPattern(TogglePattern.Pattern)).Toggle();

    /// <summary>How much of the Filters button is drawn in the accent.</summary>
    /// <remarks>Near the accent rather than equal to it: the icon is thin, so its edges are blended.</remarks>
    private static int AccentPixels(AstridApp app)
    {
        var button = app.FindById("FilterButton")
            ?? throw new InvalidOperationException("the header has no Filters button");
        var bounds = button.Current.BoundingRectangle;
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        Assert.False(shot.IsBlank(), "nothing was rendered: a locked or non-rendering session. See docs/TESTING.md.");
        var accent = ShellColours.Brush("light", "AstridAccentColor");
        return shot
            .Histogram((int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height)
            .Where(entry => new[] { 16, 8, 0 }.All(shift =>
                Math.Abs(((entry.Colour >> shift) & 0xFF) - ((accent >> shift) & 0xFF)) <= 24))
            .Sum(entry => entry.Count);
    }

    private void Picture(AstridApp app, string name)
    {
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine(shot.IsBlank()
            ? $"{name}: not captured, the window drew nothing"
            : $"picture: {shot.SavePng(Path.Combine(AppContext.BaseDirectory, name))}");
    }

    private static void Open(AstridApp app, string name)
    {
        var walker = TreeWalker.ControlViewWalker;
        var element = app.Require(name);
        while (element is not null && element.Current.ControlType != ControlType.ListItem)
        {
            element = walker.GetParent(element);
        }
        ((SelectionItemPattern)element!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(800);
    }
}
