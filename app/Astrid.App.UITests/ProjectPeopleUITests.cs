using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The Membership tab of a list in a project, in the built app (task 4842c482, the screen rows of
/// astrid-web's PROJECT_MEMBERSHIP.md). <c>ProjectPeopleTests</c> holds what is sent; this is that
/// the groups, the menu and the questions reach the screen with the core's words.
/// </summary>
[Collection("ui")]
public sealed class ProjectPeopleUITests
{
    private const string FlagOn = """{"version":1,"features":{"project_mode":true,"project_members":true}}""";

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public ProjectPeopleUITests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private static StubServer Server() => StubServer.Start()
        .Route("/api/v1/features", FlagOn)
        .Route("/api/v1/projects/p1/members", """
            {"members":[
              {"user":{"id":"u-smoke","name":"Smoke Tester"},"role":"owner"},
              {"user":{"id":"cathy","name":"Cathy Reed"},"role":"member"},
              {"user":{"id":"dana","name":"Dana Cole"},"role":"member"}],
             "invitations":[{"id":"i1","email":"new@example.com","role":"admin"}],"canManage":true}
            """);

    private static AstridApp OpenMembers(StubServer? server, string list, System.Action<string> seed, bool flag = true)
    {
        var app = AstridApp.Launch(signedIn: true, seed: flag ? seed + Seeds.ProjectMembersFlag : seed, server: server);
        Thread.Sleep(1200);
        app.Select(list);
        app.Invoke("List settings");
        app.Select("Members");
        Thread.Sleep(1200);
        return app;
    }

    [Fact]
    public void People_are_in_two_groups_and_adding_asks_where_task_4842c482()
    {
        using var server = Server();
        using var app = OpenMembers(server, Seeds.RosterListName, Seeds.ProjectWithPeople);

        foreach (var words in new[]
        {
            "From Apollo", "Cathy Reed", "Admin on this list", "Dana Cole", "new@example.com",
            "Only on this list", "Sam Ortiz", "Only this list", "The whole project",
        })
        {
            Sees(app, words);
        }
        Assert.False(app.Sees("Shared with", 300), "the older single list is still drawn");
        Assert.True(IsChosen(app, "InviteOnlyThisList"), "this list is not the first choice");
        Picture(app, "project-people-groups");

        const string note = "They'll see every list in Apollo, including lists added later.";
        Assert.False(app.Sees(note, 300));
        app.Select("The whole project");
        Sees(app, note);
        Picture(app, "project-people-whole-project");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    [Fact]
    public void Removing_somebody_names_their_lists_first_task_4842c482()
    {
        using var server = Server();
        using var app = OpenMembers(server, Seeds.RosterListName, Seeds.ProjectWithPeople);

        app.Invoke("Options for Cathy Reed");
        Thread.Sleep(500);
        Picture(app, "project-people-menu");
        app.Invoke("Remove from Apollo");

        Sees(app, "They'll lose access to: Budget");
        Sees(app, "They'll still be on: Design");
        Sees(app, "Remove from those too");
        Picture(app, "project-people-remove");

        // Answered only as it should be asked: not from the lists too, since that was not ticked.
        server.Route("/api/v1/projects/p1/members/cathy", """{"stillOnLists":[{"id":"l1","name":"Design"}]}""")
            .Route("/api/v1/projects", """
                {"projects":[{"id":"p1","name":"Apollo","ownerId":"u-smoke",
                  "members":[{"userId":"dana","role":"member","user":{"id":"dana","name":"Dana Cole"}}]}]}
                """);
        Press(app, "Remove from Apollo");
        Thread.Sleep(1500);

        Assert.False(app.Sees("Admin on this list", 500), "Cathy is still drawn as being in the project");
        Sees(app, "Cathy Reed");
        Picture(app, "project-people-removed");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    [Fact]
    public void Moving_a_list_out_names_who_loses_it_and_cancel_keeps_it_task_4842c482()
    {
        using var server = Server();
        using var app = OpenMembers(server, Seeds.RosterListName, Seeds.ProjectWithPeople);
        app.Select("Project & Agents");
        Thread.Sleep(600);

        var box = app.FindById("ProjectBox")!;
        ((ExpandCollapsePattern)box.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        Thread.Sleep(500);
        var none = box.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>().Last();
        ((SelectionItemPattern)none.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();

        // Cathy has a seat of her own on Design, so only Dana loses it.
        Sees(app, "Will lose access: Dana Cole");
        Picture(app, "project-people-move");
        Press(app, "Cancel");
        Thread.Sleep(800);

        var chosen = ((SelectionPattern)app.FindById("ProjectBox")!.GetCurrentPattern(SelectionPattern.Pattern))
            .Current.GetSelection().Single();
        Assert.Contains("Apollo", Text(chosen));
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    [Fact]
    public void Somebody_here_through_the_project_is_offered_to_leave_it_task_4842c482()
    {
        using var server = Server();
        using var app = OpenMembers(server, Seeds.ProjectMemberListName, Seeds.ListsThroughAProject);

        Assert.False(app.Sees("Leave list", 300), "leaving the list would change nothing");
        app.Invoke("Leave project");
        Thread.Sleep(600);
        Assert.NotNull(Button(app, "Cancel"));
        Picture(app, "project-people-leave");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>The flag is kept on the device, so a start with no connection draws the groups.</summary>
    [Fact]
    public void Started_offline_the_two_groups_are_drawn_task_e46be642()
    {
        using var app = OpenMembers(null, Seeds.RosterListName, Seeds.ProjectWithPeople);

        Sees(app, "From Apollo");
        Sees(app, "Dana Cole");
        Sees(app, "Only on this list");
        Picture(app, "project-people-offline");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>
    /// Somebody added on another device appears on the open tab from the live event alone. The app is
    /// told over the stream; nothing here is pressed.
    /// </summary>
    [Fact]
    public void Somebody_added_elsewhere_appears_on_the_open_tab_task_e46be642()
    {
        using var server = Server().Live();
        using var app = OpenMembers(server, Seeds.RosterListName, Seeds.ProjectWithPeople);
        Sees(app, "Dana Cole");
        Assert.False(app.Sees("Eli Park", 300));

        server.Route("/api/v1/projects", """
                {"projects":[{"id":"p1","name":"Apollo","ownerId":"u-smoke","members":[
                  {"userId":"cathy","role":"member","user":{"id":"cathy","name":"Cathy Reed"}},
                  {"userId":"dana","role":"member","user":{"id":"dana","name":"Dana Cole"}},
                  {"userId":"eli","role":"member","user":{"id":"eli","name":"Eli Park"}}]}]}
                """)
            .Route("/api/v1/projects/p1/members", """
                {"members":[
                  {"user":{"id":"u-smoke","name":"Smoke Tester"},"role":"owner"},
                  {"user":{"id":"cathy","name":"Cathy Reed"},"role":"member"},
                  {"user":{"id":"dana","name":"Dana Cole"},"role":"member"},
                  {"user":{"id":"eli","name":"Eli Park"},"role":"member"}],
                 "invitations":[],"canManage":true}
                """);
        server.Say("""{"type":"project_member_added","data":{"projectId":"p1","userId":"eli","listIds":["l1","l2"]}}""");

        Sees(app, "Eli Park");
        Assert.False(app.Sees("new@example.com", 500), "the accepted invitation is still drawn as pending");
        Picture(app, "project-people-live");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>With the server's flag off, or never asked for, the tab is as it was.</summary>
    [Fact]
    public void Without_the_flag_the_tab_is_as_it_was_task_4842c482()
    {
        using var app = OpenMembers(null, Seeds.RosterListName, Seeds.ProjectWithPeople, flag: false);

        Sees(app, "Shared with");
        Sees(app, "Sam Ortiz");
        Assert.False(app.Sees("The whole project", 300));
        Assert.False(app.Sees("From Apollo", 300));
        Picture(app, "project-people-flag-off");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>The names are read only for a failure: reading them all while a dialog opens can throw.</summary>
    private static void Sees(AstridApp app, string words)
    {
        if (!app.Sees(words))
        {
            Assert.Fail($"no '{words}'. Saw: {string.Join(", ", app.Names())}");
        }
    }

    private static string Text(AutomationElement element) => string.Join(" ",
        element.FindAll(TreeScope.Subtree, Condition.TrueCondition).Cast<AutomationElement>().Select(part => part.Current.Name));

    private static bool IsChosen(AstridApp app, string id) =>
        ((SelectionItemPattern)app.FindById(id)!.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected;

    /// <summary>A dialog's button: its title can have the same words.</summary>
    private static AutomationElement? Button(AstridApp app, string name) => app.Window.FindFirst(
        TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, name)));

    private static void Press(AstridApp app, string name) =>
        ((InvokePattern)Button(app, name)!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    private void Picture(AstridApp app, string name)
    {
        Thread.Sleep(700);
        using var shot = Capture.Window(new System.IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(Path.Combine(System.AppContext.BaseDirectory, $"{name}-4842c482.png")));
    }
}
