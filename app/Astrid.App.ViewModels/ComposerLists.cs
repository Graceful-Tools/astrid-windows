using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// What the core's <c>composer</c> rule is told about a list (tasks 1c84c554, 6f248704): the list
/// in the core's wire shape, as far as <c>listMembers</c> describes it.
/// </summary>
/// <remarks>
/// One place, because the list, the board column and the project view all ask the same question
/// about the same lists, and a field one of them forgot would gate that surface differently.
/// <c>listMembers</c> answers from the cache, so building this never waits on the network.
/// </remarks>
internal static class ComposerLists
{
    /// <summary>
    /// The list as the rule reads it. A privacy the core does not know is left out rather than
    /// sent: an unknown value would fail the whole question.
    /// </summary>
    public static object From(ListSettings settings) => new
    {
        id = settings.ListId,
        name = settings.Name,
        ownerId = settings.OwnerId,
        privacy = settings.Privacy?.ToUpperInvariant() is "PRIVATE" or "SHARED" or "PUBLIC"
            ? settings.Privacy.ToUpperInvariant()
            : null,
        listMembers = settings.Members
            .Select(member => new { userId = member.UserId, role = member.Role })
            .ToArray(),
    };

    /// <summary>
    /// Read one list's roster through the core, or null when the cache cannot describe it.
    /// </summary>
    public static async Task<ListSettings?> ReadAsync(IAstridCore core, string listId,
        CancellationToken cancellationToken)
    {
        var response = await core.CallAsync(Commands.ListMembers(listId), cancellationToken);
        return response.Ok ? response.Read<ListSettings>() : null;
    }
}
