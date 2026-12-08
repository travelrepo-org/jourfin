using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format;
using Jourfin.Format.Container;
using Jourfin.Tests.Format;

namespace Jourfin.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class ConformanceTests
{
    public static TheoryData<string> Fixtures => [.. ConformanceSuite.Names()];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task EveryFixtureConforms(string fixture)
    {
        var failures = await ConformanceSuite.CheckAsync(Path.Combine(ConformanceSuite.Fixtures, fixture), TestContext.Current.CancellationToken);
        Assert.True(failures.Count == 0, fixture + ":\n" + string.Join("\n", failures));
    }

    [Fact]
    public void TheSuiteCoversTheFixturesTheFormatDocumentNames()
    {
        Assert.Equal(["clocks", "embedded-templates", "every-template", "hamburg", "linked", "minimal", "new-zealand", "no-times", "no-trip", "older-version", "older-version-track", "older-version-track-migrated", "recordings", "tokyo", "tracks", "two-outputs", "unknown-extensions"],
            ConformanceSuite.Names());
        var format = File.ReadAllText(Path.Combine(FormatSupport.Root, "docs", "PROJECT_FORMAT.md"));
        Assert.All(ConformanceSuite.Names(), name => Assert.Contains($"`{name}`", format, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARequiredFieldThatIsMissingFailsTheSuiteWithItsName()
    {
        using var temp = new TempFolder();
        var folder = Path.Combine(temp.Path, "broken");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(ConformanceSuite.Fixtures, "minimal"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(Path.Combine(ConformanceSuite.Fixtures, "minimal"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        var media = Path.Combine(folder, "document", "media.yaml");
        await File.WriteAllLinesAsync(media, (await File.ReadAllLinesAsync(media, TestContext.Current.CancellationToken)).Where(l => !l.TrimStart().StartsWith("media_type:", StringComparison.Ordinal)), TestContext.Current.CancellationToken);
        var failures = await ConformanceSuite.CheckAsync(folder, TestContext.Current.CancellationToken);
        Assert.Contains(failures, f => f.Contains("media_type", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("name")]
    [InlineData("parts")]
    public async Task ATrackWithoutARequiredFieldFailsTheSuiteWithItsName(string field)
    {
        using var temp = new TempFolder();
        var source = Path.Combine(ConformanceSuite.Fixtures, "tracks");
        var folder = Path.Combine(temp.Path, "broken");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        // The hand-drawn walk to Todai-ji loses the field, with whatever belongs to it.
        var track = Path.Combine(folder, "document", "tracks", "0195f36c-4d2c-7000-8000-0000000a0001.yaml");
        var lines = await File.ReadAllLinesAsync(track, TestContext.Current.CancellationToken);
        var kept = new List<string>();
        var skipping = false;
        foreach (var line in lines)
        {
            if (line.StartsWith(field + ":", StringComparison.Ordinal)) skipping = true;
            else if (skipping && !line.StartsWith(' ') && !line.StartsWith('-')) skipping = false;
            if (!skipping) kept.Add(line);
        }
        await File.WriteAllLinesAsync(track, kept, TestContext.Current.CancellationToken);
        var failures = await ConformanceSuite.CheckAsync(folder, TestContext.Current.CancellationToken);
        Assert.Contains(failures, f => f.Contains(field, StringComparison.Ordinal) && f.Contains("0195f36c-4d2c-7000-8000-0000000a0001", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutTimesNothingAsksForATime()
    {
        using var temp = new TempFolder();
        var file = temp.File("no-times.jourfin");
        FormatSupport.Pack(Path.Combine(ConformanceSuite.Fixtures, "no-times"), file);
        var project = (await ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document;
        Assert.All(project.Library, m => { Assert.Null(m.Taken); Assert.Null(m.Position); });
        Assert.All(project.Storyboard.Chapters, c =>
        {
            Assert.Equal(CommandOrigin.User, c.Title.OverriddenBy);
            Assert.Null(c.Title.Suggestion);
            Assert.Null(c.Media.Suggestion);
            Assert.Empty(c.Candidates);
            Assert.Equal(ChapterSpan.None, c.Span.Value);
        });
        Assert.Empty(await ProjectFile.ValidateAsync(file, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TwoOutputsShareTheLibrary()
    {
        using var temp = new TempFolder();
        var file = temp.File("two.jourfin");
        FormatSupport.Pack(Path.Combine(ConformanceSuite.Fixtures, "two-outputs"), file);
        var project = (await ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document;
        var shared = project.Library[0].Id;
        Assert.Equal(2, project.ReferenceCount(shared));
        Assert.Equal(2, project.UsedIn(shared).Select(u => u.Production).Distinct().Count());
        Assert.Equal(DiagnosticCodes.MediaInUse, Assert.Single(new Jourfin.Core.Commands.RemoveMedia(shared).Validate(project)).Code);
    }

    [Fact]
    public async Task TheOlderVersionGetsWhatItsMigrationAdds()
    {
        using var temp = new TempFolder();
        var file = temp.File("older.jourfin");
        FormatSupport.Pack(Path.Combine(ConformanceSuite.Fixtures, "older-version"), file);
        var plain = await ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken);
        Assert.Equal("en", plain.Document.Language);
        var migrated = ProjectFile.Open(file, ConformanceSuite.MarksMigration.Pipeline, TestContext.Current.CancellationToken);
        Assert.Equal("1.2", ((UnknownScalar)((UnknownMapping)migrated.Document.Extensions.Namespaces.Single(n => n.Key == "conformance").Value).Fields[0].Value).Value);
    }

    [Fact]
    public async Task FilesFromEarlierReleasesStillOpen()
    {
        // From 0.2 on, each release adds its samples here; new code must open them all (none yet).
        var compat = Path.Combine(FormatSupport.Root, "samples", "compat");
        foreach (var file in Directory.Exists(compat) ? Directory.EnumerateFiles(compat, "*.jourfin", SearchOption.AllDirectories) : [])
        {
            var found = await ProjectFile.ValidateAsync(file, TestContext.Current.CancellationToken);
            Assert.True(found.All(d => d.Severity != Severity.Error), $"{file}: {string.Join(", ", found.Select(d => d.Code))}");
        }
    }
}
