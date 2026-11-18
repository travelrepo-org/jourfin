using System.Reflection;
using System.Text.Json;
using Jourfin.Core;
using Jourfin.Core.Commands;

namespace Jourfin.Tests.Core;

public sealed class StringTests
{
    private static Dictionary<string, string> Strings(string language)
    {
        using var stream = Assembly.Load("Jourfin.UI").GetManifestResourceStream($"Jourfin.UI.Strings.{language}.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    [Fact]
    public void EnglishAndGermanHaveTheSameKeys() => Assert.Equal(Strings("en").Keys.Order(), Strings("de").Keys.Order());

    [Fact]
    public void EveryCommandLabelAndDiagnosticHasAString()
    {
        var keys = typeof(DocumentCommand).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(DocumentCommand)) && !t.IsAbstract && t != typeof(CommandGroup))
            .Select(t => ((DocumentCommand)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t)).LabelKey)
            .Concat(DiagnosticCodes.MessageKeys.Values)
            .ToHashSet();
        foreach (var language in new[] { "en", "de" })
        {
            var strings = Strings(language);
            Assert.All(keys, key => Assert.True(strings.ContainsKey(key), $"{language}: {key}"));
        }
    }
}
