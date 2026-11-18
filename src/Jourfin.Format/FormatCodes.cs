using System.Globalization;
using System.Text;

namespace Jourfin.Format;

/// <summary>
/// Diagnostic codes of the format. Each has a message key <c>Diagnostic.&lt;Code in Pascal case&gt;</c> in the
/// strings, such as <c>Diagnostic.FormatNotZip</c> for <c>format.not-zip</c>. The first argument is the file
/// or entry, the second, when present, a technical detail.
/// </summary>
public static class FormatCodes
{
    /// <summary>The file does not exist.</summary>
    public const string FileNotFound = "file.not-found";

    /// <summary>The file is not a ZIP archive.</summary>
    public const string NotZip = "format.not-zip";

    /// <summary>The archive does not start with the Jourfin <c>mimetype</c> entry.</summary>
    public const string NotJourfin = "format.not-jourfin";

    /// <summary>An entry name is absolute or climbs out of the archive.</summary>
    public const string UnsafePath = "format.unsafe-path";

    /// <summary>There is no <c>jourfin.yaml</c>.</summary>
    public const string NoManifest = "format.no-manifest";

    /// <summary>The manifest's format version cannot be read.</summary>
    public const string BadVersion = "format.bad-version";

    /// <summary>The file was made with a newer major version.</summary>
    public const string NewerMajor = "format.newer-major";

    /// <summary>No migration leads from the file's version to this one.</summary>
    public const string NoMigration = "format.no-migration";

    /// <summary>The file needs features this version does not have; it opens read-only.</summary>
    public const string UnknownFeature = "format.unknown-feature";

    /// <summary>An asset the project needs is not in the file and was not provided.</summary>
    public const string AssetMissing = "asset.missing";

    /// <summary>An asset's bytes do not match its hash.</summary>
    public const string AssetHashMismatch = "asset.hash-mismatch";

    /// <summary>A document is not valid YAML.</summary>
    public const string YamlSyntax = "yaml.syntax";

    /// <summary>A document breaks its JSON Schema.</summary>
    public const string SchemaInvalid = "schema.invalid";

    /// <summary>A required field is missing.</summary>
    public const string SchemaRequired = "schema.required";

    /// <summary>A field has the wrong shape.</summary>
    public const string SchemaShape = "schema.shape";

    /// <summary>A field's value cannot be read.</summary>
    public const string SchemaValue = "schema.value";

    /// <summary>A reference names something that is not in the project.</summary>
    public const string MissingReference = "ref.missing";

    /// <summary>Two things share an id.</summary>
    public const string DuplicateId = "id.duplicate";

    /// <summary>A page of a slideshow or video has no duration.</summary>
    public const string NoDuration = "page.no-duration";

    /// <summary>A clip ends before it starts.</summary>
    public const string ClipRange = "clip.range";

    /// <summary>A position has no provenance; it is treated as set by hand.</summary>
    public const string NoProvenance = "position.no-provenance";

    /// <summary>Every code above, for tests and the strings check.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        FileNotFound, NotZip, NotJourfin, UnsafePath, NoManifest, BadVersion, NewerMajor, NoMigration, UnknownFeature,
        AssetMissing, AssetHashMismatch, YamlSyntax, SchemaInvalid, SchemaRequired, SchemaShape, SchemaValue,
        MissingReference, DuplicateId, NoDuration, ClipRange, NoProvenance,
        "yaml.empty", "yaml.documents", "yaml.root", "yaml.unsafe", "yaml.key", "yaml.duplicate",
    ];

    /// <summary>The message key of a code.</summary>
    /// <param name="code">The code, such as <c>format.not-zip</c>.</param>
    public static string Key(string code)
    {
        var key = new StringBuilder("Diagnostic.");
        foreach (var part in code.Split('.', '-'))
        {
            if (part.Length > 0) key.Append(char.ToUpper(part[0], CultureInfo.InvariantCulture)).Append(part[1..]);
        }
        return key.ToString();
    }
}
