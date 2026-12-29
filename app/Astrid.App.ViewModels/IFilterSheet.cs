using System.Collections.ObjectModel;
using System.ComponentModel;
using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// What the header's Sort &amp; Filters draws from: the open list's, or the project view's while it
/// is open (task 4519f4a6, ADEV-713).
/// </summary>
/// <remarks>
/// One flyout, two sources. Which groups exist, what each pick means and where a pick is saved are
/// each source's core command (<c>filterOptions</c> and <c>setFilter</c> for a list,
/// <c>projectViewFilterOptions</c> and <c>saveProjectBoardRows</c> for a project); the flyout only
/// draws the groups and hands a pick back. <see cref="ShellViewModel.Filters"/> says which one is on
/// screen.
/// </remarks>
public interface IFilterSheet : INotifyPropertyChanged
{
    /// <summary>The popover's first tier: sort, show tasks, assignee, when the core sent them.</summary>
    ObservableCollection<FilterGroupView> FrequentFilterGroups { get; }

    /// <summary>Everything else the core sent, in its order, behind "All filters".</summary>
    ObservableCollection<FilterGroupView> OtherFilterGroups { get; }

    /// <summary>Whether anything narrows what is shown.</summary>
    bool IsFiltered { get; }

    /// <summary>Whether this person may make their view the default for everyone.</summary>
    bool CanSetDefaultView { get; }

    /// <summary>Whether there is a default view to go back to.</summary>
    bool CanReturnToDefaultView { get; }

    /// <summary>Fetch the groups, as the flyout opens.</summary>
    Task LoadFiltersAsync(CancellationToken cancellationToken = default);

    /// <summary>Save one choice, then redraw. A null <paramref name="value"/> clears the filter.</summary>
    Task<bool> SetFilterAsync(string field, string? value, CancellationToken cancellationToken = default);
}

/// <summary>
/// The popover's two tiers, split once for both sources (task fdd8ef7f, Option 3).
/// </summary>
public static class FilterTiers
{
    /// <summary>
    /// The filters people reach for most, in the order the popover leads with them: sort, show
    /// tasks, assignee — web's own frequency ordering (AWTD-1271).
    /// </summary>
    /// <remarks>
    /// Which groups EXIST, and what each pick means, stays the core's; this only says which of them
    /// lead. It is a presentation order, written once here, and belongs in the core as a group
    /// property when a second client adopts the two tiers.
    /// </remarks>
    private static readonly string[] FrequentFields = ["sortBy", "filterCompletion", "filterAssignee"];

    /// <summary>
    /// The groups this build can draw. A kind it does not know is left out, never drawn as a radio
    /// group (core CONTRACTS D81; task d5c40949).
    /// </summary>
    public static IReadOnlyList<FilterGroup> Drawable(IReadOnlyList<FilterGroup> groups) =>
        groups.Where(group => group.IsKnown).ToList();

    /// <summary>
    /// Put <paramref name="groups"/> into the two tiers. A group already on the sheet is updated
    /// where it is, so the control somebody just pressed stays (task d5c40949).
    /// </summary>
    public static void Split(IReadOnlyList<FilterGroup> groups,
        ObservableCollection<FilterGroupView> frequent, ObservableCollection<FilterGroupView> other)
    {
        groups = Drawable(groups);
        Draw(frequent, FrequentFields
            .Select(field => groups.FirstOrDefault(group => group.Field == field))
            .OfType<FilterGroup>()
            .ToList());
        Draw(other, groups.Where(group => !FrequentFields.Contains(group.Field)).ToList());
    }

    private static void Draw(ObservableCollection<FilterGroupView> drawn, IReadOnlyList<FilterGroup> groups)
    {
        for (var at = 0; at < groups.Count; at++)
        {
            if (at == drawn.Count)
            {
                drawn.Add(new FilterGroupView(groups[at]));
            }
            else if (!drawn[at].TryUpdate(groups[at]))
            {
                drawn[at] = new FilterGroupView(groups[at]);
            }
        }
        while (drawn.Count > groups.Count)
        {
            drawn.RemoveAt(drawn.Count - 1);
        }
    }
}
