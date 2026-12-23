using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The header says "Not synced yet" after a write made in this window, without waiting for a sync
/// pass (task 684feb8a, ADEV-1119).
/// </summary>
/// <remarks>
/// The core announces what it delivered and what the live stream brought, and nothing for a write
/// still in the journal, so the window asks for itself once its commands have settled.
/// </remarks>
public sealed class OutboxAfterLocalWriteTests
{
    private static readonly object Empty = new { total = 0, offset = 0, rows = Array.Empty<object>() };

    /// <summary>The pause after a command, ended when the test says so.</summary>
    private sealed class Pauses
    {
        private readonly List<TaskCompletionSource> _open = [];

        public Task Begin()
        {
            var pause = new TaskCompletionSource();
            _open.Add(pause);
            return pause.Task;
        }

        public void EndAll()
        {
            var open = _open.ToArray();
            _open.Clear();
            foreach (var pause in open)
            {
                pause.SetResult();
            }
        }
    }

    /// <summary>Work posted to the UI thread, run by the test's own thread.</summary>
    private sealed class Posted
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Func<Task>> _work = [];

        public void Post(Func<Task> work) => _work.Add(work);

        /// <summary>Run the next piece, waiting for it to be posted. False when nothing comes.</summary>
        public async Task<bool> RunNextAsync(TimeSpan wait)
        {
            if (!_work.TryTake(out var work, wait))
            {
                return false;
            }
            await work();
            return true;
        }
    }

    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Briefly = TimeSpan.FromMilliseconds(200);

    /// <summary>A started, offline window whose opening commands have already settled.</summary>
    private static async Task<(FakeCore Core, ShellViewModel Shell, Pauses Pauses, Posted Posted)> Started()
    {
        var core = new FakeCore()
            .AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false })
            .AnswerOk("lists", new object[] { new { id = "l1", name = "Home" } })
            .AnswerOk("rowsForList", Empty)
            .AnswerOk("outboxStats", new { hasUnsentWork = false })
            .AnswerOk("sync", new { fetched = false })
            .AnswerOk("outboxStats", new { hasUnsentWork = false });
        var pauses = new Pauses();
        var posted = new Posted();
        var shell = new ShellViewModel(core, posted.Post, outboxSettle: pauses.Begin);
        await shell.StartAsync();

        core.AnswerOk("outboxStats", new { hasUnsentWork = false });
        pauses.EndAll();
        // Waited for, not hoped for: left behind on a slow machine, it is taken for the test's own.
        Assert.True(await posted.RunNextAsync(Soon), "the opening commands were never followed by a read");
        return (core, shell, pauses, posted);
    }

    private static int Count(FakeCore core, string kind) => core.SentKinds().Count(sent => sent == kind);

    [Fact]
    public async Task A_task_typed_here_is_said_to_be_unsent_without_a_sync_pass_task_684feb8a()
    {
        var (core, shell, pauses, posted) = await Started();
        using var _ = shell;
        var passes = Count(core, "sync");
        core.AnswerOk("createTask", new { id = "temp-1", title = "Buy oat milk" })
            .AnswerOk("rowsForList", Empty)
            .AnswerOk("outboxStats", new { pending = 1, hasUnsentWork = true });

        Assert.True(await shell.Tasks.CreateTaskAsync("Buy oat milk"));
        pauses.EndAll();

        Assert.True(await posted.RunNextAsync(Soon), "the write never made the window re-read the Outbox");
        Assert.True(shell.HasUnsentWork);
        Assert.Equal(passes, Count(core, "sync"));
    }

    /// <summary>
    /// A write from the keyboard goes by the same door. The dispatcher used to hold a route to the
    /// core of its own, which the window could not see.
    /// </summary>
    [Fact]
    public async Task A_command_from_the_keyboard_is_noticed_too_task_684feb8a()
    {
        var (core, shell, pauses, posted) = await Started();
        using var _ = shell;
        core.AnswerOk("resolveShortcut", new { action = (string?)null })
            .AnswerOk("outboxStats", new { pending = 1, hasUnsentWork = true });

        await new ShortcutDispatcher(shell).HandleAsync("x", isTextFieldFocused: false, isModalPresented: false);
        pauses.EndAll();

        Assert.True(await posted.RunNextAsync(Soon), "the command never made the window re-read the Outbox");
        Assert.True(shell.HasUnsentWork);
    }

    /// <summary>Online, a write is gone a moment later. The words must not blink in between.</summary>
    [Fact]
    public async Task Nothing_is_read_until_the_write_has_had_time_to_go_task_684feb8a()
    {
        var (core, shell, pauses, posted) = await Started();
        using var _ = shell;
        var said = new List<bool>();
        shell.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ShellViewModel.HasUnsentWork))
            {
                said.Add(shell.HasUnsentWork);
            }
        };
        var reads = Count(core, "outboxStats");
        core.AnswerOk("createTask", new { id = "temp-1", title = "Buy oat milk" })
            .AnswerOk("rowsForList", Empty);

        await shell.Tasks.CreateTaskAsync("Buy oat milk");

        Assert.False(await posted.RunNextAsync(Briefly));
        Assert.Equal(reads, Count(core, "outboxStats"));

        // Delivered during the pause, so that is what the read finds.
        core.AnswerOk("outboxStats", new { hasUnsentWork = false });
        pauses.EndAll();
        Assert.True(await posted.RunNextAsync(Soon));
        Assert.Empty(said);
    }

    /// <summary>One read for a run of commands, and the read does not ask for another.</summary>
    [Fact]
    public async Task A_run_of_commands_is_read_once_task_684feb8a()
    {
        var (core, shell, pauses, posted) = await Started();
        using var _ = shell;
        var reads = Count(core, "outboxStats");
        for (var index = 0; index < 5; index++)
        {
            await shell.Core.CallAsync(Commands.CompleteTask($"t{index}", true));
        }
        core.AnswerOk("outboxStats", new { pending = 5, hasUnsentWork = true });

        pauses.EndAll();
        Assert.True(await posted.RunNextAsync(Soon));
        pauses.EndAll();

        Assert.False(await posted.RunNextAsync(Briefly));
        Assert.Equal(reads + 1, Count(core, "outboxStats"));
    }

    /// <summary>What the last session left unsent is not said behind the sign-in screen.</summary>
    [Fact]
    public async Task Signing_out_is_not_followed_by_a_read_task_684feb8a()
    {
        var (core, shell, pauses, posted) = await Started();
        using var _ = shell;
        core.AnswerOk("signOut").AnswerOk("outboxStats", new { pending = 1, hasUnsentWork = true });

        await shell.SignOutAsync();
        pauses.EndAll();

        Assert.False(await posted.RunNextAsync(Briefly));
        Assert.False(shell.HasUnsentWork);
    }
}
