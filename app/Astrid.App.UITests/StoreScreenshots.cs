using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Windows.Automation;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace Astrid.App.UITests;

/// <summary>
/// The seven Store screenshots, taken from the built app with a made-up person's tasks
/// (task 7c984761). Not a test of anything: it does nothing unless
/// <c>ASTRID_STORE_SCREENSHOTS</c> names the folder to write them to. See packaging/README.md.
/// </summary>
/// <remarks>
/// Everything on screen is invented here and nothing talks to a server, so no real account's
/// tasks can end up in the listing. The names of the files are the listing's.
/// </remarks>
public sealed partial class StoreScreenshots(ITestOutputHelper output)
{
    /// <summary>What the listing has always been: comfortably over the Store's 1366x768.</summary>
    private const int Width = 2538;
    private const int Height = 1589;

    private const string Me = "u-grace";

    [Fact]
    public void Take_the_seven_store_screenshots()
    {
        var folder = Environment.GetEnvironmentVariable("ASTRID_STORE_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }
        Directory.CreateDirectory(folder);

        using var server = StubServer.Start().Live();
        using var app = AstridApp.Launch(signedIn: true, seed: cache => Demo(cache, server), server: server);
        Assert.True(app.Sees("Weekend in Lisbon", 15000), "the made-up lists did not appear");
        var window = new IntPtr(app.Window.Current.NativeWindowHandle);
        Resize(window);
        Thread.Sleep(1500);

        void Shoot(string name)
        {
            Thread.Sleep(1200);
            Assert.DoesNotContain(app.Names(), said => said.Contains("no route in the stub", StringComparison.Ordinal));
            Assert.False(app.Sees("Offline", 100), "the picture would say Offline");
            output.WriteLine(Save(window, Path.Combine(folder, name)));
        }

        app.Select("Weekend in Lisbon");
        Shoot("01-list.png");

        app.Select("Book the train to Sintra");
        Shoot("02-task-detail.png");

        app.Invoke("Search");
        Shoot("03-command-palette.png");
        Native.Press(window, 0x1B);
        Thread.Sleep(600);

        app.Select("Family & Friends");
        Shoot("04-shared-list.png");

        app.Select("Fitness");
        Shoot("05-repeating-tasks.png");

        app.Invoke("List settings");
        app.Select("Admin");
        Shoot("06-list-settings.png");
        Native.Press(window, 0x1B);
        Thread.Sleep(600);

        app.Invoke("Account");
        app.Select("Appearance");
        Shoot("07-appearance.png");

        // What the app asked for and did not get, for when a picture shows an error.
        output.WriteLine("shots unanswered: " + string.Join("\n shots ", server.Unanswered().Distinct()));
    }

    private static string Utc(int days, int hour) =>
        DateTime.Today.AddDays(days).AddHours(hour).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    private static void Demo(string cachePath, StubServer server)
    {
        // What a sync reads back is what was put in the cache, so the app is online and nothing changes.
        var lists = new List<object>();
        var tasks = new List<object>();
        using var connection = new SqliteConnection($"Data Source={cachePath}");
        connection.Open();
        using var transaction = connection.BeginTransaction();

        void Put(string sql, params (string, object?)[] values)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in values)
            {
                command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }
            command.ExecuteNonQuery();
        }

        var people = new Dictionary<string, object>
        {
            [Me] = new { id = Me, name = "Grace", email = "grace@example.com" },
            ["u-ana"] = new { id = "u-ana", name = "Ana", email = "ana@example.com" },
            ["u-marcus"] = new { id = "u-marcus", name = "Marcus", email = "marcus@example.com" },
            ["ai-agent-astrid"] = new { id = "ai-agent-astrid", name = "Astrid", email = "astrid@astrid.cc", isAIAgent = true },
        };
        foreach (var (id, person) in people)
        {
            Put("INSERT OR REPLACE INTO users (id, json) VALUES ($id, $json)",
                ("$id", id), ("$json", JsonSerializer.Serialize(person)));
        }
        Put("INSERT OR REPLACE INTO metadata (key, value) VALUES ('account.current-user', $json)",
            ("$json", JsonSerializer.Serialize(people[Me])));
        Put("INSERT OR REPLACE INTO metadata (key, value) VALUES ('theme.mode', 'ocean')");

        var order = 0;
        void List(string id, string name, string colour, bool favourite, bool shared = false)
        {
            var members = (shared ? new[] { Me, "u-ana", "u-marcus" } : [Me])
                .Select(person => new { userId = person, listId = id, role = person == Me ? "admin" : "member", user = people[person] });
            var row = new
            {
                id, name, color = colour, privacy = shared ? "SHARED" : "PRIVATE", ownerId = Me, owner = people[Me],
                listMembers = members, isFavorite = favourite, favoriteOrder = order,
            };
            lists.Add(row);
            Put("INSERT OR REPLACE INTO lists (id, name, color, privacy, owner_id, is_favorite, favorite_order, json)"
                + " VALUES ($id, $name, $colour, $privacy, $me, $favourite, $order, $json)",
                ("$id", id), ("$name", name), ("$colour", colour), ("$privacy", shared ? "SHARED" : "PRIVATE"), ("$me", Me),
                ("$favourite", favourite ? 1 : 0), ("$order", order),
                ("$json", JsonSerializer.Serialize(row)));
            order++;
        }

        var made = 0;
        string Item(string list, string title, int priority = 0, string? due = null, bool allDay = true,
            string? repeating = null, string? who = Me, string? description = null, string? reminder = null)
        {
            var id = $"d{++made}";
            var created = DateTime.UtcNow.AddDays(-3).AddMinutes(-made).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
            var row = new
            {
                id, title, description = description ?? string.Empty, priority, dueDateTime = due, isAllDay = allDay,
                repeating = repeating ?? "never", assigneeId = who, assignee = who is null ? null : people[who],
                creatorId = Me, creator = people[Me], createdAt = created, updatedAt = created, reminderTime = reminder,
                lists = new[] { new { id = list, name = list } }, listIds = new[] { list },
            };
            tasks.Add(row);
            Put("INSERT OR REPLACE INTO tasks (id, title, due_date_time, is_all_day, priority, repeating, assignee_id, creator_id, created_at, json)"
                + " VALUES ($id, $title, $due, $allDay, $priority, $repeating, $who, $me, $created, $json)",
                ("$id", id), ("$title", title), ("$due", due), ("$allDay", allDay ? 1 : 0), ("$priority", priority),
                ("$repeating", repeating ?? "never"), ("$who", who), ("$me", Me), ("$created", created),
                ("$json", JsonSerializer.Serialize(row)));
            Put("INSERT OR REPLACE INTO task_lists_membership (task_id, list_id) VALUES ($task, $list)",
                ("$task", id), ("$list", list));
            return id;
        }

        static string Day(int days) => DateTime.Today.AddDays(days).ToString("yyyy-MM-dd") + "T00:00:00Z";

        List("home", "Home", "#22c55e", favourite: true);
        List("family", "Family & Friends", "#ec4899", favourite: true, shared: true);
        List("fitness", "Fitness", "#f97316", favourite: true);
        List("work", "Work", "#3b82f6", favourite: true);
        List("lisbon", "Weekend in Lisbon", "#06b6d4", favourite: false, shared: true);
        List("reading", "Reading list", "#8b5cf6", favourite: false);
        List("garden", "Garden", "#84cc16", favourite: false);

        var train = Item("lisbon", "Book the train to Sintra", 3, Utc(1, 10), allDay: false,
            description: "The early one, before the crowds.", reminder: Utc(1, 9));
        Item("lisbon", "Reserve a table for Saturday", 2, Day(2), who: "u-ana");
        Item("lisbon", "Check passports", 3, Day(3));
        Item("lisbon", "Find a tile workshop", 1, who: "u-marcus");
        Item("lisbon", "Make a playlist for the drive", 0, who: "u-ana");
        Item("lisbon", "Pack walking shoes", 0, Day(5));

        Item("family", "Call Mum and Dad", 2, Utc(0, 18), allDay: false, repeating: "weekly");
        Item("family", "Flowers for Ana's birthday", 3, Day(1));
        Item("family", "Plan the summer picnic", 1, Day(6), who: "u-marcus");
        Item("family", "Movie night", 1, Utc(4, 19), allDay: false, repeating: "weekly", who: "u-ana");
        Item("family", "Send the holiday photos", 0);

        Item("fitness", "Morning run", 2, Utc(1, 7), allDay: false, repeating: "daily");
        Item("fitness", "Strength training", 3, Utc(2, 18), allDay: false, repeating: "weekly");
        Item("fitness", "Pilates", 1, Utc(3, 12), allDay: false, repeating: "weekly");
        Item("fitness", "Swim with Marcus", 1, Utc(5, 9), allDay: false, repeating: "weekly");
        Item("fitness", "Book a check-up", 0, Day(20), repeating: "yearly");

        foreach (var title in new[] { "Fix the kitchen tap", "Order light bulbs", "Water the plants" })
        {
            Item("home", title, 1, Day(1));
        }
        foreach (var title in new[] { "Prepare Monday's review", "Share the budget draft" })
        {
            Item("work", title, 2, Day(4));
        }
        foreach (var title in new[] { "The Left Hand of Darkness", "The Summer Book", "Invisible Cities" })
        {
            Item("reading", title);
        }
        Item("garden", "Plant the tulips", 1, Day(8));

        void Comment(string id, string author, int minutesAgo, string content) =>
            Put("INSERT OR REPLACE INTO comments (id, task_id, author_id, created_at, json) VALUES ($id, $task, $author, $at, $json)",
                ("$id", id), ("$task", train), ("$author", author),
                ("$at", DateTime.UtcNow.AddMinutes(-minutesAgo).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")),
                ("$json", JsonSerializer.Serialize(new
                {
                    id, taskId = train, authorId = author, author = people[author], content, type = "MARKDOWN",
                    createdAt = DateTime.UtcNow.AddMinutes(-minutesAgo).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
                })));
        Comment("c1", "ai-agent-astrid", 23,
            "Palace first, then lunch in the old town. Shall I add both?");

        var said = 0;
        var messages = new Dictionary<string, List<object>>();
        void Say(string list, string who, int minutesAgo, string content)
        {
            var id = $"m{++said}";
            var at = DateTime.UtcNow.AddMinutes(-minutesAgo).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
            var row = new { id, channelId = "c-" + list, authorId = who, author = people[who], content, createdAt = at };
            messages.TryAdd(list, []);
            messages[list].Add(row);
            Put("INSERT OR REPLACE INTO chat_messages (id, channel_id, author_id, created_at, json) VALUES ($id, $channel, $who, $at, $json)",
                ("$id", id), ("$channel", "c-" + list), ("$who", who), ("$at", at),
                ("$json", JsonSerializer.Serialize(row)));
        }
        foreach (var list in new[] { "lisbon", "family", "fitness" })
        {
            Put("INSERT OR REPLACE INTO chat_channels (id, list_id, json) VALUES ($id, $list, $json)",
                ("$id", "c-" + list), ("$list", list),
                ("$json", JsonSerializer.Serialize(new { id = "c-" + list, listId = list })));
        }
        Say("lisbon", "u-ana", 58, "I found a lovely place for Saturday dinner!");
        Say("lisbon", Me, 55, "Perfect. Can you book it for eight?");
        Say("lisbon", "u-ana", 54, "Done. Marcus, are you driving?");
        Say("lisbon", "u-marcus", 41, "Yes, and Ana is on music.");
        Say("family", "u-marcus", 95, "Shall we do the picnic by the lake again?");
        Say("family", Me, 90, "Yes please. I'll bring the blankets.");
        Say("family", "u-ana", 72, "And I'm choosing the film on Friday.");
        Say("fitness", Me, 34, "What should I do on a rest day?");
        Say("fitness", "ai-agent-astrid", 33, "An easy walk and some stretching. Shall I add a 20-minute stretch for Sunday?");

        transaction.Commit();

        foreach (var (list, page) in messages)
        {
            server.RouteAnyQuery($"/api/v1/chat/channels/c-{list}/messages",
                JsonSerializer.Serialize(new { messages = page, hasMore = false }));
        }
        var now = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
        server
            .Route("/api/v1/users/me", JsonSerializer.Serialize(new { user = people[Me] }))
            .Route($"/api/v1/users/{Me}/profile",
                JsonSerializer.Serialize(new { user = people[Me], stats = new { completed = 128, inspired = 17, supported = 24 } }))
            .Route("/api/v1/users/me/settings", "{}")
            .Route("/api/v1/users/me/smart-tasks", "{}")
            .RouteAnyQuery("/api/v1/chat/computer", "{}")
            .Route("/api/v1/features", """{"features":{}}""")
            .RouteAnyQuery("/api/v1/projects", """{"projects":[]}""")
            .RouteAnyQuery("/api/v1/lists", JsonSerializer.Serialize(new { lists, serverTime = now }))
            .RouteAnyQuery("/api/v1/tasks", JsonSerializer.Serialize(new { tasks, serverTime = now }));
    }

    /// <summary>What Windows shows of the window: without the invisible border it is resized by, or the thin line
    /// around it, which comes out black.</summary>
    private static Rectangle Shown(IntPtr window)
    {
        Marshal.ThrowExceptionForHR(DwmGetWindowAttribute(window, 9, out var bounds, Marshal.SizeOf<Bounds>()));
        return Rectangle.FromLTRB(bounds.Left + 2, bounds.Top + 2, bounds.Right - 2, bounds.Bottom - 2);
    }

    private static void Resize(IntPtr window)
    {
        SetWindowPos(window, IntPtr.Zero, 0, 0, Width, Height, 0x0014);
        Thread.Sleep(500);
        var shown = Shown(window);
        SetWindowPos(window, IntPtr.Zero, 0, 0, Width + Width - shown.Width, Height + Height - shown.Height, 0x0014);
    }

    private static string Save(IntPtr window, string path)
    {
        using var capture = Capture.Window(window);
        Assert.False(capture.IsBlank(), "the window drew nothing: the PC may be locked");
        var whole = capture.SavePng(Path.ChangeExtension(path, ".whole.png"));
        var shown = Shown(window);
        using (var from = new Bitmap(whole))
        using (var cropped = from.Clone(
            new Rectangle(shown.Left - capture.Left, shown.Top - capture.Top, shown.Width, shown.Height),
            PixelFormat.Format24bppRgb))
        {
            cropped.Save(path, ImageFormat.Png);
        }
        File.Delete(whole);
        return $"{path} {shown.Width}x{shown.Height}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr window, int attribute, out Bounds value, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(
        IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
