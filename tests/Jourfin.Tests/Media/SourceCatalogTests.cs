using System.Diagnostics;
using Jourfin.Application.Media;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Infrastructure;
using Jourfin.Media;
using Jourfin.Tests.Format;
using NodaTime;
using SkiaSharp;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Media;

/// <summary>The source catalogue and the import browser's filters (T07), and removing from the library.</summary>
public sealed class SourceCatalogTests
{
    private static readonly (string Name, double Lat, double Lon)[] Along =
    [
        ("Tokyo", 35.6812, 139.7671), ("Nikko", 36.7581, 139.5989), ("Kyoto", 34.9858, 135.7588), ("Nara", 34.6851, 135.8430), ("Osaka", 34.6687, 135.5013),
        ("Hamburg", 53.5511, 9.9937),
    ];

    /// <summary>
    /// A folder of 2000 small photos: most taken along the sample trip in April 2027 with places, some in Hamburg a year
    /// before, some without any time. Two cameras.
    /// </summary>
    private static string Folder(TempFolder temp)
    {
        var folder = Path.Combine(temp.Path, "Pictures");
        var one = SyntheticPhoto.Jpeg(32, 24, new SKColor(120, 160, 190));
        for (var i = 0; i < 2000; i++)
        {
            byte[] bytes;
            if (i % 10 == 9) bytes = one;
            else
            {
                var hamburg = i % 10 == 8;
                var spot = hamburg ? Along[5] : Along[i % 5];
                var taken = hamburg ? new DateTime(2026, 6, 1 + i % 20, 12, 0, 0) : new DateTime(2027, 4, 2 + i % 5 * 1, 8 + i % 10, i % 60, 0);
                bytes = SyntheticPhoto.Jpeg(32, 24, new SKColor((byte)(i % 255), 140, 180), new SyntheticPhoto.Exif(taken, hamburg ? "+02:00" : "+09:00", i % 2 == 0 ? "SONY" : "Google",
                    i % 2 == 0 ? "ILCE-7M4" : "Pixel 8", 1, spot.Lat + i % 7 * 0.001, spot.Lon));
            }
            SyntheticPhoto.Write(Path.Combine(folder, $"{i / 500:00}"), $"IMG_{i:0000}.JPG", bytes);
        }
        return folder;
    }

    private static Project Trip(MediaSource source)
    {
        var places = Along.Take(5).Select((p, i) => new TripPlace(IdOf<TripLink>(0x6100 + i).Value, p.Name, null, p.Lat, p.Lon, "Asia/Tokyo")).ToValueList();
        var snapshot = new TripSnapshot
        {
            Id = IdOf<TripLink>(4),
            Title = "Spring in Japan",
            Start = new LocalDate(2027, 4, 2),
            End = new LocalDate(2027, 4, 9),
            Zone = "Asia/Tokyo",
            Places = places,
            Days = [.. Enumerable.Range(0, 8).Select(d => new TripDay(new LocalDate(2027, 4, 2 + d), []))],
        };
        var project = Japan();
        return project with { Sources = [.. project.Sources, source], TripSnapshots = [snapshot] };
    }

    [Fact]
    public async Task TwoThousandPhotosAreCataloguedAndFilteredToTheTripInUnderASecond()
    {
        using var temp = new TempFolder();
        var source = new MediaSource { Id = IdOf<MediaSource>(0x6000), Kind = SourceKind.Folder, Name = "Pictures", Root = Folder(temp) };
        using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        var progress = new List<int>();
        var items = await SourceCatalog.ScanAsync(source, new FolderSource(), cache, new Progress<ImportProgress>(p => progress.Add(p.Done)), TestContext.Current.CancellationToken);
        Assert.Equal(2000, items.Count);
        Assert.Equal(2000, cache.Catalog(source.Id.Value).Count);
        Assert.Equal(200, items.Count(i => i.Taken is null && i.Wall is null));
        Assert.Equal(["Google Pixel 8", "SONY ILCE-7M4"], items.Select(i => i.Camera).OfType<string>().Distinct().Order());

        // A second scan reads nothing again; a removed file leaves the catalogue.
        File.Delete(Path.Combine(source.Root!, "00", "IMG_0000.JPG"));
        var watch = Stopwatch.StartNew();
        var again = await SourceCatalog.ScanAsync(source, new FolderSource(), cache, null, TestContext.Current.CancellationToken);
        Assert.Equal(1999, again.Count);
        Assert.Equal(1999, cache.Catalog(source.Id.Value).Count);

        var project = Trip(source);
        watch.Restart();
        var suggested = SourceCatalog.Filter(cache.Catalog(source.Id.Value), CatalogFilter.ForTrips(project), project);
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 1000, $"filtering took {watch.ElapsedMilliseconds} ms");
        // The trip's days in Japan: everything taken there, nothing from Hamburg or without a time.
        Assert.Equal(1599, suggested.Count);
        Assert.All(suggested, i => Assert.True(i.Latitude < 40));

        // By place: around Nara within 5 km, by camera, and only photos.
        var nara = SourceCatalog.Filter(again, new CatalogFilter(Places: [(new GeoPoint(34.6851, 135.8430), 5)]), project);
        Assert.All(nara.Where(i => i.Latitude is not null), i => Assert.InRange(i.Latitude!.Value, 34.68, 34.70));
        Assert.Contains(nara, i => i.Latitude is null);
        var pixel = SourceCatalog.Filter(again, new CatalogFilter(Camera: "Google Pixel 8", Videos: false), project);
        Assert.All(pixel, i => Assert.Equal("Google Pixel 8", i.Camera));
        // Browsing changed nothing in the project.
        Assert.Equal(Japan().Library, project.Library);
    }

    [Fact]
    public void APhotoOnAPageCannotLeaveTheLibraryUntilItIsTakenOffThePage()
    {
        var project = Japan() with { Storyboard = Storyboard.Empty };
        var shown = IdOf<MediaItem>(12);
        var refused = Assert.Single(new RemoveMedia(shown).Validate(project));
        Assert.Equal(DiagnosticCodes.MediaInUse, refused.Code);
        Assert.Equal("Spring in Japan 2", refused.Arguments[0]);

        var off = new RemoveElement(IdOf<Element>(53)).Apply(project);
        Assert.Empty(new RemoveMedia(shown).Validate(off.Document));
        var gone = new RemoveMedia(shown).Apply(off.Document);
        Assert.DoesNotContain(gone.Document.Library, m => m.Id == shown);
        // Both steps undo: the photo is back in the library and on its page.
        var back = off.Inverse.Apply(gone.Inverse.Apply(gone.Document).Document).Document;
        Assert.Equal(project.Library, back.Library);
        Assert.Equal(project.Productions, back.Productions);
    }

    [Fact]
    public async Task StarsAndFavouritesComeFromTheServerFilterAndRankTheSuggestion()
    {
        using var temp = new TempFolder();
        var fake = new FakeImmich();
        // Three in Hamburg: a favourite, one with four stars, and its burst repeat a second later.
        fake.Assets.Clear();
        fake.Assets.Add(new FakeImmich.Fake("s1", "a-hamburg", "IMG_0001.JPG", Instant.FromUtc(2026, 6, 6, 10, 0, 0), "Europe/Berlin", 53.5511, 9.9937));
        fake.Assets.Add(new FakeImmich.Fake("s2", "a-hamburg", "IMG_0002.JPG", Instant.FromUtc(2026, 6, 6, 10, 5, 0), "Europe/Berlin", 53.5511, 9.9937, Rating: 4));
        fake.Assets.Add(new FakeImmich.Fake("s3", "a-hamburg", "IMG_0003.JPG", Instant.FromUtc(2026, 6, 6, 10, 5, 1), "Europe/Berlin", 53.5511, 9.9937, Rating: 4));
        fake.Assets.Add(new FakeImmich.Fake("s4", "a-hamburg", "IMG_0004.JPG", Instant.FromUtc(2026, 6, 6, 11, 0, 0), "Europe/Berlin", 53.5511, 9.9937, Favorite: true));
        var secrets = new MemorySecrets();
        var immich = new Jourfin.Media.Immich.ImmichSource(secrets, fake);
        var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Immich, Name = "Home server", Server = "https://photos.example.org" };
        await secrets.WriteAsync(Jourfin.Media.Immich.ImmichSource.KeyName(source.Id), FakeImmich.Key, TestContext.Current.CancellationToken);
        using var cache = new Jourfin.Infrastructure.MediaCache(Path.Combine(temp.Path, "cache"));
        await SourceCatalog.ScanAsync(source, immich, cache, null, TestContext.Current.CancellationToken, new SourceQuery(["a-hamburg"]));

        // The cache keeps stars and favourites.
        var items = cache.Catalog(source.Id.Value).OrderBy(i => i.Ref).ToList();
        Assert.Equal([0, 4, 4, 0], items.Select(i => i.Rating ?? -1));
        Assert.Equal([false, false, false, true], items.Select(i => i.Favorite));

        var project = Japan() with { TripSnapshots = [], Library = [], Productions = [], Storyboard = Storyboard.Empty, Sources = [source] };
        Assert.Equal(["s2", "s3", "s4"], SourceCatalog.Filter(items, new CatalogFilter(MinRating: 3), project).Select(i => i.Ref));
        Assert.Equal(["s4"], SourceCatalog.Filter(items, new CatalogFilter(Favorites: true), project).Select(i => i.Ref));

        // Best first: four stars, the favourite (counts three), the four-star repeat a burst pushes down, the plain one.
        var ranked = SourceCatalog.Rank(SourceCatalog.Filter(items, new CatalogFilter(), project), project);
        Assert.Equal(["s2", "s4", "s3", "s1"], ranked.Select(r => r.Item.Ref));
        Assert.Contains("Rank.Burst", ranked.Single(r => r.Item.Ref == "s3").Reasons);
        Assert.Contains("Rank.Favorite", ranked.Single(r => r.Item.Ref == "s4").Reasons);
    }
}
