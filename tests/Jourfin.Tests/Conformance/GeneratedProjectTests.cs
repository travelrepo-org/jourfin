using CsCheck;
using Jourfin.Core.Model;
using Jourfin.Format;
using Jourfin.Format.Container;
using Jourfin.Tests.Format;
using Jourfin.Tests.Generators;

namespace Jourfin.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class GeneratedProjectTests
{
    [Fact]
    public async Task GeneratedProjectsRoundTripThroughAFileAndValidate()
    {
        using var temp = new TempFolder();
        var n = 0;
        await ModelGen.Project.SampleAsync(async project =>
        {
            var (withAssets, assets) = FormatSupport.WithRealAssets(project);
            var path = temp.File($"p{Interlocked.Increment(ref n)}.jourfin");
            var saved = await ProjectFile.SaveAsync(withAssets, path, new SaveOptions { Assets = assets, Now = project.Manifest.Created });
            var opened = await ProjectFile.OpenAsync(path);
            var problems = await ProjectFile.ValidateAsync(path);
            File.Delete(path);
            if (opened.Document != saved.Document) throw new InvalidOperationException("Read back differently: " + Difference(saved.Document, opened.Document));
            if (problems.Any(d => d.Severity == Jourfin.Core.Severity.Error)) throw new InvalidOperationException("Not valid: " + string.Join("; ", problems.Select(d => d.Code + " " + string.Join(" | ", d.Arguments))));
            return true;
        }, iter: 1000, threads: 1);
    }

    /// <summary>The first part of a project that differs, for a readable failure.</summary>
    private static string Difference(Project written, Project read)
    {
        static string? First<T>(string what, IReadOnlyList<T> a, IReadOnlyList<T> b) where T : notnull
        {
            if (a.Count != b.Count) return $"{what}: {a.Count} written, {b.Count} read";
            for (var i = 0; i < a.Count; i++) if (!a[i].Equals(b[i])) return $"{what}[{i}]:\n  written {a[i]}\n  read    {b[i]}";
            return null;
        }
        return First("library", written.Library, read.Library)
            ?? First("chapters", written.Storyboard.Chapters, read.Storyboard.Chapters)
            ?? First("productions", written.Productions, read.Productions)
            ?? First("pages", written.Productions.SelectMany(p => p.Pages).ToList(), read.Productions.SelectMany(p => p.Pages).ToList())
            ?? First("elements", written.Productions.SelectMany(p => p.Pages).SelectMany(p => p.Elements).ToList(), read.Productions.SelectMany(p => p.Pages).SelectMany(p => p.Elements).ToList())
            ?? First("tracks", written.Tracks, read.Tracks)
            ?? (written.Extensions != read.Extensions ? $"extensions: {written.Extensions} / {read.Extensions}" : null)
            ?? (written.LibraryExtensions != read.LibraryExtensions ? $"library extensions: {written.LibraryExtensions} / {read.LibraryExtensions}" : null)
            ?? (written.Manifest != read.Manifest ? $"manifest: {written.Manifest} / {read.Manifest}" : null)
            ?? "elsewhere: " + written + "\n" + read;
    }

    [Fact]
    public void GeneratedProjectsAreValidForTheCommandsToo()
    {
        ModelGen.Project.Sample(project =>
            Semantics.Check(project, project.Library.Select(m => m.Hash).Concat(project.Library.Where(m => m.Motion is not null).Select(m => m.Motion!.Hash)).Concat(project.Recordings.Where(r => r.Original is not null).Select(r => r.Original!)).ToHashSet())
                .All(d => d.Severity != Jourfin.Core.Severity.Error),
            iter: 300);
    }
}
