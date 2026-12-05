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
    private static object Effective(string merge = "never", string additive = "never") => new
    {
        routing = new { assignTo = (string?)null, agents = (string[]?)null },
        autonomy = new
        {
            merge, deploy = "never",
            migrate = new { additive, destructive = "never" },
            release = "never", spend = "never", promoteIdea = "never",
            experimentStart = "never", experimentStop = "never",
        },
        escalation = new { to = "listOwner" },
    };

    private static object Policy(object? list = null, string preset = "person", bool canEditList = true,
        string? projectId = "p1", object? effective = null) => new
    {
        listId = "l1",
        projectId,
        list,
        project = (object?)null,
        effective = effective ?? Effective(),
        preset,
        engine = "core",
        canEdit = new { list = canEditList, project = false },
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
