using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// List settings' "How ideas are judged" (task e45ff066): the core's <c>ideas</c> section, the
/// project's <c>tradeoff</c> layer. Read from <c>getListOrchestrationPolicy</c> (the read the agent
/// policy already makes), written with <c>setProjectTradeoff</c> (astrid-core ADEV-590, online
/// only). What a field falls back to is the server's resolved policy, never a default held here.
/// </summary>
public sealed class IdeasViewModelTests
{
    private static object Resolved(string riskReviewAt = "medium", double guardrailReview = 0.1,
        string[]? goalOrder = null) => new
    {
        goalOrder = goalOrder ?? [],
        risk = new { reviewAt = riskReviewAt, refuseAt = "high" },
        guardrail = new { reviewAtBreachProbability = guardrailReview, refuseAtBreachProbability = 0.5 },
        experimentFirst = new { confidenceBelow = "medium", riskAtLeast = "medium" },
        minConfidenceToAct = "medium",
    };

    private static object Effective(object? tradeoff) => new
    {
        routing = new { assignTo = (string?)null },
        autonomy = new { merge = "never" },
        escalation = new { to = "listOwner" },
        tradeoff,
    };

    private static object Policy(object? projectTradeoff, object? resolved = null, bool canEditProject = true,
        object? list = null) => new
    {
        listId = "l1",
        projectId = "p1",
        list,
        project = projectTradeoff is null ? null : new { tradeoff = projectTradeoff, escalation = new { to = "taskCreator" } },
        effective = Effective(resolved),
        preset = "person",
        engine = "core",
        canEdit = new { list = true, project = canEditProject },
    };

    private static object ProjectAnswer(object? projectTradeoff, object? resolved) => new
    {
        projectId = "p1",
        project = projectTradeoff is null ? null : new { tradeoff = projectTradeoff },
        effective = Effective(resolved),
        preset = "person",
        engine = "core",
        canEdit = true,
    };

    private static readonly Goal[] TwoGoals =
    [
        new() { Id = "g1", Statement = "Grow signups" },
        new() { Id = "g2", Statement = "Cut churn" },
    ];

    private static async Task<(IdeasViewModel View, FakeCore Core)> Loaded(object policy, Goal[]? goals = null)
    {
        var core = new FakeCore().AnswerOk("getListOrchestrationPolicy", policy);
        var read = await core.CallAsync(Commands.GetListOrchestrationPolicy("l1"));
        var view = new IdeasViewModel(core);
        view.Adopt(read.Read<ListOrchestrationPolicy>(), goals ?? []);
        return (view, core);
    }

    /// <summary>
    /// With no trade-off stated the switch is off and no threshold is drawn: nothing is labelled.
    /// </summary>
    [Fact]
    public async Task With_none_stated_the_switch_is_off_and_draws_no_thresholds_task_e45ff066()
    {
        var (view, _) = await Loaded(Policy(projectTradeoff: null));

        Assert.True(view.IsLoaded);
        Assert.False(view.IsStated);
        Assert.True(view.CanEdit);
        Assert.Empty(view.Rows);
        Assert.Empty(view.Goals);
    }

    /// <summary>
    /// A stated policy draws the seven thresholds in the order the core's <c>IDEAS_KEYS</c> lists
    /// them. A field the project does not set shows "Default (…)" with the server's resolved value;
    /// one it sets shows that value. A probability is a value from 0 to 1.
    /// </summary>
    [Fact]
    public async Task A_stated_policy_draws_seven_thresholds_in_the_core_s_order_task_e45ff066()
    {
        var (view, _) = await Loaded(Policy(
            projectTradeoff: new { risk = new { reviewAt = "low" } },
            resolved: Resolved(riskReviewAt: "low")));

        Assert.True(view.IsStated);
        Assert.Equal(
            ["list_settings.ideas.risk_review_at", "list_settings.ideas.risk_refuse_at",
             "list_settings.ideas.guardrail_review_at", "list_settings.ideas.guardrail_refuse_at",
             "list_settings.ideas.confidence_below", "list_settings.ideas.experiment_risk_at_least",
             "list_settings.ideas.min_confidence_to_act"],
            view.Rows.Select(row => row.LabelKey));

        var reviewAt = view.Rows[0];
        Assert.Equal("low", reviewAt.Selected.Value);
        Assert.Equal([null, "low", "medium", "high"], reviewAt.Choices.Select(choice => choice.Value));
        Assert.Equal("low", reviewAt.Choices[1].TitleKey);

        var refuseAt = view.Rows[1];
        Assert.Null(refuseAt.Selected.Value);
        Assert.Equal("list_settings.ideas.default", refuseAt.Selected.TitleKey);
        Assert.Equal("high", refuseAt.Selected.ValueKey);

        var guardrail = view.Rows[2];
        Assert.Null(guardrail.Selected.Value);
        Assert.Equal(IdeasViewModel.Percent(0.1), guardrail.Selected.ValueText);
        Assert.Equal([null, "0.05", "0.1", "0.25", "0.5", "0.75", "0.9"], guardrail.Choices.Select(c => c.Value));
    }

    /// <summary>Switching it on states an empty policy, which the server resolves to its defaults.</summary>
    [Fact]
    public async Task Switching_it_on_states_an_empty_policy_and_draws_the_server_s_defaults_task_e45ff066()
    {
        var (view, core) = await Loaded(Policy(projectTradeoff: null));
        core.AnswerOk("setProjectTradeoff", ProjectAnswer(new { }, Resolved()));

        Assert.True(await view.SetStatedAsync(true));

        var sent = core.Sent.Last(json => json.Contains("\"setProjectTradeoff\""));
        Assert.Contains("\"projectId\":\"p1\"", sent, StringComparison.Ordinal);
        Assert.Contains("\"tradeoff\":{}", sent, StringComparison.Ordinal);
        Assert.True(view.IsStated);
        Assert.Equal(7, view.Rows.Count);
        Assert.Equal("medium", view.Rows[0].Selected.ValueKey);
    }

    /// <summary>Switching it off sends no policy, which the core reads as removing the key.</summary>
    [Fact]
    public async Task Switching_it_off_clears_the_policy_task_e45ff066()
    {
        var (view, core) = await Loaded(Policy(new { minConfidenceToAct = "high" }, Resolved()));
        core.AnswerOk("setProjectTradeoff", ProjectAnswer(null, null));

        Assert.True(await view.SetStatedAsync(false));

        var sent = core.Sent.Last(json => json.Contains("\"setProjectTradeoff\""));
        Assert.DoesNotContain("\"tradeoff\"", sent, StringComparison.Ordinal);
        Assert.False(view.IsStated);
        Assert.Empty(view.Rows);
    }

    /// <summary>
    /// Changing one threshold sends the project's trade-off with that field set and every other
    /// field as it was; going back to the default removes it, and an emptied group is dropped. The
    /// policy stays stated even when every field is removed.
    /// </summary>
    [Fact]
    public async Task A_threshold_writes_the_project_s_tradeoff_field_by_field_task_e45ff066()
    {
        var (view, core) = await Loaded(Policy(
            new { risk = new { reviewAt = "low" }, minConfidenceToAct = "high" }, Resolved(riskReviewAt: "low")));

        core.AnswerOk("setProjectTradeoff", ProjectAnswer(
            new { risk = new { reviewAt = "low" }, guardrail = new { refuseAtBreachProbability = 0.25 }, minConfidenceToAct = "high" },
            Resolved(riskReviewAt: "low")));
        Assert.True(await view.ChooseAsync("guardrailRefuse", "0.25"));
        var sent = core.Sent.Last(json => json.Contains("\"setProjectTradeoff\""));
        Assert.Contains("\"guardrail\":{\"refuseAtBreachProbability\":0.25}", sent, StringComparison.Ordinal);
        Assert.Contains("\"risk\":{\"reviewAt\":\"low\"}", sent, StringComparison.Ordinal);
        Assert.Contains("\"minConfidenceToAct\":\"high\"", sent, StringComparison.Ordinal);
        Assert.Equal("0.25", view.Rows[3].Selected.Value);

        var (bare, bareCore) = await Loaded(Policy(new { risk = new { reviewAt = "low" } }, Resolved(riskReviewAt: "low")));
        bareCore.AnswerOk("setProjectTradeoff", ProjectAnswer(new { }, Resolved()));
        Assert.True(await bare.ChooseAsync("riskReviewAt", null));
        var cleared = bareCore.Sent.Last(json => json.Contains("\"setProjectTradeoff\""));
        Assert.Contains("\"tradeoff\":{}", cleared, StringComparison.Ordinal);
        Assert.True(bare.IsStated);
        Assert.Null(bare.Rows[0].Selected.Value);
    }

    /// <summary>
    /// The goal order ranks the project's goals; an unranked goal follows the ranked ones. Moving a
    /// goal writes the whole order, and Use the default order removes it.
    /// </summary>
    [Fact]
    public async Task The_goal_order_moves_goals_and_resets_task_e45ff066()
    {
        var (view, core) = await Loaded(Policy(new { goalOrder = new[] { "g2" } }, Resolved(goalOrder: ["g2"])), TwoGoals);

        Assert.Equal(["g2", "g1"], view.Goals.Select(goal => goal.Id));
        Assert.True(view.IsGoalOrderRanked);
        Assert.False(view.Goals[0].CanMoveUp);
        Assert.True(view.Goals[0].CanMoveDown);

        core.AnswerOk("setProjectTradeoff", ProjectAnswer(new { goalOrder = new[] { "g1", "g2" } }, Resolved(goalOrder: ["g1", "g2"])));
        Assert.True(await view.MoveGoalAsync("g1", -1));
        var sent = core.Sent.Last(json => json.Contains("\"setProjectTradeoff\""));
        Assert.Contains("\"goalOrder\":[\"g1\",\"g2\"]", sent, StringComparison.Ordinal);
        Assert.Equal(["g1", "g2"], view.Goals.Select(goal => goal.Id));

        core.AnswerOk("setProjectTradeoff", ProjectAnswer(new { }, Resolved()));
        Assert.True(await view.ResetGoalOrderAsync());
        var reset = core.Sent.Last(json => json.Contains("\"setProjectTradeoff\""));
        Assert.Contains("\"tradeoff\":{}", reset, StringComparison.Ordinal);
        Assert.False(view.IsGoalOrderRanked);
    }

    /// <summary>A single goal has nothing to order, so no order is drawn.</summary>
    [Fact]
    public async Task One_goal_draws_no_order_task_e45ff066()
    {
        var (view, _) = await Loaded(Policy(new { }, Resolved()), [TwoGoals[0]]);

        Assert.Empty(view.Goals);
    }

    /// <summary>
    /// The save is online only: a refusal is said, and the editor redraws what was showing. A
    /// reader the server does not let edit the project's layer cannot send at all.
    /// </summary>
    [Fact]
    public async Task A_refused_save_is_said_and_a_reader_cannot_edit_task_e45ff066()
    {
        var (view, core) = await Loaded(Policy(new { minConfidenceToAct = "high" }, Resolved()));
        core.AnswerFailure("setProjectTradeoff", AstridFailureKind.Offline, "no network");

        Assert.False(await view.ChooseAsync("minConfidenceToAct", "low"));
        Assert.Equal("no network", view.ErrorMessage);
        Assert.Equal("high", view.Rows[6].Selected.Value);

        var (reader, readerCore) = await Loaded(Policy(new { }, Resolved(), canEditProject: false));
        Assert.False(reader.CanEdit);
        Assert.False(reader.Rows[0].CanEdit);
        Assert.False(await reader.SetStatedAsync(false));
        Assert.DoesNotContain(readerCore.Sent, json => json.Contains("\"setProjectTradeoff\""));
    }

    /// <summary>
    /// When the list states a trade-off of its own, the list's effective policy is not what the
    /// project's fields fall back to, so no value is claimed for Default.
    /// </summary>
    [Fact]
    public async Task A_list_s_own_tradeoff_claims_no_default_value_task_e45ff066()
    {
        var (view, _) = await Loaded(Policy(new { }, Resolved(riskReviewAt: "high"),
            list: new { tradeoff = new { risk = new { reviewAt = "high" } } }));

        var reviewAt = view.Rows[0];
        Assert.Equal("list_settings.ideas.default", reviewAt.Selected.TitleKey);
        Assert.Null(reviewAt.Selected.ValueKey);
        Assert.Null(reviewAt.Selected.ValueText);
    }

    /// <summary>A list in no project, or a policy that could not be read, draws nothing.</summary>
    [Fact]
    public void No_policy_draws_nothing_task_e45ff066()
    {
        var view = new IdeasViewModel(new FakeCore());
        view.Adopt(null, TwoGoals);

        Assert.False(view.IsLoaded);
        Assert.Empty(view.Rows);
    }
}
