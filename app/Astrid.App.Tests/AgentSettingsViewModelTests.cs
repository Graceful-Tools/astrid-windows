using Astrid.App.ViewModels;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>The AI agents page: the hub, the credentials, the webhook.</summary>
public sealed class AgentSettingsViewModelTests
{
    private static object Token(string id, string actsAs, string status, string? lastUsedAt) => new
    {
        id,
        kind = "accessToken",
        category = "token",
        owner = (string?)null,
        name = id,
        actsAs,
        scopes = new[] { "tasks:read" },
        createdAt = "2026-05-01T10:00:00Z",
        lastUsedAt,
        status,
        revocable = true,
        manageIn = "agents",
    };

    /// <summary>
    /// Task b0693462: one row per agent in the core's <c>agentRows</c> order, each showing the
    /// mailbox the core's <c>agentIdentity</c> gives for its mode, and Connected or Not connected
    /// by the core's <c>agentRowStatus</c> — the rule web's row asks, fed the same inputs: the
    /// mode, whether Astrid's credential is in place, the connections filed on the row, whether a
    /// webhook server is active, and the latest work as the agent. One action per row: Connect
    /// when not connected, Manage when connected.
    /// </summary>
    [Fact]
    public async Task Agent_rows_are_connected_by_the_core_s_rule_task_b0693462()
    {
        var domain = BrandDefaults.Domain;
        var core = new FakeCore()
            .AnswerOk("agents", new
            {
                agents = new[]
                {
                    new { id = "claude", name = "Claude", mode = "api", modes = new[] { "api", "polling", "webhook", "off" } },
                    new { id = "openai", name = "Codex", mode = "polling", modes = new[] { "api", "polling", "webhook", "off" } },
                    new { id = "muse", name = "Muse", mode = "off", modes = new[] { "polling", "off" } },
                    new { id = "copilot", name = "GitHub Copilot", mode = "api", modes = new[] { "api", "polling", "off" } },
                    new { id = "gemini", name = "Gemini", mode = "webhook", modes = new[] { "api", "polling", "webhook", "off" } },
                },
                modes = new Dictionary<string, string>(),
                credentials = new[] { new { serviceId = "claude", name = "Anthropic", configured = true } },
                copilot = new { connected = true },
            })
            .AnswerOk("connections", new
            {
                connections = Array.Empty<object>(),
                reviewCount = 0,
                sections = new[]
                {
                    new
                    {
                        titleKey = "connections.category.token",
                        showsOwnerBadges = false,
                        rows = new[]
                        {
                            Token("tok-codex", "codex@" + domain, "active", "2026-11-20T09:00:00Z"),
                            Token("tok-gemini", "gemini@" + domain, "expired", "2026-10-01T09:00:00Z"),
                        },
                    },
                },
            });
        var settings = new SettingsViewModel(core);

        await settings.Agents.LoadAgentsAsync();
        await settings.Connections.LoadAsync();

        var rows = settings.Agents.Rows;
        Assert.Equal(new[] { "claude", "codex", "muse", "copilot", "gemini" }, rows.Select(row => row.Key));
        // Codex polls, so it answers as codex@, not the openai@ its mode is stored under.
        Assert.Equal(
            new[] { "claude", "codex", "muse", "copilot", "gemini" }.Select(m => $"{m}@{domain}"),
            rows.Select(row => row.Mailbox));
        // Claude: Astrid runs it on a key it holds. Codex: a live token works as it. Muse: off.
        // Copilot: signed in. Gemini: webhook mode with no active webhook server, and its only
        // token expired — filed on the row, so it is still when Gemini was last seen.
        Assert.Equal(new[] { true, true, false, true, false }, rows.Select(row => row.IsConnected));
        Assert.Equal(
            new[] { "agents.manage", "agents.manage", "agents.connect", "agents.manage", "agents.connect" },
            rows.Select(row => row.ActionKey));
        Assert.Equal("2026-11-20T09:00:00Z", rows[1].LastSeen);
        Assert.Equal("2026-10-01T09:00:00Z", rows[4].LastSeen);
        Assert.Null(rows[0].LastSeen);
        // The mode combo and the key box live in the row's Manage view now.
        Assert.Equal("polling", rows[1].Mode);
        Assert.Equal(4, rows[1].Modes.Count);
        Assert.True(rows[0].TakesKey);
        Assert.False(rows[3].TakesKey);
    }

    /// <summary>
    /// Task f37ae741 ("an agent shows the same Connected state as on web"), with 9bbbb8dc: a
    /// polling agent with no live connection is Connected when a connection worked as it in the
    /// last 14 days, which web reads from the agent-modes route's <c>lastWorkedAt</c> (ADEV-437).
    /// The core passes that map through from astrid-core c03876a (ADEV-459); before it, Windows
    /// showed such an agent Not connected while web showed it Connected. The map is keyed by full
    /// address, as web's agent-hub.tsx looks it up, and a stale entry does not count.
    /// </summary>
    [Fact]
    public async Task A_polling_agent_that_worked_recently_is_connected_as_on_web_task_f37ae741()
    {
        var domain = BrandDefaults.Domain;
        var recent = DateTimeOffset.UtcNow.AddDays(-2).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var core = new FakeCore()
            .AnswerOk("agents", new
            {
                agents = new[]
                {
                    new { id = "claude", name = "Claude", mode = "polling", modes = new[] { "api", "polling", "webhook", "off" } },
                    new { id = "gemini", name = "Gemini", mode = "polling", modes = new[] { "api", "polling", "webhook", "off" } },
                },
                modes = new Dictionary<string, string>(),
                credentials = Array.Empty<object>(),
                copilot = new { connected = false },
                lastWorkedAt = new Dictionary<string, string>
                {
                    ["claude@" + domain] = recent,
                    ["gemini@" + domain] = "2026-01-01T00:00:00Z",
                },
            });
        var settings = new SettingsViewModel(core);

        await settings.Agents.LoadAgentsAsync();

        var rows = settings.Agents.Rows.ToDictionary(row => row.Key);
        Assert.True(rows["claude"].IsConnected);
        Assert.Equal(recent, rows["claude"].LastSeen);
        Assert.False(rows["gemini"].IsConnected);
    }

    /// <summary>
    /// Task f8dc67f2 (astrid-web DESIGN_SYSTEM.md → Agents &amp; Connections, as web's
    /// agent-hub.tsx draws it): a provider key is a section 3 row, one per STORED key, named on
    /// the agent row it runs ("Used by {agent}") and opening that row to change it. The key is
    /// edited once, in the row's Manage view and only in api mode; the webhook settings are drawn
    /// only in the Manage view of an agent row in webhook mode.
    /// </summary>
    [Fact]
    public async Task Provider_keys_are_section_3_rows_and_the_webhook_lives_on_its_agent_task_f8dc67f2()
    {
        var core = new FakeCore().AnswerOk("agents", new
        {
            agents = new[]
            {
                new { id = "claude", name = "Claude", mode = "api", modes = new[] { "api", "polling", "webhook", "off" } },
                new { id = "openai", name = "Codex", mode = "polling", modes = new[] { "api", "polling", "webhook", "off" } },
                new { id = "gemini", name = "Gemini", mode = "webhook", modes = new[] { "api", "polling", "webhook", "off" } },
            },
            modes = new Dictionary<string, string>(),
            credentials = new[]
            {
                new { serviceId = "claude", name = "Anthropic", configured = true },
                new { serviceId = "openai", name = "OpenAI", configured = false },
            },
            copilot = new { connected = false },
        });
        var agents = new SettingsViewModel(core).Agents;

        await agents.LoadAgentsAsync();

        // Only the stored key, named by its service and by the agent it runs.
        var key = Assert.Single(agents.ProviderKeys);
        Assert.Equal("claude", key.ServiceId);
        Assert.Equal("Anthropic", key.Label);
        Assert.Equal("Claude", key.UsedBy);
        Assert.Equal("claude", key.RowKey);
        Assert.True(agents.HasProviderKeys);

        var rows = agents.Rows.ToDictionary(row => row.Key);
        // The key box: Claude runs on Astrid's key; Codex is polled, so it has none to show.
        Assert.True(rows["claude"].ShowsKeyBox);
        Assert.False(rows["codex"].ShowsKeyBox);
        Assert.False(rows["gemini"].ShowsKeyBox);
        // The webhook block: only on the agent in webhook mode, bound to the page's settings.
        Assert.Equal(new[] { "gemini" }, agents.Rows.Where(row => row.ShowsWebhook).Select(row => row.Key));
        Assert.Same(agents, rows["gemini"].WebhookHost);
        Assert.Null(rows["claude"].WebhookHost);

        // Manage on the key row opens the agent row, and pressing it again leaves it open.
        agents.OpenRow("claude");
        agents.OpenRow("claude");
        Assert.True(agents.Rows.Single(row => row.Key == "claude").IsExpanded);
    }

    /// <summary>No key stored: section 3 says so rather than drawing an empty group.</summary>
    [Fact]
    public async Task No_stored_key_says_so_task_f8dc67f2()
    {
        var core = new FakeCore().AnswerOk("agents", new
        {
            agents = Array.Empty<object>(),
            modes = new Dictionary<string, string>(),
            credentials = new[] { new { serviceId = "claude", name = "Anthropic", configured = false } },
            copilot = new { connected = false },
        });
        var agents = new SettingsViewModel(core).Agents;

        await agents.LoadAgentsAsync();

        Assert.Empty(agents.ProviderKeys);
        Assert.False(agents.HasProviderKeys);
    }

    /// <summary>
    /// Each row arrives from the core with its mode and the modes it may be offered resolved, so
    /// no control that shows an agent has to join the server's map or know which are locked.
    /// </summary>
    [Fact]
    public async Task An_agents_mode_and_choices_come_resolved_from_the_core()
    {
        var core = new FakeCore().AnswerOk("agents", new
        {
            agents = new[]
            {
                new { id = "claude", name = "Claude", email = "claude@astrid.cc", mode = "api", locked = false,
                      modes = new[] { "api", "polling", "webhook", "off" } },
                new { id = "gemini", name = "Gemini", email = "gemini@astrid.cc", mode = "webhook", locked = false,
                      modes = new[] { "api", "polling", "webhook", "off" } },
            },
            modes = new Dictionary<string, string> { ["claude"] = "api", ["gemini"] = "webhook" },
            credentials = new[]
            {
                new { serviceId = "openai", name = "OpenAI", configured = true },
                new { serviceId = "anthropic", name = "Anthropic", configured = false },
            },
        });
        var view = new SettingsViewModel(core).Agents;

        await view.LoadAgentsAsync();

        Assert.Equal("api", view.Agents[0].Mode);
        Assert.False(view.Agents[0].NeedsOwnCredential);
        Assert.Equal("webhook", view.Agents[1].Mode);
        Assert.True(view.Agents[1].NeedsOwnCredential);
        Assert.Equal(4, view.Agents[1].Modes.Count);
        Assert.True(view.Credentials[0].Configured);
    }

    /// <summary>An agent the core sends without a mode is off, not unknown.</summary>
    [Fact]
    public async Task An_agent_with_no_mode_is_off()
    {
        var core = new FakeCore().AnswerOk("agents", new
        {
            agents = new[] { new { id = "astrid", name = "Astrid" } },
            modes = new Dictionary<string, string>(),
            credentials = Array.Empty<object>(),
        });
        var view = new SettingsViewModel(core).Agents;

        await view.LoadAgentsAsync();

        Assert.Equal("off", view.Agents[0].Mode);
    }

    /// <summary>
    /// A harness the account runs itself — Muse, a CLI with no executor on the server — is a row
    /// whose chooser offers polling and off and nothing the server would refuse (task 42349da6).
    /// The row comes from the server's list, so a new CLI needs no build here.
    /// </summary>
    [Fact]
    public async Task A_locked_harness_agent_offers_only_polling_and_off()
    {
        var core = new FakeCore().AnswerOk("agents", new
        {
            agents = new[]
            {
                new { id = "muse", name = "Muse", email = "muse@astrid.cc", mode = "polling", locked = true,
                      modes = new[] { "polling", "off" } },
            },
            modes = new Dictionary<string, string> { ["muse"] = "polling" },
            credentials = Array.Empty<object>(),
        });
        var view = new SettingsViewModel(core).Agents;

        await view.LoadAgentsAsync();

        var muse = Assert.Single(view.Agents);
        Assert.Equal("Muse", muse.Name);
        Assert.True(muse.Locked);
        Assert.Equal(new[] { "polling", "off" }, muse.Modes);
    }

    /// <summary>
    /// The model behind @astrid (task 810e1876): the options and the choice come from the core;
    /// choosing sends the agent's id, choosing "let Astrid choose" sends none, and the page
    /// redraws from what the core answers.
    /// </summary>
    [Fact]
    public async Task The_model_behind_astrid_is_listed_chosen_and_cleared_task_810e1876()
    {
        var core = new FakeCore()
            .AnswerOk("astridModel", new
            {
                options = new[]
                {
                    new { id = "claude-agent", name = "Claude", service = "claude", serviceLabel = "claude", isSelected = true },
                    new { id = "own", name = "Mine", service = "openclaw", serviceLabel = "Custom Agent", isSelected = false },
                },
                selected = "claude-agent",
            })
            .AnswerOk("setAstridModel", new
            {
                options = new[]
                {
                    new { id = "claude-agent", name = "Claude", service = "claude", serviceLabel = "claude", isSelected = false },
                    new { id = "own", name = "Mine", service = "openclaw", serviceLabel = "Custom Agent", isSelected = true },
                },
                selected = "own",
            })
            .AnswerOk("setAstridModel", new
            {
                options = new[]
                {
                    new { id = "claude-agent", name = "Claude", service = "claude", serviceLabel = "claude", isSelected = false },
                },
                selected = (string?)null,
            });
        var view = new SettingsViewModel(core).Agents;
        Assert.False(view.NoAstridModels, "not asked yet is not none");

        await view.LoadAstridModelAsync();
        Assert.Equal(2, view.AstridModels.Count);
        Assert.True(view.HasAstridModels);
        Assert.Equal("claude-agent", view.SelectedAstridModelId);
        Assert.False(view.LetsAstridChoose);
        Assert.Equal("Custom Agent", view.AstridModels[1].ServiceLabel);

        Assert.True(await view.ChooseAstridModelAsync("own"));
        Assert.Contains(core.Sent, json => json.Contains("\"kind\":\"setAstridModel\"") && json.Contains("\"agentId\":\"own\""));
        Assert.Equal("own", view.SelectedAstridModelId);
        Assert.True(view.AstridModels[1].IsSelected);

        Assert.True(await view.ChooseAstridModelAsync(null));
        Assert.Null(view.SelectedAstridModelId);
        Assert.True(view.LetsAstridChoose);
        Assert.Single(view.AstridModels);
    }

    /// <summary>With nothing that could power it, the page says what to do rather than showing an empty list.</summary>
    [Fact]
    public async Task With_no_agent_to_choose_the_page_says_so_task_810e1876()
    {
        var core = new FakeCore().AnswerOk("astridModel", new { options = Array.Empty<object>(), selected = (string?)null });
        var view = new SettingsViewModel(core).Agents;

        await view.LoadAstridModelAsync();

        Assert.True(view.NoAstridModels);
        Assert.False(view.HasAstridModels);
    }

    /// <summary>A blank box is not a key.</summary>
    [Fact]
    public async Task An_empty_key_is_not_sent()
    {
        var core = new FakeCore();
        var view = new SettingsViewModel(core).Agents;

        Assert.False(await view.SaveCredentialAsync("openai", "   "));
        Assert.Empty(core.Sent);
    }
}
