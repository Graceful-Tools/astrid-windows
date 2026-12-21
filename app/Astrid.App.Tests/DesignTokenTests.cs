using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// Every themed brush the shell paints with is a design token, and says which one (task b4807cb5).
/// </summary>
/// <remarks>
/// <para>
/// astrid-core's <c>design/tokens.json</c> is the one source for how Astrid looks, and each client
/// takes a value by re-vendoring at a revision — "a value never changes in a client's copy". This
/// shell had no copy to change: the brushes were hand-transcribed from astrid-web's
/// <c>styles/themes/*.css</c> with a comment saying so and nothing comparing them. Which is how
/// the accent sat at <c>#3B82F6</c> here after iOS, Mac and the shared tokens had all moved to
/// <c>#2563EB</c> (DS26: a fill that carries a label is dark enough for it).
/// </para>
/// <para>
/// So <c>design/tokens.resolved.json</c> is vendored beside <c>design/REVISION</c>, and this reads
/// it. The failure message carries the token name and both values, because the point is that the
/// next re-vendor is a diff to read rather than a hunt.
/// </para>
/// <para>
/// There was no Windows emitter in astrid-core when that was written, so the brushes were written
/// out by hand in <c>App.xaml</c> and these assertions were what held them to the tokens. ADEV-1
/// built the emitter and task 1fae8c54 adopted its output: <c>App.xaml</c> merges
/// <c>design/AstridTokens.xaml</c>, the sixty-six hand-written brushes are gone, and
/// <see cref="ThemeBrushes"/> reads that file. The assertions stayed — they now ask the same
/// question of astrid-core's two generated artefacts, the dictionary the shell paints from and the
/// resolved tokens, which is a cross-check neither file can satisfy alone.
/// </para>
/// <para>
/// There is no exception list. There was one, holding four brushes at astrid-web's older CSS with
/// the reason "DS26 names Light's two selection tints among the values that stay" — and DS26 is the
/// accent and error darkening, not the surfaces. Their row is DS3, which reads "open on Windows", so
/// task 1481f33a took the tokens and the list went with them. The priority palette was the last
/// thing outside this file — sampled from the checkbox art and pinned to those images — until task
/// 82e4ad32 moved it in here too (astrid-core DS2/DS21), which is why the table below carries four
/// <c>AstridPriority*</c> rows and <c>PriorityPaletteTests</c> now names them as well.
/// </para>
/// </remarks>
public sealed class DesignTokenTests
{
    private static readonly XNamespace Ui = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>The brush in <c>App.xaml</c>, and the token in each theme it is drawn from.</summary>
    /// <remarks>
    /// <c>AstridSurface</c> and <c>AstridSurfaceHover</c> are the card and the card's hover, which
    /// are different tokens in a light theme and a dark one — astrid-core's DS9: the card is
    /// <c>bg-hover</c> on light, <c>bg-secondary</c> on dark.
    ///
    /// <c>AstridPriorityLow</c> is the other one: <c>priority-low</c> is an alias resolving to
    /// <c>{brand.accent}</c> on light and <c>{brand.accent-ink-dark}</c> on dark, which is why the
    /// four priority colours could not stay <c>const string</c>s (task 82e4ad32).
    /// </remarks>
    internal static readonly (string Brush, string LightToken, string DarkToken)[] Brushes =
    [
        ("AstridSurface", "bg-hover", "bg-secondary"),
        ("AstridSurfaceHover", "bg-tertiary", "bg-tertiary"),
        ("AstridBorder", "border", "border"),
        ("AstridBorderHover", "border-hover", "border-hover"),
        ("AstridBgSelected", "bg-selected", "bg-selected"),
        ("AstridBgSelectedBorder", "bg-selected-border", "bg-selected-border"),
        ("AstridBgHover", "bg-hover", "bg-hover"),
        ("AstridTextPrimary", "text-primary", "text-primary"),
        ("AstridTextSecondary", "text-secondary", "text-secondary"),
        ("AstridTextMuted", "text-muted", "text-muted"),
        ("AstridAccentHover", "accent-hover", "accent-hover"),
        ("AstridAccentInk", "accent-ink", "accent-ink"),
        ("AstridBorderFocus", "border-focus", "border-focus"),
        ("AstridError", "error", "error"),
        ("AstridErrorInk", "error-ink", "error-ink"),
        ("AstridPriorityNone", "priority-none", "priority-none"),
        ("AstridPriorityLow", "priority-low", "priority-low"),
        ("AstridPriorityMedium", "priority-medium", "priority-medium"),
        ("AstridPriorityHigh", "priority-high", "priority-high"),
    ];

    /// <summary>The WinUI brushes an accent button is drawn from, and the token each one takes.</summary>
    private static readonly (string Brush, string Token)[] AccentButton =
    [
        ("AccentFillColorDefaultBrush", "accent"),
        ("AccentFillColorSecondaryBrush", "accent-hover"),
        ("TextOnAccentFillColorPrimaryBrush", "accent-text"),
    ];

    internal static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(LocalisationTests.AppDirectory(), "..", ".."));

    internal static JsonElement Tokens() =>
        JsonDocument
            .Parse(File.ReadAllText(Path.Combine(RepoRoot(), "design", "tokens.resolved.json")))
            .RootElement;

    /// <summary>A token's value, following a <c>{brand.x}</c> reference to the brand it names.</summary>
    internal static string Token(JsonElement tokens, string theme, string name)
    {
        var value = tokens.GetProperty("themes").GetProperty(theme).GetProperty("colors")
            .GetProperty(name).GetString()!;
        var reference = Regex.Match(value, @"^\{brand\.(?<key>[a-z-]+)\}$");
        var resolved = reference.Success
            ? tokens.GetProperty("brand").GetProperty(reference.Groups["key"].Value).GetString()!
            : value;
        return resolved.ToUpperInvariant();
    }

    /// <summary>Every <c>SolidColorBrush</c> in one of the shell's theme dictionaries.</summary>
    /// <remarks>
    /// This read <c>App.xaml</c> until task 1fae8c54, when the sixty-six hand-written brushes went
    /// and <c>App.xaml</c> began merging astrid-core's generated <c>design/AstridTokens.xaml</c>
    /// instead. The dictionary the shell paints from is that file, so this reads it — every
    /// assertion below goes on asking the same question of the same colours.
    /// </remarks>
    internal static Dictionary<string, string> ThemeBrushes(string dictionary) =>
        GeneratedBrushes(dictionary);

    /// <summary>
    /// <c>Default</c> and <c>Light</c> are the same dictionary twice — WinUI resolves
    /// <c>Default</c> when the system reports no preference — so both are checked against the
    /// light theme.
    /// </summary>
    [Theory]
    [InlineData("Default", "light")]
    [InlineData("Light", "light")]
    [InlineData("Dark", "dark")]
    public void Every_themed_brush_is_the_token_it_claims_task_b4807cb5(string dictionary, string theme)
    {
        var tokens = Tokens();
        var brushes = ThemeBrushes(dictionary);
        var wrong = new List<string>();

        foreach (var (brush, lightToken, darkToken) in Brushes)
        {
            var name = theme == "dark" ? darkToken : lightToken;
            Assert.True(brushes.ContainsKey(brush), $"{dictionary} has no {brush}, which should be {name}");

            var expected = Token(tokens, theme, name);
            if (brushes[brush] != expected)
            {
                wrong.Add($"{dictionary}/{brush}: {brushes[brush]}, but {theme}.{name} is {expected}");
            }
        }

        Assert.Empty(wrong);
    }

    /// <summary>
    /// A surface or a border is the token's value (astrid-core DS3), not astrid-web's older CSS.
    /// </summary>
    /// <remarks>
    /// <para>
    /// These four sat in an exception list until task 1481f33a, excused by the reason "DS26 names
    /// Light's two selection tints among the values that stay". DS26 is the accent and error
    /// darkening; the register row that governs a surface or a border is DS3, and it reads "open on
    /// Windows". So the exception was a misread row rather than a decision, and the brushes take the
    /// tokens.
    /// </para>
    /// <para>
    /// Named separately from <see cref="Every_themed_brush_is_the_token_it_claims_task_b4807cb5"/>,
    /// which reads <see cref="Brushes"/>: this one writes the four brushes and their tokens out, so
    /// it still fails if a future edit drops a row from that table. The way these values escaped
    /// before was the covering mechanism, not the values.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("Default", "light")]
    [InlineData("Light", "light")]
    [InlineData("Dark", "dark")]
    public void Surfaces_and_borders_are_the_tokens_not_webs_old_css_task_1481f33a(
        string dictionary,
        string theme)
    {
        (string Brush, string Token)[] surfaces =
        [
            ("AstridBorder", "border"),
            ("AstridBorderHover", "border-hover"),
            ("AstridBgSelected", "bg-selected"),
            ("AstridBgSelectedBorder", "bg-selected-border"),
        ];

        var tokens = Tokens();
        var brushes = ThemeBrushes(dictionary);
        var wrong = new List<string>();

        foreach (var (brush, token) in surfaces)
        {
            Assert.True(brushes.ContainsKey(brush), $"{dictionary} has no {brush}, which is {token}");

            var expected = Token(tokens, theme, token);
            if (brushes[brush] != expected)
            {
                wrong.Add($"{dictionary}/{brush}: {brushes[brush]}, but {theme}.{token} is {expected}");
            }
        }

        Assert.Empty(wrong);
    }

    /// <summary>
    /// <c>App.xaml</c> hand-writes no themed brush at all: it merges the generated dictionary
    /// (task 1fae8c54).
    /// </summary>
    /// <remarks>
    /// <para>
    /// This was <c>No_themed_brush_is_outside_the_token_table</c>, which asked that every brush
    /// written here be one the token table names — the best available check while sixty-six of
    /// them were written here by hand. They are not any more, so the question is no longer "is this
    /// one of ours" but "is there one at all": a brush reappearing in a theme dictionary is a value
    /// living in a client's copy, which is the one thing astrid-core's design register forbids, and
    /// it would quietly beat the generated dictionary because a dictionary's own entries win over
    /// the ones it merges.
    /// </para>
    /// <para>
    /// The accent ramp stays, and is the reason this asserts on brushes rather than on the
    /// dictionaries being empty: <c>SystemAccentColor</c> and its six shades are <c>Color</c>
    /// entries WinUI derives its own chrome from, and the register holds none of those shades
    /// (<c>design/README.md</c>).
    /// <see cref="Every_theme_dictionary_pins_the_accent_to_the_brand_task_b37d76c3"/> is their
    /// gate.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("Default")]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void App_xaml_hand_writes_no_themed_brush_task_1fae8c54(string dictionary)
    {
        var app = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "App.xaml")).Root!;
        var themed = app.Descendants(Ui + "ResourceDictionary.ThemeDictionaries").Single();
        var wanted = themed.Elements(Ui + "ResourceDictionary")
            .Single(entry => (string?)entry.Attribute(Xaml + "Key") == dictionary);

        var written = wanted.Elements(Ui + "SolidColorBrush")
            .Select(brush => (string)brush.Attribute(Xaml + "Key")!)
            .ToList();

        Assert.True(
            written.Count == 0,
            $"App.xaml's {dictionary} dictionary writes {string.Join(", ", written)} by hand. The "
            + "shell's colours are astrid-core's generated design/AstridTokens.xaml, which App.xaml "
            + "merges; a brush stated here shadows it and is a value living in a client's copy.");
    }

    /// <summary>
    /// The generated dictionary is merged, and the file it names is the vendored one
    /// (task 1fae8c54).
    /// </summary>
    /// <remarks>
    /// Named apart from the test above because they are the two halves of one change and either
    /// alone passes on a broken shell: brushes deleted and nothing merged leaves every surface
    /// unpainted, and a merge with the brushes still here changes nothing while reading as done.
    /// The <c>Page</c> item in the csproj is checked too — a <c>Source</c> naming a file the project
    /// does not compile is a launch-time <c>XamlParseException</c>, not a build error.
    /// </remarks>
    [Fact]
    public void App_xaml_merges_the_vendored_token_dictionary_task_1fae8c54()
    {
        const string source = "ms-appx:///Assets/Design/AstridTokens.xaml";

        var app = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "App.xaml")).Root!;
        var merged = app.Descendants(Ui + "ResourceDictionary.MergedDictionaries").Single();

        Assert.Contains(
            merged.Elements(Ui + "ResourceDictionary"),
            entry => (string?)entry.Attribute("Source") == source);

        var csproj = File.ReadAllText(
            Path.Combine(LocalisationTests.AppDirectory(), "Astrid.App.csproj"));
        Assert.Contains(@"Link=""Assets\Design\AstridTokens.xaml""", csproj, StringComparison.Ordinal);
    }

    /// <summary>
    /// A trade-off grid's five ratings are the tokens' palette, in order, with the tokens' ink
    /// (task <c>cca2483d</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>palette/tradeoff</c> and <c>palette/tradeoff-text</c> are arrays, worst to best, so the
    /// order is part of what is being checked: swapping two fills would still be five valid
    /// colours and would quietly invert what a grid says.
    /// </para>
    /// <para>
    /// These brushes sit outside the theme dictionaries, like the accent and for a stronger
    /// reason: they are the Google Docs ratings palette rather than Astrid's, and web draws the
    /// same five in both themes. A grid is read by comparing one cell against another, and the
    /// comparison has to survive one reader on a dark machine and another on a light one
    /// discussing the same decision.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_tradeoff_palette_matches_the_tokens_task_cca2483d()
    {
        var app = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "App.xaml")).Root!;
        var brushes = app.Descendants(Ui + "SolidColorBrush")
            .Where(brush => ((string?)brush.Attribute(Xaml + "Key"))?.StartsWith("AstridTradeoff",
                StringComparison.Ordinal) == true)
            .ToDictionary(
                brush => (string)brush.Attribute(Xaml + "Key")!,
                brush => ((string)brush.Attribute("Color")!).ToUpperInvariant());

        string[] names = ["VeryPoor", "Poor", "Mixed", "Good", "VeryGood"];
        var palette = Tokens().GetProperty("palette");
        var fills = palette.GetProperty("tradeoff").EnumerateArray().ToArray();
        var inks = palette.GetProperty("tradeoff-text").EnumerateArray().ToArray();

        Assert.Equal(names.Length, fills.Length);
        Assert.Equal(names.Length, inks.Length);
        Assert.Equal(names.Length * 2, brushes.Count);

        for (var i = 0; i < names.Length; i++)
        {
            var fill = $"AstridTradeoff{names[i]}";
            Assert.True(brushes.ContainsKey(fill), $"App.xaml has no {fill}");
            Assert.True(brushes.ContainsKey(fill + "Ink"), $"App.xaml has no {fill}Ink");
            Assert.Equal(fills[i].GetString()!.ToUpperInvariant(), brushes[fill]);
            Assert.Equal(inks[i].GetString()!.ToUpperInvariant(), brushes[fill + "Ink"]);
        }
    }

    /// <summary>
    /// A list with no colour, or one that cannot be read, is drawn in the list palette's blue
    /// (task <c>c4174b14</c>).
    /// </summary>
    /// <remarks>
    /// Three converters each typed <c>Color.FromArgb(255, 59, 130, 246)</c> for this. It is the
    /// palette's blue rather than the accent on purpose: astrid-core's register leaves the list
    /// palette out of DS26, so a list keeps the colour it was picked in when the accent darkened.
    /// </remarks>
    [Fact]
    public void The_list_fallback_is_the_list_palettes_blue_task_c4174b14()
    {
        var app = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "App.xaml")).Root!;
        var colour = app.Descendants(Ui + "Color")
            .Single(entry => (string?)entry.Attribute(Xaml + "Key") == "AstridListDefaultColor");
        var palette = Tokens().GetProperty("palette").GetProperty("list").EnumerateArray()
            .Select(entry => entry.GetString()!.ToUpperInvariant())
            .ToArray();

        Assert.Contains(colour.Value.Trim().ToUpperInvariant(), palette);
        Assert.Equal("#3B82F6", colour.Value.Trim().ToUpperInvariant());
    }

    /// <summary>
    /// The accent fill is the same in every theme (DS26), so it is stated once outside the theme
    /// dictionaries — and it is the fill, not the old blue and not the ink.
    /// </summary>
    [Fact]
    public void The_accent_brush_is_the_brands_accent_task_b4807cb5()
    {
        var app = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "App.xaml")).Root!;
        var accent = app.Descendants(Ui + "SolidColorBrush")
            .Single(brush => (string?)brush.Attribute(Xaml + "Key") == "AstridAccentBrush");
        var colour = app.Descendants(Ui + "Color")
            .Single(entry => (string?)entry.Attribute(Xaml + "Key") == "AstridAccentColor");

        var expected = Tokens().GetProperty("brand").GetProperty("accent").GetString()!.ToUpperInvariant();
        Assert.Equal(expected, ((string)accent.Attribute("Color")!).ToUpperInvariant());

        // The same value as a Color as well, because a tint needs one: a SolidColorBrush takes an
        // opacity off a colour, not off another brush.
        Assert.Equal(expected, colour.Value.Trim().ToUpperInvariant());
    }

    /// <summary>
    /// WinUI would otherwise draw an accent button from the machine's accent and, on a dark theme,
    /// as a pale fill with a near-black label — the thing DS26 exists to stop.
    /// </summary>
    [Theory]
    [InlineData("Default", "light")]
    [InlineData("Light", "light")]
    [InlineData("Dark", "dark")]
    public void An_accent_button_is_the_tokens_fill_and_its_label_is_white_task_b4807cb5(
        string dictionary,
        string theme)
    {
        var tokens = Tokens();
        var brushes = ThemeBrushes(dictionary);

        foreach (var (brush, token) in AccentButton)
        {
            Assert.True(brushes.ContainsKey(brush), $"{dictionary} has no {brush}, which should be {token}");
            Assert.Equal(Token(tokens, theme, token), brushes[brush]);
        }
    }

    /// <summary>
    /// The accent fill is never drawn as text or as a line (astrid-core DS25, DS26).
    /// </summary>
    /// <remarks>
    /// This is the rule that is easy to lose: `AstridAccentBrush` is the right answer for a button
    /// and the wrong one for a label, a glyph or a focus ring, and the two are one character apart.
    /// Web found it the expensive way — reading the single mid-tone as text dropped its links to
    /// 3.68:1 — so the shell is checked rather than trusted. A `Foreground` wants
    /// `AstridAccentInk`; a focus line wants `AstridBorderFocus`, which goes lighter on a dark
    /// theme where the fill is 2.84:1 against a card.
    /// </remarks>
    [Fact]
    public void The_accent_fill_is_never_text_or_a_line_task_b4807cb5()
    {
        var app = LocalisationTests.AppDirectory();
        var misread = new List<string>();

        // The curated source list, not every *.xaml under the project: a recursive sweep also
        // finds the copies under obj/ and bin/, which carry whatever the last build saw and
        // reported three files that do not contain the string at all.
        foreach (var path in LocalisationTests.WindowXaml(app).Append(Path.Combine(app, "App.xaml")))
        {
            var xaml = File.ReadAllText(path);

            foreach (var property in new[] { "Foreground", "FocusVisualPrimaryBrush", "BorderBrush" })
            {
                // Set on the element, and set through a Setter in a Style — the second form is how
                // the focus ring is set, so a check that only knew the first would have passed
                // while every focus line in the shell was still the fill.
                var reference = @"""\{\w+Resource\s+AstridAccentBrush\}""";
                var patterns = new[]
                {
                    $@"(?<![\w.]){property}\s*=\s*{reference}",
                    $@"Property\s*=\s*""{property}""\s+Value\s*=\s*{reference}",
                };

                if (patterns.Any(pattern => Regex.IsMatch(xaml, pattern)))
                {
                    misread.Add($"{Path.GetFileName(path)}: {property} is the accent fill, not an ink");
                }
            }
        }

        Assert.Empty(misread);
    }

    /// <summary>
    /// The vendored copy says which revision it is, as a full sha. A short one is ambiguous as
    /// astrid-core's history grows, which is the rule its own CONSUMERS.md states for the pins.
    /// </summary>
    [Fact]
    public void The_vendored_tokens_name_their_revision_task_b4807cb5()
    {
        var revision = File.ReadAllText(Path.Combine(RepoRoot(), "design", "REVISION")).Trim();

        Assert.Matches("^[0-9a-f]{40}$", revision);
    }

    /// <summary>The shared checkbox art, vendored beside the tokens at the same revision.</summary>
    internal static string CheckboxArtPath() =>
        Path.Combine(RepoRoot(), "design", "AstridCheckbox.xaml");

    /// <summary>
    /// The art's own <c>body-sha256</c> header is the hash of everything below it (task 82e4ad32).
    /// </summary>
    /// <remarks>
    /// <para>
    /// astrid-core stamps every generated source file with a hash of its body, and its
    /// <c>design/README.md</c> says what the stamp is for: "A consumer checks that hash in its own
    /// gate, with no access to this repository, so a hand-edited copy fails there." This is that
    /// gate. The tokens have <see cref="The_vendored_tokens_name_their_revision_task_b4807cb5"/>,
    /// which says the copy knows which revision it came from; this says the copy has not been
    /// touched since.
    /// </para>
    /// <para>
    /// It matters more here than for the tokens. <c>tokens.resolved.json</c> is read by these tests
    /// and nothing else, so an edit to it shows up as a brush assertion failing. The art is XAML
    /// that the shell will merge and draw, where a hand-tweaked path or a retyped colour would look
    /// deliberate and never fail anything.
    /// </para>
    /// <para>
    /// <c>\r\n</c> is folded to <c>\n</c> before hashing, which is what astrid-core itself does when
    /// it hashes a file (<c>crates/xtask/src/assets.rs</c>: <c>file_hash</c>). Git checks a text
    /// file out in the platform's endings, so a byte-exact comparison would fail on Windows for a
    /// file nobody had edited — <c>.gitattributes</c> pins this one to LF, and the fold means a
    /// checkout that somehow missed that still gates the content rather than the line endings.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_vendored_checkbox_art_matches_its_declared_hash_task_82e4ad32()
    {
        var text = File.ReadAllText(CheckboxArtPath()).Replace("\r\n", "\n");
        var stamp = Regex.Match(
            text, @"^<!-- body-sha256: (?<hash>[0-9a-f]{64}) -->\n", RegexOptions.Multiline);
        Assert.True(stamp.Success, "the vendored checkbox art carries no body-sha256 header");

        var body = text[(stamp.Index + stamp.Length)..];
        var hashed = Convert
            .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)))
            .ToLowerInvariant();

        Assert.Equal(stamp.Groups["hash"].Value, hashed);
    }

    /// <summary>The generated Windows token dictionary, vendored beside the art at the same revision.</summary>
    internal static string TokenDictionaryPath() =>
        Path.Combine(RepoRoot(), "design", "AstridTokens.xaml");

    /// <summary>
    /// The generated dictionary's own <c>body-sha256</c> header is the hash of everything below it
    /// (task fdd8ef7f).
    /// </summary>
    /// <remarks>
    /// The same gate the art has, for the same reason, and folding <c>\r\n</c> to <c>\n</c> the same
    /// way astrid-core does when it stamps. This file is more exposed than the art, not less: it is
    /// a table of sixty-three colours in three themes, where a single retyped hex would look exactly
    /// like the generator's own output.
    /// </remarks>
    [Fact]
    public void The_vendored_token_dictionary_matches_its_declared_hash_task_fdd8ef7f()
    {
        var text = File.ReadAllText(TokenDictionaryPath()).Replace("\r\n", "\n");
        var stamp = Regex.Match(
            text, @"^<!-- body-sha256: (?<hash>[0-9a-f]{64}) -->\n", RegexOptions.Multiline);
        Assert.True(stamp.Success, "the vendored token dictionary carries no body-sha256 header");

        var body = text[(stamp.Index + stamp.Length)..];
        var hashed = Convert
            .ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)))
            .ToLowerInvariant();

        Assert.Equal(stamp.Groups["hash"].Value, hashed);
    }


    /// <summary>Every <c>SolidColorBrush</c> in one of the generated dictionary's themes.</summary>
    internal static Dictionary<string, string> GeneratedBrushes(string dictionary)
    {
        var generated = XDocument.Load(TokenDictionaryPath()).Root!;
        var themed = generated.Descendants(Ui + "ResourceDictionary.ThemeDictionaries").Single();
        var wanted = themed.Elements(Ui + "ResourceDictionary")
            .Single(entry => (string?)entry.Attribute(Xaml + "Key") == dictionary);
        return wanted.Elements(Ui + "SolidColorBrush")
            .ToDictionary(
                brush => (string)brush.Attribute(Xaml + "Key")!,
                brush => ((string)brush.Attribute("Color")!).ToUpperInvariant());
    }

    /// <summary>
    /// Every brush <c>App.xaml</c> hand-writes is the value astrid-core generates for it
    /// (task fdd8ef7f).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The other assertions in this file read <c>tokens.resolved.json</c>, which is data: they say a
    /// brush equals the token this test file claims it is drawn from, so the claim and the check
    /// share an author. This reads <c>design/AstridTokens.xaml</c>, which is astrid-core's own
    /// rendering of those tokens into this shell's brush names — so it compares what the shell
    /// paints to what the register says the shell should paint, with nothing of ours in between.
    /// </para>
    /// <para>
    /// It is driven from <c>App.xaml</c>'s keys rather than the generated file's, deliberately. The
    /// generated dictionary carries sixty-three brushes and the shell uses twenty-two; the ones it
    /// does not use are not a failure. A brush it *does* use that the register does not know about
    /// would be — so an unmapped key fails here rather than being skipped.
    /// </para>
    /// <para>
    /// This was the gate that made the hand-written brushes safe to keep until they could be
    /// deleted: it compared each of <c>App.xaml</c>'s sixty-six to the generated value. The three
    /// things adoption waited on from astrid-core all arrived with ADEV-1 — a <c>Default</c> theme
    /// dictionary, the two DS9 surface aliases, and WinUI's accent-button names — and task
    /// 1fae8c54 then deleted the brushes and merged the file, so there is no longer a second copy
    /// to compare. What is left to check is the half that was always the point: a brush the shell
    /// PAINTS with is one astrid-core's register carries.
    /// </para>
    /// <para>
    /// Driven from the shell's own XAML, not from <see cref="Brushes"/>. That table is this file's
    /// claim about which token each brush is; a <c>ThemeResource</c> naming a key no theme
    /// dictionary defines is a different mistake, and one the table cannot see because it would
    /// never be added to it. XAML catches the unresolvable key at build time — but only for a key
    /// nothing defines anywhere, and the shell's root dictionary and <c>ShellResources</c> define
    /// plenty. A themed name resolved out of the ROOT is the failure here: it is one value in both
    /// appearances, which is the white-on-white bug with a different cause.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("Default")]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void Every_brush_the_shell_paints_with_is_in_the_register_task_1fae8c54(string dictionary)
    {
        var generated = GeneratedBrushes(dictionary);
        Assert.NotEmpty(generated);

        // Everything App.xaml states outside the theme dictionaries, plus ShellResources' keys and
        // the checkbox art's: a ThemeResource naming one of those is answered, and is not themed.
        var app = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "App.xaml")).Root!;
        var themeDictionaries = app.Descendants(Ui + "ResourceDictionary.ThemeDictionaries").Single();
        var elsewhere = app.Descendants()
            .Where(element => !element.Ancestors().Contains(themeDictionaries))
            .Concat(XDocument
                .Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", "ShellResources.xaml"))
                .Root!.Descendants())
            .Concat(XDocument.Load(CheckboxArtPath()).Root!.DescendantsAndSelf())
            .Select(element => (string?)element.Attribute(Xaml + "Key"))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        var missing = new List<string>();
        var seen = 0;

        foreach (var path in LocalisationTests.WindowXaml(LocalisationTests.AppDirectory()))
        {
            var xaml = File.ReadAllText(path);
            foreach (var use in Regex.Matches(xaml, @"\{ThemeResource\s+(?<key>Astrid[A-Za-z]+)\}"))
            {
                var key = ((Match)use).Groups["key"].Value;
                seen++;

                if (!generated.ContainsKey(key) && !elsewhere.Contains(key))
                {
                    missing.Add($"{Path.GetFileName(path)}: {key}");
                }
            }
        }

        // A sweep that stopped finding them would pass by reading nothing. The shell names its
        // themed brushes in the hundreds; a hundred is far below that and far above an accident.
        Assert.True(seen > 100, $"only {seen} ThemeResource uses found — the sweep read nothing");
        Assert.Empty(missing.Distinct());
    }

    /// <summary>
    /// The one colour in the art that is not <c>currentColor</c> is the shared token (task 82e4ad32).
    /// </summary>
    /// <remarks>
    /// The box and the repeat frame stroke from <c>{TemplateBinding Foreground}</c>, so whatever
    /// draws them decides their colour and nothing can drift. The tick cannot: it is a fixed
    /// <c>SolidColorBrush</c> inside the dictionary, and it is therefore the one value in this file
    /// that could quietly stop agreeing with every other client. astrid-core publishes it as
    /// <c>checkbox-check</c>, in all three themes, so this reads the vendored tokens rather than
    /// repeating the hex.
    /// </remarks>
    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    [InlineData("ocean")]
    public void The_checkbox_tick_is_the_shared_token_task_82e4ad32(string theme)
    {
        var art = XDocument.Load(CheckboxArtPath()).Root!;
        var tick = art.Elements(Ui + "SolidColorBrush")
            .Single(brush => (string?)brush.Attribute(Xaml + "Key") == "AstridCheckboxCheckBrush");

        Assert.Equal(
            Token(Tokens(), theme, "checkbox-check"),
            ((string)tick.Attribute("Color")!).ToUpperInvariant());
    }

    /// <summary>A number the shell states in XAML because it cannot read the vendored JSON at runtime.</summary>
    /// <remarks>
    /// <c>ShellResources.xaml</c> is where the sizes live — the corner-radius scale is already there
    /// — and it is one of the two files <see cref="DesignMetrics"/> exempts from the literal budget,
    /// for exactly this reason: a number written down once, with something comparing it to its
    /// source, is the opposite of the 346 literal margins that budget counts.
    /// </remarks>
    private static double ShellNumber(string key)
    {
        var dictionary = XDocument
            .Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", "ShellResources.xaml"))
            .Root!;
        var entry = dictionary.Elements()
            .Single(element => (string?)element.Attribute(Xaml + "Key") == key);

        return double.Parse(entry.Value.Trim(), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// A selected row is outlined in the accent at the token's opacity, not filled at a hand-typed
    /// one (astrid-core DS5, task 787c7aa5).
    /// </summary>
    /// <remarks>
    /// The sidebar drew selection as a fill at <c>0.15</c>, and its hover and pressed states at
    /// <c>0.22</c> — three numbers that came from astrid-web's CSS and belonged to nothing. DS5 took
    /// the Mac's answer instead (Jon, 2026-11-10): an outline, at <c>state.selection-outline-opacity</c>.
    /// So the brush is stated once beside <c>AstridAccentBrush</c>, outside the theme dictionaries
    /// because the accent does not follow the theme, and this reads its opacity out of the vendored
    /// tokens rather than repeating the number.
    /// </remarks>
    [Fact]
    public void The_selection_outline_is_the_accent_at_the_tokens_opacity_task_787c7aa5()
    {
        var app = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "App.xaml")).Root!;
        var outline = app.Descendants(Ui + "SolidColorBrush")
            .Single(brush => (string?)brush.Attribute(Xaml + "Key") == "AstridSelectionOutline");

        var expected = Tokens().GetProperty("state").GetProperty("selection-outline-opacity").GetDouble();
        var actual = double.Parse((string)outline.Attribute("Opacity")!, CultureInfo.InvariantCulture);

        Assert.Equal(expected, actual);

        // The accent itself, by reference rather than by a second copy of the hex: the mistake DS26
        // caught was one file moving to #2563EB while another kept #3B82F6.
        Assert.Equal("{StaticResource AstridAccentColor}", (string)outline.Attribute("Color")!);
    }

    /// <summary>
    /// The outline's width is a density lookup, and Windows is the pointer density (DS5, task 787c7aa5).
    /// </summary>
    /// <remarks>
    /// astrid-core's register reads DS5 as "1.5 wide on pointer layouts and 2.5 on touch", and the
    /// tokens carry both: <c>size.compact.selection-outline</c> and
    /// <c>size.comfortable.selection-outline</c>. This shell has no density setting today, so it
    /// takes the compact one — but it takes it from the density rather than from a constant, so the
    /// day a comfortable mode arrives the other value is already there and this test says which one
    /// the shell is using. Asserting the comfortable value is different is the part that would fail
    /// if a re-vendor collapsed the two, which is the change that would make the lookup pointless.
    /// </remarks>
    [Fact]
    public void The_selection_outline_is_the_pointer_densitys_width_task_787c7aa5()
    {
        var size = Tokens().GetProperty("size");
        var compact = size.GetProperty("compact").GetProperty("selection-outline").GetDouble();
        var comfortable = size.GetProperty("comfortable").GetProperty("selection-outline").GetDouble();

        Assert.NotEqual(compact, comfortable);
        Assert.Equal(compact, ShellNumber("AstridSelectionOutlineThickness"));
    }

    /// <summary>
    /// The list's add-task field is the composer field the tokens describe, at the pointer
    /// density (astrid-core DS44/DS45, ADEV-943; task 20517fb3).
    /// </summary>
    /// <remarks>
    /// The box was <c>AstridSurfaceHover</c> with no border and a 12,7 padding that belonged to
    /// nothing. The tokens give the field an <c>input-bg</c> ground, an <c>input-border</c> stroke
    /// and a radius and padding of its own. This shell is a pointer layout, as the selection
    /// outline above says, so it takes <c>layout.compact</c>: DS45 names Windows among that row's
    /// readers. The stroke width is stated in <c>ShellResources.xaml</c> because a
    /// <c>Thickness</c> cannot take the vendored <c>x:Double</c>, and this compares it to the
    /// source.
    /// </remarks>
    [Fact]
    public void The_add_task_field_is_the_pointer_densitys_composer_field_task_20517fb3()
    {
        var layout = Tokens().GetProperty("layout");
        var compact = layout.GetProperty("compact").GetProperty("composer-field-border-width").GetDouble();
        var comfortable = layout.GetProperty("comfortable").GetProperty("composer-field-border-width").GetDouble();
        Assert.NotEqual(compact, comfortable);
        Assert.Equal(compact, ShellNumber("AstridComposerFieldThickness"));

        var shell = XDocument
            .Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", "ShellResources.xaml"))
            .Root!;
        var setters = shell.Elements(Ui + "Style")
            .Single(style => (string?)style.Attribute(Xaml + "Key") == "QuickAddFieldStyle")
            .Elements(Ui + "Setter")
            .ToDictionary(setter => (string)setter.Attribute("Property")!, setter => (string?)setter.Attribute("Value"));
        Assert.Equal("{ThemeResource AstridInputBg}", setters["Background"]);
        Assert.Equal("{ThemeResource AstridInputBorder}", setters["BorderBrush"]);
        Assert.Equal("{StaticResource AstridComposerFieldThickness}", setters["BorderThickness"]);
        Assert.Equal("{StaticResource AstridComposerFieldRadius}", setters["CornerRadius"]);
        Assert.Equal("{StaticResource AstridComposerFieldPadding}", setters["Padding"]);

        var box = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", "TaskRowsView.xaml"))
            .Root!
            .Descendants(Ui + "TextBox")
            .Single(element => (string?)element.Attribute(Xaml + "Name") == "QuickAddBox");
        Assert.Equal("{StaticResource QuickAddFieldStyle}", (string?)box.Attribute("Style"));
        // Nothing on the element overrides what the style draws.
        foreach (var property in setters.Keys)
        {
            Assert.Null(box.Attribute(property));
        }
    }

    /// <summary>
    /// The sidebar states no selection colour of its own any more (DS5, task 787c7aa5).
    /// </summary>
    /// <remarks>
    /// Named apart from the two tests above because they check the value and this checks the
    /// mechanism. The three literals were overrides of WinUI's own
    /// <c>ListViewItemBackgroundSelected*</c> brushes, declared on the sidebar's panel; re-declaring
    /// any one of them would quietly beat the outline the row style now draws, and every assertion
    /// about the brush would still pass.
    /// </remarks>
    [Fact]
    public void The_sidebar_states_no_selection_colour_of_its_own_task_787c7aa5()
    {
        var sidebar = File.ReadAllText(
            Path.Combine(LocalisationTests.AppDirectory(), "Views", "SidebarView.xaml"));

        Assert.DoesNotContain("ListViewItemBackgroundSelected", sidebar, StringComparison.Ordinal);
    }

    /// <summary>
    /// The window is painted with the token surfaces, never WinUI's system fills (DS3, DS9, task ff134135).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>SolidBackgroundFillColorBaseBrush</c> and <c>LayerFillColorDefaultBrush</c> are WinUI's
    /// neutral greys. In Light they sit close enough to the tokens (<c>#F3F3F3</c> against
    /// <c>#F9FAFB</c>) that nobody saw it. In Dark the sidebar and the page behind the rows came out
    /// <c>#202020</c> while the rows, the columns and the details panel are the tokens' slate. That
    /// made two palettes in one window, where the Mac has one.
    /// </para>
    /// <para>
    /// Every window XAML is checked, comments stripped, because the next screen that reaches for a
    /// system fill is the one nobody is thinking about. A ground is <c>bg-primary</c>, the sidebar
    /// is <c>sidebar-bg</c>, and a card is <c>surface</c>, and each of those is a brush in the
    /// vendored dictionary.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_window_paints_no_system_fill_task_ff134135()
    {
        var offenders = LocalisationTests.WindowXaml(LocalisationTests.AppDirectory())
            .SelectMany(path => SystemFill
                .Matches(XamlComment.Replace(File.ReadAllText(path), string.Empty))
                .Select(match => $"{Path.GetFileName(path)}: {match.Value}"))
            .ToArray();

        Assert.Empty(offenders);
    }

    /// <summary>
    /// Each ground names its token, and the chrome over Ocean's wash names the one veil (task ff134135).
    /// </summary>
    /// <remarks>
    /// The test above only says what is NOT there, so it would pass a window painted Transparent
    /// all over. This one says what is: the page and the list sheet on <c>bg-primary</c>, and the
    /// sidebar, its rail and the title bar strip on <c>sidebar-bg</c>. The title bar is one surface
    /// with the sidebar under it. Ocean is the one look whose chrome is not a token: the register
    /// has no Ocean sidebar, and the wash has always shown through the chrome. So the chrome
    /// switches to <c>AstridOceanVeil</c>, which is stated once in <c>App.xaml</c> beside the wash;
    /// the test below checks that half.
    /// </remarks>
    [Theory]
    [InlineData("ShellPage.xaml", "AstridBgPrimary", 2)]
    [InlineData("Views/SignInOverlay.xaml", "AstridBgPrimary", 1)]
    [InlineData("Views/SidebarView.xaml", "AstridSidebarBg", 2)]
    [InlineData("Views/TitleBarView.xaml", "AstridSidebarBg", 1)]
    [InlineData("Views/TourOverlay.xaml", "AstridSurface", 1)]
    public void Each_ground_names_its_token_task_ff134135(string file, string brush, int grounds)
    {
        var xaml = XamlComment.Replace(
            File.ReadAllText(Path.Combine(LocalisationTests.AppDirectory(), file)), string.Empty);

        // Any reference, not only a Background attribute: SignIn's ground is a Style setter, so
        // that WearSurface can lay the wash over it as a local value.
        Assert.Equal(grounds, Regex.Matches(xaml, $@"\{{(Theme|Static)Resource {brush}\}}").Count);
    }

    /// <summary>
    /// In Ocean the chrome wears the veil, so the wash still shows through it (task ff134135).
    /// </summary>
    /// <remarks>
    /// Opaque <c>sidebar-bg</c> everywhere would have quietly turned Ocean's cyan chrome near-white.
    /// The tokens are Style setters so that the veil can be a local value over them, the way
    /// SignIn wears the wash. This checks the three links: the page tells both parts, and each
    /// part reads the one veil.
    /// </remarks>
    [Fact]
    public void Ocean_chrome_wears_the_veil_task_ff134135()
    {
        var app = LocalisationTests.AppDirectory();
        var shell = File.ReadAllText(Path.Combine(app, "ShellPage.xaml.cs"));

        Assert.Contains("Sidebar.WearSurface(ocean);", shell, StringComparison.Ordinal);
        Assert.Contains("TitleBar.WearSurface(ocean);", shell, StringComparison.Ordinal);
        foreach (var part in new[] { "SidebarView.xaml.cs", "TitleBarView.xaml.cs" })
        {
            Assert.Contains(
                @"Resources[""AstridOceanVeil""]",
                File.ReadAllText(Path.Combine(app, "Views", part)),
                StringComparison.Ordinal);
        }
    }

    private static readonly Regex SystemFill =
        new(@"\b(LayerFillColor|SolidBackgroundFillColor)\w*", RegexOptions.CultureInvariant);

    private static readonly Regex XamlComment = new("<!--.*?-->", RegexOptions.Singleline);

    /// <summary>
    /// Completing a task pops the mark to the token's scale, on the token's spring (DS16, task 787c7aa5).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>motion.spring</c> is a named entry with its own parameters — a damping ratio and a period —
    /// rather than a duration and an easing curve, and DS16 says to read it instead of approximating
    /// it. WinUI can express it exactly: Composition's <c>SpringVector3NaturalMotionAnimation</c>
    /// takes a <c>DampingRatio</c> and a <c>Period</c>, which are those two numbers. So nothing was
    /// substituted, and there is nothing for astrid-core's register to record.
    /// </para>
    /// <para>
    /// All three are asserted together: a pop at the right scale on the wrong spring, or the right
    /// spring at the wrong scale, is the same bug.
    /// </para>
    /// </remarks>
    [Fact]
    public void Completing_a_task_pops_the_mark_on_the_tokens_spring_task_787c7aa5()
    {
        var tokens = Tokens();
        var spring = tokens.GetProperty("motion").GetProperty("spring");

        Assert.Equal(
            tokens.GetProperty("state").GetProperty("complete-pop-scale").GetDouble(),
            ShellNumber("AstridCompletePopScale"));
        Assert.Equal(spring.GetProperty("damping").GetDouble(), ShellNumber("AstridSpringDamping"));
        Assert.Equal(spring.GetProperty("ms").GetDouble(), ShellNumber("AstridSpringMs"));
    }

    /// <summary>
    /// The mark reads those three numbers rather than carrying its own (task 787c7aa5).
    /// </summary>
    /// <remarks>
    /// A resource nobody looks up is a number that agrees with the tokens and changes nothing on
    /// screen, and the test above would pass for ever while the pop ran at whatever was typed into
    /// <c>PriorityMark</c>. The art is already resolved out of the application's resources there
    /// (<c>AstridCheckboxBoxStyle</c> and the other two), so this is the same route, not a new one.
    /// </remarks>
    [Fact]
    public void The_mark_takes_the_pop_from_the_resources_task_787c7aa5()
    {
        var mark = File.ReadAllText(Path.Combine(LocalisationTests.AppDirectory(), "PriorityMark.cs"));

        foreach (var key in new[] { "AstridCompletePopScale", "AstridSpringDamping", "AstridSpringMs" })
        {
            Assert.Contains(key, mark, StringComparison.Ordinal);
        }
    }

    /// <summary>The three XAML elements that give a row a selected state of its own.</summary>
    private static readonly string[] Selectors = ["ListView", "GridView", "ListBox"];

    /// <summary>
    /// Every surface in the shell that can select says how it selects (task b37d76c3).
    /// </summary>
    /// <remarks>
    /// <para>
    /// 787c7aa5 gave the sidebar DS5's outline and checked the other selectable surfaces by hand.
    /// This is that check as a test, because the thing it found is the kind that comes back: the
    /// command palette was a bare <c>ListView</c> with <c>SelectionMode="Single"</c> and no answer
    /// at all, so it wore WinUI's own <c>ListViewItemPresenter</c> — a grey fill and an accent
    /// indicator bar — while the other three surfaces outlined or tinted. Not the machine's accent
    /// (see <see cref="Every_theme_dictionary_pins_the_accent_to_the_brand_task_b37d76c3"/>), but
    /// the same question answered a fourth way by a surface nobody had asked.
    /// </para>
    /// <para>
    /// So the assertion is the question, not one answer to it: a selecting list either names an
    /// <c>ItemContainerStyle</c> — <c>SidebarRowStyle</c> and its DS5 outline, for the sidebar's
    /// three lists, the settings cards and now the palette — or overrides WinUI's selected-row
    /// brushes itself, which is what the task rows do to wear DS3's tint. The rows doing that is
    /// the answer rather than the one surface still to be converted: task 16392d99 settled that
    /// DS5's outline is the <em>chrome's</em> selection and a row of content keeps its own tint,
    /// and <see cref="The_outline_is_the_chromes_selection_and_the_rows_tint_task_16392d99"/> is
    /// that split as a test. What a selecting list may not do is stay silent. <c>SelectionMode="None"</c> lists are skipped: they have no selected state to
    /// get wrong, which is why the notification flyout and the scope grid are not here.
    /// </para>
    /// </remarks>
    [Fact]
    public void Every_selectable_list_says_how_it_selects_task_b37d76c3()
    {
        var views = Path.Combine(LocalisationTests.AppDirectory(), "Views");
        var silent = new List<string>();
        var checkedLists = 0;

        foreach (var file in Directory.EnumerateFiles(views, "*.xaml", SearchOption.AllDirectories))
        {
            var root = XDocument.Load(file, LoadOptions.SetLineInfo).Root!;

            foreach (var list in root.Descendants().Where(el => Selectors.Contains(el.Name.LocalName)))
            {
                if ((string?)list.Attribute("SelectionMode") == "None")
                {
                    continue;
                }

                checkedLists++;

                var kind = list.Name.LocalName;
                var namesStyle = list.Attribute("ItemContainerStyle") is not null
                    || list.Element(Ui + $"{kind}.ItemContainerStyle") is not null;
                var overridesBrushes = (list.Element(Ui + $"{kind}.Resources")?.Elements() ?? [])
                    .Any(entry => ((string?)entry.Attribute(Xaml + "Key"))
                        ?.Contains("ItemBackgroundSelected", StringComparison.Ordinal) == true);

                if (!namesStyle && !overridesBrushes)
                {
                    silent.Add(
                        $"{Path.GetFileName(file)}:{((IXmlLineInfo)list).LineNumber} — a selecting "
                        + $"{kind} with neither an ItemContainerStyle nor selected-row brushes of "
                        + "its own, so it wears WinUI's selection chrome rather than the shell's");
                }
            }
        }

        Assert.Empty(silent);

        // The sidebar's three, the settings sections, the task rows, the palette. A sweep that
        // stopped finding them would pass by reading nothing.
        Assert.Equal(6, checkedLists);
    }

    /// <summary>
    /// DS5's outline is the chrome's selection; a task row keeps DS3's tint (task 16392d99).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The sweep above asks every selecting list to answer. It deliberately does not ask <em>which</em>
    /// answer, because when it was written nobody had decided: three surfaces outlined and a fourth
    /// tinted, and the register did not say whether the odd one out was the rule or the bug. This
    /// test is that decision, so the sweep's "which is what the task rows do to wear DS3's tint" is
    /// now an expectation with a test under it rather than a note of what was there.
    /// </para>
    /// <para>
    /// It is the rule. astrid-core's register names <c>bg-selected-border</c> as "the line around a
    /// selected row" — a row-selection token that is not <c>state.selection-outline-opacity</c>, and
    /// would have nothing left to be if DS5 answered for every selected row. And DS26, decided the
    /// day after DS5 was taken, keeps <c>bg-selected</c> among the values that stay and measures
    /// <c>priority-low</c> <em>on a selected row</em> — a contrast ratio that only exists if a
    /// selected row still has a fill to read a mark against. So DS5 is the selection of a list that
    /// navigates or configures, where there is no card to tint; a row of content carries its own
    /// selected state. DS5's register row now says that, naming these four surfaces.
    /// </para>
    /// <para>
    /// Asserted as a split rather than four checks, because the failure worth catching is a surface
    /// crossing from one side to the other — which is what a reader of DS5 alone would do to the
    /// task rows. The rows are named by file rather than by line: the sweep above already reports
    /// line numbers, and a line number here would go stale on the next edit to the view.
    /// </para>
    /// </remarks>
    [Fact]
    public void The_outline_is_the_chromes_selection_and_the_rows_tint_task_16392d99()
    {
        var views = Path.Combine(LocalisationTests.AppDirectory(), "Views");
        var files = Directory.EnumerateFiles(views, "*.xaml", SearchOption.AllDirectories).ToArray();

        // SidebarRowStyle, and every style based on it: the settings cards are a BasedOn style, and
        // a BasedOn style inherits the ControlTemplate that draws the outline.
        var outlineStyles = new HashSet<string> { "SidebarRowStyle" };
        foreach (var file in files)
        {
            foreach (var style in XDocument.Load(file).Root!.Descendants(Ui + "Style"))
            {
                var key = (string?)style.Attribute(Xaml + "Key");
                var basedOn = (string?)style.Attribute("BasedOn");

                if (key is not null && basedOn is not null
                    && outlineStyles.Any(name => basedOn.Contains(name, StringComparison.Ordinal)))
                {
                    outlineStyles.Add(key);
                }
            }
        }

        var outlined = new List<string>();
        var tinted = new List<string>();

        foreach (var file in files)
        {
            var root = XDocument.Load(file).Root!;

            foreach (var list in root.Descendants().Where(el => Selectors.Contains(el.Name.LocalName)))
            {
                if ((string?)list.Attribute("SelectionMode") == "None")
                {
                    continue;
                }

                var named = (string?)list.Attribute("ItemContainerStyle") ?? string.Empty;

                if (outlineStyles.Any(name => named.Contains(name, StringComparison.Ordinal)))
                {
                    outlined.Add(Path.GetFileName(file));
                    continue;
                }

                // Not the chrome's outline, so it must say what its Selected state draws, and
                // both halves are the tokens': `bg-selected` is the fill and `bg-selected-border`
                // is the line around it. A row that answered with anything else would pass the
                // sweep above — it named a token — while drawing a selection from nothing.
                //
                // Read off the inline ControlTemplate's visual states rather than off
                // `ListViewItem*` resource overrides, which is where this used to look. Those
                // overrides went when the rows grew a template of their own (task 066ae38c):
                // WinUI's ListViewItemPresenter offers a selected BACKGROUND and no selected
                // BORDER, so there was no resource route to the line and `AstridBgSelectedBorder`
                // sat declared in all three theme dictionaries, asserted against the vendored
                // tokens by this very file, and drawn by nothing.
                var selected = list
                    .Descendants(Ui + "VisualState")
                    .Where(state => (string?)state.Attribute(Xaml + "Name") == "Selected")
                    .SelectMany(state => state.Descendants(Ui + "Setter"))
                    .Select(setter => (
                        Target: (string?)setter.Attribute("Target") ?? string.Empty,
                        Value: (string?)setter.Attribute("Value") ?? string.Empty))
                    .ToArray();

                Assert.NotEmpty(selected);
                var fill = selected.Where(setter => setter.Target.EndsWith(".Background", StringComparison.Ordinal)).ToArray();
                var line = selected.Where(setter => setter.Target.EndsWith(".BorderBrush", StringComparison.Ordinal)).ToArray();
                Assert.NotEmpty(fill);
                Assert.All(fill, setter => Assert.Contains("AstridBgSelected}", setter.Value, StringComparison.Ordinal));
                Assert.NotEmpty(line);
                Assert.All(line, setter => Assert.Contains("AstridBgSelectedBorder}", setter.Value, StringComparison.Ordinal));
                tinted.Add(Path.GetFileName(file));
            }
        }

        // One surface tints, and it is the task rows. The other five are the chrome: the sidebar's
        // three lists, the settings cards and the command palette.
        Assert.Equal(["TaskRowsView.xaml"], tinted);
        Assert.Equal(5, outlined.Count);

        // And the rows do not wear both. The outline brush is a ThemeResource any view could reach
        // for, so the register's answer is only kept if this view never names it.
        Assert.DoesNotContain(
            "AstridSelectionOutline",
            File.ReadAllText(Path.Combine(views, "TaskRowsView.xaml")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The accent a selected row is drawn in is the brand's, in every theme (task b37d76c3).
    /// </summary>
    /// <remarks>
    /// <para>
    /// WinUI derives its selection chrome — the indicator bar, a selected accent fill, the focus
    /// ring — from <c>SystemAccentColor</c>, which follows Windows personalisation. <c>App.xaml</c>
    /// has overridden that colour rather than the brushes since the shell was written, under the
    /// comment "the accent is the BRAND's, not the machine's", and that is what keeps a palette row
    /// on an orange machine Astrid blue.
    /// </para>
    /// <para>
    /// It was held by the comment alone. A fourth theme dictionary, or a dropped line in an
    /// existing one, would hand that surface back to personalisation and nothing would say so —
    /// the brushes would still be tokens and every other test here would stay green. So the pin is
    /// read back: each dictionary states the colour, and states the accent token's value.
    /// <c>SystemAccentColorLight1</c> and the rest are not checked against tokens, because they are
    /// the shades WinUI expects to derive and the token set has no name for them.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("Default", "light")]
    [InlineData("Light", "light")]
    [InlineData("Dark", "dark")]
    public void Every_theme_dictionary_pins_the_accent_to_the_brand_task_b37d76c3(
        string dictionary,
        string theme)
    {
        var app = XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "App.xaml")).Root!;
        var themed = app.Descendants(Ui + "ResourceDictionary.ThemeDictionaries").Single();
        var wanted = themed.Elements(Ui + "ResourceDictionary")
            .Single(entry => (string?)entry.Attribute(Xaml + "Key") == dictionary);

        var accent = wanted.Elements(Ui + "Color")
            .SingleOrDefault(color => (string?)color.Attribute(Xaml + "Key") == "SystemAccentColor");

        Assert.True(
            accent is not null,
            $"{dictionary} does not pin SystemAccentColor, so WinUI draws its selection chrome in "
            + "whatever accent the person chose in Windows personalisation");
        Assert.Equal(Token(Tokens(), theme, "accent"), accent!.Value.Trim().ToUpperInvariant());
    }
}
