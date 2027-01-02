using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>The bell: what is new, and clearing it.</summary>
public sealed class NotificationsViewModelTests
{
    private static object Inbox(int unread, params (string Id, string Kind, bool Read)[] rows) => new
    {
        unreadCount = unread,
        notifications = rows.Select(row => new
        {
            id = row.Id,
            kind = row.Kind,
            labelKey = $"notification.{row.Kind}",
            taskId = "t1",
            taskTitle = "Book flights",
            taskIdentifier = "AST-142",
            taskCompleted = false,
            isRead = row.Read,
            createdAt = "2026-09-07T11:00:00Z",
        }).ToArray(),
    };

    /// <summary>The badge is right the moment the window opens: it comes from the cache.</summary>
    [Fact]
    public async Task The_badge_comes_from_the_cache_with_no_network()
    {
        var core = new FakeCore().AnswerOk("notifications", Inbox(2, ("n1", "assigned", false), ("n2", "mentioned", false)));
        var view = new NotificationsViewModel(core);

        await view.LoadAsync();

        Assert.Equal(["notifications"], core.SentKinds());
        Assert.Equal(2, view.UnreadCount);
        Assert.True(view.HasUnread);
        Assert.Equal("2", view.UnreadText);
        Assert.Equal(2, view.Items.Count);
        Assert.Equal("notification.assigned", view.Items[0].LabelKey);
        Assert.False(view.IsEmpty);
    }

    [Fact]
    public async Task A_refresh_asks_the_server_and_draws_what_it_says()
    {
        var core = new FakeCore().AnswerOk("refreshNotifications", Inbox(1, ("n1", "replied", false)));
        var view = new NotificationsViewModel(core);

        await view.RefreshAsync();

        Assert.Equal(["refreshNotifications"], core.SentKinds());
        Assert.Equal(1, view.UnreadCount);
    }

    /// <summary>Offline, the cached inbox stands and nothing is said.</summary>
    [Fact]
    public async Task A_refresh_that_cannot_reach_the_server_keeps_the_cache_and_says_nothing()
    {
        var core = new FakeCore()
            .AnswerOk("notifications", Inbox(1, ("n1", "assigned", false)))
            .AnswerFailure("refreshNotifications", AstridFailureKind.Offline);
        var view = new NotificationsViewModel(core);
        await view.LoadAsync();

        await view.RefreshAsync();

        Assert.Equal(1, view.UnreadCount);
        Assert.Null(view.ErrorMessage);
    }

    [Fact]
    public async Task Marking_all_read_clears_the_badge()
    {
        var core = new FakeCore()
            .AnswerOk("notifications", Inbox(2, ("n1", "assigned", false), ("n2", "mentioned", false)))
            .AnswerOk("markAllNotificationsRead", Inbox(0, ("n1", "assigned", true), ("n2", "mentioned", true)));
        var view = new NotificationsViewModel(core);
        await view.LoadAsync();

        Assert.True(await view.MarkAllReadAsync());

        Assert.Equal(0, view.UnreadCount);
        Assert.False(view.HasUnread);
        Assert.True(view.Items.All(item => item.IsRead));
    }

    /// <summary>Nothing unread means nothing to send.</summary>
    [Fact]
    public async Task Marking_all_read_with_nothing_unread_sends_nothing()
    {
        var core = new FakeCore().AnswerOk("notifications", Inbox(0, ("n1", "assigned", true)));
        var view = new NotificationsViewModel(core);
        await view.LoadAsync();

        Assert.True(await view.MarkAllReadAsync());

        Assert.DoesNotContain("markAllNotificationsRead", core.SentKinds());
    }

    private static object Row(string id, string? taskId = null, string? channelId = null,
        string? listId = null, bool read = false, string? title = null, string? body = null) => new
        {
            id,
            kind = "mentioned",
            labelKey = "notification.mentioned",
            title,
            body,
            taskId,
            taskTitle = taskId is null ? null : "Book flights",
            chatChannelId = channelId,
            chatListId = listId,
            isRead = read,
        };

    private static object Rows(int unread, params object[] rows) => new { unreadCount = unread, notifications = rows };

    /// <summary>The server's words, as sent; an older server sends none and the kind is worded here.</summary>
    [Fact]
    public async Task A_row_says_what_the_server_wrote_task_3fb8c8ac()
    {
        var core = new FakeCore().AnswerOk("notifications", Rows(2,
            Row("n1", "t1", title: "Comment from Claude", body: "\"Ready for review\" in ADEV-1"),
            Row("n2", "t1")));
        var view = new NotificationsViewModel(core);

        await view.LoadAsync();

        var worded = view.Items[0];
        Assert.True(worded.HasWords);
        Assert.Equal("Comment from Claude", worded.Title);
        Assert.Equal("\"Ready for review\" in ADEV-1", worded.Body);
        Assert.Equal("Comment from Claude, \"Ready for review\" in ADEV-1", worded.ToString());
        Assert.False(view.Items[1].HasWords);
        Assert.Equal("Book flights", view.Items[1].ToString());
    }

    /// <summary>A row stands for its whole task, or its whole chat, and clears all of it.</summary>
    [Theory]
    [InlineData("t1", null, "{\"kind\":\"markTaskNotificationsRead\",\"taskIds\":[\"t1\"]}")]
    [InlineData(null, "c1", "{\"kind\":\"markChatNotificationsRead\",\"channelIds\":[\"c1\"]}")]
    [InlineData(null, null, "{\"kind\":\"markNotificationsRead\",\"ids\":[\"n1\"]}")]
    public async Task Clearing_a_row_clears_everything_about_it_task_3fb8c8ac(
        string? taskId, string? channelId, string sent)
    {
        var core = new FakeCore()
            .AnswerOk("notifications", Rows(1, Row("n1", taskId, channelId)))
            .AnswerOk("markTaskNotificationsRead", Rows(0))
            .AnswerOk("markChatNotificationsRead", Rows(0))
            .AnswerOk("markNotificationsRead", Rows(0));
        var view = new NotificationsViewModel(core);
        await view.LoadAsync();

        Assert.True(await view.ClearAsync(view.Items[0]));

        Assert.Equal(sent, core.Sent[^1]);
        Assert.False(view.HasUnread);
    }

    /// <summary>A read row still clears a newer unread one about the same task; else nothing is sent.</summary>
    [Fact]
    public async Task A_read_row_clears_only_when_its_task_has_something_unread_task_3fb8c8ac()
    {
        var core = new FakeCore()
            .AnswerOk("notifications", Rows(2, Row("n1", "t1", read: true), Row("n2", "t1"),
                Row("n3", "t2", read: true), Row("n4", channelId: "c1")))
            .AnswerOk("markTaskNotificationsRead", Rows(1));
        var view = new NotificationsViewModel(core);
        await view.LoadAsync();
        var (again, done) = (view.Items[0], view.Items[2]);

        Assert.True(await view.ClearAsync(done));
        Assert.DoesNotContain("markTaskNotificationsRead", core.SentKinds());

        Assert.True(await view.ClearAsync(again));
        Assert.Contains("markTaskNotificationsRead", core.SentKinds());
    }

    /// <summary>A badge reading "137" is noise; the web caps it too.</summary>
    [Fact]
    public async Task The_badge_is_capped()
    {
        var core = new FakeCore().AnswerOk("notifications", new { unreadCount = 137, notifications = Array.Empty<object>() });
        var view = new NotificationsViewModel(core);

        await view.LoadAsync();

        Assert.Equal("99+", view.UnreadText);
    }
}
