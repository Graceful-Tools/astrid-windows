using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// Connect an agent and Add a connection, drawn from the core's connection catalog (task
/// 864ff856; astrid-web DESIGN_SYSTEM.md → Agents &amp; Connections screen). Every step on screen is
/// the core's text: these read the real catalog through the FFI and compare against it.
/// </summary>
public class ConnectionFlowViewModelTests
{
    private const string Origin = "https://astrid.cc";
    private const string Domain = "astrid.cc";

    private static IReadOnlyList<ConnectionCatalogEntry> Catalog() => AstridClient.ConnectionCatalog("Astrid", Domain);

    private static ConnectionFlowViewModel Connect(bool astridCanRun = true) =>
        ConnectionFlowViewModel.ForAgent(Catalog(), "Claude", "claude", "claude", astridCanRun, Origin, Domain, "Astrid");

    private static ConnectionFlowViewModel Add(string direction) =>
        ConnectionFlowViewModel.ForAdd(Catalog(), direction, Origin, Domain, "Astrid");

    [Fact]
    public void Connect_an_agent_I_run_it_shows_the_core_catalog_steps_ending_in_test_task_864ff856()
    {
        var catalog = Catalog();
        Assert.NotEmpty(catalog);
        var flow = Connect();
        Assert.Equal(ConnectionFlowStage.Choose, flow.Stage);

        flow.ChooseSelf();

        Assert.Equal(ConnectionFlowStage.Steps, flow.Stage);
        Assert.Equal("polling", flow.ChosenMode);
        Assert.Equal("claude-code", flow.Current?.Id);
        // The core's words, every one; nothing Windows wrote.
        Assert.Equal(
            catalog.Single(entry => entry.Id == "claude-code").Steps.Select(step => step.Text),
            flow.Steps.Select(step => step.Text));
        Assert.True(flow.Steps.Count <= 3);
        Assert.True(flow.Steps[^1].IsTest);
        Assert.Equal(1, flow.Steps[0].Number);
        Assert.Equal("claude mcp add --transport http astrid https://astrid.cc/mcp", flow.Snippet);
        Assert.Equal("claude@astrid.cc", flow.WorksAsAddress);
    }

    [Fact]
    public void Astrid_runs_it_asks_for_the_provider_key_with_the_core_s_steps_task_864ff856()
    {
        var flow = Connect();
        Assert.True(flow.AstridCanRun);

        flow.ChooseAstrid();

        Assert.Equal(ConnectionFlowStage.Key, flow.Stage);
        Assert.Equal("api", flow.ChosenMode);
        Assert.Equal("claude", flow.KeyServiceId);
        Assert.Equal("provider-claude", flow.Current?.Id);
        Assert.True(flow.Steps[^1].IsTest);

        flow.Back();
        Assert.Equal(ConnectionFlowStage.Choose, flow.Stage);
        Assert.False(Connect(astridCanRun: false).AstridCanRun);
    }

    [Fact]
    public void Add_lists_the_catalog_for_its_direction_with_something_else_last_task_864ff856()
    {
        var inbound = Add("inbound");
        Assert.Equal(ConnectionFlowStage.Pick, inbound.Stage);
        Assert.All(inbound.Listed, entry => Assert.Equal("inbound", entry.Direction));
        Assert.DoesNotContain(inbound.Listed, entry => entry.SomethingElse);
        Assert.Contains(inbound.Elsewhere, entry => entry.Id == "rest-api");
        Assert.True(inbound.HasElsewhere);

        inbound.Query = "curs";
        Assert.Equal(["cursor"], inbound.Listed.Select(entry => entry.Id));
        Assert.False(inbound.IsEmptyResult);

        inbound.Query = "nothing could match this";
        Assert.Empty(inbound.Listed);
        Assert.True(inbound.IsEmptyResult);

        var outbound = Add("outbound");
        Assert.All(outbound.Listed, entry => Assert.Equal("outbound", entry.Direction));
        Assert.False(outbound.HasElsewhere);
    }

    [Fact]
    public void Picking_asks_works_as_only_when_it_can_be_either_task_864ff856()
    {
        var flow = Add("inbound");
        flow.Pick("claude-code");
        Assert.Equal(ConnectionFlowStage.WorksAs, flow.Stage);
        Assert.Equal(["claude"], flow.WorksAsAgents);

        flow.ChooseWorksAs(null);
        Assert.Equal(ConnectionFlowStage.Steps, flow.Stage);
        Assert.Null(flow.WorksAsAddress);

        // A single fixed identity needs no question, and mints for that agent.
        var server = Add("inbound");
        server.Pick("webhook-server");
        Assert.Equal(ConnectionFlowStage.Steps, server.Stage);
        Assert.Equal("webhookServer", server.MintPreset);
        Assert.Equal("claude", server.MintMailbox);

        // One of several agents is asked.
        var actions = Add("inbound");
        actions.Pick("github-actions");
        Assert.Equal(ConnectionFlowStage.WorksAs, actions.Stage);
        actions.ChooseWorksAs("codex");
        Assert.Equal("githubActions", actions.MintPreset);
        Assert.Equal("codex", actions.MintMailbox);
        // The queue-gate workflow is the core's template since ADEV-465 (task f37ae741's pin
        // bump), so the flow gives it here, filled for the chosen agent and this server.
        Assert.NotNull(actions.Snippet);
        Assert.StartsWith("name: ", actions.Snippet);
        Assert.Contains("astrid-agent queue --agent codex ", actions.Snippet);
        Assert.Contains("ASTRID_API_URL: https://astrid.cc\n", actions.Snippet);
        Assert.DoesNotContain("{mailbox}", actions.Snippet);
        Assert.DoesNotContain("{origin}", actions.Snippet);

        var rest = Add("inbound");
        rest.Pick("rest-api");
        Assert.Equal(ConnectionFlowStage.Steps, rest.Stage);
        Assert.Equal("https://astrid.cc/api/v1/oauth/token", rest.Snippet);

        var key = Add("outbound");
        key.Pick("provider-openai");
        Assert.Equal(ConnectionFlowStage.Steps, key.Stage);
        Assert.Equal("openai", key.KeyServiceId);
        Assert.Null(key.MintPreset);
    }
}
