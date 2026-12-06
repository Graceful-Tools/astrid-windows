using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The list's settings are drawn from the core's one layout (task 79a79fa2, astrid-core ADEV-528).
/// </summary>
/// <remarks>
/// The flyout laid out its own three tabs — List, Members, Admin — while iOS and web each laid out
/// theirs. The order and the gates are <c>astrid_rules::rows::list_settings</c>, locked by
/// <c>contracts/fixtures/list-settings.json</c>; these go through the real door, so a pin that moves
/// a tab fails here rather than in a flyout somebody is looking at.
/// </remarks>
public class ListSettingsLayoutTests
{
    private static ListSettingsInput Editor() => new()
    {
        InProject = true,
        HasBoard = true,
        CanEditSettings = true,
    };

    [Fact]
    public void An_editor_s_tabs_are_the_core_s_with_project_and_agents_last_task_79a79fa2()
    {
        var layout = AstridClient.ListSettings(Editor());

        Assert.Equal(
            ["members", "insights", "admin", "projectAgents"],
            layout.Tabs.Select(tab => tab.Id));
        Assert.Equal(
            ["list_settings.tab.members", "list_settings.tab.insights", "list_settings.tab.admin",
             "list_settings.tab.project_agents"],
            layout.Tabs.Select(tab => tab.TitleKey));
    }

    [Fact]
    public void A_reader_sees_members_and_insights_only_task_79a79fa2()
    {
        var layout = AstridClient.ListSettings(Editor() with { CanEditSettings = false });

        Assert.Equal(["members", "insights"], layout.Tabs.Select(tab => tab.Id));
    }

    [Fact]
    public void Board_columns_need_a_board_task_79a79fa2()
    {
        var withBoard = AstridClient.ListSettings(Editor());
        var projectAgents = withBoard.Tabs.Single(tab => tab.Id == "projectAgents");
        Assert.Equal(
            ["project", "boardColumns", "boardRows", "goals", "connectedServices", "ideas", "aiAgent",
             "agentPolicy"],
            projectAgents.Sections.Select(section => section.Id));
        Assert.Equal(
            ["add", "rename", "reorder", "remove"],
            projectAgents.Sections[1].Rows[0].Operations);

        var noProject = AstridClient.ListSettings(Editor() with { InProject = false });
        Assert.Equal(
            ["project", "goals", "aiAgent", "agentPolicy"],
            noProject.Tabs.Single(tab => tab.Id == "projectAgents").Sections.Select(s => s.Id));
    }

    [Fact]
    public void Admin_sections_come_in_the_core_s_order_task_79a79fa2()
    {
        var admin = AstridClient.ListSettings(Editor()).Tabs.Single(tab => tab.Id == "admin");

        Assert.Equal(
            ["nameAndDescription", "appearance", "defaultTaskSettings", "externalSync",
             "recentlyCompleted", "listId", "dangerZone"],
            admin.Sections.Select(section => section.Id));
        Assert.Equal("list_settings.section.danger_zone", admin.Sections[^1].TitleKey);
        Assert.Equal("destructiveAction", admin.Sections[^1].Rows[0].Kind);
    }

    /// <summary>
    /// The view model draws the core's tabs and sections in the core's order, leaving out only the
    /// sections this shell has no editor for yet, and a tab with nothing left in it.
    /// </summary>
    [Fact]
    public void The_view_model_draws_the_core_s_order_minus_what_it_cannot_draw_task_79a79fa2()
    {
        var drawn = ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor()));

        Assert.Equal(
            ["members", "insights", "admin", "projectAgents"],
            drawn.Select(tab => tab.Id));
        Assert.Equal(
            ["nameAndDescription", "appearance", "defaultTaskSettings", "externalSync",
             "recentlyCompleted", "listId", "dangerZone"],
            drawn.Single(tab => tab.Id == "admin").Sections.Select(section => section.Id));
        Assert.Equal(
            ["project", "boardColumns", "boardRows", "goals", "connectedServices", "ideas", "aiAgent",
             "agentPolicy"],
            drawn.Single(tab => tab.Id == "projectAgents").Sections.Select(section => section.Id));
    }

    /// <summary>
    /// "How ideas are judged" is drawn now that the core's catalog has its words (task e45ff066):
    /// inside a project only, after connected services, as the core lays it out.
    /// </summary>
    [Fact]
    public void How_ideas_are_judged_is_drawn_inside_a_project_task_e45ff066()
    {
        Assert.Contains("ideas", ListSettingsViewModel.DrawnSections);

        var ideas = ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor()))
            .SelectMany(tab => tab.Sections)
            .Single(section => section.Id == "ideas");
        Assert.Equal("list_settings.section.ideas", ideas.TitleKey);

        Assert.DoesNotContain(
            ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor() with { InProject = false, HasBoard = false }))
                .SelectMany(tab => tab.Sections),
            section => section.Id == "ideas");
    }

    /// <summary>
    /// Connected services are drawn inside a project only (task 39457485): they read the project's
    /// connectors. The core lays out one editor offering connect, test and remove.
    /// </summary>
    [Fact]
    public void Connected_services_are_drawn_only_inside_a_project_task_39457485()
    {
        Assert.Contains("connectedServices", ListSettingsViewModel.DrawnSections);

        var services = ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor()))
            .SelectMany(tab => tab.Sections)
            .Single(section => section.Id == "connectedServices");
        Assert.Equal("list_settings.section.connected_services", services.TitleKey);
        Assert.Equal(["connect", "test", "remove"], Assert.Single(services.Rows).Operations);

        Assert.DoesNotContain(
            ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor() with { InProject = false, HasBoard = false }))
                .SelectMany(tab => tab.Sections),
            section => section.Id == "connectedServices");
    }

    /// <summary>
    /// Goals and guardrails are drawn whether or not the list is in a project (task a2174b80): on a
    /// list in none, the first goal saved makes the project (web ADEV-476). The core lays out a
    /// goals editor and a guardrails editor, each with add and remove.
    /// </summary>
    [Fact]
    public void Goals_are_drawn_with_or_without_a_project_task_a2174b80()
    {
        Assert.Contains("goals", ListSettingsViewModel.DrawnSections);
        foreach (var input in new[] { Editor(), Editor() with { InProject = false, HasBoard = false } })
        {
            var goals = ListSettingsViewModel.Drawable(AstridClient.ListSettings(input))
                .SelectMany(tab => tab.Sections)
                .Single(section => section.Id == "goals");
            Assert.Equal("list_settings.section.goals", goals.TitleKey);
            Assert.Equal(["goals", "guardrails"], goals.Rows.Select(row => row.Id));
            Assert.All(goals.Rows, row => Assert.Equal(["add", "remove"], row.Operations));
        }
    }

    /// <summary>
    /// The board rows editor is drawn right after the board columns, and like them only when there
    /// is a board (task 44e3c6b7): a swimlane is a list, so it offers add, reorder and remove.
    /// </summary>
    [Fact]
    public void Board_rows_are_drawn_after_board_columns_and_only_on_a_board_task_44e3c6b7()
    {
        Assert.Contains("boardRows", ListSettingsViewModel.DrawnSections);
        var project = ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor()))
            .Single(tab => tab.Id == "projectAgents")
            .Sections;
        var rows = project.Single(section => section.Id == "boardRows");
        Assert.Equal("list_settings.section.board_rows", rows.TitleKey);
        Assert.Equal(["add", "reorder", "remove"], rows.Rows.Single().Operations);
        Assert.Equal("boardColumns", project[project.ToList().IndexOf(rows) - 1].Id);

        var noBoard = ListSettingsViewModel.Drawable(
            AstridClient.ListSettings(Editor() with { InProject = false, HasBoard = false }));
        Assert.DoesNotContain(noBoard.SelectMany(tab => tab.Sections), s => s.Id == "boardRows");
    }

    /// <summary>
    /// The list id is drawn, between External sync and the danger zone where the core puts it
    /// (task 2f92f769): a value somebody pastes into an agent's config or a support message.
    /// </summary>
    [Fact]
    public void The_list_id_section_is_drawn_where_the_core_puts_it_task_2f92f769()
    {
        Assert.Contains("listId", ListSettingsViewModel.DrawnSections);
        var admin = ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor()))
            .Single(tab => tab.Id == "admin")
            .Sections;

        var listId = admin.Single(section => section.Id == "listId");
        Assert.Equal("list_settings.section.list_id", listId.TitleKey);
        Assert.Equal("copyValue", listId.Rows.Single().Kind);
        Assert.Equal("dangerZone", admin[admin.ToList().IndexOf(listId) + 1].Id);
    }

    /// <summary>
    /// The Recently completed window picker is drawn, after External sync where the core puts it,
    /// and only for an editor (task abacbc78): web returns no picker without canEditSettings.
    /// </summary>
    [Fact]
    public void Recently_completed_is_drawn_for_an_editor_only_task_abacbc78()
    {
        Assert.Contains("recentlyCompleted", ListSettingsViewModel.DrawnSections);
        var admin = ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor()))
            .Single(tab => tab.Id == "admin")
            .Sections;
        var section = admin.Single(s => s.Id == "recentlyCompleted");
        Assert.Equal("list_settings.section.recently_completed", section.TitleKey);
        Assert.Equal("externalSync", admin[admin.ToList().IndexOf(section) - 1].Id);

        var reader = ListSettingsViewModel.Drawable(
            AstridClient.ListSettings(Editor() with { CanEditSettings = false }));
        Assert.DoesNotContain(reader.SelectMany(tab => tab.Sections), s => s.Id == "recentlyCompleted");
    }

    /// <summary>
    /// The flyout has a panel for every section the view model says it draws, and no other — a
    /// section listed without a panel would be a title over nothing; a panel not listed, a section
    /// the core lays out that never shows.
    /// </summary>
    [Fact]
    public void The_flyout_has_a_panel_for_exactly_the_drawn_sections_task_79a79fa2()
    {
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var flyout = System.Xml.Linq.XDocument.Load(Path.Combine(
            LocalisationTests.AppDirectory(), "Views", "ListSettingsFlyout.xaml")).Root!;
        var parking = flyout.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "Parking");
        var tags = parking.Elements()
            .Select(e => (string?)e.Attribute("Tag"))
            .OfType<string>()
            .Order(StringComparer.Ordinal);

        Assert.Equal(ListSettingsViewModel.DrawnSections.Order(StringComparer.Ordinal), tags);
    }

    /// <summary>
    /// The aiAgent section's pickers are the core's model and repository rows, labelled with the
    /// row's catalog key (task 995db69f). The picker web calls "model for this list" chooses
    /// <c>defaultAgentId</c>, and it was already here, but labelled "Agent" by a hand-written
    /// header the core's layout never names.
    /// </summary>
    [Fact]
    public void The_ai_agent_pickers_are_labelled_from_the_core_s_rows_task_995db69f()
    {
        var aiAgent = ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor()))
            .SelectMany(tab => tab.Sections)
            .Single(section => section.Id == "aiAgent");
        Assert.Equal(["model", "repository"], aiAgent.Rows.Select(row => row.Id));
        Assert.All(aiAgent.Rows, row => Assert.Equal("picker", row.Kind));

        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var views = Path.Combine(LocalisationTests.AppDirectory(), "Views");
        var panel = System.Xml.Linq.XDocument.Load(Path.Combine(views, "ListSettingsFlyout.xaml")).Root!
            .Descendants().Single(e => (string?)e.Attribute(x + "Name") == "AgentPanel");
        var pickers = panel.Descendants().Where(e => e.Name.LocalName == "ComboBox").ToList();
        Assert.Equal(["ModelBox", "RepositoryBox"], pickers.Select(e => (string?)e.Attribute(x + "Name")));
        Assert.All(pickers, picker =>
        {
            Assert.Null(picker.Attribute("Header"));
            Assert.Null(picker.Attribute(x + "Uid"));
        });

        var codeBehind = File.ReadAllText(Path.Combine(views, "ListSettingsFlyout.xaml.cs"));
        Assert.All(aiAgent.Rows, row => Assert.Contains($"Strings.Get(\"{row.TitleKey}\")", codeBehind));
    }

    /// <summary>
    /// Agent policy is drawn (task 995db69f): the core lays it out on Project &amp; Agents, after
    /// the aiAgent section, in a project or not, since a list in none has its own layer.
    /// </summary>
    [Fact]
    public void Agent_policy_is_drawn_after_the_ai_agent_section_task_995db69f()
    {
        Assert.Contains("agentPolicy", ListSettingsViewModel.DrawnSections);
        foreach (var inProject in new[] { true, false })
        {
            var sections = ListSettingsViewModel.Drawable(
                    AstridClient.ListSettings(Editor() with { InProject = inProject, HasBoard = inProject }))
                .Single(tab => tab.Id == "projectAgents").Sections.Select(section => section.Id).ToList();
            Assert.Equal("agentPolicy", sections[^1]);
            Assert.Equal("aiAgent", sections[^2]);
        }
    }

    /// <summary>
    /// The project section is drawn first on Project &amp; Agents (task 1b37ff8d): in a project its
    /// picker, board toggle and key; in none, Create a project in their place. Every row's label is
    /// its catalog key, used in the code-behind.
    /// </summary>
    [Fact]
    public void The_project_section_is_drawn_first_with_the_cores_rows_task_1b37ff8d()
    {
        Assert.Contains("project", ListSettingsViewModel.DrawnSections);
        var inProject = ListSettingsViewModel.Drawable(AstridClient.ListSettings(Editor()))
            .Single(tab => tab.Id == "projectAgents").Sections;
        Assert.Equal("project", inProject[0].Id);
        Assert.Equal(["project", "board", "projectKey"], inProject[0].Rows.Select(row => row.Id));

        var loose = ListSettingsViewModel.Drawable(
                AstridClient.ListSettings(Editor() with { InProject = false, HasBoard = false }))
            .Single(tab => tab.Id == "projectAgents").Sections[0];
        Assert.Equal(["createProject"], loose.Rows.Select(row => row.Id));

        var codeBehind = File.ReadAllText(Path.Combine(
            LocalisationTests.AppDirectory(), "Views", "ListSettingsFlyout.xaml.cs"));
        Assert.All(inProject[0].Rows.Concat(loose.Rows),
            row => Assert.Contains($"Strings.Get(\"{row.TitleKey}\")", codeBehind));
    }

    // That every title has a word is crates/astrid-ffi/tests/copy_catalog_contract.rs's question:
    // it reads the resw and Strings.cs against the core's whole catalog, which this project cannot.
}
