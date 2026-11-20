using YamlDotNet.Serialization;

namespace Jourfin.Application;

/// <summary>One note of a release in every language it was written in. English is always there.</summary>
/// <param name="Icon">A Lucide icon for a highlight, or null.</param>
/// <param name="Texts">The text by language.</param>
public sealed record ReleaseEntry(string? Icon, IReadOnlyDictionary<string, string> Texts)
{
    /// <summary>The text in <paramref name="language"/>, or English for releases written before that language existed.</summary>
    /// <param name="language">The interface language.</param>
    public string Text(string language) => Texts.GetValueOrDefault(language) ?? Texts["en"];
}

/// <summary>A release with its notes.</summary>
/// <param name="Version">The version, such as <c>0.1.0</c>.</param>
/// <param name="Date">The release date as written, or null.</param>
/// <param name="Highlights">What What's new shows.</param>
/// <param name="Changes">Other changes.</param>
/// <param name="Fixes">Fixes.</param>
public sealed record ReleaseNote(string Version, string? Date, IReadOnlyList<ReleaseEntry> Highlights, IReadOnlyList<ReleaseEntry> Changes, IReadOnlyList<ReleaseEntry> Fixes)
{
    /// <summary>The release's code name.</summary>
    public string CodeName => CodeNames.For(Version);
}

/// <summary>
/// The release notes bundled with the app, from <c>docs/releases/*.yaml</c> (the same files that make CHANGELOG.md
/// and the GitHub release text), and when to show What's new: once after an update, never after a fresh install.
/// Kept in step with Jourfold's ReleaseNotes.
/// </summary>
public static class ReleaseNotes
{
    private static readonly Lazy<IReadOnlyList<ReleaseNote>> Bundled = new(() =>
    {
        var assembly = typeof(ReleaseNotes).Assembly;
        return Parse(assembly.GetManifestResourceNames().Where(n => n.StartsWith("Jourfin.Releases.", StringComparison.Ordinal)).Select(name =>
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }));
    });

    /// <summary>All bundled releases, newest first.</summary>
    public static IReadOnlyList<ReleaseNote> All => Bundled.Value;

    /// <summary>Reads release files; files without a version are skipped. Newest first.</summary>
    /// <param name="files">The YAML texts.</param>
    public static IReadOnlyList<ReleaseNote> Parse(IEnumerable<string> files)
    {
        var yaml = new DeserializerBuilder().Build();
        var result = new List<ReleaseNote>();
        foreach (var text in files)
        {
            if (yaml.Deserialize<Dictionary<string, object?>>(text) is not { } data || data.GetValueOrDefault("version")?.ToString() is not { } version) continue;
            IReadOnlyList<ReleaseEntry> Entries(string key) => (data.GetValueOrDefault(key) as List<object?> ?? []).OfType<Dictionary<object, object?>>()
                .Select(e => new ReleaseEntry(e.GetValueOrDefault("icon")?.ToString(),
                    e.Where(p => p.Key.ToString() != "icon" && p.Value is not null).ToDictionary(p => p.Key.ToString()!, p => string.Join(' ', p.Value!.ToString()!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))))
                .Where(e => e.Texts.ContainsKey("en")).ToArray();
            result.Add(new(version, data.GetValueOrDefault("date")?.ToString(), Entries("highlights"), Entries("changes"), Entries("fixes")));
        }
        return [.. result.OrderByDescending(r => r.Version, Comparer<string>.Create(UpdateCheck.Compare))];
    }

    /// <summary>
    /// The releases to present after an update from <paramref name="seen"/> to <paramref name="current"/>, newest
    /// first. A first start (nothing seen, nothing used before) shows nothing; a first start of a version that records
    /// this, on a computer where Jourfin was used before, shows the current release.
    /// </summary>
    /// <param name="all">The releases to choose from.</param>
    /// <param name="seen">The version whose notes were last shown, or null.</param>
    /// <param name="current">The running version.</param>
    /// <param name="usedBefore">Whether Jourfin was used on this computer before.</param>
    public static IReadOnlyList<ReleaseNote> Since(IReadOnlyList<ReleaseNote> all, string? seen, string current, bool usedBefore)
    {
        if (seen == current || seen is null && !usedBefore) return [];
        return [.. all.Where(r => UpdateCheck.Compare(r.Version, current) <= 0
            && (seen is null ? r.Version == current : UpdateCheck.Compare(r.Version, seen) > 0)
            && r.Highlights.Count + r.Changes.Count > 0)];
    }
}
