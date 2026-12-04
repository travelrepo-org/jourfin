using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format.Container;
using NodaTime;

namespace Jourfin.Tests.Format;

/// <summary>Recordings in the project file (T05 §2): every field survives a save and a read, and the schema holds.</summary>
public sealed class RecordingFormatTests
{
    [Fact]
    public async Task ARecordingWithEveryFieldRoundTrips()
    {
        using var temp = new TempFolder();
        var start = Instant.FromUtc(2027, 4, 8, 1, 0);
        var project = new Jourfin.Core.Commands.CreateProject(new Id<Project>(new Guid("0195f36c-4d2c-7000-8000-0000000d0000")), "Nara", StorageMode.Portable, start, "Jourfin 0.2.0", new Id<MediaSource>(new Guid("0195f36c-4d2c-7000-8000-0000000d0009"))).Apply(Jourfin.Core.Commands.CreateProject.Blank).Document with
        {
            Recordings =
            [
                new Recording
                {
                    Id = new Id<Recording>(new Guid("0195f36c-4d2c-7000-8000-0000000d0001")),
                    Name = "Nara Park",
                    Device = "Forerunner 265",
                    SourceName = "Records.json",
                    SourceFormat = "google-history",
                    Range = new TimeRange(start, start + Duration.FromHours(1)),
                    Origins = [RecordingOrigin.Import("Records.json"), RecordingOrigin.FromTrip(new Id<TripLink>(new Guid("0195f36c-4d2c-7000-8000-0000000d0002")), new Guid("0195f36c-4d2c-7000-8000-0000000d0003"), "assets/sha256/ab/ab", "nara.gpx") with { Gone = true }],
                    ReferenceOnly = Suggested<bool>.Of(new Suggestion<bool>(true, SuggestionBasis.Content, 0.8, "Suggestion.SameWay")),
                    SameAs = new Id<Recording>(new Guid("0195f36c-4d2c-7000-8000-0000000d0004")),
                    JoinGroup = Suggested<Guid?>.Of(new Suggestion<Guid?>(new Guid("0195f36c-4d2c-7000-8000-0000000d0005"), SuggestionBasis.Content, 0.7, "Suggestion.JoinRecordings")).Override(null, CommandOrigin.User),
                    Accuracy = 7.5,
                    Original = new ContentHash("sha256", new string('a', 64)),
                    Segments = [new RecordingSegment([new RecordedPoint(start, 34.6851, 135.843, 100.5), new RecordedPoint(null, 34.6853, 135.8429, null)])],
                    Markers = [new RecordingMarker("Todai-ji", 34.689, 135.8398, null), new RecordingMarker(null, 34.6851, 135.843, start)],
                    Activities = [new RecordingActivity(start, start + Duration.FromMinutes(20), "walk")],
                },
            ],
        };
        var (withAssets, assets) = FormatSupport.WithRealAssets(project);
        var path = temp.File("nara.jourfin");
        await ProjectFile.SaveAsync(withAssets, path, new SaveOptions { Assets = assets, Now = project.Manifest.Created }, TestContext.Current.CancellationToken);
        var back = (await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken)).Document;
        var expected = withAssets.Recordings[0];
        var actual = Assert.Single(back.Recordings);
        foreach (var property in typeof(Recording).GetProperties().Where(p => p.Name is not ("Points" or "Span")))
        {
            Assert.True(Equals(property.GetValue(expected), property.GetValue(actual)), $"{property.Name}: {property.GetValue(expected)} != {property.GetValue(actual)}");
        }
        Assert.DoesNotContain(await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken), d => d.Severity == Severity.Error);
        var text = FormatSupport.Entries(path).Text($"document/recordings/{expected.Id}.yaml");
        Assert.Contains("- ['2027-04-08T01:00:00Z', 34.6851, 135.843, 100.5]", text, StringComparison.Ordinal);
        Assert.Contains("- [null, 34.6853, 135.8429]", text, StringComparison.Ordinal);
    }
}
