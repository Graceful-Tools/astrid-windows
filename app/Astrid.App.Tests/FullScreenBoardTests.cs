using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The header's full screen gives a board the messages pane's width, and is remembered, as
/// astrid-web's is (task 65edf788, ADEV-1091; web ADEV-1009).
/// </summary>
public sealed class FullScreenBoardTests
{
    private static readonly Action<Func<Task>> RunInline = work => work().GetAwaiter().GetResult();

    private sealed class Remembered : IDevicePreferences
    {
        public Dictionary<string, bool> Flags { get; } = [];

        public bool Flag(string key, bool fallback) =>
            Flags.TryGetValue(key, out var value) ? value : fallback;

        public void SetFlag(string key, bool value) => Flags[key] = value;

        public void ClearFlag(string key) => Flags.Remove(key);
    }

    /// <summary>A shell with a list open whose project gives it a board.</summary>
    private static async Task<ShellViewModel> Open(Remembered device)
    {
        var members = new
        {
            listId = "l1", name = "Garden", ownerId = "me", privacy = "SHARED", currentUserId = "me",
            canManageList = true, members = new[] { new { userId = "me", role = "member" } },
        };
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", new[] { new { id = "l1", name = "Garden", isFavorite = false, projectId = "p1" } })
            .AnswerOk("rowsForList", new { total = 0, offset = 0, rows = Array.Empty<object>() })
            .AnswerOk("rowsForList", new { total = 0, offset = 0, rows = Array.Empty<object>() })
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false })
            .AnswerOk("listMembers", members)
            .AnswerOk("listMembers", members)
            .AnswerOk("listMembers", members);
        var shell = new ShellViewModel(core, RunInline, device);
        await shell.StartAsync();
        await shell.OpenListAsync("l1", "Garden");
        return shell;
    }

    [Fact]
    public async Task Only_a_board_with_its_messages_beside_it_offers_full_screen_task_65edf788()
    {
        using var shell = await Open(new Remembered());
        Assert.False(shell.CanEnterBoardFullScreen, "the list view has no full screen");

        var raised = new List<string?>();
        shell.PropertyChanged += (_, args) => raised.Add(args.PropertyName);
        await shell.ShowBoardAsync(true);

        Assert.True(shell.CanEnterBoardFullScreen);
        Assert.Contains(nameof(ShellViewModel.CanEnterBoardFullScreen), raised);

        await shell.ShowChatAsync(false);
        Assert.False(shell.CanEnterBoardFullScreen, "there is no pane left to drop");
        Assert.True(shell.ShowsMessagesRail);
    }

    [Fact]
    public async Task Full_screen_drops_the_messages_and_gives_them_back_task_65edf788()
    {
        var device = new Remembered();
        using var shell = await Open(device);
        await shell.ShowBoardAsync(true);
        Assert.True(shell.ShowsMessagesPane);

        shell.ShowBoardFullScreen(true);

        Assert.False(shell.ShowsMessagesPane);
        Assert.False(shell.ShowsMessagesRail, "the header has the way back, so the rail's width is the board's");
        Assert.True(shell.CanExitBoardFullScreen);
        Assert.False(shell.CanEnterBoardFullScreen);
        Assert.False(device.Flags.ContainsKey(DevicePreferences.ChatOpen), "the pane's own setting is not touched");

        shell.ShowBoardFullScreen(false);

        Assert.True(shell.ShowsMessagesPane);
        Assert.False(shell.CanExitBoardFullScreen);
    }

    /// <summary>It is the board's: turning to the list brings the messages back beside it.</summary>
    [Fact]
    public async Task The_list_view_keeps_its_messages_task_65edf788()
    {
        using var shell = await Open(new Remembered());
        await shell.ShowBoardAsync(true);
        shell.ShowBoardFullScreen(true);

        await shell.ShowBoardAsync(false);

        Assert.True(shell.ShowsMessagesPane);
        Assert.False(shell.CanExitBoardFullScreen);
    }

    [Fact]
    public async Task Full_screen_is_remembered_on_this_device_task_65edf788()
    {
        var device = new Remembered();
        using (var shell = await Open(device))
        {
            shell.ShowBoardFullScreen(true);
        }

        using var next = await Open(device);
        await next.ShowBoardAsync(true);

        Assert.False(next.ShowsMessagesPane);
        Assert.True(next.CanExitBoardFullScreen);
    }

    /// <summary>Asking for the messages shows them, even where full screen would have hidden them.</summary>
    [Fact]
    public async Task Opening_the_messages_leaves_full_screen_task_65edf788()
    {
        using var shell = await Open(new Remembered());
        await shell.ShowBoardAsync(true);
        shell.ShowBoardFullScreen(true);

        await shell.ShowChatAsync(false);
        Assert.True(shell.ShowsMessagesRail);
        await shell.ShowChatAsync(true);

        Assert.True(shell.ShowsMessagesPane);
    }
}
