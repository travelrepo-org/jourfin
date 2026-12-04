using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jourfin.Core;
using Jourfin.Format.Container;
using Json.Schema;

namespace Jourfin.Format;

/// <summary>
/// The JSON Schemas (2020-12) of the format's documents, from <c>schemas/jourfin/1.0/</c>, and their check.
/// YAML is read with the core schema's types: plain <c>true</c>, <c>false</c>, <c>null</c> and numbers are
/// typed; everything else, and anything quoted, is a string.
/// </summary>
public static partial class Schemas
{
    private static readonly Dictionary<string, JsonSchema> ByName = Load();
    private static readonly Lock Gate = new();

    /// <summary>The schema names, such as <c>production</c>.</summary>
    public static IReadOnlyCollection<string> Names => ByName.Keys;

    /// <summary>The schema for an entry, or null for documents this version does not know.</summary>
    /// <param name="entry">The entry name.</param>
    public static string? For(string entry) => entry switch
    {
        Layout.Manifest => "manifest",
        Layout.Project => "project",
        Layout.Media => "media",
        Layout.Storyboard => "storyboard",
        _ when entry.StartsWith(Layout.Trips, StringComparison.Ordinal) => "trip",
        _ when entry.StartsWith(Layout.Recordings, StringComparison.Ordinal) => "recording",
        _ when entry.StartsWith(Layout.Tracks, StringComparison.Ordinal) => "track",
        _ when entry.StartsWith(Layout.Productions, StringComparison.Ordinal) => "production",
        _ => null,
    };

    /// <summary>Checks every known document against its schema.</summary>
    /// <param name="documents">The documents by entry name.</param>
    public static ValueList<Diagnostic> Validate(IReadOnlyDictionary<string, UnknownMapping> documents)
    {
        var found = new List<Diagnostic>();
        foreach (var (entry, document) in documents.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            if (For(entry) is not { } name) continue;
            var failures = Check(name, ToJson(document)!);
            if (failures.Count > 0)
            {
                found.Add(Diagnostic.Error(FormatCodes.SchemaInvalid, null, FormatCodes.Key(FormatCodes.SchemaInvalid), entry, string.Join("; ", failures)));
            }
        }
        return found.ToValueList();
    }

    /// <summary>The failed rules for a document, as "location: message" lines, deepest first.</summary>
    /// <param name="name">The schema name.</param>
    /// <param name="document">The document as JSON.</param>
    public static IReadOnlyList<string> Check(string name, JsonNode document)
    {
        var schema = ByName[name];
        EvaluationResults result;
        // A schema is prepared on first use; one evaluation at a time keeps that exact (as in TravelRepo).
        lock (Gate) result = schema.Evaluate(document, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (result.IsValid) return [];
        return (result.Details ?? [])
            // An "if" that does not match is how a schema picks a branch, not a failure; leave its messages out.
            .Where(d => d.Errors is { Count: > 0 } && !d.EvaluationPath.ToString().Contains("/if", StringComparison.Ordinal))
            .SelectMany(d => d.Errors!.Select(e => (At: d.InstanceLocation.ToString(), Text: e.Value)))
            .Distinct()
            .OrderByDescending(f => f.At.Count(c => c == '/'))
            .Select(f => $"{(f.At.Length > 0 ? f.At : "/")}: {f.Text}")
            .Take(8)
            .ToList();
    }

    /// <summary>A YAML tree as JSON, with YAML core schema typing.</summary>
    /// <param name="node">The tree.</param>
    public static JsonNode? ToJson(UnknownNode node) => node switch
    {
        UnknownMapping m => new JsonObject(m.Fields.Select(f => KeyValuePair.Create(f.Key, ToJson(f.Value)))),
        UnknownSequence s => new JsonArray(s.Items.Select(ToJson).ToArray()),
        UnknownScalar { Value: null } => null,
        UnknownScalar { Style: not ScalarStyle.Plain } s => JsonValue.Create(s.Value),
        UnknownScalar { Value: "true" } => JsonValue.Create(true),
        UnknownScalar { Value: "false" } => JsonValue.Create(false),
        UnknownScalar s when Integer().IsMatch(s.Value!) && long.TryParse(s.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var i) => JsonValue.Create(i),
        UnknownScalar s when Float().IsMatch(s.Value!) => JsonValue.Create(double.Parse(s.Value!, CultureInfo.InvariantCulture)),
        UnknownScalar s => JsonValue.Create(s.Value),
        _ => null,
    };

    private static Dictionary<string, JsonSchema> Load()
    {
        var assembly = typeof(Schemas).Assembly;
        const string prefix = "Jourfin.Format.Schemas.";
        var texts = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".schema.json", StringComparison.Ordinal))
            .ToDictionary(n => n[prefix.Length..^".schema.json".Length], n =>
            {
                using var stream = assembly.GetManifestResourceStream(n)!;
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            });
        var schemas = texts.ToDictionary(t => t.Key, t => JsonSchema.FromText(t.Value));
        foreach (var schema in schemas.Values) SchemaRegistry.Global.Register(schema);
        return schemas.Where(s => s.Key != "common").ToDictionary(s => s.Key, s => s.Value);
    }

    [GeneratedRegex(@"^[-+]?[0-9]+$")]
    private static partial Regex Integer();

    [GeneratedRegex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$")]
    private static partial Regex Float();
}
