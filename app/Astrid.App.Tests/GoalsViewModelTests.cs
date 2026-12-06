using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// A board's goals and guardrails, read and written through the core (task ec11e539, following
/// web ADEV-179 and core ADEV-187).
/// </summary>
public sealed class GoalsViewModelTests
{
    private static object Answer(bool canEdit, bool empty = false) => new
    {
        listId = "l1",
        projectId = "p1",
        projectName = "Fund",
        goals = empty
            ? Array.Empty<object>()
            : new object[]
            {
                new { id = "g1", statement = "Maximise long-term returns", measure = "IRR", target = "8%", current = "6.1%" },
                new { id = "g2", statement = "Keep the books simple" },
            },
        guardrails = empty
            ? Array.Empty<object>()
            : new object[] { new { id = "r1", statement = "Break no applicable laws", kind = "enforced" } },
        canEdit,
    };

    [Fact]
    public async Task A_lists_board_shows_its_goals_and_guardrails_task_ec11e539()
    {
        var core = new FakeCore().AnswerOk("getListGoals", Answer(canEdit: false));
        var goals = new GoalsViewModel(core);

        await goals.LoadForListAsync("l1");

        Assert.Contains(core.Sent, json => json.Contains("\"kind\":\"getListGoals\"")
                                           && json.Contains("\"listId\":\"l1\""));
        Assert.True(goals.HasAny);
        Assert.Equal(["g1", "g2"], goals.Goals.Select(goal => goal.Id));
        Assert.Equal("IRR", goals.Goals[0].Measure);
        Assert.True(Assert.Single(goals.Guardrails).IsEnforced);
        Assert.False(goals.CanEdit);
        Assert.Equal("p1", goals.ProjectId);
    }

    /// <summary>Both lists empty draws nothing at all — not "Goals: 0 · Guardrails: 0".</summary>
    [Fact]
    public async Task A_board_with_no_goals_draws_nothing_task_ec11e539()
    {
        var core = new FakeCore().AnswerOk("getProjectGoals", Answer(canEdit: true, empty: true));
        var goals = new GoalsViewModel(core);

        await goals.LoadForProjectAsync("p1");

        Assert.False(goals.HasAny);
        // An owner can still add the first one, which is why the editor is offered on CanEdit.
        Assert.True(goals.CanEdit);
    }

    /// <summary>A list on no board, or a read the core refused, is nothing to show and no error.</summary>
    [Fact]
    public async Task A_refused_read_is_nothing_to_show_task_ec11e539()
    {
        var core = new FakeCore().AnswerFailure("getListGoals", AstridFailureKind.NotFound, "gone");
        var goals = new GoalsViewModel(core);

        await goals.LoadForListAsync("l1");

        Assert.False(goals.HasAny);
        Assert.False(goals.CanEdit);
    }

    /// <summary>
    /// Saving PUTs the whole value: a new row goes without an id so the server assigns one, and
    /// the server's echo — with its ids — is what is drawn afterwards.
    /// </summary>
    [Fact]
    public async Task Saving_sends_the_whole_value_and_draws_the_echo_task_ec11e539()
    {
        var core = new FakeCore().AnswerOk("getProjectGoals", Answer(canEdit: true));
        var goals = new GoalsViewModel(core);
        await goals.LoadForProjectAsync("p1");

        core.AnswerOk("setProjectGoals", new
        {
            projectId = "p1",
            projectName = "Fund",
            goals = new object[] { new { id = "g3", statement = "Grow the fund" } },
            guardrails = Array.Empty<object>(),
            canEdit = true,
        });
        var saved = await goals.SaveAsync(
            [new GoalDraft(null, "Grow the fund", null, null, null)],
            []);

        Assert.True(saved);
        var sent = core.Sent.Last(json => json.Contains("\"kind\":\"setProjectGoals\""));
        Assert.Contains("\"projectId\":\"p1\"", sent);
        Assert.Contains("\"statement\":\"Grow the fund\"", sent);
        Assert.DoesNotContain("\"id\":", sent);
        Assert.Contains("\"guardrails\":[]", sent);
        Assert.Equal("g3", Assert.Single(goals.Goals).Id);
        Assert.Empty(goals.Guardrails);
    }

    /// <summary>A refused save keeps what was on screen and says why.</summary>
    [Fact]
    public async Task A_refused_save_keeps_the_old_value_and_says_so_task_ec11e539()
    {
        var core = new FakeCore().AnswerOk("getProjectGoals", Answer(canEdit: true));
        var goals = new GoalsViewModel(core);
        await goals.LoadForProjectAsync("p1");

        core.AnswerFailure("setProjectGoals", AstridFailureKind.Refused, "not an owner");
        var saved = await goals.SaveAsync([], []);

        Assert.False(saved);
        Assert.Equal(2, goals.Goals.Count);
        Assert.NotNull(goals.ErrorMessage);
    }

    // ── Written from the list (task a2174b80, core ADEV-588) ────────────────────────────────

    private static object ListAnswer(string? projectId, bool canEdit = true) => new
    {
        listId = "l1",
        projectId,
        projectName = projectId is null ? null : "Fund",
        goals = projectId is null
            ? Array.Empty<object>()
            : new object[] { new { id = "g1", statement = "Grow", target = "8%", targetDate = "2027-03-01" } },
        guardrails = projectId is null
            ? Array.Empty<object>()
            : new object[]
            {
                new
                {
                    id = "r1", statement = "Spend under budget", kind = "enforced",
                    check = new { type = "metric", op = "<=", threshold = 100 },
                },
            },
        canEdit,
    };

    /// <summary>
    /// Goals opened from a list are saved through the list, so the server edits whichever project
    /// that list is in — the list settings editor's write.
    /// </summary>
    [Fact]
    public async Task Goals_opened_from_a_list_are_saved_through_the_list_task_a2174b80()
    {
        var core = new FakeCore().AnswerOk("getListGoals", ListAnswer("p1"));
        var goals = new GoalsViewModel(core);
        await goals.LoadForListAsync("l1");

        core.AnswerOk("setListGoals", ListAnswer("p1"));
        Assert.True(await goals.SaveAsync([new GoalDraft("g1", "Grow", null, "8%", null)], []));

        var sent = core.Sent.Last(json => json.Contains("\"kind\":\"setListGoals\""));
        Assert.Contains("\"listId\":\"l1\"", sent);
        Assert.DoesNotContain(core.Sent, json => json.Contains("\"kind\":\"setProjectGoals\""));
        Assert.Equal("l1", goals.ListId);
    }

    /// <summary>
    /// A list in no project can still be given its first goal: the server makes the goals-only
    /// project on that save (web ADEV-476). So the editor is offered on the server's canEdit alone.
    /// </summary>
    [Fact]
    public async Task A_list_in_no_project_can_be_given_its_first_goal_task_a2174b80()
    {
        var core = new FakeCore().AnswerOk("getListGoals", ListAnswer(projectId: null));
        var goals = new GoalsViewModel(core);
        await goals.LoadForListAsync("l1");

        Assert.Null(goals.ProjectId);
        Assert.True(goals.CanEdit);

        core.AnswerOk("setListGoals", new
        {
            listId = "l1", projectId = "p9", projectName = "Goals", canEdit = true,
            goals = new object[] { new { id = "g1", statement = "Ship it" } },
            guardrails = Array.Empty<object>(),
        });
        Assert.True(await goals.SaveAsync([new GoalDraft(null, "Ship it", null, null, null)], []));
        Assert.Equal("p9", goals.ProjectId);
    }

    /// <summary>
    /// The server replaces goals whole: a goal's target date and an enforced guardrail's check
    /// that the editor does not show must go back as they came, or a save erases what web set.
    /// A guardrail turned back to stated drops its check, as on web.
    /// </summary>
    [Fact]
    public async Task A_save_keeps_the_target_date_and_the_check_it_did_not_edit_task_a2174b80()
    {
        var core = new FakeCore().AnswerOk("getListGoals", ListAnswer("p1"));
        var goals = new GoalsViewModel(core);
        await goals.LoadForListAsync("l1");
        var goal = Assert.Single(goals.Goals);
        var rail = Assert.Single(goals.Guardrails);

        core.AnswerOk("setListGoals", ListAnswer("p1"));
        await goals.SaveAsync(
            [GoalsViewModel.Draft(goal, "Grow faster", null, "9%", null)],
            [GoalsViewModel.Draft(rail, "Spend under budget", "enforced")]);

        var sent = core.Sent.Last(json => json.Contains("\"kind\":\"setListGoals\""));
        Assert.Contains("\"id\":\"g1\"", sent);
        Assert.Contains("\"statement\":\"Grow faster\"", sent);
        Assert.Contains("\"targetDate\":\"2027-03-01\"", sent);
        Assert.Contains("\"check\":{\"type\":\"metric\",\"op\":\"\\u003C=\",\"threshold\":100}", sent);

        Assert.Null(GoalsViewModel.Draft(rail, "Spend under budget", "stated").Check);
        Assert.Null(GoalsViewModel.Draft((Goal?)null, "New", null, null, null).TargetDate);
    }

    // ── Target date, metric source and guardrail limit (task c77aec67, core ADEV-595) ──────────

    private static object MetricAnswer() => new
    {
        listId = "l1",
        projectId = "p1",
        projectName = "Fund",
        goals = new object[]
        {
            new
            {
                id = "g1", statement = "Cut churn", target = "5", targetDate = "2027-03-01",
                metric = new
                {
                    direction = "up", target = 5.0, current = 10.0, unit = "%",
                    source = new { connectorId = "c1", metricKey = "churn" },
                },
            },
        },
        guardrails = new object[]
        {
            new
            {
                id = "r1", statement = "Spend under budget", kind = "enforced",
                check = new
                {
                    type = "metric", source = new { connectorId = "c1", metricKey = "spend" },
                    op = "<=", threshold = 100, unit = "USD",
                },
            },
            new
            {
                id = "r2", statement = "Ask before deploying", kind = "enforced",
                check = new { type = "policy", field = "deploy", atLeast = "ask" },
            },
        },
        canEdit = true,
    };

    private static async Task<GoalsViewModel> LoadedWithMetrics(FakeCore core)
    {
        core.AnswerOk("getListGoals", MetricAnswer());
        var goals = new GoalsViewModel(core);
        await goals.LoadForListAsync("l1");
        return goals;
    }

    /// <summary>The target date is typed, not only carried: a new one is sent, a cleared one goes.</summary>
    [Fact]
    public async Task A_goal_sends_the_target_date_typed_task_c77aec67()
    {
        var goals = await LoadedWithMetrics(new FakeCore());
        var goal = Assert.Single(goals.Goals);

        Assert.Equal("2027-06-30",
            GoalsViewModel.Draft(goal, "Cut churn", null, "5", null, "2027-06-30", goal.Metric?.Source).TargetDate);
        Assert.Null(GoalsViewModel.Draft(goal, "Cut churn", null, "5", null, " ", goal.Metric?.Source).TargetDate);

        // The date picker's value, both ways, in the server's YYYY-MM-DD.
        Assert.Equal(new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero).Date, GoalsViewModel.DateOf("2027-03-01")?.Date);
        Assert.Null(GoalsViewModel.DateOf("next spring"));
        Assert.Equal("2027-03-01", GoalsViewModel.DateText(new DateTimeOffset(2027, 3, 1, 15, 0, 0, TimeSpan.FromHours(-8))));
        Assert.Null(GoalsViewModel.DateText(null));
    }

    /// <summary>
    /// A plain-number target sets the metric's target too, and which way is better is the core's
    /// answer (projectGoalDirection) from the target against the reading, as on web. Words stay prose,
    /// and an untouched target leaves the metric as the server sent it.
    /// </summary>
    [Fact]
    public async Task A_number_target_sets_the_metric_and_the_core_says_its_direction_task_c77aec67()
    {
        var goals = await LoadedWithMetrics(new FakeCore());
        var goal = Assert.Single(goals.Goals);
        Assert.Equal(10.0, goal.Metric?.Current);

        var lower = GoalsViewModel.Draft(goal, "Cut churn", null, "3", null, goal.TargetDate, goal.Metric?.Source);
        Assert.Equal(3.0, lower.Metric?.Target);
        Assert.Equal("down", lower.Metric?.Direction);
        // The server's half of the block rides along untouched.
        Assert.Equal(10.0, lower.Metric?.Current);
        Assert.Equal("%", lower.Metric?.Unit);

        var prose = GoalsViewModel.Draft(goal, "Cut churn", null, "much lower", null, goal.TargetDate, goal.Metric?.Source);
        Assert.Null(prose.Metric?.Target);

        var untouched = GoalsViewModel.Draft(goal, "Cut churn", null, "5", null, goal.TargetDate, goal.Metric?.Source);
        Assert.Equal(goal.Metric, untouched.Metric);

        // A new goal with a number and no reading starts its metric at the core's default.
        var fresh = GoalsViewModel.Draft(null, "Grow", null, "12", null, null, null);
        Assert.Equal(12.0, fresh.Metric?.Target);
        Assert.Equal("up", fresh.Metric?.Direction);
        Assert.Null(GoalsViewModel.Draft(null, "Grow", null, "lots", null, null, null).Metric);
    }

    /// <summary>
    /// Where the number is read from: a connector and a metric key, sent with the metric. A source
    /// with only one half is left out until it is complete, as web's editor does; None clears it.
    /// </summary>
    [Fact]
    public async Task A_metric_source_is_sent_and_a_half_typed_one_is_left_out_task_c77aec67()
    {
        var core = new FakeCore();
        var goals = await LoadedWithMetrics(core);
        var goal = Assert.Single(goals.Goals);

        core.AnswerOk("setListGoals", MetricAnswer());
        await goals.SaveAsync(
            [GoalsViewModel.Draft(goal, "Cut churn", null, "5", null, goal.TargetDate, new MetricSource("c2", "mau"))],
            []);
        var sent = core.Sent.Last(json => json.Contains("\"kind\":\"setListGoals\""));
        Assert.Contains("\"source\":{\"connectorId\":\"c2\",\"metricKey\":\"mau\"}", sent);
        Assert.Contains("\"direction\":\"up\"", sent);

        var halfTyped = GoalsViewModel.Draft(goal, "Cut churn", null, "5", null, null, new MetricSource("c2", " "));
        Assert.NotNull(halfTyped.Metric);
        Assert.Null(halfTyped.Metric!.Source);
        Assert.Null(GoalsViewModel.Draft(goal, "Cut churn", null, "5", null, null, null).Metric?.Source);
        Assert.Null(GoalsViewModel.Draft(null, "New", null, null, null, null, new MetricSource("", "mau")).Metric);
    }

    /// <summary>
    /// What a source can be picked from: the project's metric connectors, read when the editor
    /// opens. A list in no project has none to read, so nothing is asked.
    /// </summary>
    [Fact]
    public async Task The_source_picker_offers_the_projects_metric_connectors_task_c77aec67()
    {
        var core = new FakeCore();
        var goals = await LoadedWithMetrics(core);
        core.AnswerOk("getProjectConnectors", new
        {
            projectId = "p1",
            connectors = new object[]
            {
                new { id = "c1", projectId = "p1", kind = "metric", serviceKey = "posthog", name = "PostHog", state = "ok" },
                new { id = "c3", projectId = "p1", kind = "experiment", serviceKey = "growthbook", name = "GrowthBook", state = "ok" },
            },
        });

        await goals.LoadSourcesAsync();

        Assert.Contains(core.Sent, json => json.Contains("\"kind\":\"getProjectConnectors\"") && json.Contains("\"p1\""));
        Assert.Equal(["c1"], goals.MetricConnectors.Select(connector => connector.Id));

        var orphan = new FakeCore().AnswerOk("getListGoals", ListAnswer(projectId: null));
        var noProject = new GoalsViewModel(orphan);
        await noProject.LoadForListAsync("l1");
        await noProject.LoadSourcesAsync();
        Assert.DoesNotContain(orphan.Sent, json => json.Contains("\"getProjectConnectors\""));
        Assert.Empty(noProject.MetricConnectors);
    }

    /// <summary>
    /// An enforced guardrail's limit is a metric check: a source, at most or at least, and a
    /// threshold. What the editor does not show (the unit, the server's reading) rides along; a
    /// policy check it cannot edit is kept; stated drops the check.
    /// </summary>
    [Fact]
    public async Task An_enforced_guardrails_limit_is_sent_as_a_metric_check_task_c77aec67()
    {
        var goals = await LoadedWithMetrics(new FakeCore());
        var spend = goals.Guardrails[0];
        var policy = goals.Guardrails[1];

        var limit = GoalsViewModel.LimitOf(spend);
        Assert.Equal(new MetricSource("c1", "spend"), limit?.Source);
        Assert.Equal("<=", limit?.Op);
        Assert.Equal(100.0, limit?.Threshold);
        Assert.Null(GoalsViewModel.LimitOf(policy));

        var raised = GoalsViewModel.Draft(spend, "Spend under budget", "enforced",
            new MetricLimit(new MetricSource("c1", "spend"), ">=", 250));
        var check = raised.Check!.Value;
        Assert.Equal("metric", check.GetProperty("type").GetString());
        Assert.Equal(">=", check.GetProperty("op").GetString());
        Assert.Equal(250.0, check.GetProperty("threshold").GetDouble());
        Assert.Equal("spend", check.GetProperty("source").GetProperty("metricKey").GetString());
        Assert.Equal("USD", check.GetProperty("unit").GetString());

        var linked = GoalsViewModel.Draft(null, "Keep errors low", "enforced",
            new MetricLimit(new MetricSource("c1", "errors"), "<=", null)).Check!.Value;
        Assert.False(linked.TryGetProperty("op", out _));
        Assert.False(linked.TryGetProperty("threshold", out _));

        Assert.Equal("policy", GoalsViewModel.Draft(policy, "Ask before deploying", "enforced",
            new MetricLimit(null, "<=", null)).Check!.Value.GetProperty("type").GetString());
        Assert.Null(GoalsViewModel.Draft(spend, "Spend under budget", "enforced", new MetricLimit(new MetricSource("c1", ""), "<=", 5)).Check);
        Assert.Null(GoalsViewModel.Draft(spend, "Spend under budget", "stated",
            new MetricLimit(new MetricSource("c1", "spend"), "<=", 5)).Check);
    }
}
