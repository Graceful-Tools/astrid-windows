using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.IO;
using System.Text;
using Windows.UI;
using Windows.UI.Text;

namespace Astrid.App;

/// <summary>
/// A colour for a list, from the hex the server stores.
/// </summary>
/// <remarks>
/// It used to answer for a priority too, building a brush out of <c>PriorityPalette</c>'s hex. That
/// moved to the <c>PriorityOutline</c> attached property in task 82e4ad32, because a priority's colour
/// now depends on the theme — <c>priority-low</c> is a different brand value on dark — and a
/// converter is handed a value and a target type but never the element, so it has no theme to
/// resolve in. A list's colour is a person's pick out of a fixed palette and the same in every
/// theme, so it stays here.
/// </remarks>
public sealed partial class PriorityBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value switch
    {
        string hex => new SolidColorBrush(Parse(hex)),
        _ => new SolidColorBrush(Colors.Transparent),
    };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("colours are read-only in the UI");

    /// <summary>
    /// Read <c>#rrggbb</c> or <c>#aarrggbb</c>.
    /// </summary>
    /// <remarks>
    /// Anything unreadable falls back to <see cref="Colours.ListDefault"/> rather than throwing. A list colour comes
    /// from the server and from other clients; one bad value must not take the window down.
    /// </remarks>
    private static Color Parse(string hex)
    {
        var text = hex.TrimStart('#');
        if (text.Length == 6 && uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var rgb))
        {
            return Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }
        if (text.Length == 8 && uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out var argb))
        {
            return Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
        }
        return Colours.ListDefault;
    }
}

/// <summary>Turns a subtask depth into a left margin.</summary>
public sealed partial class DepthIndentConverter : IValueConverter
{
    /// <summary>
    /// How far one level of nesting moves a row, and how many levels are drawn as indent: the
    /// generated <c>layout.compact.subtask-indent</c> and <c>subtask-max-depth</c> (task 5988cf90).
    /// </summary>
    /// <remarks>
    /// Read from the resources rather than typed here — this was a hand-written 24 against the
    /// register's 16. The depth cap is the drawing's, not a rule about tasks: a row nested deeper
    /// than the token's levels still shows, at the deepest indent, so a long parent chain cannot
    /// push a title off the screen. The fallbacks are the token values, for a converter used
    /// before the application's resources exist (a test).
    /// </remarks>
    private static double Token(string key, double fallback) =>
        Application.Current?.Resources.TryGetValue(key, out var found) == true && found is double value
            ? value
            : fallback;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not int depth || depth <= 0)
        {
            return new Thickness(0);
        }
        var levels = Math.Min(depth, Token("AstridSubtaskMaxDepth", 4));
        return new Thickness(levels * Token("AstridSubtaskIndent", 16), 0, 0, 0);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("indentation is read-only in the UI");
}

/// <summary>
/// Shows an element when there is something to show.
/// </summary>
/// <remarks>
/// Handles a bool, a count, and a string, because all three mean "is there anything here?" and
/// three converters that differ only in their type check would be three places to fix the next
/// time the answer changes.
/// </remarks>
public sealed partial class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value switch
    {
        bool flag => flag ? Visibility.Visible : Visibility.Collapsed,
        int count => count > 0 ? Visibility.Visible : Visibility.Collapsed,
        string text => string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible,
        null => Visibility.Collapsed,
        _ => Visibility.Visible,
    };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("visibility is read-only in the UI");
}

/// <summary>One of the three numbers on a profile, with its label.</summary>
/// <remarks>
/// One converter with a key rather than three classes: the numbers differ, the sentence does not.
/// </remarks>
public sealed partial class StatConverter : IValueConverter
{
    /// <summary>Which number this instance shows: <c>stats.completed</c> and its two siblings.</summary>
    public string Key { get; set; } = "stats.completed";

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not ProfileStats stats)
        {
            return string.Empty;
        }
        var count = Key switch
        {
            "stats.inspired" => stats.Inspired,
            "stats.supported" => stats.Supported,
            _ => stats.Completed,
        };
        return Strings.Get(Key, count);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("statistics are read-only in the UI");
}

/// <summary>A count with the sentence it belongs in (task 84e077ca).</summary>
/// <remarks>
/// The view model hands over numbers, never words — so "2 writes were refused" and "Nothing to
/// retry" are one binding with two keys rather than a string built where no translator can reach
/// it. <see cref="ZeroKey"/> is a separate key because zero is rarely "0 of them": it is usually a
/// different sentence, and sometimes nothing at all, which is what an empty <see cref="ZeroKey"/>
/// means.
/// </remarks>
public sealed partial class CountedWordsConverter : IValueConverter
{
    /// <summary>The key for one or more, with <c>{0}</c> where the number goes.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>The key for none. Empty for the counts that simply disappear at zero.</summary>
    public string ZeroKey { get; set; } = string.Empty;

    public object Convert(object value, Type targetType, object parameter, string language) => value switch
    {
        int count when count > 0 => Strings.Get(Key, count),
        int => ZeroKey.Length > 0 ? Strings.Get(ZeroKey) : string.Empty,
        _ => string.Empty,
    };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a count's sentence is read-only in the UI");
}

/// <summary>Whether a service has a key stored.</summary>
/// <remarks>
/// "Set up" rather than the key itself, because the server never answers with a key — which is the
/// right shape, and the reason the box beside this is empty even when a key exists.
/// </remarks>
public sealed partial class CredentialStateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        Strings.Get(value is true ? "agents.key_set" : "agents.no_key");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a key's state is read-only in the UI");
}

/// <summary>A connection row's words for one field: <c>Prefix.value</c> from the strings table.</summary>
/// <remarks>
/// The owner and the status arrive as the core's wire words (<c>thirdParty</c>, <c>expired</c>);
/// the sentence is the translator's. One converter per prefix, declared in the resources.
/// </remarks>
public sealed partial class PrefixedWordsConverter : IValueConverter
{
    public string Prefix { get; set; } = string.Empty;

    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string word && word.Length > 0 ? Strings.Get($"{Prefix}.{word}") : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("words are not a value to read back");
}

/// <summary>Who a connection authors as: the address, or "You" when it is the account holder.</summary>
public sealed partial class ActsAsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string email && email.Length > 0 ? email : Strings.Get("connections.acts_as_you");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("an author is not a value to read back");
}

/// <summary>An instant as the reader's short date, or "Never" when there is none.</summary>
public sealed partial class IsoDayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string instant
        && DateTimeOffset.TryParse(instant, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed.ToLocalTime().ToString("d")
            : Strings.Get("connections.never");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a date is not a value to read back");
}

/// <summary>Why a connection looks unused, as a sentence with its day count.</summary>
public sealed partial class ReviewLineConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is ConnectionReview review
            ? Strings.Get($"connections.review.{review.Reason}", review.Days)
            : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a review is not a value to read back");
}

/// <summary>A row that is expired or disabled is drawn faded, as the web fades it.</summary>
public sealed partial class RowOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? 1.0 : 0.7;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("opacity is read-only in the UI");
}

/// <summary>A list's colour at a tenth of its strength, for a chip behind its name.</summary>
/// <remarks>
/// astrid-web writes this as <c>{color}15</c> — the colour with an eight-percent alpha — so a chip
/// carries the list's identity without competing with the task title in front of it.
/// </remarks>
public sealed partial class ChipTintConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var colour = Colours.Parse(value as string) ?? Colours.ListDefault;
        return new SolidColorBrush(
            Windows.UI.Color.FromArgb(0x15, colour.R, colour.G, colour.B));
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a tint is not a value to read back");
}

/// <summary>The funnel goes accent-coloured when something is narrowing the list.</summary>
/// <remarks>
/// <para>
/// The word "Filtered" used to say it. With an icon-only toolbar the colour has to, or a list
/// quietly hiding half its tasks looks like a list that lost them.
/// </para>
/// <para>
/// The unfiltered colour is <c>AstridTextPrimary</c>, which is themed — white on dark, near-black
/// on light — so it goes through <see cref="ThemeBrushes"/> rather than the application, which
/// would answer for the light theme whatever the app is wearing (task 770625f8).
/// </para>
/// </remarks>
public sealed partial class FilterTintConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        ThemeBrushes.For(value is true ? "AstridAccentBrush" : "AstridTextPrimary");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a tint is not a value to read back");
}

/// <summary>A count worth showing: present, and more than none.</summary>
/// <remarks>
/// A badge reading "0" beside every empty list is noise on a sidebar that exists to be scanned,
/// and a list with no count at all has nothing to say.
///
/// Pass <c>empty</c> as the parameter to ask the opposite question — whether there is nothing —
/// which is what an empty-state placeholder is bound to.
/// </remarks>
public sealed partial class CountVisibleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var any = value is int count && count > 0;
        var wanted = parameter as string != "empty";
        return any == wanted ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a count is not a visibility to read back");
}

/// <summary>A finished task is quieter, at the three-quarters the web uses.</summary>
public sealed partial class CompletedOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? 0.75 : 1.0;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("an opacity is not a value to read back");
}

/// <summary>And struck through, which is how a list says "done" without a word.</summary>
public sealed partial class CompletedStrikeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true
            ? Windows.UI.Text.TextDecorations.Strikethrough
            : Windows.UI.Text.TextDecorations.None;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a decoration is not a value to read back");
}

/// <summary>Reading a `#rrggbb` from the core into a colour.</summary>
internal static class Colours
{
    /// <summary>
    /// What a list with no readable colour is drawn in: <c>AstridListDefaultColor</c> in
    /// <c>App.xaml</c>, the list palette's blue (task c4174b14).
    /// </summary>
    public static Windows.UI.Color ListDefault =>
        (Windows.UI.Color)Microsoft.UI.Xaml.Application.Current.Resources["AstridListDefaultColor"];

    public static Windows.UI.Color? Parse(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return null;
        }
        var text = hex.Trim().TrimStart('#');
        if (text.Length != 6 || !int.TryParse(
                text, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var packed))
        {
            return null;
        }
        return Windows.UI.Color.FromArgb(
            255, (byte)(packed >> 16), (byte)(packed >> 8), (byte)packed);
    }
}

/// <summary>A picture, or something to open.</summary>
/// <remarks>
/// Which of the two a file is comes from the core, not from the extension read here — the same
/// rule decides it on every surface. See <c>astrid_core::rows::comment::renders_inline</c>.
/// </remarks>
public sealed partial class FileGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? "" : "";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a glyph is not a value to read back");
}

/// <summary>What the timer button says.</summary>
public sealed partial class TimerButtonConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        Strings.Get(value is true ? "timer.stop" : "timer.start");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("the timer is a button, not a field");
}

/// <summary>How long a task has been worked on.</summary>
/// <remarks>
/// The caption the Mac keeps once the timer is stopped, so hiding the section never hides the data.
/// The words are the core's <c>lastValue</c> when there is one, because that string is stored on
/// the task and read by every client — a Mac showing "1h 5m" beside a Windows "65 minutes" for the
/// same session is a difference nobody can explain.
/// </remarks>
public sealed partial class LoggedTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not TimerState timer || timer.LoggedMinutes <= 0)
        {
            return string.Empty;
        }
        var hours = timer.LoggedMinutes / 60;
        var minutes = timer.LoggedMinutes % 60;
        var total = hours > 0
            ? Strings.Get("timer.hours_minutes", hours, minutes)
            : Strings.Get("timer.minutes", minutes);
        return Strings.Get("timer.logged", total);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("logged time is read-only in the UI");
}

/// <summary>What goes above a chat bubble: who said it, and whether it has landed.</summary>
/// <remarks>
/// In the shell rather than on the model, because "· sending" is a word in a language. A message
/// the server wrote gets no byline at all — it is nobody's message.
/// </remarks>
public sealed partial class MessageBylineConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not MessageRow message || message.IsSystem)
        {
            return string.Empty;
        }
        var author = message.AuthorName ?? Strings.Get("user.unknown");
        return message.IsPending ? Strings.Get("chat.sending", author) : author;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a byline is read-only in the UI");
}

/// <summary>What the filter button says: whether anything is being hidden.</summary>
/// <remarks>
/// A list quietly showing half its tasks because of a setting made last month — possibly on
/// another client — is a list that looks like it lost them. The button is where that gets noticed.
/// </remarks>
public sealed partial class FilterStateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        Strings.Get(value is true ? "filter.button.active" : "filter.button");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a filter is chosen from the sheet");
}

/// <summary>
/// Strikes text through when the thing it names is finished (task 69a840a4).
/// </summary>
/// <remarks>
/// A completed blocker stays on the WAITING ON row rather than vanishing — the reader wants to
/// see that the thing they were held by is done — and the strike is how it says so.
/// </remarks>
public sealed partial class StrikethroughConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? TextDecorations.Strikethrough : TextDecorations.None;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a strike follows the task, not the other way round");
}

/// <summary>Visible when the value is false — for the half of a pair that is not showing.</summary>
public sealed partial class NotVisibleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("visibility is read-only in the UI");
}

/// <summary>
/// Turns the core's due-date answer into words.
/// </summary>
/// <remarks>
/// <para>
/// The core deliberately returns a key rather than a sentence — see <c>astrid_core::rows</c> — so
/// the arithmetic lives in one place and the words live where they can be translated. This is the
/// other half of that split.
/// </para>
/// <para>
/// The literals here are the placeholder for the <c>.resw</c> resources that arrive with
/// localisation. They are in one class rather than scattered through XAML precisely so that swap
/// is a small change.
/// </para>
/// </remarks>
public sealed partial class DueLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not DueLabel due)
        {
            return string.Empty;
        }

        return due.Key switch
        {
            "today" => Strings.Get("due.today"),
            "tomorrow" => Strings.Get("due.tomorrow"),
            "yesterday" => Strings.Get("due.yesterday"),
            "on" => Format(due),
            // A task with no date reads as "No due date" rather than as nothing: this text is on a
            // button, and a button with no label is one nobody knows they can press.
            _ => Strings.Get("due.none"),
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("due labels are read-only in the UI");

    /// <summary>
    /// A date far enough out to need naming, in the reader's own format.
    /// </summary>
    /// <remarks>
    /// With the weekday, because what you want to know about "12 August" when scheduling is
    /// whether it is a Wednesday or a Saturday, and nothing else on the row says so.
    /// </remarks>
    private static string Format(DueLabel due)
    {
        if (!DateOnly.TryParse(due.Date, out var date))
        {
            return string.Empty;
        }

        var day = date.ToDateTime(TimeOnly.MinValue).ToString("ddd d MMM");
        return due.Time is { Length: > 0 } time ? $"{day}, {time}" : day;
    }
}

/// <summary>
/// A resource key from the core, as words.
/// </summary>
/// <remarks>
/// <para>
/// The core returns <c>picker.today</c> rather than "Today" on purpose — see
/// <c>astrid_core::rows::due_picks</c> — so the arithmetic lives in one place and the words live
/// where they can be translated. This is the lookup, and it is the only place in the shell that
/// turns a key into English.
/// </para>
/// <para>
/// The table here is the placeholder for the <c>.resw</c> resources. Keeping it in one converter
/// rather than scattered through XAML is what makes that swap a small change; an unknown key falls
/// back to itself, which is ugly on screen and immediately obvious in a screenshot, rather than
/// blank and invisible.
/// </para>
/// </remarks>
/// <summary>Whether a task has a reminder, as words.</summary>
/// <remarks>
/// The state, not the instant: the row says whether anything will happen, and the picker beneath
/// it says when. A row showing a raw timestamp beside a due date is two dates and no explanation.
/// </remarks>
public sealed partial class ReminderStateConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        Strings.Get(value is true ? "reminder.set" : "reminder.none");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a reminder is chosen from the picker");
}

/// <summary>
/// A repeat, as a sentence.
/// </summary>
/// <remarks>
/// <para>
/// The core hands over parts — a key, a number, some weekday names — rather than a sentence,
/// because a sentence assembled from fragments is what does not survive translation: the order of
/// "every 2 weeks" and "on Mondays" is not the English order everywhere. Joining them is this
/// converter's job, and it is the only place in the shell that knows the English order.
/// </para>
/// <para>
/// Weekday and month names come from .NET's culture data rather than a table typed here, so they
/// are already right in whatever the reader's Windows is set to.
/// </para>
/// </remarks>
public sealed partial class RepeatSummaryConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not IEnumerable<SummaryPart> parts)
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        foreach (var part in parts)
        {
            var piece = Say(part);
            if (piece.Length == 0)
            {
                continue;
            }
            if (text.Length > 0)
            {
                // Only the trailing qualifier takes a comma, the way the Apple clients word it.
                text.Append(part.Key == "repeat.from_due_date" ? ", " : " ");
            }
            text.Append(piece);
        }
        // A task that does not repeat says so. An empty label beside "No due date" reads as a
        // field that failed to load rather than one with nothing in it.
        return text.Length > 0 ? text.ToString() : Strings.Get("repeat.none");
    }

    private static string Say(SummaryPart part)
    {
        var count = part.Count ?? 1;
        var format = System.Globalization.CultureInfo.CurrentCulture;
        // The plural keys carry one word per CLDR category and the core picks between them. The
        // shell used to ask `count == 1` and keep a singular key beside each plural one, which is
        // right in English and in German and wrong in every language with more than two forms --
        // Russian needs a third word at 2, Polish a different one at 22 (task b656efce).
        return part.Key switch
        {
            // The four cadences took iOS's spelling when the core followed it (D49); the
            // qualifiers below kept theirs.
            "repeating.daily" or "repeating.weekly" or "repeating.monthly" or "repeating.yearly"
                or "repeat.from_due_date" => Strings.Get(part.Key),
            "repeat.every_n_days" or "repeat.every_n_weeks" or "repeat.every_n_months"
                or "repeat.every_n_years" => Plural(part.Key, count),
            "repeat.on_weekdays" => Strings.Get(
                "repeat.on_weekdays", string.Join(", ", part.Values.Select(Weekday))),
            "repeat.on_day_of_month" => Strings.Get("repeat.on_day_of_month", Ordinal(count)),
            "repeat.on_nth_weekday" => Strings.Get(
                "repeat.on_nth_weekday",
                Ordinal(count),
                Weekday(part.Values.FirstOrDefault() ?? string.Empty)),
            // "The last Thursday" has no ordinal, so the core sends no count with it (task
            // e4f160cc); an ordinal of nothing would read "on the 0th Thursday".
            "repeat.on_last_weekday" => Strings.Get(
                "repeat.on_last_weekday",
                Weekday(part.Values.FirstOrDefault() ?? string.Empty)),
            "repeat.on_month_and_day" => Strings.Get(
                "repeat.on_month_and_day", Month(part.Values.FirstOrDefault()), Ordinal(count)),
            "repeat.ends_after" => Strings.Get("repeat.ends_after", count),
            "repeat.ends_on" => DateTimeOffset.TryParse(part.Date, out var until)
                ? Strings.Get("repeat.ends_on", until.ToLocalTime().ToString("d", format))
                : string.Empty,
            _ => string.Empty,
        };
    }

    /// <summary>A wire weekday as this reader's Windows names it.</summary>
    private static string Weekday(string wire) =>
        Enum.TryParse<DayOfWeek>(wire, ignoreCase: true, out var day)
            ? System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat
                .GetAbbreviatedDayName(day)
            : wire;

    private static string Month(string? number) =>
        int.TryParse(number, out var month) && month is >= 1 and <= 12
            ? System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(month)
            : string.Empty;

    /// <summary>"1st", "22nd", "13th" — in whatever language this reader is in.</summary>
    /// <remarks>
    /// <para>
    /// This was a private <c>% 100</c> / <c>% 10</c> suffix rule with four keys of its own,
    /// described in the code it replaced as "the honest halfway" because a rule that produces the
    /// right form for every language was "a bigger job than a repeat summary is worth". The core
    /// has that rule now — CLDR for twelve languages, fixtured — so the halfway is no longer the
    /// best available (task b656efce).
    /// </para>
    /// <para>
    /// The categories are the ORDINAL ones, which is not the same question as the cardinal plural
    /// above: English's cardinal 3 is <c>other</c> and its ordinal 3 is <c>few</c>.
    /// </para>
    /// </remarks>
    private static string Ordinal(long number) =>
        Plural(Plurals.OrdinalKey, number, CountForm.Ordinal);

    /// <summary>The word for a plural key, from the category the core picks for this reader.</summary>
    /// <remarks>
    /// The locale is the reader's UI culture, passed whole: the core takes the language subtag, so
    /// <c>de-DE</c> and <c>pt-BR</c> are answered rather than falling through to <c>other</c>.
    /// </remarks>
    private static string Plural(string key, long count, CountForm form = CountForm.Cardinal)
    {
        var locale = System.Globalization.CultureInfo.CurrentUICulture.Name;
        var category = AstridClient.PluralCategory(locale, form, count);
        return Strings.Get($"{key}.{category}", count);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a repeat is chosen from the picker");
}

/// <summary>
/// Who holds a task, as words.
/// </summary>
/// <remarks>
/// Unassigned is a state in its own right, not an empty name, so it gets the word both Apple
/// clients use — under the key they use, <c>assignee.unassigned</c>, rather than English typed
/// into a third place.
/// </remarks>
public sealed partial class AssigneeNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is UserSummary user ? user.DisplayName : Strings.Get("assignee.unassigned");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("the assignee is chosen from the picker");
}

/// <summary>
/// The project view composer's prompt, "Add a task to {list}" (task 4519f4a6): the core's
/// <c>tasks.addTaskToList</c> with the list's name.
/// </summary>
public sealed partial class AddTaskToListConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        Strings.Get("tasks.addTaskToList", value as string ?? string.Empty);

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

public sealed partial class PickTitleConverter : IValueConverter
{
    // A filter pick comes whole, because its title can carry an argument: "Also in {list}" with the
    // list's name (core ADEV-736). Every other caller hands over a bare key.
    public object Convert(object value, Type targetType, object parameter, string language) => value switch
    {
        FilterPick { Title: { } title } pick => Strings.Get(pick.TitleKey, title),
        FilterPick pick => Strings.Get(pick.TitleKey),
        // Why a personal agent cannot be given work: a key with whose it is (task 72241d08).
        UserAgentWords { Key: { } key } words => Strings.Get(key, words.Arguments),
        string key => Strings.Get(key),
        _ => value ?? string.Empty,
    };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("titles are read-only in the UI");
}

/// <summary>
/// Which side of the thread a comment bubble sits on.
/// </summary>
/// <remarks>
/// astrid-web reverses the bubble row for its own messages (<c>.chat-bubble-row-mine</c>). The
/// core decides whose a comment is; this only turns that into an alignment.
/// </remarks>
public sealed partial class BubbleAlignConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("an alignment is not a value to read back");
}

/// <summary>The bubble's own ground: mine on the surface tint, theirs a shade deeper.</summary>
/// <remarks>
/// <para>
/// astrid-web's <c>.chat-bubble-mine</c> / <c>.chat-bubble-other</c>. Two shades rather than a
/// colour, because a coloured bubble competes with the list colours the panel is full of.
/// </para>
/// <para>
/// Both shades are themed, and reading them off the application answered with the light theme's in
/// every appearance: in dark, every bubble came back a near-white rectangle with the thread's white
/// text on it, unreadable (task 770625f8). <see cref="ThemeBrushes"/> asks the theme the app is
/// actually wearing.
/// </para>
/// </remarks>
public sealed partial class BubbleBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        ThemeBrushes.For(value is true ? "AstridBgSelected" : "AstridSurfaceHover");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a bubble's ground is not a value to read back");
}

/// <summary>A list's colour at full strength, for a chip that carries white text.</summary>
/// <remarks>
/// The task-detail chips are the list's own colour with white on top — astrid-web draws them from
/// <c>list.color</c> directly. <see cref="ChipTintConverter"/> is the row's quieter version.
/// </remarks>
public sealed partial class ChipColourConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        new SolidColorBrush(
            Colours.Parse(value as string) ?? Colours.ListDefault);

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a chip's colour is not a value to read back");
}

/// <summary>
/// A list's colour at the opacity given as the converter parameter, for the wash and stroke of a
/// DS33 pill (task ac748cb1).
/// </summary>
/// <remarks>
/// The opacities are the vendored <c>pill.fill-opacity</c> and <c>pill.stroke-opacity</c>. They are
/// written in the XAML that binds them, so <c>MacDetailChromeTests</c> can hold them to the tokens.
/// </remarks>
public sealed partial class ChipAtOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        new SolidColorBrush(Colours.Parse(value as string) ?? Colours.ListDefault)
        {
            Opacity = double.Parse((string)parameter, System.Globalization.CultureInfo.InvariantCulture),
        };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>
/// A file on disk, as something an <c>Image</c> can draw.
/// </summary>
/// <remarks>
/// A path is not an image source: XAML needs a <see cref="BitmapImage"/>, and binding the string
/// draws nothing at all rather than failing loudly. Decoded at the width it is drawn, because a
/// phone photograph decoded at full size to fill a 220px bubble is forty megabytes of bitmap per
/// comment.
///
/// Anything unreadable comes back null and the row falls back to its chip — a half-written file in
/// the pending directory must not take the window down.
/// </remarks>
/// <summary>
/// A picture on the web, or nothing.
/// </summary>
/// <remarks>
/// <c>x:Bind</c> from a <c>string</c> to <c>Image.Source</c> hands the string to the framework's
/// converter, which throws "The parameter is incorrect" for an empty or null one — and the
/// account photo is null on every fresh launch, so the window died at its first binding pass
/// with nothing on screen (found by the UI smoke tests, 2026-09-11). No address means no image.
/// </remarks>
public sealed partial class RemoteImageConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, string language)
    {
        if (RemotePicture.Address(value as string, App.ServerOrigin) is not { } uri)
        {
            return null;
        }
        try
        {
            // An agent's icon is an SVG, which a BitmapImage cannot decode (task 72241d08).
            return RemotePicture.IsAgentIcon(uri, App.ServerOrigin)
                ? AgentIconSource.For(uri)
                : new BitmapImage(uri);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("an image is not read back into an address");
}

/// <summary>
/// An empty board column's art: its empathy frame when the core sent a local path to one, otherwise
/// the brand mark (task b9893539).
/// </summary>
/// <remarks>
/// The core answers a path only once the frame is in this installation's cache, so a missing file
/// here means it was evicted between the answer and the draw. A frame that exists but will not
/// decode is caught by the view's <c>ImageFailed</c>, which puts the mark back — web's
/// preload-then-swap, where the mascot stays until the frame has loaded.
/// </remarks>
public sealed partial class EmptyFrameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not string path || string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return Brand.SmallMark;
        }
        try
        {
            return new BitmapImage(new Uri(path));
        }
        catch (Exception)
        {
            return Brand.SmallMark;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>
/// What goes in the priority-coloured square at the start of a row that is not yours
/// (PRODUCT_CONTRACT.md §4): the unassigned mark — a resource, because it is the first letter of
/// the reader's word for "unassigned", not a literal U — or the core's initials for the assignee.
/// </summary>
public sealed partial class LeadingMarkConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is TaskRow row && row.Leading.Kind == "avatar"
            ? row.AvatarInitials
            : Strings.Get("tasks.unassigned_mark");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a mark is not read back");
}

/// <summary>The mark on a list chip: a list, or a tag when the list is a label.</summary>
public sealed partial class ChipGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? "" : "";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a glyph is not read back");
}

public sealed partial class FileThumbnailConverter : IValueConverter
{
    /// <summary>The widest a thumbnail is drawn, and so the widest it needs decoding.</summary>
    private const int DecodeWidth = 240;

    public object? Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not string path || string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return null;
        }
        try
        {
            var image = new BitmapImage
            {
                DecodePixelWidth = DecodeWidth,
                UriSource = new Uri(path),
            };
            return image;
        }
        catch (Exception)
        {
            // An unreadable file is a chip, not a crash.
            return null;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a thumbnail is not a value to read back");
}

/// <summary>
/// What a default's choice is called: a member's name when it has one, otherwise the word its
/// resource key names (task c4102c67).
/// </summary>
/// <summary>
/// A string key to its words, for text a view model answers as a key — the verification state on
/// the account page, for one (task 19fd9289). Anything that is not a string draws as nothing.
/// </summary>
public sealed partial class WordsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string key && key.Length > 0 ? Strings.Get(key) : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("words are not a value to read back");
}

/// <summary>
/// An agent row's "Last seen {date}" or "Never seen" (task b0693462), from the core's
/// <c>lastSeen</c> instant, in the reader's date format.
/// </summary>
public sealed partial class AgentLastSeenConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string instant
        && DateTimeOffset.TryParse(instant, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Get("agents.last_seen"),
                parsed.ToLocalTime().ToString("d", System.Globalization.CultureInfo.CurrentCulture))
            : Strings.Get("agents.never_seen");

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>How an agent row is connected — who runs it — with the brand's name filled in (task b0693462).</summary>
public sealed partial class AgentHowConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string key && key.Length > 0
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.Get(key), BrandCopy.AppName)
            : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}

/// <summary>"Added" plus the day a passkey was registered, in the reader's format (task 19fd9289).</summary>
public sealed partial class PasskeyAddedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string instant
        && DateTimeOffset.TryParse(instant, null, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
            ? Strings.Get("passkeys.added") + parsed.ToLocalTime().ToString("d")
            : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a date line is not a value to read back");
}

/// <summary>
/// One word from the strings table, for a button inside a data template — which cannot reach the
/// page to be worded there. The key is set where the converter is declared.
/// </summary>
public sealed partial class FixedWordsConverter : IValueConverter
{
    public string Key { get; set; } = string.Empty;

    public object Convert(object value, Type targetType, object parameter, string language) =>
        Strings.Get(Key);

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("words are not a value to read back");
}

/// <summary>
/// A value put into a sentence from the strings table — "✓ on Nov 19", "Completed Nov 19" — for an
/// element inside a data template, which cannot reach the page to be worded there. Nothing at all
/// for an empty value, so an element that is hidden anyway says nothing to a screen reader either.
/// </summary>
public sealed partial class FilledWordsConverter : IValueConverter
{
    /// <summary>The key, with <c>{0}</c> where the value goes.</summary>
    public string Key { get; set; } = string.Empty;

    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string text && text.Length > 0 ? Strings.Get(Key, text) : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException(); // read-only words, like FixedWordsConverter
}

/// <summary>
/// An escalated card's reason line, "Agent stopped without finishing · 5h" (task 5d117b30). With
/// <see cref="Spoken"/> it is what a screen reader hears, "Needs you: " in front.
/// </summary>
public sealed partial class AttentionLineConverter : IValueConverter
{
    public bool Spoken { get; set; }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not Astrid.Core.Bindings.TaskAttention { WordsKey: { } key } attention)
        {
            return string.Empty;
        }
        var line = Astrid.App.ViewModels.AttentionLine.Say(Strings.Get(key), attention.At, DateTimeOffset.UtcNow);
        return Spoken ? Astrid.App.ViewModels.AttentionLine.Spoken(Strings.Get("board.card.attention_label"), line) : line;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException(); // read-only words
}

public sealed partial class ChoiceLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value switch
        {
            Astrid.App.ViewModels.DefaultChoice choice =>
                choice.Text ?? (choice.TitleKey is { } key ? Strings.Get(key) : string.Empty),
            // "Inherited (Never)": the value's own word goes into the label's placeholder (task 995db69f).
            // An agent or people by name: alone, or in the label's placeholder (task 67378cb6).
            Astrid.App.ViewModels.AgentPolicyChoice policy =>
                (policy.ValueKey is { } inner ? Strings.Get(inner) : policy.ValueText) is { } said
                    ? policy.TitleKey.Length == 0 ? said : Strings.Get(policy.TitleKey, said)
                    : Strings.Get(policy.TitleKey),
            // "Merge pull requests: Allowed" (task 67378cb6).
            Astrid.App.ViewModels.AgentPolicyLine line => Strings.Get("list_settings.agent_policy.line",
                Strings.Get(line.LabelKey),
                line.ValueKey is { } word ? Strings.Get(word) : line.ValueText ?? "—"),
            // "Default (Medium)", "Default (10%)", a level's own word, or a percentage (task e45ff066).
            // A Default whose value the server did not resolve says so with a dash, not a guess.
            Astrid.App.ViewModels.IdeasChoice ideas =>
                (ideas.ValueKey is { } word ? Strings.Get(word) : ideas.ValueText) is var inner
                && ideas.TitleKey is { } title
                    ? Strings.Get(title, inner ?? "—")
                    : inner ?? string.Empty,
            _ => string.Empty,
        };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a label is not a value to read back");
}

/// <summary>
/// How far a reply steps in, and from which side: the parent author's, as the web's
/// <c>pl-10</c> / <c>pr-10</c> (task 97c817dd). A top-level comment steps in from neither.
/// </summary>
public sealed partial class ReplyIndentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value switch
        {
            "right" => new Thickness(0, 4, 40, 4),
            "left" => new Thickness(40, 4, 0, 4),
            _ => new Thickness(0, 4, 0, 4),
        };

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a margin is not a value to read back");
}

/// <summary>The ring round the chosen colour swatch: a 2px border when chosen, none otherwise.</summary>
public sealed partial class SwatchRingConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is true ? new Thickness(2) : new Thickness(0);

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a border is not a value to read back");
}


// ── What a list has been doing (task 48c624ad) ────────────────────────────────────────────────
//
// The view model carries numbers and resource keys and never a sentence, so these are where the
// Insights panel's words come from. The spellings are web's own, under `listInsights` in
// lib/i18n/locales/*.json, because the two clients should read the same.

/// <summary>Nothing, said once: an em dash where a missing value would otherwise be a blank.</summary>
/// <remarks>
/// A dash is not a word in a language, which is why it is here rather than in the resources — and
/// why a value the server does not have must not be drawn as an empty label, which reads as a
/// panel that failed to load rather than as a fact nobody has recorded.
/// </remarks>
public sealed partial class DashedTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is string text && text.Length > 0 ? text : "—";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a placeholder is not a value to read back");
}

/// <summary>One of the window picker's three buttons: "7 days", "30 days", "90 days".</summary>
/// <remarks>
/// Inside a DataTemplate, so it cannot be worded by an <c>x:Uid</c> — and the three are a list in
/// the view model rather than three buttons in the XAML, because the route answers 400 to a fourth
/// and the core is what decides which three those are.
/// </remarks>
public sealed partial class InsightWindowConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is int days ? Strings.Get($"listInsights.days{days}") : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a window is not a value to read back");
}

/// <summary>A median, at the unit the view model chose — or an em dash when there is no median.</summary>
public sealed partial class InsightDurationConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is Astrid.App.ViewModels.InsightDurationLabel { Key: { } key } median
            ? Strings.Get(key, median.Amount)
            // Not "0": nothing was measured, and a zero would read as instantaneous.
            : "—";

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a median is not a value to read back");
}

/// <summary>How many went into a median — and nothing at all when there is no median to qualify.</summary>
public sealed partial class InsightSampleConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is Astrid.App.ViewModels.InsightDurationLabel { HasMedian: true } median
            ? Strings.Get("listInsights.sampleSize", median.SampleSize)
            : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a sample size is not a value to read back");
}

/// <summary>One of the chart's two totals, with its word: "60 new", "45 completed".</summary>
/// <remarks>
/// Not <see cref="CountedWordsConverter"/>, which disappears at zero: a window in which nothing
/// was completed is worth saying out loud beside one in which sixty tasks were created.
/// </remarks>
public sealed partial class InsightCountConverter : IValueConverter
{
    /// <summary>Which total this instance says: <c>listInsights.createdTotal</c> or its sibling.</summary>
    public string Key { get; set; } = "listInsights.createdTotal";

    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is int count ? Strings.Get(Key, count) : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a total is not a value to read back");
}

/// <summary>
/// A contributor's line: the three profile metrics the ranking uses, or the activity that breaks
/// their ties (AWTD-1333).
/// </summary>
/// <remarks>
/// One converter with a key rather than two classes, as <see cref="StatConverter"/> is: the three
/// numbers differ, the shape of the sentence does not.
/// </remarks>
public sealed partial class InsightCountsConverter : IValueConverter
{
    /// <summary><c>listInsights.profileCounts</c> or <c>listInsights.activityCounts</c>.</summary>
    public string Key { get; set; } = "listInsights.profileCounts";

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not InsightContributor person)
        {
            return string.Empty;
        }
        return Key == "listInsights.activityCounts"
            ? Strings.Get(Key, person.Created, person.Edited, person.Commented)
            : Strings.Get(Key, person.Completed, person.Inspired, person.Supported);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a contributor's counts are read-only in the UI");
}

/// <summary>One series as a polyline over the plot.</summary>
/// <remarks>
/// The view model hands over fractions — 0 to 1 across the window, 0 to 1 up from the busiest day
/// in either series — because it must not know how wide the panel is. This is where they become
/// pixels, and the only place the plot's size is stated, so the two lines cannot end up on
/// different scales. Y is flipped: a chart's zero is at the bottom and a canvas's is at the top.
/// </remarks>
public sealed partial class InsightLineConverter : IValueConverter
{
    public double PlotWidth { get; set; } = 288;

    public double PlotHeight { get; set; } = 120;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var points = new PointCollection();
        if (value is IEnumerable<Astrid.App.ViewModels.InsightSeriesPoint> series)
        {
            foreach (var point in series)
            {
                points.Add(new Windows.Foundation.Point(
                    point.X * PlotWidth, PlotHeight - (point.Y * PlotHeight)));
            }
        }
        // A Polyline of one point draws nothing, and a one-day window is a legitimate answer from
        // a list created yesterday. Carry it across as a flat line rather than as a blank chart.
        if (points.Count == 1)
        {
            points.Add(new Windows.Foundation.Point(PlotWidth, points[0].Y));
        }
        return points;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException("a chart is not a value to read back");
}

/// <summary>
/// A view model's message, in the reader's language (task 56baf980). A key the app set itself, or
/// one the core gave a failure it worded (task 367f6a97), is looked up; a sentence the server sent
/// is drawn as it came.
/// </summary>
public sealed partial class MessageConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        value is not string text ? string.Empty
        : Messages.IsKey(text) ? Strings.Get(text)
        : text;

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
