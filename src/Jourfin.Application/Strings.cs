using System.Globalization;
using System.Text.Json;

namespace Jourfin.Application;

/// <summary>
/// The user-facing strings (<c>Jourfin.UI/Strings/{en,de}.json</c>) for clients without Avalonia, such as the
/// command line. English is the source and the fallback for a missing key.
/// </summary>
public sealed class Strings
{
    private static readonly Dictionary<string, Strings> Loaded = [];
    private readonly IReadOnlyDictionary<string, string> _texts;
    private readonly IReadOnlyDictionary<string, string> _fallback;

    private Strings(string language, IReadOnlyDictionary<string, string> texts, IReadOnlyDictionary<string, string> fallback)
    {
        Language = language;
        Culture = CultureInfo.GetCultureInfo(language);
        _texts = texts;
        _fallback = fallback;
    }

    /// <summary>The languages Jourfin ships.</summary>
    public static IReadOnlyList<string> Languages { get; } = ["en", "de"];

    /// <summary>The language of these strings.</summary>
    public string Language { get; }

    /// <summary>The culture for numbers and dates in that language.</summary>
    public CultureInfo Culture { get; }

    /// <summary>The strings for a language, or English when Jourfin does not ship it.</summary>
    /// <param name="language">A language such as <c>de</c> or <c>de-AT</c>; null for the system's.</param>
    public static Strings For(string? language)
    {
        var code = (language ?? CultureInfo.CurrentUICulture.Name).Split('-', '_')[0].ToLowerInvariant();
        if (!Languages.Contains(code)) code = "en";
        lock (Loaded)
        {
            if (Loaded.TryGetValue(code, out var strings)) return strings;
            var english = Read("en");
            strings = new Strings(code, code == "en" ? english : Read(code), english);
            Loaded[code] = strings;
            return strings;
        }
    }

    /// <summary>The text for a key; the key itself when no language has it.</summary>
    /// <param name="key">The key.</param>
    public string this[string key] => _texts.TryGetValue(key, out var text) || _fallback.TryGetValue(key, out text) ? text : key;

    /// <summary>The text for a key with its placeholders filled.</summary>
    /// <param name="key">The key.</param>
    /// <param name="arguments">The values for <c>{0}</c>, <c>{1}</c> and so on.</param>
    public string Format(string key, params object?[] arguments) => string.Format(Culture, this[key], arguments);

    /// <summary>Whether a key exists in this language.</summary>
    /// <param name="key">The key.</param>
    public bool Has(string key) => _texts.ContainsKey(key);

    private static Dictionary<string, string> Read(string language)
    {
        using var stream = typeof(Strings).Assembly.GetManifestResourceStream($"Jourfin.Application.Strings.{language}.json")
            ?? throw new InvalidOperationException($"The {language} strings are not embedded.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
    }
}
