using System.IO.Compression;
using System.Text;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format;
using Jourfin.Format.Container;
using Jourfin.Format.Yaml;
using Jourfin.Tests.Format;
using NodaTime;

namespace Jourfin.Tests.Conformance;

/// <summary>
/// The format's conformance suite (docs/PROJECT_FORMAT.md §8). Every fixture under <c>tests/fixtures/</c> is packed and
/// put through the same checks; a format change that breaks one breaks the suite. A fixture may declare the
/// diagnostics it documents on purpose in <c>expected.yaml</c>.
/// </summary>
public static class ConformanceSuite
{
    public static string Fixtures => Path.Combine(FormatSupport.Root, "tests", "fixtures");

    /// <summary>Every fixture that holds a project; folders that only wait for a later milestone are left out.</summary>
    public static IEnumerable<string> Names() =>
        Directory.EnumerateDirectories(Fixtures).Where(d => File.Exists(Path.Combine(d, "jourfin.yaml"))).Select(Path.GetFileName).Order(StringComparer.Ordinal)!;

    /// <summary>The diagnostic codes a fixture expects, from its expected.yaml.</summary>
    public static IReadOnlyList<string> Expected(string folder)
    {
        var file = Path.Combine(folder, "expected.yaml");
        if (!File.Exists(file)) return [];
        var root = YamlTree.Parse(File.ReadAllText(file));
        return root.Fields.FirstOrDefault(f => f.Key == "diagnostics")?.Value is UnknownSequence s
            ? [.. s.Items.OfType<UnknownScalar>().Select(x => x.Value!).Order(StringComparer.Ordinal)]
            : [];
    }

    /// <summary>Runs every check on a fixture folder and returns what failed, empty when it conforms.</summary>
    public static async Task<IReadOnlyList<string>> CheckAsync(string folder, CancellationToken cancellation)
    {
        var failures = new List<string>();
        var work = Path.Combine(Path.GetTempPath(), "jourfin-conformance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var file = Path.Combine(work, "project.jourfin");
            FormatSupport.Pack(folder, file);

            // 1. Validation: exactly the expected diagnostics.
            var found = await ProjectFile.ValidateAsync(file, cancellation);
            var codes = found.Select(d => d.Code).Order(StringComparer.Ordinal).ToList();
            if (!codes.SequenceEqual(Expected(folder)))
            {
                failures.Add("validation: " + string.Join("; ", found.Select(d => $"{d.Code} {string.Join(" | ", d.Arguments)}")) + $" (expected: {string.Join(", ", Expected(folder))})");
                return failures;
            }

            // 2. Opening and a structural round trip through a save.
            var opened = await ProjectFile.OpenAsync(file, cancellation);
            var copy = Path.Combine(work, "copy.jourfin");
            var saved = await ProjectFile.SaveAsync(opened.Document, copy, new SaveOptions { Origin = opened.Origin, Now = opened.Document.Manifest.Modified }, cancellation);
            var reopened = await ProjectFile.OpenAsync(copy, cancellation);
            if (reopened.Document != saved.Document) failures.Add("round trip: the project read back differs from the one written");
            if (saved.Document with { Manifest = opened.Document.Manifest } != opened.Document) failures.Add("round trip: saving changed more than the manifest");

            // 3. Untouched documents keep their bytes; unknown entries survive. A file of an older version is migrated
            //    when it is opened, so its documents are written anew; only the current version keeps bytes.
            var before = FormatSupport.Entries(file);
            var after = FormatSupport.Entries(copy);
            var current = FormatVersion.Parse(System.Text.RegularExpressions.Regex.Match(before.Text(Layout.Manifest), "format: (\\S+)").Groups[1].Value) == FormatVersion.Current;
            foreach (var (name, bytes) in before.Where(e => current && e.Key != Layout.Manifest && !e.Key.StartsWith(Layout.Cache, StringComparison.Ordinal)))
            {
                if (!after.TryGetValue(name, out var written)) failures.Add($"bytes: {name} was dropped");
                else if (!bytes.AsSpan().SequenceEqual(written)) failures.Add($"bytes: {name} changed although nothing in it changed");
            }

            // 4. The written documents match their schemas and mean the same.
            if ((await ProjectFile.ValidateAsync(copy, cancellation)).Select(d => d.Code).Order(StringComparer.Ordinal).ToList() is var again && !again.SequenceEqual(Expected(folder)))
            {
                failures.Add("written file: " + string.Join(", ", again));
            }

            // 5. The migration pipeline runs: the real steps and a test step to 1.2 apply to the file and the result still reads.
            var migrated = ProjectFile.Open(file, MarksMigration.Pipeline, cancellation);
            if (migrated.Origin.Version != new FormatVersion(1, 2) || migrated.Document.Language.Length == 0
                || migrated.Document.Extensions.Namespaces.All(n => n.Key != "conformance"))
            {
                failures.Add("migration: the test step to 1.2 did not apply");
            }
        }
        catch (ProjectFileException e)
        {
            failures.Add($"{e.Diagnostic.Code}: {string.Join(" | ", e.Diagnostic.Arguments)}");
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
        return failures;
    }

    /// <summary>A stand-in for a future 1.1 → 1.2 step: adds the language where it is missing and marks the project.</summary>
    public sealed class MarksMigration : IMigration
    {
        /// <summary>The real steps and this one, up to 1.2.</summary>
        public static Migrations Pipeline { get; } = new(new FormatVersion(1, 2), [.. Migrations.Default.Steps, new MarksMigration()]);

        public FormatVersion From => new(1, 1);

        public FormatVersion To => new(1, 2);

        public void Apply(IDictionary<string, UnknownMapping> documents)
        {
            if (!documents.TryGetValue(Layout.Project, out var project)) return;
            var fields = project.Fields.ToList();
            if (fields.All(f => f.Key != "language")) fields.Insert(3, new UnknownField("language", new UnknownScalar("en")));
            var extensions = fields.FindIndex(f => f.Key == "extensions");
            var mark = new UnknownField("conformance", new UnknownMapping([new UnknownField("migrated", new UnknownScalar("1.2"))]));
            if (extensions < 0) fields.Add(new UnknownField("extensions", new UnknownMapping([mark])));
            else fields[extensions] = fields[extensions] with { Value = ((UnknownMapping)fields[extensions].Value) with { Fields = ((UnknownMapping)fields[extensions].Value).Fields.Add(mark) } };
            documents[Layout.Project] = project with { Fields = fields.ToValueList() };
        }
    }
}
