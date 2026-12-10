using Astrid.Core.Bindings;

namespace Astrid.App;

/// <summary>
/// The words for bulk selection (task ea9b2075): the delete question and the skipped line.
/// </summary>
/// <remarks>
/// The core counts, the catalog words, and the core's plural rule picks the row: these keys are
/// plural in astrid-core's <c>strings/windows/</c>, held as one resource per CLDR category, so a
/// Russian reader gets "задачи" for 3 and "задач" for 5. Nothing is decided here but which key.
/// </remarks>
internal static class SelectionWords
{
    /// <summary>"Delete 3 tasks?"</summary>
    internal static string DeleteQuestion(int count) => Counted("selection_delete_confirm", count);

    internal static string DeleteYes => Strings.Get("selection_delete_yes");

    /// <summary>
    /// One line for everything skipped, one clause per reason, in the core's order, joined with
    /// the catalog's own "{0} and {1}".
    /// </summary>
    internal static string Notice(SelectionNotice notice)
    {
        string? line = null;
        foreach (var reason in notice.Reasons)
        {
            var clause = Counted(KeyFor(reason.Reason), reason.Count);
            line = line is null ? clause : Strings.Get("list.conjunction", line, clause);
        }
        return line ?? string.Empty;
    }

    private static string KeyFor(string reason) => reason switch
    {
        "cannotEdit" => "selection_skipped_cannot_edit",
        "needsWaitCondition" => "selection_skipped_needs_wait",
        _ => "selection_skipped_not_found",
    };

    private static string Counted(string key, int count)
    {
        var locale = System.Globalization.CultureInfo.CurrentUICulture.Name;
        var category = AstridClient.PluralCategory(locale, CountForm.Cardinal, count);
        return Strings.Get($"{key}_{category}", count);
    }
}
