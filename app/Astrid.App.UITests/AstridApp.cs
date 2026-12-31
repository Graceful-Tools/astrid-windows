using System.IO;
using System.Threading;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace Astrid.App.UITests;

/// <summary>
/// The app under test: launched into a data directory of its own, and driven through the
/// accessibility tree.
/// </summary>
/// <remarks>
/// <para>
/// <c>ASTRID_DATA_DIR</c> points the cache and the credential at a temporary folder, so a test run
/// cannot touch the account of whoever is running it. The session written there is not a real one —
/// nothing here talks to a server — which is exactly right for a smoke test: the app is offline,
/// every write goes to the Outbox, and what is being checked is that the shell, the boundary and
/// the core work together at all.
/// </para>
/// <para>
/// Everything is found by its automation name, which is the same name a screen reader reads. A
/// control these tests cannot reach is a control somebody using Narrator cannot reach either.
/// </para>
/// </remarks>
public sealed class AstridApp : IDisposable
{
    private Process _process;

    private AstridApp(Process process, string dataDirectory, AutomationElement window)
    {
        _process = process;
        DataDirectory = dataDirectory;
        Window = window;
    }

    public string DataDirectory { get; }

    public AutomationElement Window { get; private set; }

    /// <summary>Where the crash log would be, if the app wrote one.</summary>
    /// <remarks>
    /// Only an unhandled exception writes this, so its existence alone is the assertion. Ordinary
    /// warnings go to <see cref="LogPath"/> — they shared this file until task 46c3fdfd, and two of
    /// them fire on every launch on a machine with another Astrid installed, which made the whole
    /// suite unpassable.
    /// </remarks>
    public string CrashLogPath => Path.Combine(DataDirectory, "crash.log");

    /// <summary>The app's general log: everything it noted, crashes included.</summary>
    public string LogPath => Path.Combine(DataDirectory, "astrid.log");

    /// <summary>Launch the app with an empty cache, signed in or signed out.</summary>
    /// <param name="signedIn">Whether a session is written first.</param>
    /// <param name="language">
    /// A BCP-47 tag for the app's words, or null for the machine's own. Set through the app's
    /// <c>ASTRID_LANGUAGE</c> hook, so the machine's display language is left alone (task
    /// b9dd4a25). The x:Uid chrome follows Windows regardless — see <c>App.PrepareResources</c>.
    /// </param>
    /// <param name="seed">
    /// Rows to put in the cache before the app draws — for what an offline app cannot make for
    /// itself, such as a list that has a board. Runs against the cache file after a first start has
    /// created it, so the schema is the core's own and never a copy kept here.
    /// </param>
    /// <param name="server">
    /// A stub server for the surfaces that cannot be drawn without one (task 68b00422). The app
    /// is pointed at it through <c>ASTRID_SERVER_URL</c>, which accepts http on loopback and
    /// nothing else — so no production rule is relaxed to make this work. Null is the ordinary
    /// case: most of the app is a projection over the cache and needs no server at all.
    /// </param>
    public static AstridApp Launch(bool signedIn, string? language = null,
        Action<string>? seed = null, StubServer? server = null)
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "astrid-uitests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(directory);
        if (signedIn)
        {
            WriteSession(directory);
        }

        if (seed is not null)
        {
            // The first start is only for the cache file: the core opens it and runs its
            // migrations, which is the one way the schema exists on disk.
            var (first, _) = Start(directory, language, server);
            first.Kill();
            first.WaitForExit(5000);
            first.Dispose();
            seed(CacheFile(directory));
        }

        var (process, window) = Start(directory, language, server);
        // The first paint is a cache read, but the window appears before it lands.
        Thread.Sleep(1500);
        var app = new AstridApp(process, directory, window);

        // Every launch here is a first run in a fresh data directory, so the tour is up. A person
        // presses "Got it" before doing anything else, and a test that reached past it would be
        // testing something nobody sees.
        if (app.Find("Got it", 1500) is not null)
        {
            app.Invoke("Got it");
        }
        return app;
    }

    /// <summary>
    /// Close the app and start it again on the same data, for what has to outlive a start
    /// (task feec1551). A stopped <paramref name="server"/> is a start with no connection; it still
    /// has to be named, because the cache file is the server's.
    /// </summary>
    public void Restart(StubServer? server = null)
    {
        _process.Kill();
        _process.WaitForExit(5000);
        _process.Dispose();
        (_process, Window) = Start(DataDirectory, null, server);
        Thread.Sleep(1500);
    }

    /// <summary>
    /// The cache file the app actually made.
    /// </summary>
    /// <remarks>
    /// NOT hardcoded as <c>astrid.db</c> any more. A chosen server gets a cache of its own —
    /// <c>astrid-&lt;host&gt;-&lt;port&gt;.db</c>, so two servers' accounts can never share one
    /// (<c>ServerSelection.CacheFileName</c>) — so with a stub server the seed would have written
    /// a file the app never opens, and every seeded row would have gone silently missing.
    /// Reading back what the first start left is the one answer that cannot drift from that rule.
    /// </remarks>
    private static string CacheFile(string directory)
    {
        var made = Directory.GetFiles(directory, "*.db");
        return made.Length == 1
            ? made[0]
            : throw new InvalidOperationException(
                $"expected one cache file in {directory}, found {made.Length}: " +
                string.Join(", ", made.Select(Path.GetFileName)));
    }

    private static (Process Process, AutomationElement Window) Start(string directory,
        string? language, StubServer? server = null)
    {
        var start = new ProcessStartInfo(ExecutablePath()) { UseShellExecute = false };
        start.Environment["ASTRID_DATA_DIR"] = directory;
        if (server is not null)
        {
            start.Environment["ASTRID_SERVER_URL"] = server.Origin;
        }
        if (language is not null)
        {
            start.Environment["ASTRID_LANGUAGE"] = language;
        }
        var process = Process.Start(start)
            ?? throw new InvalidOperationException("the app did not start");

        var window = WaitForWindow(process.Id)
            ?? throw new InvalidOperationException("the app started but never showed a window");
        return (process, window);
    }

    /// <summary>
    /// Bring the app in front and make it the active window, for the tests that use a real mouse.
    /// </summary>
    /// <remarks>
    /// UI Automation reaches an occluded, inactive window perfectly well; a pointer does not. So
    /// anything driven by <see cref="Native.Click"/> or <see cref="Native.Drag"/> has to ask for
    /// this first, and has to fail loudly when it cannot get it — otherwise the click lands in
    /// another window and the test reports whatever it was checking as broken (task f850514f).
    /// </remarks>
    public void Activate()
    {
        if (!TryActivate())
        {
            var handle = new IntPtr(Window.Current.NativeWindowHandle);
            throw new InvalidOperationException(
                $"could not bring the app to the front: its window is {handle} and in front is " +
                $"{Native.Describe(Native.Foreground())}. A real mouse cannot reach a window that " +
                "is not there, so anything this test went on to check would be a false failure. " +
                "A locked session is the usual reason, and it cannot be worked around: unlock the " +
                "machine and run these again. See docs/TESTING.md.");
        }
    }

    /// <summary>
    /// Try to bring the app in front, for the places where a real click is a nicety rather than
    /// the thing being tested.
    /// </summary>
    /// <remarks>
    /// Light-dismissing a flyout is the case: if the click does not land, the next <c>Find</c> simply
    /// looks past the flyout, and failing the test over it would lose the coverage those tests do
    /// give on a machine where no window can be activated at all.
    /// </remarks>
    public bool TryActivate()
    {
        var handle = new IntPtr(Window.Current.NativeWindowHandle);
        if (!Native.BringToForeground(handle))
        {
            return false;
        }
        // The activation itself is a layout pass and a focus change; the first pointer message
        // after it is the one that gets eaten if it arrives too early.
        Thread.Sleep(300);
        return true;
    }

    /// <summary>Find one element by the name a screen reader would read.</summary>
    public AutomationElement? Find(string name, int timeoutMilliseconds = 4000)
    {
        var condition = new PropertyCondition(AutomationElement.NameProperty, name);
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        do
        {
            var found = Window.FindFirst(TreeScope.Descendants, condition);
            if (found is not null)
            {
                return found;
            }
            Thread.Sleep(200);
        }
        while (DateTime.UtcNow < deadline);
        return null;
    }

    /// <summary>
    /// Find one element by its <c>AutomationId</c> — for a control whose name is ambiguous.
    /// </summary>
    /// <remarks>
    /// Polls, for the same reason <see cref="Find"/> does: a tree that has not settled answers an
    /// immediate query with nothing at all rather than with a partial list, which reads as "the
    /// control is not there" (task e785bbf3). An id is also stable across languages, where a name
    /// is not.
    /// </remarks>
    public AutomationElement? FindById(string automationId, int timeoutMilliseconds = 4000)
    {
        var condition = new PropertyCondition(
            AutomationElement.AutomationIdProperty, automationId);
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        do
        {
            var found = Window.FindFirst(TreeScope.Descendants, condition);
            if (found is not null)
            {
                return found;
            }
            Thread.Sleep(200);
        }
        while (DateTime.UtcNow < deadline);
        return null;
    }

    public AutomationElement Require(string name) =>
        Find(name)
        // With what IS on screen: a missing control is nearly always the app showing a different
        // screen than the test expected, and the names say which.
        ?? throw new InvalidOperationException(
            $"no element named '{name}' on screen. Saw: {string.Join(", ", Names())}");

    /// <summary>Press a button.</summary>
    public void Invoke(string name)
    {
        var pattern = (InvokePattern)Require(name).GetCurrentPattern(InvokePattern.Pattern);
        pattern.Invoke();
        Thread.Sleep(600);
    }

    /// <summary>Press a control by its <c>AutomationId</c> (task e785bbf3).</summary>
    /// <remarks>
    /// For the two buttons both called "Add": <see cref="Invoke"/> takes the first match in TREE
    /// ORDER, so which one it pressed was an accident of layout, and the name it matches is not
    /// "Add" in every language.
    /// </remarks>
    public void InvokeById(string automationId)
    {
        var element = FindById(automationId)
            ?? throw new InvalidOperationException(
                $"no control with AutomationId '{automationId}' on screen. Saw: "
                + string.Join(", ", Names()));
        var pattern = (InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern);
        pattern.Invoke();
        Thread.Sleep(600);
    }

    /// <summary>Flip a toggle button, which has no Invoke — it is on or off.</summary>
    public void Toggle(string name)
    {
        var pattern = (TogglePattern)Require(name).GetCurrentPattern(TogglePattern.Pattern);
        pattern.Toggle();
        Thread.Sleep(800);
    }

    /// <summary>Open an expander, which has neither Invoke nor Toggle — it expands (task fdd8ef7f).</summary>
    public void Expand(string name)
    {
        var pattern = (ExpandCollapsePattern)Require(name).GetCurrentPattern(ExpandCollapsePattern.Pattern);
        pattern.Expand();
        Thread.Sleep(600);
    }

    /// <summary>Choose a tab, which is selected rather than pressed (task 83ca5cd9).</summary>
    /// <remarks>
    /// Matched on the name AND on offering selection, because a tab's word is short — "List" —
    /// and the first element in tree order with that name is not necessarily the tab.
    /// </remarks>
    public void Select(string name)
    {
        var tab = Window.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.NameProperty, name))
            .Cast<AutomationElement>()
            .FirstOrDefault(element => element.GetSupportedPatterns().Contains(SelectionItemPattern.Pattern))
            ?? throw new InvalidOperationException(
                $"no selectable element named '{name}' on screen. Saw: {string.Join(", ", Names())}");
        ((SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(600);
    }

    /// <summary>Type into a box, replacing what is there.</summary>
    public void Type(string name, string text)
    {
        var element = Require(name);
        var pattern = (ValuePattern)element.GetCurrentPattern(ValuePattern.Pattern);
        pattern.SetValue(text);
        Thread.Sleep(200);
    }

    /// <summary>
    /// Type into a box found by its <c>AutomationId</c>: for a box whose name is its prompt, which
    /// the core chooses and which changes with the window (task 1c84c554).
    /// </summary>
    public void TypeById(string automationId, string text)
    {
        var element = FindById(automationId)
            ?? throw new InvalidOperationException(
                $"no control with AutomationId '{automationId}' on screen. Saw: "
                + string.Join(", ", Names()));
        var pattern = (ValuePattern)element.GetCurrentPattern(ValuePattern.Pattern);
        pattern.SetValue(text);
        Thread.Sleep(200);
    }

    /// <summary>Every name on screen. What a failure message should show.</summary>
    public IReadOnlyList<string> Names() =>
        Window.FindAll(TreeScope.Descendants, Condition.TrueCondition)
            .Cast<AutomationElement>()
            .Select(element => element.Current.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToList();

    /// <summary>Wait until something with this name is on screen.</summary>
    public bool Sees(string name, int timeoutMilliseconds = 4000) =>
        Find(name, timeoutMilliseconds) is not null;

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill();
                _process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
        _process.Dispose();

        try
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // A file still held open by the process that just died. A temp folder is not worth
            // failing a test over.
        }
    }

    /// <summary>
    /// A stored session, so the app draws its shell rather than the sign-in screen.
    /// </summary>
    /// <remarks>
    /// Not a real one, and it does not have to be: the credential file only has to decrypt and
    /// carry a non-empty cookie for the app to consider itself signed in. Everything these tests
    /// then do is local, which is the point.
    /// </remarks>
    private static void WriteSession(string directory)
    {
        var plain = System.Text.Encoding.UTF8.GetBytes(
            """{"astrid.session-cookie":"ui-smoke-test-not-a-real-session"}""");
        var sealedBytes = System.Security.Cryptography.ProtectedData.Protect(
            plain, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
        File.WriteAllBytes(Path.Combine(directory, "astrid.credentials"), sealedBytes);
    }

    /// <summary>
    /// The built executable for this architecture.
    /// </summary>
    /// <remarks>
    /// Found by walking up to the repository root rather than by a relative path from the test
    /// binary, so the tests run the same from a solution build, a single-project build and the
    /// gate.
    /// </remarks>
    /// <summary>The executable these tests launch, for a test that needs to name it.</summary>
    public static string ExecutableUnderTest() => ExecutablePath();

    private static string ExecutablePath()
    {
        var overridden = Environment.GetEnvironmentVariable("ASTRID_APP_EXE");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return overridden;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "app")))
        {
            directory = directory.Parent;
        }
        if (directory is null)
        {
            throw new InvalidOperationException("could not find the repository root");
        }

        var runtime = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? "win-arm64"
            : "win-x64";
        var candidates = new[] { "Debug", "Release" }
            .Select(configuration => Path.Combine(
                directory.FullName,
                "app", "Astrid.App", "bin", configuration,
                "net10.0-windows10.0.19041.0", runtime, "Astrid.App.exe"))
            .Where(File.Exists)
            .ToList();

        return candidates.FirstOrDefault()
            ?? throw new InvalidOperationException(
                "Astrid.App.exe was not found — build the app before running the UI tests");
    }

    private static AutomationElement? WaitForWindow(int processId)
    {
        var condition = new PropertyCondition(AutomationElement.ProcessIdProperty, processId);
        for (var attempt = 0; attempt < 60; attempt++)
        {
            var window = AutomationElement.RootElement.FindFirst(TreeScope.Children, condition);
            if (window is not null)
            {
                return window;
            }
            Thread.Sleep(500);
        }
        return null;
    }
}
