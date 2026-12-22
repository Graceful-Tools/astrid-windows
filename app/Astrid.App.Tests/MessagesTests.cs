using System.Reflection;
using System.Text.RegularExpressions;
using Astrid.App.ViewModels;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// A view model's failure messages reach the reader in their own language (task 56baf980).
/// </summary>
public sealed partial class MessagesTests
{
    [GeneratedRegex("\"((?:[^\"\\\\\n]|\\\\.)*)\"")]
    private static partial Regex Literal();

    /// <summary>
    /// Reads as a sentence: two words and a full stop, once the interpolated holes are out of it.
    /// </summary>
    private static bool IsSentence(string literal)
    {
        var words = Regex.Replace(literal, "\\{[^}]*\\}", string.Empty);
        return Regex.IsMatch(words, "[A-Za-z]{2,} .*[.!?]$");
    }

    /// <summary>A literal given straight to a property that is drawn as a message.</summary>
    [GeneratedRegex("(?:Message|TestResult) =[^=>;]*?\"([^\"]*)\"[^;]*;")]
    private static partial Regex Assigned();

    private static IEnumerable<(string File, string Code)> Sources() =>
        Directory.EnumerateFiles(
                Path.Combine(LocalisationTests.AppDirectory(), "..", "Astrid.App.ViewModels"),
                "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(path => (Path.GetFileName(path), string.Join('\n', File.ReadLines(path)
                .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)))));

    [Fact]
    public void No_view_model_says_an_English_sentence_task_56baf980()
    {
        var sentences = Sources().SelectMany(source => Literal().Matches(source.Code)
                .Where(match => IsSentence(match.Groups[1].Value))
                .Select(match => $"{source.File}: {match.Value}"))
            .ToList();
        var assigned = Sources().SelectMany(source => Assigned().Matches(source.Code)
                .Where(match => match.Groups[1].Value.Contains(' ', StringComparison.Ordinal))
                .Select(match => $"{source.File}: {match.Groups[1].Value}"))
            .ToList();

        Assert.True(sentences.Count + assigned.Count == 0,
            "a view model sets an English sentence — add a key to Messages and the twelve .resw:\n  "
            + string.Join("\n  ", sentences.Concat(assigned)));
    }

    [Fact]
    public void Every_message_has_its_words_task_56baf980()
    {
        var keys = typeof(Messages).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.Name != nameof(Messages.Prefix))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToList();
        var resw = File.ReadAllText(Path.Combine(
            LocalisationTests.AppDirectory(), "Strings", "en-US", "Resources.resw"));
        var fallback = File.ReadAllText(Path.Combine(LocalisationTests.AppDirectory(), "Strings.cs"));

        Assert.NotEmpty(keys);
        Assert.All(keys, key =>
        {
            Assert.StartsWith(Messages.Prefix, key, StringComparison.Ordinal);
            Assert.Contains($"name=\"{key.Replace('.', '_')}\"", resw, StringComparison.Ordinal);
            Assert.Contains($"[\"{key}\"]", fallback, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// A name made of an English word and somebody's title is English in every language, and only
    /// a screen reader's user finds out (task 9d68d1aa).
    /// </summary>
    [Fact]
    public void No_binding_makes_an_English_action_name_task_9d68d1aa()
    {
        var bindings = Path.Combine(LocalisationTests.AppDirectory(), "..", "Astrid.Core.Bindings", "Models.cs");
        var names = Sources().Append(("Models.cs", File.ReadAllText(bindings)))
            .SelectMany(source => Regex.Matches(source.Item2, "\\$\"[A-Z][a-z]+ [^\"]*\\{(?:Title|Name|Hex)\\}[^\"]*\"")
                .Select(match => $"{source.Item1}: {match.Value}"))
            .ToList();
        Assert.True(names.Count == 0, string.Join("\n", names));
    }

    /// <summary>A message drawn without the converter would show the key itself.</summary>
    [Fact]
    public void Every_drawn_message_goes_through_the_converter_task_56baf980()
    {
        var bare = LocalisationTests.WindowXaml(LocalisationTests.AppDirectory())
            .SelectMany(path => Regex.Matches(File.ReadAllText(path),
                    "Text=\"\\{x:Bind [\\w.]*(?:ErrorMessage|WebhookTestResult)[^\"]*\"")
                .Where(match => !match.Value.Contains("StaticResource MessageText", StringComparison.Ordinal))
                .Select(match => $"{Path.GetFileName(path)}: {match.Value}"))
            .ToList();
        Assert.True(bare.Count == 0, string.Join("\n", bare));
    }
}
