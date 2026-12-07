using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Desktop;
using Jourfin.Tests.Media;
using NodaTime;
using SkiaSharp;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Desktop;

/// <summary>The import browser (T07): a folder with more than the trip, filtered to it, and only the selection imported.</summary>
public sealed class ImportBrowserTests
{
    [AvaloniaFact]
    public async Task AFolderWithMoreThanTheTripIsFilteredToItAndOnlyTheSelectionComesIn()
    {
        using var t = new TestWindow();
        await t.CreateAsync();
        var m = t.Model;
        // The sample trip's days in Kyoto, three photos there and three from a weekend in Hamburg the year before.
        var folder = t.File("Pictures");
        for (var i = 0; i < 6; i++)
        {
            var kyoto = i < 3;
            SyntheticPhoto.Write(folder, $"IMG_{i:0000}.JPG", SyntheticPhoto.Jpeg(64, 48, new SKColor((byte)(40 * i), 120, 160),
                new SyntheticPhoto.Exif(kyoto ? new DateTime(2027, 4, 4, 10 + i, 0, 0) : new DateTime(2026, 6, 6, 12 + i, 0, 0), kyoto ? "+09:00" : "+02:00", "SONY", "ILCE-7M4", 1,
                    kyoto ? 34.9858 : 53.5511, kyoto ? 135.7588 : 9.9937)));
        }
        var link = new TripLink { Id = IdOf<TripLink>(0x7000), Path = t.File("Trips"), Commit = "0000000", Variant = "main", Imported = TestWindow.Now };
        Assert.True(m.Run(new AddTripLink(link)));
        Assert.True(m.Run(new SetTripSnapshot(link.Id, new TripSnapshot
        {
            Id = link.Id,
            Title = "Spring in Japan",
            Start = new LocalDate(2027, 4, 2),
            End = new LocalDate(2027, 4, 9),
            Zone = "Asia/Tokyo",
            Places = [new TripPlace(IdOf<TripLink>(0x7001).Value, "Kyoto Station", null, 34.9858, 135.7588, "Asia/Tokyo")],
        })));
        Assert.True(m.Run(new AddSource(new MediaSource { Id = IdOf<MediaSource>(0x7002), Kind = SourceKind.Folder, Name = "Pictures", Root = folder })));

        // The real dialog: it scans, suggests the trip's three, and imports the two left selected.
        m.Interaction = t.Window.Dialogs;
        var browsing = m.BrowseSourcesAsync();
        await Probe.Until(() => Probe.Texts(Probe.Sheet(t.Window)).Any(x => x.StartsWith("3 of 6 match", StringComparison.Ordinal)), 8000);
        var sheet = Probe.Sheet(t.Window);
        Assert.Contains("3 of 6 match · 3 selected", Probe.Texts(sheet));
        var tiles = Probe.All<ToggleButton>(sheet).Where(b => b.Classes.Contains("tile")).ToList();
        Assert.Equal(3, tiles.Count);
        Assert.All(tiles, b => Assert.StartsWith("IMG_000", Probe.Name(b), StringComparison.Ordinal));
        tiles[1].IsChecked = false;
        Probe.Layout();
        Assert.Contains("3 of 6 match · 2 selected", Probe.Texts(sheet));
        Assert.Empty(m.Workspace!.Document.Library);
        Probe.Click(sheet, "Import 2");
        await browsing;
        await Probe.Until(() => m.Workspace.Document.Library.Count == 2, 8000);
        Assert.Equal(["IMG_0000.JPG", "IMG_0002.JPG"], m.Workspace.Document.Library.Select(x => x.Name).Order());

        // Opened again, what is in the library is hidden and the third is offered.
        m.Interaction = t.Answers;
        await m.BrowseSourcesAsync();
        var again = t.Answers.Browsers.Single();
        Assert.Equal(["IMG_0001.JPG"], again.Matching.Select(i => i.Name));
    }
}
