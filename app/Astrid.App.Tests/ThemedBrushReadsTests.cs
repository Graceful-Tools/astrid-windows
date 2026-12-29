using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// A brush read from code asks the element, never the application (task 770625f8).
/// </summary>
/// <remarks>
/// <para>
/// <c>Application.Current.Resources[key]</c> resolves a key in <c>ThemeDictionaries</c> against
/// <c>Application.RequestedTheme</c>, which this app never sets — the appearance is applied by
/// setting <c>RequestedTheme</c> on ShellPage's root, the only way to change it after startup. So
/// every XAML <c>ThemeResource</c> follows the element while every lookup from code goes on
/// answering with the <c>Default</c> dictionary, which is the light one. <c>ThemeBrushes</c> is the
/// lookup that asks the right question; see its own remarks.
/// </para>
/// <para>
/// This is a source-level check because there is nothing else available. The test project is plain
/// <c>net10.0</c> and does not reference <c>Astrid.App</c> — see its csproj: a test project that has
/// to start the Windows App SDK is one that gets skipped on the machine where it matters — so a
/// converter cannot be instantiated here and a dark-theme assertion cannot be made at all. It is
/// the same reason <see cref="DesignTokenTests"/> and <see cref="LocalisationTests"/> read the XAML
/// as XML.
/// </para>
/// <para>
/// It is inverted on purpose: safe by default, rather than a list of the keys known to be themed.
/// A themed key read from code fails quietly — in a light theme the two answers agree and nothing
/// looks wrong, which is how the chat bubbles drew white text on the light theme's near-white
/// <c>AstridBgSelected</c> for as long as they did. A list of offenders would have to be extended
/// by whoever added the next brush to a theme dictionary, which is exactly the person not thinking
/// about this. So every key is an offender until <see cref="SafeToReadFromTheApp"/> says why it is
/// not.
/// </para>
/// </remarks>
public sealed class ThemedBrushReadsTests
{
    private static readonly XNamespace Ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>
    /// The resources the shell may read straight off the application, and why each one is safe.
    /// </summary>
    /// <remarks>
    /// A resource belongs here when it cannot differ between appearances: it is outside
    /// <c>App.xaml</c>'s <c>ThemeDictionaries</c> and nothing in a theme dictionary shadows it. A
    /// brush that is one value in both themes today but might not be tomorrow does not belong
    /// here — it belongs in the theme dictionaries, stated twice, and read through
    /// <c>ThemeBrushes</c>.
    /// </remarks>
    private static readonly Dictionary<string, string> SafeToReadFromTheApp = new()
    {
        ["AstridAccentBrush"] = "App.xaml's root dictionary: the brand accent, one value in every appearance",
        ["AstridOceanBrush"] = "App.xaml's root dictionary: the Ocean wash, which is what Ocean IS",
        ["AstridOceanVeil"] = "App.xaml's root dictionary: the chrome over the wash, and Ocean is always light (ff134135)",
        ["AstridListDefaultColor"] = "App.xaml's root dictionary: a list palette colour, the same in every appearance (c4174b14)",
        ["AccentButtonStyle"] = "a WinUI Style, not a brush; its own setters resolve per theme",
        ["AssigneeConnectStyle"] = "ShellResources.xaml's root: a Style that sets a size and a padding; its colours are WinUI's own link's (dc2985af)",
        ["AssigneeRefusalStyle"] = "ShellResources.xaml: a Style whose one colour is a ThemeResource, which the TextBlock it is set on resolves for itself (72241d08)",
        ["AssigneeIconStyle"] = "ShellResources.xaml: a Style of sizes and a corner, with no colour (72241d08)",
        ["LeadingControlSize"] = "ShellResources.xaml's root: a size, not a brush, one value in every appearance (fd2cb71f)",
        ["SuggestionTemplate"] = "ShellResources.xaml's root: a DataTemplate; the brushes in it are ThemeResources each row resolves for itself (dd6a4d23)",
    };

    /// <summary>Every <c>.cs</c> file the shell is built from, skipping the generated trees.</summary>
    private static IEnumerable<string> ShellSources() =>
        Directory
            .EnumerateFiles(LocalisationTests.AppDirectory(), "*.cs", SearchOption.AllDirectories)
            .Where(path =>
            {
                var relative = Path.GetRelativePath(LocalisationTests.AppDirectory(), path);
                var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return !parts.Contains("obj") && !parts.Contains("bin");
            });

    /// <summary>Every key in <c>App.xaml</c>, and whether it sits in a theme dictionary.</summary>
    private static (HashSet<string> Themed, HashSet<string> Root) AppKeys()
    {
        var app = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "App.xaml")).Root!;
        var dictionaries = app.Descendants(Ui + "ResourceDictionary.ThemeDictionaries").Single();
        var themed = dictionaries
            .Descendants()
            .Select(element => (string?)element.Attribute(Xaml + "Key"))
            .OfType<string>()
            .ToHashSet();

        // And the generated token dictionary's, which is where the shell's themed brushes live
        // since task 1fae8c54 — App.xaml's own theme dictionaries now carry only the accent ramp.
        // Reading App.xaml alone would classify every one of them as a ROOT key, which inverts
        // this file: `AstridBgSelected` read straight off the application is the white-on-white
        // chat bubble, and this test would have started calling it safe.
        themed.UnionWith(XDocument.Load(DesignTokenTests.TokenDictionaryPath()).Root!
            .Descendants(Ui + "ResourceDictionary.ThemeDictionaries")
            .Single()
            .Descendants()
            .Select(element => (string?)element.Attribute(Xaml + "Key"))
            .OfType<string>());

        // Everything else keyed anywhere in App.xaml, minus the theme dictionaries' own names.
        var root = app
            .Descendants()
            .Where(element => !element.Ancestors().Contains(dictionaries) && element != dictionaries)
            .Select(element => (string?)element.Attribute(Xaml + "Key"))
            .OfType<string>()
            .Where(key => !themed.Contains(key))
            .ToHashSet();

        // And the generated dictionary's root keys, merged into App.xaml beside it: the layout
        // tokens a converter reads from code (`AstridSubtaskIndent`, task 5988cf90).
        root.UnionWith(XDocument.Load(DesignTokenTests.TokenDictionaryPath()).Root!
            .Elements()
            .Select(element => (string?)element.Attribute(Xaml + "Key"))
            .OfType<string>()
            .Where(key => !themed.Contains(key)));

        // ShellResources.xaml counts too. It is the other file the design-metrics budget exempts,
        // and it holds the keyed values that are NOT brushes but are read from code the same way:
        // `AstridCompletePopScale`, `AstridSpringDamping` and `AstridSpringMs` (DS16), and the
        // checkbox styles. Those arrived after this test was first written, which is why it
        // failed on a tree it had never seen (task 787c7aa5 landed them; 770625f8 is this file).
        //
        // Looking in only one of the two would make the test say "App.xaml does not define this"
        // about a key that is defined, two files away, and read correctly.
        var shell = XDocument
            .Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", "ShellResources.xaml"))
            .Root!
            .Descendants()
            .Select(element => (string?)element.Attribute(Xaml + "Key"))
            .OfType<string>();
        root.UnionWith(shell.Where(key => !themed.Contains(key)));

        // And the vendored checkbox art, which App.xaml merges in as a resource dictionary
        // (`ms-appx:///Assets/Design/AstridCheckbox.xaml`, copied from `design/` at build time).
        // It is generated by astrid-core and holds `AstridCheckboxBoxStyle` and its two siblings,
        // which `PriorityMark` reads by name. A key defined in a MERGED dictionary is as defined
        // as one written inline; this test only has to know where to look.
        var design = Path.Combine(
            Path.GetDirectoryName(Path.GetDirectoryName(LocalisationTests.AppDirectory())!)!,
            "design",
            "AstridCheckbox.xaml");
        if (File.Exists(design))
        {
            root.UnionWith(XDocument.Load(design).Root!
                .DescendantsAndSelf()
                .Select(element => (string?)element.Attribute(Xaml + "Key"))
                .OfType<string>()
                .Where(key => !themed.Contains(key)));
        }

        return (themed, root);
    }

    /// <summary>
    /// No shell code reads a resource off the application unless it is one that cannot be themed.
    /// </summary>
    [Fact]
    public void A_brush_read_from_code_never_asks_the_application_task_770625f8()
    {
        var offenders = new List<string>();

        foreach (var path in ShellSources())
        {
            var lines = File.ReadAllLines(path);
            var text = string.Join("\n", lines);

            // The read, and everything up to the closing bracket — which covers the ternary form,
            // `Resources[mine ? "A" : "B"]`, where two keys hide behind one lookup.
            foreach (var read in Regex.Matches(text, @"Application\.Current\.Resources\[(?<keys>[^\]]*)\]"))
            {
                var match = (Match)read;
                var line = text[..match.Index].Count(c => c == '\n') + 1;
                foreach (var literal in Regex.Matches(match.Groups["keys"].Value, @"""(?<key>[^""]+)"""))
                {
                    var key = ((Match)literal).Groups["key"].Value;
                    if (!SafeToReadFromTheApp.ContainsKey(key))
                    {
                        offenders.Add(
                            $"{Path.GetFileName(path)}:{line} reads \"{key}\" from the application; "
                            + "ask the element instead (ThemeBrushes), or say in SafeToReadFromTheApp why it cannot be themed");
                    }
                }
            }
        }

        Assert.Empty(offenders);
    }

    /// <summary>
    /// Every Astrid brush key named in shell code is one <c>App.xaml</c> actually defines.
    /// </summary>
    /// <remarks>
    /// An unknown key does not throw: <c>ThemeBrushes</c> hands back gray, and a misspelling shows
    /// up as a grey shape somebody has to notice. XAML cannot make this mistake — an unresolvable
    /// <c>ThemeResource</c> fails the build — so only code needs saying.
    /// </remarks>
    [Fact]
    public void Every_brush_key_named_in_code_is_one_App_xaml_defines_task_770625f8()
    {
        var (themed, root) = AppKeys();
        var unknown = new List<string>();

        foreach (var path in ShellSources())
        {
            if (Path.GetFileName(path) == "ThemeBrushes.cs")
            {
                // Its own remarks name keys as examples, and it is the thing being described.
                continue;
            }

            foreach (var literal in Regex.Matches(File.ReadAllText(path), @"""(?<key>Astrid[A-Za-z]+)"""))
            {
                var key = ((Match)literal).Groups["key"].Value;
                if (!themed.Contains(key) && !root.Contains(key))
                {
                    unknown.Add(
                        $"{Path.GetFileName(path)} names \"{key}\", which neither App.xaml nor "
                        + "ShellResources.xaml defines");
                }
            }
        }

        Assert.Empty(unknown);
    }
}
