namespace Astrid.App;

/// <summary>
/// What a screen reader calls a button that acts on one named thing, in the reader's language
/// (task 9d68d1aa). The bindings used to type these in English.
/// </summary>
/// <remarks>
/// Functions the views bind to, because the name needs both the words, which only the app has, and
/// the thing's own title, which only the row has.
/// </remarks>
public static class ActionNames
{
    /// <summary>The leading mark: complete, copy, or open the options, as the core answered.</summary>
    public static string Leading(string key, string title) => Strings.Get(key, title);

    public static string Copy(string name) => Strings.Get("action_name.copy", name);

    public static string Remove(string name) => Strings.Get("action_name.remove", name);

    public static string RemoveFrom(string name) => Strings.Get("action_name.remove_from", name);

    public static string Rename(string name) => Strings.Get("action_name.rename", name);

    public static string MoveUp(string name) => Strings.Get("list_settings.ideas.move_up", name);

    public static string MoveDown(string name) => Strings.Get("list_settings.ideas.move_down", name);
}
