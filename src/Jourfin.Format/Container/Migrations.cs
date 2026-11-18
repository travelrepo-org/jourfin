using System.Globalization;
using System.Text.RegularExpressions;
using Jourfin.Core;

namespace Jourfin.Format.Container;

/// <summary>A format version such as <c>jourfin/1.0</c>.</summary>
/// <param name="Major">Changes a reader must understand.</param>
/// <param name="Minor">Additions an older reader of the same major version can open and preserve.</param>
public readonly partial record struct FormatVersion(int Major, int Minor) : IComparable<FormatVersion>
{
    /// <summary>The version this Jourfin writes.</summary>
    public static FormatVersion Current { get; } = new(1, 0);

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
    public static Migrations Default { get; } = new(FormatVersion.Current, []);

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
