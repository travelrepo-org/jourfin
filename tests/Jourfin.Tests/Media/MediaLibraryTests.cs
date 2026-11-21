using System.Diagnostics;
using Jourfin.Application.Media;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format.Container;
using Jourfin.Infrastructure;
using Jourfin.Media;
using Jourfin.Tests.Format;
using NodaTime;
using SkiaSharp;

namespace Jourfin.Tests.Media;

/// <summary>The media library (T02): metadata, hashing and duplicates, thumbnails, the cache, import and resume.</summary>
public sealed class MediaLibraryTests
{
    private static readonly Jourfin.Tests.Desktop.FixedClock Clock = new(Instant.FromUtc(2027, 4, 20, 18, 0));

    public static readonly SyntheticPhoto.Exif KegonFalls = new(new DateTime(2027, 4, 5, 13, 42, 10), "+09:00", "SONY", "ILCE-7M4", 1, 36.7383, 139.5014, 1268.4);

    private static async Task<(TempFolder Temp, ProjectWorkspace Workspace, MediaCache Cache)> Project(StorageMode mode = StorageMode.Portable)
    {
        var temp = new TempFolder();
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", mode, Clock)).Value!;
        return (temp, workspace, new MediaCache(Path.Combine(temp.Path, "cache")));
    }

    [Fact]
    public void MetadataReadsTimeOffsetCameraAndPlace()
    {
        var meta = MediaMetadata.Read(new MemoryStream(SyntheticPhoto.Jpeg(64, 48, SKColors.SeaGreen, KegonFalls)));
        Assert.Equal((64, 48), (meta.Width, meta.Height));
        Assert.Equal("SONY ILCE-7M4", meta.Camera);
        Assert.Equal(new LocalDateTime(2027, 4, 5, 13, 42, 10), meta.Wall);
        Assert.Equal(Offset.FromHours(9), meta.Offset);
        Assert.Equal(Instant.FromUtc(2027, 4, 5, 4, 42, 10), meta.Taken!.Instant);
        Assert.Equal(TimeBasis.Zoned, meta.Taken.Basis);
        Assert.Equal(36.7383, meta.Position!.Latitude, 3);
        Assert.Equal(139.5014, meta.Position.Longitude, 3);
        Assert.Equal(1268.4, meta.Position.Altitude!.Value, 1);
        Assert.Equal(Provenance.Measured, meta.Position.Provenance);
    }

    [Fact]
    public void AWallTimeWithoutOffsetStaysUncalibratedAndNoExifStaysEmpty()
    {
        var wall = MediaMetadata.Read(new MemoryStream(SyntheticPhoto.Jpeg(32, 32, SKColors.Coral, new SyntheticPhoto.Exif(new DateTime(2027, 4, 3, 9, 15, 0)))));
        Assert.Null(wall.Taken!.Instant);
        Assert.Equal(TimeBasis.LocalUncalibrated, wall.Taken.Basis);
        Assert.Null(wall.Position);
        var none = MediaMetadata.Read(new MemoryStream(SyntheticPhoto.Jpeg(32, 32, SKColors.Coral)));
        Assert.Null(none.Taken);
        Assert.Null(none.Position);
        Assert.Same(MediaMetadata.Empty, MediaMetadata.Read(new MemoryStream("not an image"u8.ToArray())));
    }

    [Theory]
    [InlineData(1, 80, 40)]
    [InlineData(3, 80, 40)]
    [InlineData(6, 40, 80)]
    [InlineData(8, 40, 80)]
    public void ThumbnailsAreUprightAndSmall(int orientation, int width, int height)
    {
        var jpeg = Thumbnails.Make(new MemoryStream(SyntheticPhoto.Jpeg(800, 400, SKColors.SteelBlue)), 80, orientation)!;
        using var bitmap = SKBitmap.Decode(jpeg);
        Assert.Equal((width, height), (bitmap.Width, bitmap.Height));
        // The white stripe sits at the left of the original; after turning it is where the orientation puts it.
        var stripe = orientation switch { 1 => (5, height / 2), 3 => (width - 5, height / 2), 6 => (width / 2, 5), _ => (width / 2, height - 5) };
        Assert.True(bitmap.GetPixel(stripe.Item1, stripe.Item2).Red > 200, $"stripe for orientation {orientation}");
    }

    [Fact]
    public async Task ImportingAFolderAddsEachPhotoOnceWithThumbnails()
    {
        var (temp, workspace, cache) = await Project();
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        var folder = Path.Combine(temp.Path, "Camera");
        SyntheticPhoto.Write(folder, "DSC00001.JPG", SyntheticPhoto.Jpeg(64, 48, SKColors.SeaGreen, KegonFalls));
        SyntheticPhoto.Write(folder, "DSC00002.JPG", SyntheticPhoto.Jpeg(64, 48, SKColors.Coral));
        var copy = SyntheticPhoto.Write(Path.Combine(folder, "copies"), "same as DSC00001.jpg", File.ReadAllBytes(Path.Combine(folder, "DSC00001.JPG")));
        SyntheticPhoto.Write(folder, "notes.txt", "Lunch at the restaurant"u8.ToArray());
        SyntheticPhoto.Write(folder, "VID_0001.OSV", [1, 2, 3]);

        var import = new MediaImport(workspace, cache);
        var result = await import.ImportAsync([folder], cancellation: TestContext.Current.CancellationToken);
        Assert.Equal((2, 1, 1, 1), (result.Added, result.Duplicates, result.Skipped, result.RawHints.Count));
        Assert.Equal(2, workspace.Document.Library.Count);
        Assert.All(workspace.Document.Library, item => Assert.True(cache.HasThumbnail(item.Hash, 256) && cache.HasThumbnail(item.Hash, 1024)));
        var falls = workspace.Document.Library.Single(m => m.Position is not null);
        Assert.Equal("SONY ILCE-7M4", falls.Camera);
        Assert.Equal(StoredForm.Original, falls.Stored);

        // One undo takes the whole import back; again, everything is a duplicate.
        Assert.True(workspace.Bus.Undo().Succeeded);
        Assert.Empty(workspace.Document.Library);
        Assert.True(workspace.Bus.Redo().Succeeded);
        var again = await import.ImportAsync([folder, copy], cancellation: TestContext.Current.CancellationToken);
        Assert.Equal((0, 3), (again.Added, again.Duplicates));
    }

    [Fact]
    public async Task APortableProjectKeepsItsOriginalsAndRebuildsThumbnailsAfterTheCacheIsGone()
    {
        var (temp, workspace, cache) = await Project();
        using var _ = temp;
        var photo = SyntheticPhoto.Write(Path.Combine(temp.Path, "drop"), "IMG_2040.jpg", SyntheticPhoto.Jpeg(120, 90, SKColors.Goldenrod, KegonFalls));
        await new MediaImport(workspace, cache).ImportAsync([photo], cancellation: TestContext.Current.CancellationToken);
        await workspace.SaveAsync(TestContext.Current.CancellationToken);
        var path = workspace.Path;
        workspace.Dispose();
        cache.Dispose();
        File.Delete(photo);
        Directory.Delete(Path.Combine(temp.Path, "cache"), recursive: true);

        var reopened = (await ProjectWorkspace.OpenAsync(path, Clock, cancellation: TestContext.Current.CancellationToken)).Value!;
        using var ___ = reopened;
        using var fresh = new MediaCache(Path.Combine(temp.Path, "cache"));
        var item = Assert.Single(reopened.Document.Library);
        Assert.False(fresh.HasThumbnail(item.Hash, 256));
        await new MediaImport(reopened, fresh).EnsureThumbnailsAsync(reopened.Document.Library, TestContext.Current.CancellationToken);
        Assert.True(fresh.HasThumbnail(item.Hash, 256));
        await using var original = await reopened.OpenOriginalAsync(item, TestContext.Current.CancellationToken);
        Assert.NotNull(original);
    }

    [Fact]
    public async Task ALinkedProjectReferencesItsFolderAndStoresOnlyAddedFiles()
    {
        var (temp, workspace, cache) = await Project(StorageMode.Linked);
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        var folder = Path.Combine(temp.Path, "Pictures", "Kyoto");
        SyntheticPhoto.Write(folder, "fushimi-inari.jpg", SyntheticPhoto.Jpeg(64, 64, SKColors.OrangeRed));
        var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Folder, Name = "Kyoto", Root = folder };
        Assert.True(workspace.Execute(new Jourfin.Core.Commands.AddSource(source)).Succeeded);
        await new MediaImport(workspace, cache).ImportAsync([folder], source.Id, cancellation: TestContext.Current.CancellationToken);
        var dropped = SyntheticPhoto.Write(Path.Combine(temp.Path, "Desktop"), "nara-deer.jpg", SyntheticPhoto.Jpeg(64, 64, SKColors.SaddleBrown));
        await new MediaImport(workspace, cache).ImportAsync([dropped], cancellation: TestContext.Current.CancellationToken);

        var linked = workspace.Document.Library.Single(m => m.Source == source.Id);
        Assert.Equal((StoredForm.None, "fushimi-inari.jpg"), (linked.Stored, linked.SourceRef));
        Assert.Equal(StoredForm.Original, workspace.Document.Library.Single(m => m.Source != source.Id).Stored);
        await workspace.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, (await ProjectFile.InfoAsync(workspace.Path, TestContext.Current.CancellationToken)).Assets);
        Assert.False(workspace.Execute(new Jourfin.Core.Commands.RemoveSource(source.Id)).Succeeded);
    }

    [Fact]
    public async Task AnInterruptedImportContinuesNextTime()
    {
        var (temp, workspace, cache) = await Project();
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        var files = Enumerable.Range(1, 3).Select(i => SyntheticPhoto.Write(Path.Combine(temp.Path, "phone"), $"PXL_{i}.jpg", SyntheticPhoto.Jpeg(32, 32, new SKColor((byte)(i * 60), 90, 120)))).ToList();
        var added = workspace.Document.Sources.Single(s => s.Kind == SourceKind.Added).Id.Value;
        cache.AddPending(files.Select(f => new PendingImport(workspace.Path, f, added)));
        Assert.Equal(3, cache.Pending(workspace.Path).Count);
        var result = await new MediaImport(workspace, cache).ImportAsync([], cancellation: TestContext.Current.CancellationToken);
        Assert.Equal(3, result.Added);
        Assert.Empty(cache.Pending(workspace.Path));
    }

    [Fact]
    public async Task TwoThousandPhotosImportQuickly()
    {
        var (temp, workspace, cache) = await Project(StorageMode.Linked);
        using var _ = temp;
        using var __ = workspace;
        using var ___ = cache;
        var folder = Path.Combine(temp.Path, "many");
        // Close colours compress to the same bytes, so each photo gets its own minute to stay unique.
        for (var i = 0; i < 2000; i++) SyntheticPhoto.Write(folder, $"IMG_{i:0000}.jpg", SyntheticPhoto.Jpeg(48, 32, new SKColor((byte)(i % 251), 90, 140), new SyntheticPhoto.Exif(new DateTime(2027, 4, 1, 8, 0, 0).AddMinutes(i))));
        var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Folder, Name = "many", Root = folder };
        workspace.Execute(new Jourfin.Core.Commands.AddSource(source));
        var watch = Stopwatch.StartNew();
        var result = await new MediaImport(workspace, cache).ImportAsync([folder], source.Id, cancellation: TestContext.Current.CancellationToken);
        Assert.Equal(2000, result.Added);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), $"took {watch.Elapsed}");
    }
}
