using System.IO.Compression;
using Jourfin.Application.Projects;
using Jourfin.Application.Trips;
using Jourfin.Core.Model;
using Jourfin.Tests.Format;
using Jourfin.Trip;
using NodaTime;

namespace Jourfin.Tests.Trips;

/// <summary>
/// The project fixtures with a linked trip (tests/fixtures/tokyo, hamburg, new-zealand): each the trip fixture
/// linked into a new project and saved. <c>JOURFIN_UPDATE_FIXTURES=1</c> writes them again; otherwise this checks that
/// they still say what a fresh link says, ids and versions aside.
/// </summary>
public sealed class TripProjectFixtures
{
    private static readonly Jourfin.Tests.Desktop.FixedClock Clock = new(Instant.FromUtc(2027, 4, 20, 18, 0));

    public static TheoryData<string> Names => ["tokyo", "hamburg", "new-zealand"];

    [Theory]
    [MemberData(nameof(Names))]
    public async Task TheFixtureMatchesAFreshLink(string name)
    {
        using var temp = new TempFolder();
        var (title, build) = name switch
        {
            "tokyo" => ("Spring in Japan", (Func<string, Task>)(f => TripFixtures.SpringInJapanAsync(f, TestContext.Current.CancellationToken))),
            "hamburg" => ("Autumn in Hamburg", f => TripFixtures.AutumnInHamburgAsync(f, TestContext.Current.CancellationToken)),
            _ => ("Summer in New Zealand", f => TripFixtures.SummerInNewZealandAsync(f, TestContext.Current.CancellationToken)),
        };
        var trip = Path.Combine(temp.Path, title);
        await build(trip);
        var file = temp.File(name + ".jourfin");
        var workspace = (await ProjectWorkspace.CreateAsync(file, title, StorageMode.Linked, Clock)).Value!;
        using (workspace)
        {
            Assert.True((await new TripLinks(workspace, Clock, new TripReader(TripFixtures.Backend)).LinkAsync(trip, TestContext.Current.CancellationToken)).Applied);
            await workspace.SaveAsync(TestContext.Current.CancellationToken);
        }
        var folder = Path.Combine(FormatSupport.Root, "tests", "fixtures", name);
        if (Environment.GetEnvironmentVariable("JOURFIN_UPDATE_FIXTURES") == "1")
        {
            // The trip folder of whoever wrote the fixture is no part of it.
            Extract(file, folder, text => text.Replace(Path.GetFullPath(trip), "/home/alex/Trips/" + title, StringComparison.Ordinal));
            return;
        }
        Assert.True(File.Exists(Path.Combine(folder, "jourfin.yaml")), "Run with JOURFIN_UPDATE_FIXTURES=1 to write the fixture.");
        var fixture = temp.File("fixture.jourfin");
        FormatSupport.Pack(folder, fixture);
        var expected = (await Jourfin.Format.Container.ProjectFile.OpenAsync(fixture, TestContext.Current.CancellationToken)).Document;
        var fresh = (await Jourfin.Format.Container.ProjectFile.OpenAsync(file, TestContext.Current.CancellationToken)).Document;
        Assert.Equal(Shape(expected.TripSnapshots.Single()), Shape(fresh.TripSnapshots.Single()));
        Assert.Equal(expected.Storyboard.Chapters.Select(c => (c.Title.Value, c.Span.Value.Days.Single())), fresh.Storyboard.Chapters.Select(c => (c.Title.Value, c.Span.Value.Days.Single())));
        Assert.Equal(expected.Tracks.Select(t => (t.Name, t.Kind, t.Source?.Kind, t.Parts.Count)), fresh.Tracks.Select(t => (t.Name, t.Kind, t.Source?.Kind, t.Parts.Count)));
    }

    /// <summary>Writes a saved project into a fixture folder, as the archive lays it out, without the mimetype entry.</summary>
    internal static void Extract(string file, string folder, Func<string, string> clean)
    {
        foreach (var old in Directory.EnumerateFileSystemEntries(folder).Where(e => Path.GetFileName(e) != "README.md")) DeleteEntry(old);
        using var archive = ZipFile.OpenRead(file);
        foreach (var entry in archive.Entries.Where(e => e.FullName != "mimetype" && !e.FullName.EndsWith('/')))
        {
            var target = Path.Combine(folder, entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var reader = new StreamReader(entry.Open());
            File.WriteAllText(target, clean(reader.ReadToEnd()));
        }
    }

    /// <summary>What a snapshot says without the ids TravelRepo makes anew each time.</summary>
    private static object Shape(TripSnapshot s) => string.Join("\n", new[] { s.Title, $"{s.Start} {s.End} {s.Zone}" }
        .Concat(s.People.Select(p => p.Name))
        .Concat(s.Places.Select(p => $"{p.Name} {p.LocalName} {p.Latitude} {p.Longitude} {p.Zone}").Order(StringComparer.Ordinal))
        .Concat(s.Days.SelectMany(d => d.Items.Select(i => $"{d.Date} {i.Title} {i.Kind} {i.Precision} {i.Start} {i.End} {i.Zone} {i.Files.Count} {i.People.Count} {i.Parent is not null}")))
        .Concat(s.Unscheduled.Select(i => i.Title))
        .Concat(s.Legs.Select(l => $"{l.Kind} {l.Start} {l.End}"))
        .Concat(s.Stays.Select(x => string.Join(",", x.Nights))));

    private static void DeleteEntry(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else File.Delete(path);
    }
}
