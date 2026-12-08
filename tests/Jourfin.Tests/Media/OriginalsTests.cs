using Jourfin.Application.Media;
using Jourfin.Application.Outputs;
using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Infrastructure;
using Jourfin.Templates;
using Jourfin.Tests.Format;
using NodaTime;
using SkiaSharp;

namespace Jourfin.Tests.Media;

/// <summary>Linked originals that changed or went missing (gap round): found, taken in, re-linked, named at export.</summary>
public sealed class OriginalsTests
{
    [Fact]
    public async Task AChangedOriginalIsFoundAndTakenInAMissingOneReLinked()
    {
        using var temp = new TempFolder();
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Odds and ends.jourfin"), "Odds and ends", StorageMode.Linked, new Jourfin.Tests.Desktop.FixedClock(Instant.FromUtc(2027, 4, 20, 18, 0)))).Value!;
        using var _ = workspace;
        using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        var folder = Path.Combine(temp.Path, "Camera");
        var a = SyntheticPhoto.Write(folder, "DSC04801.JPG", SyntheticPhoto.Jpeg(300, 200, SKColors.Teal));
        var b = SyntheticPhoto.Write(folder, "DSC04802.JPG", SyntheticPhoto.Jpeg(300, 200, SKColors.Coral));
        var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Folder, Name = "Camera", Root = folder };
        Assert.True(workspace.Execute(new AddSource(source)).Succeeded);
        await new MediaImport(workspace, cache).ImportAsync([a, b], source.Id, cancellation: TestContext.Current.CancellationToken);
        var (first, second) = (workspace.Document.Library.Single(m => m.Name == "DSC04801.JPG"), workspace.Document.Library.Single(m => m.Name == "DSC04802.JPG"));
        Assert.All(workspace.Document.Library, m => Assert.Equal(StoredForm.None, m.Stored));
        Assert.Empty(await Originals.CheckAllAsync(workspace.Document, cache, TestContext.Current.CancellationToken));

        // A book shows the first photo with a crop.
        var book = new Production { Id = Id<Production>.New(), Kind = ProductionKind.PhotoBook, Title = "Odds and ends", Unit = PageUnit.Millimetres, PageSize = new Size(200, 150), Preset = "jourfin.presets.a4-landscape" };
        var element = new PhotoElement { Id = Id<Element>.New(), Frame = new Rect(10, 10, 120, 80), Media = first.Id, Crop = new Rect(0.1, 0.1, 0.8, 0.8) };
        Assert.True(workspace.Execute(new AddProduction(book)).Succeeded);
        Assert.True(workspace.Execute(new AddPage(book.Id, new Page { Id = Id<Page>.New(), Elements = [element] })).Succeeded);

        // Someone paints on the first in another program, now square; the second is moved away.
        File.WriteAllBytes(a, SyntheticPhoto.Jpeg(200, 200, SKColors.Purple));
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(5));
        var moved = Path.Combine(temp.Path, "Elsewhere", "DSC04802.JPG");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.Move(b, moved);

        var checks = await Originals.CheckAllAsync(workspace.Document, cache, TestContext.Current.CancellationToken);
        Assert.Equal([(Originals.Changed, first.Id.Value), (Originals.Missing, second.Id.Value)], checks.Select(c => (c.Code, c.Subject!.Value)));
        workspace.OriginalChecks = checks;
        Assert.Contains(workspace.Problems(), p => p.Code == Originals.Changed);

        // The export says the changed one prints as it is now.
        using (var exports = new Exports(workspace, cache, null, TemplateCatalog.BuiltIn))
        {
            Assert.Contains(exports.Prepare(book.Id, new OutputOptions()), d => d.Code == "output.original-changed" && d.Subject == first.Id.Value);
        }

        // "Use the new version": new hash and size; the crop fits the new shape again; one step undoes it.
        Assert.True(await Originals.UseNewVersionAsync(workspace, cache, first, TestContext.Current.CancellationToken));
        var taken = workspace.Document.Library.Single(m => m.Id == first.Id);
        Assert.NotEqual(first.Hash, taken.Hash);
        Assert.Equal((200, 200), (taken.Width, taken.Height));
        Assert.Equal(new Rect(0, 0, 1, 1), workspace.Document.Productions[0].Pages[0].Elements.OfType<PhotoElement>().Single().Crop);
        Assert.True(cache.HasThumbnail(taken.Hash, 256));
        Assert.True(workspace.Bus.Undo().Succeeded);
        Assert.Equal(first.Hash, workspace.Document.Library.Single(m => m.Id == first.Id).Hash);
        Assert.Equal(element.Crop, workspace.Document.Productions[0].Pages[0].Elements.OfType<PhotoElement>().Single().Crop);
        Assert.True(workspace.Bus.Redo().Succeeded);

        // "Re-link" the moved one: its folder joins as a source, and the bytes are the same, so nothing is left to check.
        Assert.True(Originals.Relink(workspace, second, moved));
        Assert.Equal(2, workspace.Document.Sources.Count(s => s.Kind == SourceKind.Folder));
        Assert.Empty(await Originals.CheckAllAsync(workspace.Document, cache, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AServerItemPrintsFromItsCachedDownloadWhenTheServerCannotGiveIt()
    {
        using var temp = new TempFolder();
        var fake = new FakeImmich();
        var secrets = new MemorySecrets();
        var immich = new Jourfin.Media.Immich.ImmichSource(secrets, fake);
        var workspace = (await ProjectWorkspace.CreateAsync(temp.File("Spring in Japan.jourfin"), "Spring in Japan", StorageMode.Linked, new Jourfin.Tests.Desktop.FixedClock(Instant.FromUtc(2027, 4, 20, 18, 0)))).Value!;
        using var cache = new MediaCache(Path.Combine(temp.Path, "cache"));
        var source = new MediaSource { Id = Id<MediaSource>.New(), Kind = SourceKind.Immich, Name = "Home server", Server = "https://photos.example.org" };
        await secrets.WriteAsync(Jourfin.Media.Immich.ImmichSource.KeyName(source.Id), FakeImmich.Key, TestContext.Current.CancellationToken);
        Assert.True(workspace.Execute(new AddSource(source)).Succeeded);
        var listed = await SourceCatalog.ScanAsync(source, immich, cache, null, TestContext.Current.CancellationToken, new SourceQuery(["a-hamburg"]));
        await ServerImport.ImportAsync(new MediaImport(workspace, cache), immich, source, [listed[0]], cache.Downloads, cancellation: TestContext.Current.CancellationToken);
        using var host = new Jourfin.Mcp.HeadlessHost(workspace, cache, cache, TemplateCatalog.BuiltIn, _ => immich, null);
        // The key is gone and the server cannot be asked; the copy from the import is used.
        await secrets.DeleteAsync(Jourfin.Media.Immich.ImmichSource.KeyName(source.Id), TestContext.Current.CancellationToken);
        var originals = fake.Originals.Count;
        await using var stream = await workspace.OpenOriginalAsync(workspace.Document.Library[0], TestContext.Current.CancellationToken);
        Assert.NotNull(stream);
        Assert.Equal(originals, fake.Originals.Count);
    }
}
