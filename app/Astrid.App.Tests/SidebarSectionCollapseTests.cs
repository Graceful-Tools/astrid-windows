using Astrid.App.ViewModels;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The two public sidebar sections hide and show, and this device remembers which are hidden
/// (task b1e3c144, core D79).
/// </summary>
/// <remarks>
/// D79 keeps the state in the shell: per device, never synced, and never seen by the core. So these
/// go through <see cref="DevicePreferences"/>, beside the sidebar's and the messages pane's flags.
/// </remarks>
public sealed class SidebarSectionCollapseTests : IDisposable
{
    private const string SharedKey = "astrid.sidebarSectionHidden.publicSharedLists";
    private const string PublicKey = "astrid.sidebarSectionHidden.publicLists";

    private readonly string _directory =
        Directory.CreateTempSubdirectory("astrid-section-collapse-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static object Section(params string[] names) => new
    {
        lists = names.Select(name => new { id = "p-" + name, name, privacy = "PUBLIC" }).ToArray(),
        total = 3,
        seeAll = true,
    };

    private static FakeCore Core() => new FakeCore().AnswerOk("sidebar", new
    {
        favorites = Array.Empty<object>(),
        lists = Array.Empty<object>(),
        publicSharedLists = Section("Book club", "Garden"),
        publicLists = Section("Packing"),
    });

    private async Task<SidebarViewModel> Launch()
    {
        var sidebar = new SidebarViewModel(Core(), DevicePreferences.Open(_directory));
        await sidebar.LoadAsync();
        return sidebar;
    }

    /// <summary>Both are shown on a device that has not said otherwise, and nothing is written.</summary>
    [Fact]
    public async Task Both_sections_start_shown_task_b1e3c144()
    {
        var sidebar = await Launch();

        Assert.True(sidebar.PublicSharedListsExpanded);
        Assert.True(sidebar.PublicListsExpanded);
        Assert.True(sidebar.PublicSharedListsSeeAll);
        Assert.True(sidebar.PublicListsSeeAll);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    /// <summary>
    /// Hiding takes the rows and "See all" away and leaves the heading, for that section only.
    /// </summary>
    [Theory]
    [InlineData(SidebarViewModel.PublicSharedSection)]
    [InlineData(SidebarViewModel.PublicSection)]
    public async Task Hiding_a_section_keeps_its_heading_task_b1e3c144(string section)
    {
        var sidebar = await Launch();
        var raised = new List<string?>();
        sidebar.PropertyChanged += (_, args) => raised.Add(args.PropertyName);
        var shared = section == SidebarViewModel.PublicSharedSection;

        sidebar.ToggleSection(section);

        Assert.True(sidebar.ShowsPublicSharedLists, "the heading stays");
        Assert.True(sidebar.ShowsPublicLists, "the heading stays");
        Assert.Equal(!shared, sidebar.PublicSharedListsExpanded);
        Assert.Equal(!shared, sidebar.PublicSharedListsSeeAll);
        Assert.Equal(shared, sidebar.PublicListsExpanded);
        Assert.Equal(shared, sidebar.PublicListsSeeAll);
        Assert.Contains(shared ? nameof(sidebar.PublicSharedListsExpanded) : nameof(sidebar.PublicListsExpanded), raised);
        Assert.Contains(shared ? nameof(sidebar.PublicSharedListsSeeAll) : nameof(sidebar.PublicListsSeeAll), raised);
    }

    /// <summary>The chevron is the project rows' own: right when hidden, down when shown.</summary>
    [Fact]
    public async Task The_chevron_points_right_when_hidden_task_b1e3c144()
    {
        var sidebar = await Launch();
        Assert.Equal("\uE70D", sidebar.PublicSharedListsChevron);

        sidebar.ToggleSection(SidebarViewModel.PublicSharedSection);

        Assert.Equal("\uE76C", sidebar.PublicSharedListsChevron);
        Assert.Equal("\uE70D", sidebar.PublicListsChevron);
    }

    /// <summary>A hidden section is still hidden after a restart and after a sync reloads it.</summary>
    [Fact]
    public async Task A_hidden_section_survives_a_restart_task_b1e3c144()
    {
        (await Launch()).ToggleSection(SidebarViewModel.PublicSharedSection);

        var next = await Launch();
        Assert.False(next.PublicSharedListsExpanded);
        Assert.True(next.PublicListsExpanded);

        await next.LoadAsync();
        Assert.False(next.PublicSharedListsExpanded);
    }

    /// <summary>Only "hidden" is remembered (D79 §5): showing a section clears its flag.</summary>
    [Fact]
    public async Task Showing_a_section_forgets_the_flag_task_b1e3c144()
    {
        var sidebar = await Launch();
        sidebar.ToggleSection(SidebarViewModel.PublicSharedSection);
        sidebar.ToggleSection(SidebarViewModel.PublicSection);
        var file = Assert.Single(Directory.GetFiles(_directory));
        Assert.Contains(SharedKey, File.ReadAllText(file));
        Assert.Contains(PublicKey, File.ReadAllText(file));

        sidebar.ToggleSection(SidebarViewModel.PublicSharedSection);

        Assert.True(sidebar.PublicSharedListsExpanded);
        Assert.True(sidebar.PublicSharedListsSeeAll);
        Assert.DoesNotContain(SharedKey, File.ReadAllText(file));
        Assert.True((await Launch()).PublicSharedListsExpanded);
    }

    /// <summary>The shell hands the sidebar the same device memory its panes use.</summary>
    [Fact]
    public void The_shell_gives_the_sidebar_its_device_memory_task_b1e3c144()
    {
        var device = DevicePreferences.Open(_directory);
        device.SetFlag(PublicKey, true);

        using var shell = new ShellViewModel(
            new FakeCore().AnswerOk("isSignedIn", new { signedIn = true, waitingForCallback = false }),
            work => work().GetAwaiter().GetResult(), device);

        Assert.False(shell.Sidebar.PublicListsExpanded);
        Assert.True(shell.Sidebar.PublicSharedListsExpanded);
    }
}
