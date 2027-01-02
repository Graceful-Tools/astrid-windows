using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The bell in the running app: the server's words, a chat mention opening its messages, and a
/// clear on another device arriving over the live stream (task 3fb8c8ac, ADEV-1700).
/// </summary>
[Collection("ui")]
public sealed class NotificationsUITests
{
    private const string Route = "/api/v1/notifications";

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public NotificationsUITests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    private static string Inbox(bool mentionRead, bool commentRead) => $$"""
        {"unreadCount":{{(mentionRead ? 0 : 1) + (commentRead ? 0 : 1)}},"notifications":[
          {"id":"n1","kind":"mentioned","title":"Ada mentioned you","body":"\"Window or aisle?\" in Messages",
           "taskId":null,"task":null,"readAt":{{Read(mentionRead)}},"createdAt":"2027-01-01T18:00:00.000Z",
           "chat":{"channelId":"c1","messageId":"m1","listId":"l3"} },
          {"id":"n2","kind":"commented","title":"Comment from Claude","body":"\"Ready for review\" in ADEV-1",
           "taskId":"p0","task":{"id":"p0","title":"Ship it","completed":false},
           "readAt":{{Read(commentRead)}},"createdAt":"2027-01-01T17:00:00.000Z"}]}
        """;

    private static string Read(bool read) => read ? "\"2027-01-01T19:00:00.000Z\"" : "null";

    [Fact]
    public void The_bell_says_the_servers_words_and_opens_a_mentions_messages_task_3fb8c8ac()
    {
        using var server = StubServer.Start().Live()
            .Route("/api/v1/users/me", $$"""{"user":{"id":"{{Seeds.OwnerId}}","name":"Smoke Tester"} }""")
            .Route(Route, Inbox(false, false))
            .RouteAnyQuery(Route, Inbox(false, false));
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.ChatWithSomebodyToMention, server: server);
        Assert.False(app.Sees(Seeds.PriorityTitles[0], 500), "the mention's list was already open");

        app.InvokeById("NotificationsButton");
        Assert.True(app.Sees("Ada mentioned you"), $"not the server's words; saw: {string.Join(", ", app.Names())}");
        Assert.True(app.Sees("\"Ready for review\" in ADEV-1"), "the second line is missing");
        Assert.Equal("2", Badge(app));
        Save(app, "bell");

        app.Invoke("Ada mentioned you, \"Window or aisle?\" in Messages");
        Assert.True(app.Sees(Seeds.PriorityTitles[0]), $"the list did not open; saw: {string.Join(", ", app.Names())}");
        Assert.True(Until(() => Badge(app) == "1"), $"the mention was not cleared: {Badge(app)}");
        Assert.True(Until(() => IsSelected(app, Seeds.PriorityListName)), "the sidebar still marks another list");
        Save(app, "mention-opened");

        // The other row is read on another device.
        server.Route(Route, Inbox(true, true)).RouteAnyQuery(Route, Inbox(true, true));
        server.Say("""{"type":"notifications_updated","data":{"cleared":{"all":false,"taskIds":["p0"],"channelIds":[],"unreadCount":0}}}""");
        Assert.True(Until(() => Badge(app) is null), $"the badge stayed: {Badge(app)}");
        Assert.False(File.Exists(app.CrashLogPath), "the app wrote a crash log");
    }

    /// <summary>The number on the bell, or null when it has none.</summary>
    private static string? Badge(AstridApp app) => app.FindById("NotificationsButton")?
        .FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
        .Cast<AutomationElement>()
        .Select(text => text.Current.Name)
        .FirstOrDefault(name => int.TryParse(name, out _));

    private static bool IsSelected(AstridApp app, string name) => app.Window
        .FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.NameProperty, name),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)))
        .Cast<AutomationElement>()
        .Any(row => row.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var pattern)
            && ((SelectionItemPattern)pattern).Current.IsSelected);

    private static bool Until(Func<bool> met)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (met())
            {
                return true;
            }
            Thread.Sleep(200);
        }
        return false;
    }

    private void Save(AstridApp app, string state)
    {
        // The words reach UI Automation before the frame that draws them.
        Thread.Sleep(700);
        using var shot = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
        _output.WriteLine("screenshot: " + shot.SavePng(
            Path.Combine(AppContext.BaseDirectory, $"{state}-3fb8c8ac.png")));
    }
}
