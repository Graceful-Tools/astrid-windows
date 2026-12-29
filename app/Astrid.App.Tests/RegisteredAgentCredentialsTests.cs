using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// The pair a registered agent signs in with (task <c>2f501aa8</c>, ADEV-1429). The server sends it
/// once, under <c>oauth</c>, and the token request needs both halves.
/// </summary>
public sealed class RegisteredAgentCredentialsTests
{
    /// <summary>The whole answer of astrid-web's <c>custom-agents/register</c> route, in its shape.</summary>
    private static readonly object Registered = new
    {
        agent = new
        {
            id = "a1",
            email = "builder.oc@astrid.cc",
            name = "builder (Custom Agent)",
            aiAgentType = "openclaw_worker",
            kind = "custom",
            ownerId = "me",
        },
        oauth = new
        {
            clientId = "astrid_client_builder",
            clientSecret = "shown-once",
            scopes = new[] { "tasks:read", "tasks:write" },
        },
        config = new
        {
            sseEndpoint = "https://astrid.cc/api/v1/agent/events",
            apiBase = "https://astrid.cc/api/v1",
            tokenEndpoint = "https://astrid.cc/api/v1/oauth/token",
        },
    };

    [Fact]
    public async Task Task2f501aa8_registering_an_agent_hands_back_its_id_and_secret()
    {
        var core = new FakeCore()
            .AnswerOk("registerCustomAgent", Registered)
            .AnswerOk("customAgents", new[] { new { id = "a1", name = "builder (Custom Agent)", kind = "custom" } });
        var agents = new SettingsViewModel(core).Agents;

        var made = await agents.RegisterAgentAsync(" builder ");

        Assert.Equal("astrid_client_builder", made?.ClientId);
        Assert.Equal("shown-once", made?.ClientSecret);
        Assert.Equal("a1", Assert.Single(agents.CustomAgents).Id);
        Assert.Contains("\"builder\"", core.Sent.Single(json => json.Contains("registerCustomAgent")));
    }

    [Fact]
    public async Task Task2f501aa8_a_refused_name_hands_back_nothing_and_says_why()
    {
        var core = new FakeCore().AnswerFailure("registerCustomAgent", AstridFailureKind.Refused);
        var agents = new SettingsViewModel(core).Agents;

        Assert.Null(await agents.RegisterAgentAsync("builder"));
        Assert.NotNull(agents.ErrorMessage);
    }
}
