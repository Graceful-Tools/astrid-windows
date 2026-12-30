namespace Astrid.App.ViewModels;

/// <summary>
/// An agent that can answer Messages from the person's own computer (task fca90c96). The setup
/// steps, the command and the note all take their words from here.
/// </summary>
/// <param name="Harness">Its name in the command's <c>--harness</c>, and the agent the key is made for.</param>
/// <param name="Name">The program's own name. Not translated.</param>
/// <param name="Plan">Whose plan pays for the replies. Not translated.</param>
/// <param name="InstallKey">The first step, which may take <paramref name="Name"/>.</param>
/// <param name="ModelNoteKey">The line about its model, when it has one.</param>
public sealed record MessagesAgent(
    string Harness, string Name, string Plan, string InstallKey, string? ModelNoteKey = null)
{
    /// <summary>
    /// Those the helper accepts: web's <c>CHAT_HARNESSES</c>. One is added there only once it is
    /// proven to use Astrid's tools and nothing else. The first is chosen by default.
    /// </summary>
    public static IReadOnlyList<MessagesAgent> All { get; } =
    [
        new("claude", "Claude Code", "Claude", "chat.computer.install_agent", "chat.computer.model_note"),
        // Its helper reads the sign-in of GitHub's command line, not Copilot's own.
        new("copilot", "GitHub Copilot", "GitHub Copilot", "chat.computer.install_copilot"),
        new("codex", "Codex", "ChatGPT", "chat.computer.install_agent"),
    ];
}
