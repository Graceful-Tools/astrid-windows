using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>One switch of a multi-select filter, as the sheet draws it (task d5c40949).</summary>
/// <remarks>
/// The core's <see cref="FilterToggle"/> with the field it belongs to, because a check box is drawn
/// one at a time and has to know which filter it writes. Kept across redraws, so the box that was
/// pressed keeps the focus.
/// </remarks>
public sealed class FilterSwitch : ObservableObject
{
    internal FilterSwitch(string field, FilterToggle toggle)
    {
        Field = field;
        Id = toggle.Id;
        Title = toggle.Title;
        Update(toggle);
    }

    public string Field { get; }

    public string Id { get; }

    /// <summary>The words themselves, not a key.</summary>
    public string Title { get; }

    public bool IsShown { get; private set; }

    /// <summary>What a tap writes: the filter's whole new value.</summary>
    public string? Value { get; private set; }

    internal void Update(FilterToggle toggle)
    {
        IsShown = toggle.IsShown;
        Value = toggle.Value;
        Redraw();
    }

    /// <summary>
    /// Say what is saved, changed or not. A check box flips itself when it is pressed, so after a
    /// refused save it is the box that is wrong and not this.
    /// </summary>
    internal void Redraw() => Raise(nameof(IsShown));
}

/// <summary>One group of the Sort &amp; Filters sheet, kept across redraws.</summary>
/// <remarks>
/// Every tap redraws the sheet from the core. Replacing the groups rebuilt every control: the one
/// just pressed lost the focus, and the sheet scrolled to wherever the focus went. For a
/// multi-select, where one tap follows another, that is unusable. So a group is updated in place.
/// </remarks>
public sealed class FilterGroupView : ObservableObject
{
    internal FilterGroupView(FilterGroup group)
    {
        Field = group.Field;
        TitleKey = group.TitleKey;
        IsMulti = group.IsMulti;
        TryUpdate(group);
    }

    public string Field { get; }

    public string TitleKey { get; }

    /// <summary>Whether this is drawn as switches rather than radio buttons.</summary>
    public bool IsMulti { get; }

    /// <summary>The choices of a single-choice group.</summary>
    public IReadOnlyList<FilterPick> Picks { get; private set; } = [];

    /// <summary>The choices of a multi-select.</summary>
    public IReadOnlyList<FilterSwitch> Switches { get; private set; } = [];

    /// <summary>The way back to everything; null while nothing is hidden.</summary>
    public FilterShowAll? ShowAll { get; private set; }

    public bool CanShowAll => ShowAll is not null;

    public string ShowAllKey => ShowAll?.TitleKey ?? string.Empty;

    /// <summary>Take the core's new answer, or say this is a different group.</summary>
    internal bool TryUpdate(FilterGroup group)
    {
        if (group.Field != Field || group.TitleKey != TitleKey || group.IsMulti != IsMulti)
        {
            return false;
        }
        if (!Picks.SequenceEqual(group.Picks))
        {
            Picks = group.Picks;
            Raise(nameof(Picks));
        }
        var toggles = group.Multi?.Toggles ?? [];
        if (Switches.Select(row => (row.Id, row.Title)).SequenceEqual(toggles.Select(to => (to.Id, to.Title))))
        {
            foreach (var (row, toggle) in Switches.Zip(toggles))
            {
                row.Update(toggle);
            }
        }
        else
        {
            Switches = toggles.Select(toggle => new FilterSwitch(Field, toggle)).ToList();
            Raise(nameof(Switches));
        }
        ShowAll = group.Multi?.ShowAll;
        Raise(nameof(ShowAllKey));
        Raise(nameof(CanShowAll));
        return true;
    }
}

/// <summary>
/// Writes a multi-select filter, one tap at a time (task d5c40949, ADEV-1452).
/// </summary>
/// <remarks>
/// Each switch's value is the filter's whole new setting, right only for the sheet it was drawn
/// with. Somebody hiding three states taps faster than a project saves, and the second tap's drawn
/// value would undo the first. So taps queue, and each reads the current value at its turn.
/// </remarks>
public sealed class FilterSwitches
{
    private readonly SemaphoreSlim _turn = new(1, 1);

    /// <summary>Set one switch.</summary>
    public Task SetAsync(IFilterSheet sheet, string field, string id, bool show) =>
        WriteAsync(sheet, field, group =>
            group.Switches.FirstOrDefault(each => each.Id == id) is { } row && row.IsShown != show
                ? (true, row.Value)
                : (false, null));

    /// <summary>Show everything again.</summary>
    public Task ShowAllAsync(IFilterSheet sheet, string field) =>
        WriteAsync(sheet, field, group => (group.CanShowAll, group.ShowAll?.Value));

    private async Task WriteAsync(IFilterSheet sheet, string field,
        Func<FilterGroupView, (bool Changes, string? Value)> choose)
    {
        await _turn.WaitAsync();
        try
        {
            var group = sheet.FrequentFilterGroups.Concat(sheet.OtherFilterGroups)
                .FirstOrDefault(each => each.Field == field);
            if (group is null || choose(group) is not { Changes: true } choice)
            {
                return;
            }
            if (!await sheet.SetFilterAsync(field, choice.Value))
            {
                foreach (var row in group.Switches)
                {
                    row.Redraw();
                }
            }
        }
        finally
        {
            _turn.Release();
        }
    }
}
