using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// What the core's <c>composer</c> rule is told about a list (tasks 1c84c554, 6f248704): the list
/// in the core's wire shape, as far as <c>listMembers</c> describes it.
/// </summary>
/// <remarks>
/// One place, because the list, the board column and the project view all ask the same question
/// about the same lists, and a field one of them forgot would gate that surface differently.
/// <c>listMembers</c> and <c>projects</c> answer from the cache, so building this never waits on
/// the network.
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
        projectId = settings.ProjectId,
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

    /// <summary>
    /// The projects <paramref name="lists"/> are in, with their people, in the core's wire shape
    /// (task d93e8509). Empty when none of them is in one, or the cache cannot say.
    /// </summary>
    /// <remarks>
    /// A project's owner and members may add to its lists with no seat on them, and the rule can
    /// only know that from here: with no project it answers from the list's own seats alone.
    /// </remarks>
    public static async Task<IReadOnlyList<object>> ReadProjectsAsync(IAstridCore core,
        IEnumerable<ListSettings> lists, CancellationToken cancellationToken)
    {
        var ids = lists.Select(list => list.ProjectId).Where(id => !string.IsNullOrEmpty(id))
            .ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0)
        {
            return [];
        }
        var response = await core.CallAsync(Commands.Projects(), cancellationToken);
        return (response.Ok ? response.ReadArray<ProjectSummary>() : [])
            .Where(project => ids.Contains(project.Id))
            .Select(project => (object)new
            {
                id = project.Id,
                ownerId = project.OwnerId,
                members = project.Members?
                    .Select(member => new { userId = member.UserId, role = member.Role })
                    .ToArray(),
            })
            .ToList();
    }
}
