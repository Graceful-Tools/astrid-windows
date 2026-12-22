using Astrid.Core.Bindings;

namespace Astrid.App.ViewModels;

/// <summary>
/// How far back a board's Done column reaches: which period was chosen, and the core's menu for it
/// (task c8be8a46, astrid-core ADEV-1043; shared with the project board by task e68cd584).
/// </summary>
/// <remarks>
/// Which periods the menu offers, where the week starts and the day each period reaches back to are
/// the core's <c>viewOptions</c> rule. This holds only which one was chosen, per board — a list's id
/// or a project's, as web keeps it — and turns the core's local day into the instant the board
/// commands take. Kept for the session: web saves it in the browser, and no core command stores it
/// per machine yet (Decided, agent 2026-12-21, on task c8be8a46).
/// </remarks>
internal sealed class DoneSincePeriod(Func<DateTimeOffset>? now)
{
    private readonly Func<DateTimeOffset> _now = now ?? (() => DateTimeOffset.Now);
    private readonly Dictionary<string, (string Kind, DateOnly? Date)> _chosen = [];

    /// <summary>The Done menu as the core last answered it, for the board last asked about.</summary>
    public ViewOptions Menu { get; private set; } = new();

    /// <summary>The day a picked date counts from, when the board's period is <c>date</c>.</summary>
    public DateOnly? DateFor(string boardId) =>
        _chosen.TryGetValue(boardId, out var chosen) && chosen.Kind == "date" ? chosen.Date : null;

    /// <summary>Choose one of the menu's presets, or All time.</summary>
    public void Choose(string boardId, string kind) => _chosen[boardId] = (kind, null);

    /// <summary>Choose Pick a date…'s day, counted from the start of that local day.</summary>
    public void ChooseDate(string boardId, DateOnly date) => _chosen[boardId] = ("date", date);

    /// <summary>
    /// Ask the core for the menu, and say what the board commands' <c>doneSince</c> is:
    /// <c>"all"</c> for All time, else the start of the period's first local day as an RFC 3339
    /// instant, or null — the list's own window — when the core named no start.
    /// </summary>
    public string? Ask(string boardId)
    {
        string? kind = null;
        DateOnly? start = null;
        if (_chosen.TryGetValue(boardId, out var saved))
        {
            (kind, start) = saved;
        }
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_now(), TimeZoneInfo.Local).DateTime);
        Menu = AstridClient.ViewOptions(kind, today);
        if (kind == "all_time")
        {
            return "all";
        }
        if (kind != "date"
            && Menu.DoneSince.FirstOrDefault(pick => pick.IsSelected)?.Start is { } day
            && DateOnly.TryParseExact(day, "yyyy-MM-dd", out var parsed))
        {
            start = parsed;
        }
        if (start is not { } first)
        {
            return null;
        }
        var midnight = first.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, TimeZoneInfo.Local.GetUtcOffset(midnight))
            .ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// A board column's header as its Done-since control reads it: the list board's column and the
/// project board's head alike (task e68cd584).
/// </summary>
public interface IDoneSinceHeader
{
    /// <summary>Whether this header carries the Done-since menu: Done's alone.</summary>
    bool HasDoneSince { get; }

    /// <summary>The menu's rows, in the core's order, the chosen one ticked.</summary>
    IReadOnlyList<DoneSincePick> DoneSinceChoices { get; }

    /// <summary>The resource key for the menu's title.</summary>
    string DoneSinceMenuTitleKey { get; }

    /// <summary>The chosen period's label key, or null when the core ticked none.</summary>
    string? DoneSinceTitleKey { get; }

    /// <summary>The picked day, when the period is Pick a date… — the header names it.</summary>
    DateOnly? DoneSinceDate { get; }

    Task ChooseDoneSinceAsync(string kind);

    Task ChooseDoneSinceDateAsync(DateOnly date);
}
