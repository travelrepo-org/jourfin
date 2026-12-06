using System.Text.RegularExpressions;
using Jourfin.Core;
using Jourfin.Core.Model;

namespace Jourfin.Format.Container;

/// <summary>Where things live inside a <c>.jourfin</c> archive (PROJECT_FORMAT.md §1).</summary>
public static partial class Layout
{
    /// <summary>The media type in the <c>mimetype</c> entry.</summary>
    public const string MediaType = "application/vnd.jourfin.project";

    /// <summary>The first entry, stored, holding <see cref="MediaType"/>.</summary>
    public const string MimeType = "mimetype";

    /// <summary>The manifest.</summary>
    public const string Manifest = "jourfin.yaml";

    /// <summary>The project document: title, trips, sources, clocks, themes, fonts, privacy.</summary>
    public const string Project = "document/project.yaml";

    /// <summary>The library.</summary>
    public const string Media = "document/media.yaml";

    /// <summary>The storyboard.</summary>
    public const string Storyboard = "document/storyboard.yaml";

    /// <summary>The folder of trip snapshots, one per linked trip.</summary>
    public const string Trips = "document/trip/";

    /// <summary>The folder of recordings, one document per recording.</summary>
    public const string Recordings = "document/recordings/";

    /// <summary>The folder of track documents.</summary>
    public const string Tracks = "document/tracks/";

    /// <summary>The folder of production documents.</summary>
    public const string Productions = "document/productions/";

    /// <summary>The asset store.</summary>
    public const string Assets = "assets/";

    /// <summary>The folder of embedded template packages, one folder per template id.</summary>
    public const string Templates = "templates/";

    /// <summary>Derived data that may be dropped; not carried over by a save.</summary>
    public const string Cache = "cache/";

    /// <summary>The entry of a trip snapshot.</summary>
    /// <param name="id">The trip link.</param>
    public static string Trip(Id<TripLink> id) => $"{Trips}{id}.yaml";

    /// <summary>The entry of a recording.</summary>
    /// <param name="id">The recording.</param>
    public static string Recording(Id<Recording> id) => $"{Recordings}{id}.yaml";

    /// <summary>The entry of a track.</summary>
    /// <param name="id">The track.</param>
    public static string Track(Id<Track> id) => $"{Tracks}{id}.yaml";

    /// <summary>The entry of a production.</summary>
    /// <param name="id">The production.</param>
    public static string Production(Id<Production> id) => $"{Productions}{id}.yaml";

    /// <summary>The entry of an asset: <c>assets/sha256/ab/abcdef…</c>.</summary>
    /// <param name="hash">The asset's hash.</param>
    public static string Asset(ContentHash hash) => $"{Assets}{hash.Algorithm}/{hash.Value[..2]}/{hash.Value}";

    /// <summary>The hash an asset entry name stands for, or null when the name is not one.</summary>
    /// <param name="entry">The entry name.</param>
    public static ContentHash? AssetHash(string entry) =>
        AssetName().Match(entry) is { Success: true } m && m.Groups[3].Value.StartsWith(m.Groups[2].Value, StringComparison.Ordinal)
            ? new ContentHash(m.Groups[1].Value, m.Groups[3].Value)
            : null;

    /// <summary>Whether an entry name is safe: relative, forward slashes, no <c>..</c>, no empty parts.</summary>
    /// <param name="entry">The entry name.</param>
    public static bool IsSafe(string entry)
    {
        var name = entry.EndsWith('/') ? entry[..^1] : entry;
        return name.Length > 0 && !name.StartsWith('/') && !name.Contains('\\') && !name.Contains(':')
            && name.Split('/').All(part => part is not ("" or "." or ".."));
    }

    [GeneratedRegex("^assets/([a-z0-9]+)/([0-9a-f]{2})/([0-9a-f]{16,128})$")]
    private static partial Regex AssetName();
}
