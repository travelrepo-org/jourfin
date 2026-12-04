using System.Globalization;
using System.Text.RegularExpressions;
using Jourfin.Core;
using Jourfin.Format.Yaml;

namespace Jourfin.Format.Container;

/// <summary>A format version such as <c>jourfin/1.0</c>.</summary>
/// <param name="Major">Changes a reader must understand.</param>
/// <param name="Minor">Additions an older reader of the same major version can open and preserve.</param>
public readonly partial record struct FormatVersion(int Major, int Minor) : IComparable<FormatVersion>
{
    /// <summary>The version this Jourfin writes.</summary>
    public static FormatVersion Current { get; } = new(1, 1);

    /// <summary>Parses <c>jourfin/&lt;major&gt;.&lt;minor&gt;</c>, or returns null.</summary>
    /// <param name="text">The manifest's <c>format</c> value.</param>
    public static FormatVersion? Parse(string? text) =>
        text is not null && Pattern().Match(text) is { Success: true } m
            ? new FormatVersion(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))
            : null;

    /// <inheritdoc />
    public int CompareTo(FormatVersion other) => Major != other.Major ? Major.CompareTo(other.Major) : Minor.CompareTo(other.Minor);

    /// <summary>Whether this version is older.</summary>
    /// <param name="a">One version.</param>
    /// <param name="b">The other.</param>
    public static bool operator <(FormatVersion a, FormatVersion b) => a.CompareTo(b) < 0;

    /// <summary>Whether this version is newer.</summary>
    /// <param name="a">One version.</param>
    /// <param name="b">The other.</param>
    public static bool operator >(FormatVersion a, FormatVersion b) => a.CompareTo(b) > 0;

    /// <summary>Whether this version is older or the same.</summary>
    /// <param name="a">One version.</param>
    /// <param name="b">The other.</param>
    public static bool operator <=(FormatVersion a, FormatVersion b) => a.CompareTo(b) <= 0;

    /// <summary>Whether this version is newer or the same.</summary>
    /// <param name="a">One version.</param>
    /// <param name="b">The other.</param>
    public static bool operator >=(FormatVersion a, FormatVersion b) => a.CompareTo(b) >= 0;

    /// <summary>The manifest form, <c>jourfin/1.0</c>.</summary>
    public override string ToString() => $"jourfin/{Major}.{Minor}";

    [GeneratedRegex(@"^jourfin/(\d{1,4})\.(\d{1,4})$")]
    private static partial Regex Pattern();
}

/// <summary>
/// One step from a format version to the next, applied to the documents as YAML trees before they are read
/// into the model. Each step has a fixture pair (before, after) in the tests.
/// </summary>
public interface IMigration
{
    /// <summary>The version it reads.</summary>
    FormatVersion From { get; }

    /// <summary>The version it produces.</summary>
    FormatVersion To { get; }

    /// <summary>Changes the documents in place, by entry name.</summary>
    /// <param name="documents">Every YAML document of the archive, including the manifest.</param>
    void Apply(IDictionary<string, UnknownMapping> documents);
}

/// <summary>The migration steps this Jourfin knows and the version it reads into.</summary>
/// <param name="Current">The version documents are migrated to.</param>
/// <param name="Steps">The steps, any order.</param>
public sealed record Migrations(FormatVersion Current, IReadOnlyList<IMigration> Steps)
{
    /// <summary>This Jourfin's migrations. There are none yet: 1.0 is the first version.</summary>
    public static Migrations Default { get; } = new(FormatVersion.Current, [new TracksMigration()]);

    /// <summary>The steps from <paramref name="from"/> to <see cref="Current"/>, or null when they do not connect.</summary>
    /// <param name="from">The file's version.</param>
    public IReadOnlyList<IMigration>? Path(FormatVersion from)
    {
        var path = new List<IMigration>();
        var at = from;
        while (at < Current)
        {
            var step = Steps.FirstOrDefault(s => s.From == at && s.To > at);
            if (step is null) return null;
            path.Add(step);
            at = step.To;
        }
        return at == Current ? path : null;
    }
}

/// <summary>
/// 1.0 → 1.1 (PROJECT_FORMAT §9): a 1.0 track was a recording's points. Each becomes a recording in
/// <c>document/recordings/</c> with the same points, name, device, file name and original, and a track of the same id
/// with one part that uses the whole recording. New ids are derived from the track's, so the step is deterministic.
/// </summary>
public sealed class TracksMigration : IMigration
{
    /// <inheritdoc />
    public FormatVersion From => new(1, 0);

    /// <inheritdoc />
    public FormatVersion To => new(1, 1);

    /// <inheritdoc />
    public void Apply(IDictionary<string, UnknownMapping> documents)
    {
        foreach (var (name, track) in documents.Where(d => d.Key.StartsWith(Layout.Tracks, StringComparison.Ordinal) && d.Key.IndexOf('/', Layout.Tracks.Length) < 0).ToList())
        {
            if (track.Fields.Any(f => f.Key == "parts") || track.Fields.All(f => f.Key != "segments")) continue;
            UnknownNode? Get(string key) => track.Fields.FirstOrDefault(f => f.Key == key)?.Value;
            var id = (Get("id") as UnknownScalar)?.Value ?? throw new ProjectFormatException("schema.required", $"{name}: id is required.");
            var recordingId = Derived(id, "recording");
            var partId = Derived(id, "part");
            var title = Get("name") ?? new UnknownScalar("Track");
            var file = (Get("source_name") as UnknownScalar)?.Value ?? (title as UnknownScalar)?.Value ?? "track";
            var known = new HashSet<string>(StringComparer.Ordinal) { "id", "type", "name", "device", "source_name", "original", "segments" };
            var recording = new List<UnknownField>
            {
                new("id", new UnknownScalar(recordingId)),
                new("type", new UnknownScalar("recording")),
                new("name", title),
            };
            if (Get("device") is { } device) recording.Add(new("device", device));
            if (Get("source_name") is { } source) recording.Add(new("source_name", source));
            recording.Add(new("source_format", new UnknownScalar("gpx")));
            recording.Add(new("origins", new UnknownSequence([new UnknownMapping([new UnknownField("kind", new UnknownScalar("import")), new UnknownField("name", new UnknownScalar(file))], Flow: true)])));
            if (Get("original") is { } original) recording.Add(new("original", original));
            recording.Add(new("segments", Get("segments")!));
            // Fields this step does not know stay with the points they described.
            recording.AddRange(track.Fields.Where(f => !known.Contains(f.Key)));
            documents[$"{Layout.Recordings}{recordingId}.yaml"] = new UnknownMapping(recording.ToValueList());
            documents[name] = new UnknownMapping(new UnknownField[]
            {
                new("id", new UnknownScalar(id)),
                new("type", new UnknownScalar("track")),
                new("name", title),
                new("parts", new UnknownSequence([new UnknownMapping([
                    new UnknownField("id", new UnknownScalar(partId)),
                    new UnknownField("type", new UnknownScalar("recording")),
                    new UnknownField("recording", new UnknownScalar(recordingId)),
                ], Flow: true)])),
            }.ToValueList());
        }
    }

    /// <summary>A UUID derived from another and a purpose: the same input gives the same id.</summary>
    private static string Derived(string id, string purpose)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id + "/" + purpose));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80); // version 8: custom
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80); // RFC 9562 variant
        return new Guid(hash.AsSpan(0, 16), bigEndian: true).ToString("D");
    }
}
