using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// List settings' agent policy (task 995db69f): the core's <c>agentPolicy</c> section, the list's
/// own layer. Read with <c>getListOrchestrationPolicy</c>, written with
/// <c>setListOrchestrationPolicy</c> (astrid-core ADEV-593). What a preset sets the nine values to,
/// and which preset the effective values show, are the core's (<c>preset_of</c>,
/// <c>with_preset</c>); this side carries the answer and edits the list's override field by field.
/// </summary>
public sealed class AgentPolicyViewModelTests
{
    private static object Effective(string merge = "never", string additive = "never",
        string? assignTo = null, object? escalation = null) => new
    {
        routing = new { assignTo, agents = (string[]?)null },
        autonomy = new
        {
            merge, deploy = "never",
            migrate = new { additive, destructive = "never" },
            release = "never", spend = "never", promoteIdea = "never",
            experimentStart = "never", experimentStop = "never",
        },
        escalation = escalation ?? new { to = "listOwner" },
    };

    private static object Policy(object? list = null, string preset = "person", bool canEditList = true,
        string? projectId = "p1", object? effective = null, object? project = null,
        string projectPreset = "person", object? inherited = null, bool canEditProject = false) => new
    {
        listId = "l1",
        projectId,
        list,
        project,
        effective = effective ?? Effective(),
        preset,
        projectPreset,
        inherited = inherited ?? new { },
        engine = "core",
        canEdit = new { list = canEditList, project = canEditProject },
    };

    /// <summary>A project's policy after a save: what <c>setProjectOrchestrationPolicy</c> answers.</summary>
    private static object ProjectAnswer(object? project = null, string preset = "person") => new
    {
        projectId = "p1",
        project,
        effective = Effective(),
        preset,
        engine = "core",
        canEdit = true,
    };

    private static async Task<(AgentPolicyViewModel View, FakeCore Core)> Loaded(object policy)
    {
        var core = new FakeCore().AnswerOk("getListOrchestrationPolicy", policy);
        var view = new AgentPolicyViewModel(core);
        await view.LoadForListAsync("l1");
        return (view, core);
    }

    /// <summary>
    /// The nine actions are the core's, in its order (<c>AGENT_POLICY_ACTIONS</c>, locked against
    /// the pinned core by <c>agent_policy_contract.rs</c>). A field the list does not set shows the
    /// value it inherits; one it sets shows that value; the preset is the core's derived answer.
    /// </summary>
    [Fact]
    public async Task The_list_s_policy_draws_nine_actions_in_the_core_s_order_task_995db69f()
    {
        var (view, core) = await Loaded(Policy(
            list: new { autonomy = new { merge = "allowed" } },
            preset: "custom",
            effective: Effective(merge: "allowed")));

        Assert.Contains(core.Sent, json => json.Contains("\"getListOrchestrationPolicy\"") && json.Contains("\"l1\""));
        Assert.True(view.IsLoaded);
        Assert.True(view.CanEdit);
        Assert.Equal(
            ["merge", "deploy", "migrateAdditive", "migrateDestructive", "release", "spend",
             "promoteIdea", "experimentStart", "experimentStop"],
            view.Rows.Select(row => row.Id));
        Assert.Equal("list_settings.agent_policy.action.migrate_additive", view.Rows[2].LabelKey);

        var merge = view.Rows[0];
        Assert.Equal("allowed", merge.Selected.Value);
        Assert.Equal(
            [null, "allowed", "ask", "never"],
            merge.Choices.Select(choice => choice.Value));
        Assert.Equal("list_settings.agent_policy.follows_project", merge.Choices[0].TitleKey);

        var deploy = view.Rows[1];
        Assert.Null(deploy.Selected.Value);
        Assert.Equal("list_settings.agent_policy.inherit", deploy.Selected.TitleKey);
        Assert.Equal("list_settings.agent_policy.autonomy.never", deploy.Selected.ValueKey);

        Assert.Equal("custom", view.SelectedPreset?.Value);
        Assert.Equal(["person", "ask", "own", "custom"], view.PresetChoices.Select(choice => choice.Value));
    }

    /// <summary>Custom is shown only when it is the answer: it is not something to pick.</summary>
    [Fact]
    public async Task Custom_is_offered_only_when_the_core_says_so_task_995db69f()
    {
        var (view, _) = await Loaded(Policy(preset: "ask"));

        Assert.Equal(["person", "ask", "own"], view.PresetChoices.Select(choice => choice.Value));
        Assert.Equal("ask", view.SelectedPreset?.Value);
        Assert.Equal("list_settings.agent_policy.preset.ask", view.SelectedPreset?.TitleKey);
    }

    /// <summary>
    /// Changing one action writes the list's override with that field set and every other key as
    /// it was; <c>migrateAdditive</c> is <c>autonomy.migrate.additive</c> on the wire. Following
    /// the project again removes the field, and an override left empty is cleared (null).
    /// </summary>
    [Fact]
    public async Task An_action_writes_the_list_s_override_field_by_field_task_995db69f()
    {
        var (view, core) = await Loaded(Policy(list: new
        {
            autonomy = new { merge = "allowed" },
            escalation = new { to = "taskCreator" },
        }));

        core.AnswerOk("setListOrchestrationPolicy", Policy(list: new
        {
            autonomy = new { merge = "allowed", migrate = new { additive = "ask" } },
            escalation = new { to = "taskCreator" },
        }, preset: "custom"));
        Assert.True(await view.ChooseAsync("migrateAdditive", "ask"));
        var sent = core.Sent.Last(json => json.Contains("\"setListOrchestrationPolicy\""));
        Assert.Contains("\"listId\":\"l1\"", sent, StringComparison.Ordinal);
        Assert.Contains("\"migrate\":{\"additive\":\"ask\"}", sent, StringComparison.Ordinal);
        Assert.Contains("\"merge\":\"allowed\"", sent, StringComparison.Ordinal);
        Assert.Contains("\"escalation\":{\"to\":\"taskCreator\"}", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("\"preset\":", sent, StringComparison.Ordinal);
        Assert.Equal("ask", view.Rows[2].Selected.Value);
        Assert.Equal("custom", view.SelectedPreset?.Value);

        var (bare, bareCore) = await Loaded(Policy(list: new { autonomy = new { merge = "allowed" } }));
        bareCore.AnswerOk("setListOrchestrationPolicy", Policy());
        Assert.True(await bare.ChooseAsync("merge", null));
        var cleared = bareCore.Sent.Last(json => json.Contains("\"setListOrchestrationPolicy\""));
        // Commands drop a null property; the core reads a missing policy as None, which clears it.
        Assert.DoesNotContain("\"policy\"", cleared, StringComparison.Ordinal);
        Assert.Null(bare.Rows[0].Selected.Value);
    }

    /// <summary>
    /// A preset sends the list's override as it stands and the preset's name; the core writes the
    /// nine values over it (<c>with_preset</c>), so this side never knows what "ask first" means.
    /// </summary>
    [Fact]
    public async Task A_preset_is_sent_for_the_core_to_apply_task_995db69f()
    {
        var (view, core) = await Loaded(Policy(list: new { escalation = new { to = "taskCreator" } }));

        core.AnswerOk("setListOrchestrationPolicy", Policy(preset: "own"));
        Assert.True(await view.ChoosePresetAsync("own"));
        var sent = core.Sent.Last(json => json.Contains("\"setListOrchestrationPolicy\""));
        Assert.Contains("\"preset\":\"own\"", sent, StringComparison.Ordinal);
        Assert.Contains("\"escalation\":{\"to\":\"taskCreator\"}", sent, StringComparison.Ordinal);
        Assert.Equal("own", view.SelectedPreset?.Value);

        // Choosing what already shows sends nothing.
        var count = core.Sent.Count;
        Assert.True(await view.ChoosePresetAsync("own"));
        Assert.Equal(count, core.Sent.Count);
    }

    /// <summary>
    /// The write is online-only in the core and refused for an agent or a reader, so a refusal is
    /// said and the policy stays as it was drawn.
    /// </summary>
    [Fact]
    public async Task A_refused_save_is_reported_and_changes_nothing_task_995db69f()
    {
        var (view, core) = await Loaded(Policy());

        core.AnswerFailure("setListOrchestrationPolicy", AstridFailureKind.Offline, "no network");
        Assert.False(await view.ChooseAsync("merge", "allowed"));
        Assert.Equal("no network", view.ErrorMessage);
        Assert.Null(view.Rows[0].Selected.Value);
        Assert.Equal("person", view.SelectedPreset?.Value);
    }

    /// <summary>Who may edit the list's layer is the server's answer (<c>canEdit.list</c>).</summary>
    [Fact]
    public async Task A_reader_sees_the_policy_but_cannot_edit_it_task_995db69f()
    {
        var (view, core) = await Loaded(Policy(canEditList: false));

        Assert.True(view.IsLoaded);
        Assert.False(view.CanEdit);
        Assert.False(await view.ChooseAsync("merge", "allowed"));
        Assert.DoesNotContain(core.Sent, json => json.Contains("\"setListOrchestrationPolicy\""));
    }

    /// <summary>
    /// Routing (task 67378cb6): "Unassigned Ready tasks go to". A list that does not set it shows
    /// what it inherits; Any agent is <c>assignTo: null</c>, a value that overrides, not an absent
    /// key; the agents offered are the core's own rows (<c>agentRows</c>), by poll mailbox, and a
    /// stored mailbox the rows do not know is still shown so it can be read.
    /// </summary>
    [Fact]
    public async Task Routing_inherits_takes_any_agent_or_names_one_task_67378cb6()
    {
        var (view, core) = await Loaded(Policy(effective: Effective(assignTo: "claude")));

        var routing = Assert.IsType<AgentPolicyRow>(view.Routing);
        Assert.Equal("routing", routing.Id);
        Assert.Equal("list_settings.agent_policy.routing.label", routing.LabelKey);
        Assert.Null(routing.Selected.Value);
        Assert.Equal("list_settings.agent_policy.inherit", routing.Selected.TitleKey);
        var claude = Assert.Single(routing.Choices, choice => choice.Value == "claude");
        Assert.False(string.IsNullOrEmpty(claude.ValueText));
        Assert.Equal(claude.ValueText, routing.Selected.ValueText);
        Assert.Contains(routing.Choices, choice => choice.Value == AgentPolicyViewModel.AnyAgent
            && choice.TitleKey == "list_settings.agent_policy.routing.any_agent");

        // Raw JSON: an anonymous object's null would be dropped, and here null is the value.
        core.AnswerOk("setListOrchestrationPolicy", Policy(
            list: System.Text.Json.JsonDocument.Parse("""{ "routing": { "assignTo": null } }""").RootElement));
        Assert.True(await view.ChooseAsync("routing", AgentPolicyViewModel.AnyAgent));
        var sent = core.Sent.Last(json => json.Contains("\"setListOrchestrationPolicy\""));
        Assert.Contains("\"routing\":{\"assignTo\":null}", sent, StringComparison.Ordinal);
        Assert.Equal(AgentPolicyViewModel.AnyAgent, view.Routing!.Selected.Value);
        Assert.Equal("list_settings.agent_policy.follows_project", view.Routing.Choices[0].TitleKey);

        var (named, namedCore) = await Loaded(Policy(
            list: new { routing = new { assignTo = "someone-else", agents = new[] { "claude" } } },
            effective: Effective(assignTo: "someone-else")));
        var stored = Assert.Single(named.Routing!.Choices, choice => choice.Value == "someone-else");
        Assert.True(stored.IsSelected);
        Assert.Equal("someone-else", stored.ValueText);

        // Following the project again removes the key and keeps its sibling.
        namedCore.AnswerOk("setListOrchestrationPolicy", Policy(list: new { routing = new { agents = new[] { "claude" } } }));
        Assert.True(await named.ChooseAsync("routing", null));
        var followed = namedCore.Sent.Last(json => json.Contains("\"setListOrchestrationPolicy\""));
        Assert.Contains("\"routing\":{\"agents\":[\"claude\"]}", followed, StringComparison.Ordinal);
    }

    /// <summary>
    /// Escalation (task 67378cb6): "Questions go to". The list owner or whoever created the task;
    /// a people escalation the list already stores is shown by name, never by a bare id.
    /// </summary>
    [Fact]
    public async Task Escalation_is_the_list_owner_the_task_creator_or_follows_task_67378cb6()
    {
        var (view, core) = await Loaded(Policy(
            list: new { autonomy = new { merge = "allowed" }, escalation = new { to = "taskCreator" } },
            effective: Effective(merge: "allowed", escalation: new { to = "taskCreator" })));

        var escalation = Assert.IsType<AgentPolicyRow>(view.Escalation);
        Assert.Equal("list_settings.agent_policy.escalation.label", escalation.LabelKey);
        Assert.Equal([null, "listOwner", "taskCreator"], escalation.Choices.Select(choice => choice.Value));
        Assert.Equal("taskCreator", escalation.Selected.Value);
        Assert.Equal("list_settings.agent_policy.escalation.task_creator", escalation.Selected.TitleKey);
        Assert.Equal("list_settings.agent_policy.follows_project", escalation.Choices[0].TitleKey);

        core.AnswerOk("setListOrchestrationPolicy", Policy(
            list: new { autonomy = new { merge = "allowed" }, escalation = new { to = "listOwner" } },
            effective: Effective(merge: "allowed")));
        Assert.True(await view.ChooseAsync("escalation", "listOwner"));
        var sent = core.Sent.Last(json => json.Contains("\"setListOrchestrationPolicy\""));
        Assert.Contains("\"escalation\":{\"to\":\"listOwner\"}", sent, StringComparison.Ordinal);
        Assert.Contains("\"merge\":\"allowed\"", sent, StringComparison.Ordinal);

        core.AnswerOk("setListOrchestrationPolicy", Policy(
            list: new { autonomy = new { merge = "allowed" } }, effective: Effective(merge: "allowed")));
        Assert.True(await view.ChooseAsync("escalation", null));
        var followed = core.Sent.Last(json => json.Contains("\"setListOrchestrationPolicy\""));
        Assert.DoesNotContain("escalation", followed, StringComparison.Ordinal);
        Assert.Null(view.Escalation!.Selected.Value);
        Assert.Equal("list_settings.agent_policy.inherit", view.Escalation.Selected.TitleKey);
        Assert.Equal("list_settings.agent_policy.escalation.list_owner", view.Escalation.Selected.ValueKey);

        var people = new FakeCore().AnswerOk("getListOrchestrationPolicy", Policy(
            list: new { escalation = new { to = "people", userIds = new[] { "u1" } } },
            effective: Effective(escalation: new { to = "people", userIds = new[] { "u1" } })));
        var named = new AgentPolicyViewModel(people) { MemberNames = new Dictionary<string, string> { ["u1"] = "Ada" } };
        await named.LoadForListAsync("l1");
        Assert.Equal("Ada", named.Escalation!.Selected.ValueText);
        Assert.Equal(AgentPolicyViewModel.People, named.Escalation.Selected.Value);
        // Choosing what already shows sends nothing.
        var count = people.Sent.Count;
        Assert.True(await named.ChooseAsync("escalation", AgentPolicyViewModel.People));
        Assert.Equal(count, people.Sent.Count);
    }

    /// <summary>
    /// "In effect on this list" (task 67378cb6): one line per field of the server's effective
    /// policy, routing first and escalation last, in web's order. Each line is a label's key and
    /// its value's key (or, for an agent or a person, the name).
    /// </summary>
    [Fact]
    public async Task The_in_effect_summary_reads_the_effective_policy_task_67378cb6()
    {
        var (view, _) = await Loaded(Policy(effective: Effective(merge: "allowed", escalation: new { to = "taskCreator" })));

        Assert.Equal(11, view.EffectiveLines.Count);
        Assert.Equal(
            new AgentPolicyLine("list_settings.agent_policy.routing.label", "list_settings.agent_policy.routing.any_agent", null),
            view.EffectiveLines[0]);
        Assert.Equal(
            new AgentPolicyLine("list_settings.agent_policy.action.merge", "list_settings.agent_policy.autonomy.allowed", null),
            view.EffectiveLines[1]);
        Assert.Equal(
            new AgentPolicyLine("list_settings.agent_policy.escalation.label", "list_settings.agent_policy.escalation.task_creator", null),
            view.EffectiveLines[^1]);

        var (routed, _) = await Loaded(Policy(effective: Effective(assignTo: "claude")));
        Assert.Null(routed.EffectiveLines[0].ValueKey);
        Assert.False(string.IsNullOrEmpty(routed.EffectiveLines[0].ValueText));
    }

    /// <summary>
    /// "This project" (task 52979461): drawn only when the server says this caller may edit the
    /// project's layer. Its preset is the core's <c>projectPreset</c>, and each field it leaves
    /// unset says "Default (…)" with the value from the core's <c>inherited.project</c>; every
    /// choice is marked as the project's, so the flyout sends it to the project.
    /// </summary>
    [Fact]
    public async Task The_project_s_layer_draws_its_preset_and_defaults_task_52979461()
    {
        var (view, _) = await Loaded(Policy(
            project: new { autonomy = new { merge = "allowed" }, routing = new { assignTo = "claude" } },
            projectPreset: "custom",
            effective: Effective(merge: "allowed", assignTo: "claude"),
            inherited: new { project = Effective(merge: "ask"), list = Effective(merge: "allowed", assignTo: "claude") },
            canEditProject: true));

        Assert.True(view.ShowsProject);
        Assert.True(view.CanEditProject);
        Assert.Equal("custom", view.SelectedProjectPreset?.Value);
        Assert.Equal(["person", "ask", "own", "custom"], view.ProjectPresetChoices.Select(choice => choice.Value));
        Assert.All(view.ProjectPresetChoices, choice => Assert.True(choice.IsProject));

        Assert.Equal(AgentPolicyViewModel.Actions.Select(action => action.Id), view.ProjectRows.Select(row => row.Id));
        var merge = view.ProjectRows[0];
        Assert.Equal("allowed", merge.Selected.Value);
        Assert.Equal("list_settings.agent_policy.default", merge.Choices[0].TitleKey);
        Assert.Equal("list_settings.agent_policy.autonomy.ask", merge.Choices[0].ValueKey);
        Assert.All(merge.Choices, choice => Assert.True(choice.IsProject));
        var deploy = view.ProjectRows[1];
        Assert.Null(deploy.Selected.Value);
        Assert.Equal("list_settings.agent_policy.default", deploy.Selected.TitleKey);
        Assert.Equal("list_settings.agent_policy.autonomy.never", deploy.Selected.ValueKey);

        var routing = Assert.IsType<AgentPolicyRow>(view.ProjectRouting);
        Assert.Equal("claude", routing.Selected.Value);
        Assert.Equal("list_settings.agent_policy.default", routing.Choices[0].TitleKey);
        Assert.Equal("list_settings.agent_policy.routing.any_agent", routing.Choices[0].ValueKey);
        var escalation = Assert.IsType<AgentPolicyRow>(view.ProjectEscalation);
        Assert.Null(escalation.Selected.Value);
        Assert.Equal("list_settings.agent_policy.default", escalation.Selected.TitleKey);
        Assert.Equal("list_settings.agent_policy.escalation.list_owner", escalation.Selected.ValueKey);

        // The list's own choices are not the project's.
        Assert.All(view.Rows.SelectMany(row => row.Choices), choice => Assert.False(choice.IsProject));

        var (reader, _) = await Loaded(Policy(canEditProject: false));
        Assert.False(reader.ShowsProject);
        Assert.Empty(reader.ProjectRows);
        Assert.Null(reader.ProjectRouting);
    }

    /// <summary>
    /// A project field or preset is written with <c>setProjectOrchestrationPolicy</c>, the project's
    /// override with that one key changed, and then the list's policy is read again: the save
    /// answers the project's view, and what the list inherits has changed with it (task 52979461).
    /// </summary>
    [Fact]
    public async Task A_project_save_writes_the_project_and_re_reads_the_list_task_52979461()
    {
        var (view, core) = await Loaded(Policy(
            project: new { escalation = new { to = "taskCreator" } },
            canEditProject: true));

        core.AnswerOk("setProjectOrchestrationPolicy", ProjectAnswer(new
        {
            autonomy = new { deploy = "ask" },
            escalation = new { to = "taskCreator" },
        }, preset: "custom"));
        core.AnswerOk("getListOrchestrationPolicy", Policy(
            project: new { autonomy = new { deploy = "ask" }, escalation = new { to = "taskCreator" } },
            projectPreset: "custom",
            canEditProject: true));
        Assert.True(await view.ChooseProjectAsync("deploy", "ask"));
        var sent = core.Sent.Last(json => json.Contains("\"setProjectOrchestrationPolicy\""));
        Assert.Contains("\"projectId\":\"p1\"", sent, StringComparison.Ordinal);
        Assert.Contains("\"autonomy\":{\"deploy\":\"ask\"}", sent, StringComparison.Ordinal);
        Assert.Contains("\"escalation\":{\"to\":\"taskCreator\"}", sent, StringComparison.Ordinal);
        Assert.DoesNotContain(core.Sent, json => json.Contains("\"setListOrchestrationPolicy\""));
        Assert.Equal(2, core.Sent.Count(json => json.Contains("\"getListOrchestrationPolicy\"")));
        Assert.Equal("ask", view.ProjectRows[1].Selected.Value);
        Assert.Equal("custom", view.SelectedProjectPreset?.Value);

        core.AnswerOk("setProjectOrchestrationPolicy", ProjectAnswer(preset: "own"));
        core.AnswerOk("getListOrchestrationPolicy", Policy(projectPreset: "own", canEditProject: true));
        Assert.True(await view.ChooseProjectPresetAsync("own"));
        var preset = core.Sent.Last(json => json.Contains("\"setProjectOrchestrationPolicy\""));
        Assert.Contains("\"preset\":\"own\"", preset, StringComparison.Ordinal);
        Assert.Equal("own", view.SelectedProjectPreset?.Value);

        // A refusal is said, and what was drawn stays.
        core.AnswerFailure("setProjectOrchestrationPolicy", AstridFailureKind.Offline, "no network");
        Assert.False(await view.ChooseProjectAsync("merge", "allowed"));
        Assert.Equal("no network", view.ErrorMessage);
        Assert.Null(view.ProjectRows[0].Selected.Value);
    }

    /// <summary>
    /// A field the list sets offers "Inherited (…)" with what it would fall back to — the core's
    /// <c>inherited.list</c> — rather than a bare "Follows the project", for the nine actions,
    /// routing and escalation (task 52979461).
    /// </summary>
    [Fact]
    public async Task A_set_list_field_says_what_it_would_inherit_task_52979461()
    {
        var (view, _) = await Loaded(Policy(
            list: new
            {
                autonomy = new { merge = "allowed" },
                routing = new { assignTo = "someone-else" },
                escalation = new { to = "listOwner" },
            },
            effective: Effective(merge: "allowed", assignTo: "someone-else"),
            inherited: new
            {
                project = Effective(),
                list = Effective(merge: "ask", assignTo: "claude", escalation: new { to = "taskCreator" }),
            }));

        var merge = view.Rows[0].Choices[0];
        Assert.Equal("list_settings.agent_policy.inherit", merge.TitleKey);
        Assert.Equal("list_settings.agent_policy.autonomy.ask", merge.ValueKey);
        Assert.False(merge.IsSelected);

        var routing = view.Routing!.Choices[0];
        Assert.Equal("list_settings.agent_policy.inherit", routing.TitleKey);
        Assert.False(string.IsNullOrEmpty(routing.ValueText));
        Assert.Null(routing.ValueKey);

        var escalation = view.Escalation!.Choices[0];
        Assert.Equal("list_settings.agent_policy.inherit", escalation.TitleKey);
        Assert.Equal("list_settings.agent_policy.escalation.task_creator", escalation.ValueKey);
    }

    /// <summary>Nothing cached and no network: nothing to draw, and no error over the flyout.</summary>
    [Fact]
    public async Task A_policy_that_cannot_be_read_draws_nothing_task_995db69f()
    {
        var core = new FakeCore().AnswerFailure("getListOrchestrationPolicy", AstridFailureKind.Offline, "no network");
        var view = new AgentPolicyViewModel(core);
        await view.LoadForListAsync("l1");

        Assert.False(view.IsLoaded);
        Assert.False(view.CanEdit);
        Assert.Empty(view.Rows);
        Assert.Null(view.ErrorMessage);
    }
}
