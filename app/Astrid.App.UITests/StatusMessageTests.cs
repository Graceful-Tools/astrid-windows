using System.IO;
using System.Threading;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// The shell's own failure line, in the running app (task 24e7a268).
/// </summary>
/// <remarks>
/// <para>
/// <c>ShellViewModel.StatusMessage</c> was set by a refused drop and by a failed "Try again", and
/// no view drew it, so both failed in silence while every view-model test passed.
/// </para>
/// <para>
/// The failure here is real rather than faked: the test holds the cache's write lock, so the core
/// cannot revive the refused write and answers with <c>failure.cache</c>. "Try again" rather than
/// the drop because it needs no mouse, and so runs on a locked session too; both set the same
/// property, which one line draws.
/// </para>
/// </remarks>
[Collection("ui")]
public sealed class StatusMessageTests
{
    private const string CacheFailure = "Something went wrong saving on this device.";

    [Fact]
    public void A_retry_the_cache_refuses_says_so_on_screen_task_24e7a268()
    {
        string? cache = null;
        using var app = AstridApp.Launch(signedIn: true, language: "en-US", seed: path =>
        {
            cache = path;
            Seeds.ListWithARefusedWrite(path);
        });
        app.Select(Seeds.HandSortedListName);
        Assert.True(app.Sees("Try again", 15000),
            $"the refused write is not offered a retry; saw: {string.Join(", ", app.Names())}");
        Assert.False(app.Sees(CacheFailure, 500), "the message is on screen before anything failed");

        using (var connection = new SqliteConnection($"Data Source={cache};Pooling=False"))
        {
            connection.Open();
            using var writeLock = connection.BeginTransaction(deferred: false);
            app.Invoke("Try again");

            // The core waits five seconds for the lock before it gives up.
            Assert.True(app.Sees(CacheFailure, 20000),
                $"the failed retry said nothing; saw: {string.Join(", ", app.Names())}");
            using var capture = Capture.Window(new IntPtr(app.Window.Current.NativeWindowHandle));
            capture.SavePng(Path.Combine(AppContext.BaseDirectory, "status-message-24e7a268.png"));
            writeLock.Rollback();
        }

        // With the lock gone the same press works, and the old reason goes with it.
        app.Invoke("Try again");
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (app.Find(CacheFailure, 0) is not null && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(200);
        }
        Assert.Null(app.Find(CacheFailure, 0));
        Assert.False(File.Exists(app.CrashLogPath), "the app logged a crash");
    }
}
