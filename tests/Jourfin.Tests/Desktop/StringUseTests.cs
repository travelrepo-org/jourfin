using System.Text.Json;
using System.Text.RegularExpressions;
using Jourfin.Tests.Format;
using Jourfin.UI;

namespace Jourfin.Tests.Desktop;

public sealed partial class StringUseTests
{
    [Fact]
    public void EveryKeyTheWindowUsesHasATextInBothLanguages()
    {
        var keys = Directory.EnumerateFiles(Path.Combine(FormatSupport.Root, "src", "Jourfin.Desktop"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => Key().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Where(k => !k.EndsWith('.'))
            .ToHashSet();
        Assert.True(keys.Count > 150, $"only {keys.Count} keys found");
        foreach (var language in new[] { "en", "de" })
        {
            var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(FormatSupport.Root, "src", "Jourfin.UI", "Strings", language + ".json")))!;
            Assert.All(keys, key => Assert.True(texts.ContainsKey(key), $"{language}: {key}"));
        }
    }

    [Theory]
    [InlineData("Spring in Japan", "SJ")]
    [InlineData("Odds and ends 2026", "OE")]
    [InlineData("Weekend in Hamburg", "WH")]
    [InlineData("Kyoto", "K")]
    [InlineData("2026", "?")]
    public void InitialsSkipSmallWords(string title, string initials) => Assert.Equal(initials, Ui.Initials(title));

    // s["Key"], S["Key"], Strings["Key"], .Format("Key", Action("Key"), TextButton("Key", Link("Key"
    [GeneratedRegex(@"(?:\b(?:s|S|Strings)\[|\.Format\(|\bAction\(|\bTextButton\(|\bLink\()""([A-Za-z][A-Za-z0-9.]*)""")]
    private static partial Regex Key();
}
