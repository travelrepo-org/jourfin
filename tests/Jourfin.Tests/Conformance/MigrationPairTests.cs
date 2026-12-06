using Jourfin.Core.Model;
using Jourfin.Format.Container;
using Jourfin.Tests.Format;

namespace Jourfin.Tests.Conformance;

/// <summary>
/// The migration pair of format 1.1 (PROJECT_FORMAT §7, T10): <c>older-version-track</c> is a 1.0 file with tracks as 1.0
/// wrote them, <c>older-version-track-migrated</c> what opening and saving it gives. The step must give exactly that.
/// <c>JOURFIN_UPDATE_FIXTURES=1</c> writes the second from the first.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class MigrationPairTests
{
    [Fact]
    public async Task TheTrackStepConvertsExactly()
    {
        using var temp = new TempFolder();
        var before = temp.File("before.jourfin");
        FormatSupport.Pack(Path.Combine(ConformanceSuite.Fixtures, "older-version-track"), before);
        var opened = await ProjectFile.OpenAsync(before, TestContext.Current.CancellationToken);
        Assert.Contains("format: jourfin/1.0", FormatSupport.Entries(before).Text("jourfin.yaml"), StringComparison.Ordinal);
        var after = temp.File("after.jourfin");
        await ProjectFile.SaveAsync(opened.Document, after, new SaveOptions { Origin = opened.Origin, Now = opened.Document.Manifest.Modified }, TestContext.Current.CancellationToken);

        var folder = Path.Combine(ConformanceSuite.Fixtures, "older-version-track-migrated");
        if (Environment.GetEnvironmentVariable("JOURFIN_UPDATE_FIXTURES") == "1")
        {
            Jourfin.Tests.Geo.ClocksFixture.Extract(after, folder);
            File.WriteAllText(Path.Combine(folder, "README.md"), "What the 1.0 → 1.1 step makes of `older-version-track`, saved as 1.1; see its README. Written by `MigrationPairTests` with `JOURFIN_UPDATE_FIXTURES=1`.\n");
            return;
        }
        var expected = temp.File("expected.jourfin");
        FormatSupport.Pack(folder, expected);
        var written = FormatSupport.Entries(after);
        var wanted = FormatSupport.Entries(expected);
        Assert.Equal(wanted.Keys.Order(StringComparer.Ordinal), written.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, bytes) in wanted) Assert.True(bytes.AsSpan().SequenceEqual(written[name]), $"{name} differs from the migrated fixture");

        // What the step means: each 1.0 track is a recording with its points and a track of the same id that uses it whole.
        var project = opened.Document;
        Assert.Equal(2, project.Recordings.Count);
        foreach (var track in project.Tracks)
        {
            var part = Assert.IsType<RecordingPart>(Assert.Single(track.Parts));
            var recording = project.Recordings.Single(r => r.Id == part.Recording);
            Assert.Equal(track.Name, recording.Name);
            Assert.Equal("gpx", recording.SourceFormat);
        }
        var toshogu = project.Recordings.Single(r => r.Name == "Toshogu Shrine");
        Assert.Equal(("Forerunner 265", "toshogu.gpx", 3), (toshogu.Device, toshogu.SourceName, toshogu.Points.Count()));
        Assert.NotNull(toshogu.Original);
        Assert.Equal("heart_rate_zone", Assert.Single(toshogu.Extensions.Unknown).Key);
        Assert.Equal(2, project.Recordings.Single(r => r.Name == "Kegon Falls").Segments.Count);
    }
}
