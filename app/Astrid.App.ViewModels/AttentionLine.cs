using System.Globalization;

namespace Astrid.App.ViewModels;

/// <summary>
/// What an escalated Inbox card says under its title: the reason, then how long ago (task
/// <c>5d117b30</c>). Whether there is anything to say is the core's answer; this only words it.
/// </summary>
public static class AttentionLine
{
    /// <summary>
    /// How long ago, in the coarsest whole unit: <c>3d</c>, <c>5h</c>, <c>7m</c>, at least
    /// <c>1m</c>. Empty when there is no time. The same text as web's <c>ageLabel</c> and the
    /// core's <c>attention::age_label</c>, which the core does not put on the wire.
    /// </summary>
    public static string Age(string? at, DateTimeOffset now)
    {
        if (!DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var since))
        {
            return string.Empty;
        }
        var ago = now - since;
        if (ago.TotalDays >= 1)
        {
            return $"{(int)ago.TotalDays}d";
        }
        return ago.TotalHours >= 1
            ? $"{(int)ago.TotalHours}h"
            : $"{Math.Max(1, (int)ago.TotalMinutes)}m";
    }

    /// <summary>The line: the words with the age in them, and no trailing separator without one.</summary>
    /// <param name="words">The reason's words, with <c>{0}</c> where the age goes.</param>
    /// <param name="at">The core's instant, or null.</param>
    /// <param name="now">The reader's now.</param>
    public static string Say(string words, string? at, DateTimeOffset now) =>
        string.Format(CultureInfo.CurrentCulture, words, Age(at, now)).TrimEnd(' ', '·');

    /// <summary>What a screen reader hears: the label, then the line.</summary>
    public static string Spoken(string label, string line) => string.Concat(label, ": ", line);
}
