using System.IO.Compression;
using System.Text;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Format;
using Jourfin.Format.Container;
using NodaTime;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Format;

public sealed class ProjectFileTests
{
    private static readonly Instant Now = Instant.FromUtc(2027, 4, 22, 20, 15);

    private static async Task<(SavedProject Saved, MemoryAssets Assets)> SaveJapan(string path)
    {
        var (project, assets) = FormatSupport.WithRealAssets(Japan());
        var saved = await ProjectFile.SaveAsync(project, path, new SaveOptions { Assets = assets, Now = Now }, TestContext.Current.CancellationToken);
        return (saved, assets);
    }

    [Fact]
    public async Task AProjectReadsBackAsItWasWritten()
    {
        using var temp = new TempFolder();
        var path = temp.File("japan.jourfin");
        var (saved, _) = await SaveJapan(path);
        var opened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(saved.Document, opened.Document);
        Assert.False(opened.ReadOnly);
        Assert.Empty(opened.Diagnostics);
        Assert.Equal(Now, opened.Document.Manifest.Modified);
        Assert.Empty(await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TheArchiveStartsWithAStoredMimetypeAndStoresAssetsUncompressed()
    {
        using var temp = new TempFolder();
        var path = temp.File("japan.jourfin");
        await SaveJapan(path);
        using var archive = ZipFile.OpenRead(path);
        var first = archive.Entries[0];
        Assert.Equal("mimetype", first.FullName);
        Assert.Equal(first.Length, first.CompressedLength);
        Assert.Equal("jourfin.yaml", archive.Entries[1].FullName);
        var assets = archive.Entries.Where(e => e.FullName.StartsWith("assets/sha256/", StringComparison.Ordinal)).ToList();
        Assert.Equal(6, assets.Count);
        Assert.All(assets, a => Assert.Equal(a.Length, a.CompressedLength));
        Assert.Contains(archive.Entries, e => e.FullName == $"document/productions/{IdOf<Production>(30)}.yaml");
    }

    [Fact]
    public async Task ChangingOneTitleChangesOnlyTheManifestAndThatDocument()
    {
        using var temp = new TempFolder();
        var path = temp.File("japan.jourfin");
        await SaveJapan(path);
        var before = FormatSupport.Entries(path);
        var opened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        var renamed = new RenameProduction(IdOf<Production>(32), "Kyoto in the round").Apply(opened.Document).Document;
        await ProjectFile.SaveAsync(renamed, path, new SaveOptions { Origin = opened.Origin, Now = Now.Plus(Duration.FromMinutes(5)) }, TestContext.Current.CancellationToken);
        var after = FormatSupport.Entries(path);

        Assert.Equal(before.Keys, after.Keys);
        var changed = before.Keys.Where(k => !before[k].AsSpan().SequenceEqual(after[k])).Order().ToList();
        Assert.Equal(["document/productions/" + IdOf<Production>(32) + ".yaml", "jourfin.yaml"], changed);
        Assert.Contains("title: Kyoto in the round", after.Text(changed[0]), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UntouchedDocumentsKeepTheirBytesEvenWhenWrittenByAnotherTool()
    {
        using var temp = new TempFolder();
        var path = temp.File("hamburg.jourfin");
        FormatSupport.Pack(Path.Combine(FormatSupport.Root, "tests/fixtures/unknown-extensions"), path);
        var before = FormatSupport.Entries(path);
        var opened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        var saved = await ProjectFile.SaveAsync(opened.Document, path, new SaveOptions { Origin = opened.Origin, Now = Now }, TestContext.Current.CancellationToken);
        var after = FormatSupport.Entries(path);
        foreach (var name in before.Keys.Where(k => k != "jourfin.yaml"))
        {
            Assert.True(after.ContainsKey(name), name);
            Assert.True(before[name].AsSpan().SequenceEqual(after[name]), name);
        }
        Assert.Equal(saved.Document, (await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken)).Document);
    }

    [Fact]
    public async Task UnknownDataSurvivesWhenItsDocumentIsRewritten()
    {
        using var temp = new TempFolder();
        var path = temp.File("hamburg.jourfin");
        FormatSupport.Pack(Path.Combine(FormatSupport.Root, "tests/fixtures/unknown-extensions"), path);
        var opened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        // Touch every known document so each is written by this version.
        var bus = new CommandBus(opened.Document);
        bus.Execute(new SetProjectTitle("Autumn in Hamburg and Berlin"));
        bus.Execute(new RenameChapter(IdOf<Chapter>(0xb020), "Harbour"));
        var doc = bus.Document;
        doc = doc with
        {
            Library = doc.Library.Replace(m => m.Name == "Elbphilharmonie.png", m => m with { Rating = 5 }),
            Storyboard = doc.Storyboard with { Chapters = doc.Storyboard.Chapters.Replace(_ => true, c => c with { Notes = "Rain all day" }) },
            Productions = doc.Productions.Replace(_ => true, p => p with { Title = "Hamburg in autumn" }),
        };
        await ProjectFile.SaveAsync(doc, path, new SaveOptions { Origin = opened.Origin, Now = Now }, TestContext.Current.CancellationToken);
        var entries = FormatSupport.Entries(path);

        var manifest = entries.Text("jourfin.yaml");
        Assert.Contains("reviewed_by: Sam", manifest, StringComparison.Ordinal);
        Assert.Contains("project_color", manifest, StringComparison.Ordinal);
        var project = entries.Text("document/project.yaml");
        foreach (var text in new[] { "snapshot_policy: keep-last-three", "kind: webdav", "sync_window_days: 30", "blur_faces: true", "palette:", "mood: rainy" })
        {
            Assert.Contains(text, project, StringComparison.Ordinal);
        }
        var media = entries.Text("document/media.yaml");
        foreach (var text in new[] { "offset_guess:", "source_satellites: 11", "colour_profile: Display P3", "detector: sv3d", "stabilised: true", "last_scan:", "rating: 5" })
        {
            Assert.Contains(text, media, StringComparison.Ordinal);
        }
        var storyboard = entries.Text("document/storyboard.yaml");
        Assert.Contains("weather: rain", storyboard, StringComparison.Ordinal);
        Assert.Contains("colour:", storyboard, StringComparison.Ordinal);
        var production = entries.Text($"document/productions/{new Guid("0195f36c-4d2c-7000-8000-00000000b030")}.yaml");
        foreach (var text in new[] { "curve: ease-out", "z: 2", "hold: 0.2", "horizon_lock: true", "shadow: soft", "type: sticker", "sticker: anchor", "title: Hamburg in autumn" })
        {
            Assert.Contains(text, production, StringComparison.Ordinal);
        }
        Assert.Contains("document/trip/0195f36c-4d2c-7000-8000-00000000b004.yaml", entries.Keys);
        Assert.Contains("document/acme-notes.yaml", entries.Keys);
        Assert.Contains("templates/acme.pages.wide/template.yaml", entries.Keys);

        var reopened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal("Rain all day", reopened.Document.Storyboard.Chapters[0].Notes);
        Assert.IsType<UnknownElement>(reopened.Document.Productions[0].Pages[1].Elements[0]);
        Assert.DoesNotContain(await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken), d => d.Severity == Severity.Error);
    }

    [Fact]
    public async Task AFailedSaveLeavesThePreviousFileAndNoTemporaryFile()
    {
        using var temp = new TempFolder();
        var path = temp.File("japan.jourfin");
        var (saved, _) = await SaveJapan(path);
        var before = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        var changed = saved.Document with { Title = "Lost" };
        await Assert.ThrowsAsync<IOException>(() => ProjectFile.SaveAsync(changed, path,
            new SaveOptions { Origin = saved.Origin, WrapOutput = s => new FailingStream(s, failAfter: 2000) }, TestContext.Current.CancellationToken));
        Assert.Equal(before, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(["japan.jourfin"], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task AMissingAssetStopsTheSaveBeforeAnythingIsWritten()
    {
        using var temp = new TempFolder();
        var path = temp.File("japan.jourfin");
        var e = await Assert.ThrowsAsync<ProjectFileException>(() => ProjectFile.SaveAsync(Japan(), path, null, TestContext.Current.CancellationToken));
        Assert.Equal(FormatCodes.AssetMissing, e.Diagnostic.Code);
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public async Task AnAssetWhoseBytesDoNotMatchItsHashIsRefused()
    {
        using var temp = new TempFolder();
        var (project, assets) = FormatSupport.WithRealAssets(Japan());
        var hash = project.Library[0].Hash;
        assets.Bytes[hash] = Encoding.UTF8.GetBytes("something else");
        var e = await Assert.ThrowsAsync<ProjectFileException>(() => ProjectFile.SaveAsync(project, temp.File("x.jourfin"), new SaveOptions { Assets = assets }, TestContext.Current.CancellationToken));
        Assert.Equal(FormatCodes.AssetHashMismatch, e.Diagnostic.Code);
    }

    [Fact]
    public async Task AnAssetNothingMentionsAnyMoreIsDropped()
    {
        using var temp = new TempFolder();
        var path = temp.File("japan.jourfin");
        var (saved, _) = await SaveJapan(path);
        var removed = saved.Document.Library[3];
        var doc = new RemoveMedia(removed.Id).Apply(saved.Document).Document;
        await ProjectFile.SaveAsync(doc, path, new SaveOptions { Origin = saved.Origin }, TestContext.Current.CancellationToken);
        var names = FormatSupport.Entries(path).Keys;
        Assert.DoesNotContain(Layout.Asset(removed.Hash), names);
        Assert.Contains(Layout.Asset(saved.Document.Library[0].Hash), names);
    }

    [Fact]
    public async Task SaveAsCarriesAssetsOverToTheNewFile()
    {
        using var temp = new TempFolder();
        var (saved, _) = await SaveJapan(temp.File("japan.jourfin"));
        var copy = temp.File("copy.jourfin");
        await ProjectFile.SaveAsync(saved.Document, copy, new SaveOptions { Origin = saved.Origin }, TestContext.Current.CancellationToken);
        Assert.Empty(await ProjectFile.ValidateAsync(copy, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task InfoCountsWithoutLoadingAssets()
    {
        using var temp = new TempFolder();
        var path = temp.File("japan.jourfin");
        await SaveJapan(path);
        var info = await ProjectFile.InfoAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal("Spring in Japan", info.Title);
        Assert.Equal("jourfin/1.1", info.Format);
        Assert.Equal(StorageMode.Portable, info.Mode);
        Assert.Equal(4, info.Photos);
        Assert.Equal(1, info.Videos);
        Assert.Equal(2, info.Chapters);
        Assert.Equal(new Dictionary<string, int> { ["photobook"] = 1, ["slideshow"] = 1 }, info.Outputs);
        Assert.Equal(6, info.Assets);
        Assert.Equal(["/home/alex/Documents/Jourfold/Spring in Japan"], info.Trips);
    }

    [Theory]
    [InlineData("not a zip at all", FormatCodes.NotZip)]
    public async Task AFileThatIsNoProjectIsRefused(string content, string code)
    {
        using var temp = new TempFolder();
        var path = temp.File("x.jourfin");
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        var e = await Assert.ThrowsAsync<ProjectFileException>(() => ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(code, e.Diagnostic.Code);
        Assert.Equal(code, Assert.Single(await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken)).Code);
    }

    [Fact]
    public async Task AZipWithoutTheMimetypeOrWithUnsafePathsIsRefused()
    {
        using var temp = new TempFolder();
        var plain = temp.File("plain.jourfin");
        using (var zip = ZipFile.Open(plain, ZipArchiveMode.Create)) zip.CreateEntry("jourfin.yaml");
        Assert.Equal(FormatCodes.NotJourfin, (await Assert.ThrowsAsync<ProjectFileException>(() => ProjectFile.OpenAsync(plain, TestContext.Current.CancellationToken))).Diagnostic.Code);

        var climbing = temp.File("climbing.jourfin");
        FormatSupport.Pack(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), climbing);
        using (var zip = ZipFile.Open(climbing, ZipArchiveMode.Update)) zip.CreateEntry("../outside.txt");
        Assert.Equal(FormatCodes.UnsafePath, (await Assert.ThrowsAsync<ProjectFileException>(() => ProjectFile.OpenAsync(climbing, TestContext.Current.CancellationToken))).Diagnostic.Code);
        Assert.Equal(FormatCodes.FileNotFound, (await Assert.ThrowsAsync<ProjectFileException>(() => ProjectFile.OpenAsync(temp.File("none.jourfin"), TestContext.Current.CancellationToken))).Diagnostic.Code);
    }

    [Fact]
    public async Task ValidationFindsBrokenReferencesMissingAssetsAndSchemaErrors()
    {
        using var temp = new TempFolder();
        var path = temp.File("minimal.jourfin");
        var source = temp.File("src");
        CopyFolder(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), source);
        var production = Directory.GetFiles(Path.Combine(source, "document/productions"))[0];
        await File.WriteAllTextAsync(production, (await File.ReadAllTextAsync(production, TestContext.Current.CancellationToken))
            .Replace("media: 0195f36c-4d2c-7000-8000-00000000a010", "media: 0195f36c-4d2c-7000-8000-00000000a099", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        Directory.Delete(Path.Combine(source, "assets"), recursive: true);
        FormatSupport.Pack(source, path);
        var found = await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal([FormatCodes.AssetMissing, FormatCodes.MissingReference], found.Select(d => d.Code).Order());

        var media = Path.Combine(source, "document/media.yaml");
        await File.WriteAllTextAsync(media, (await File.ReadAllTextAsync(media, TestContext.Current.CancellationToken)).Replace("width: 48", "width: wide", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        FormatSupport.Pack(source, path);
        var schema = Assert.Single(await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(FormatCodes.SchemaInvalid, schema.Code);
        Assert.Equal("document/media.yaml", schema.Arguments[0]);
        Assert.Contains("/items/0/width", schema.Arguments[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnchorsAndDuplicateKeysAreRefused()
    {
        using var temp = new TempFolder();
        var source = temp.File("src");
        CopyFolder(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), source);
        var storyboard = Path.Combine(source, "document/storyboard.yaml");
        foreach (var (text, code) in new[] { ("type: &a storyboard\nchapters: []\n", "yaml.unsafe"), ("type: storyboard\ntype: storyboard\nchapters: []\n", "yaml.duplicate") })
        {
            await File.WriteAllTextAsync(storyboard, text, TestContext.Current.CancellationToken);
            var path = temp.File($"{code}.jourfin");
            FormatSupport.Pack(source, path);
            Assert.Equal(code, (await Assert.ThrowsAsync<ProjectFileException>(() => ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken))).Diagnostic.Code);
        }
    }

    [Fact]
    public async Task APositionWithoutProvenanceIsTreatedAsManualWithAWarning()
    {
        using var temp = new TempFolder();
        var source = temp.File("src");
        CopyFolder(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), source);
        var media = Path.Combine(source, "document/media.yaml");
        await File.AppendAllTextAsync(media, "    position: {latitude: 34.9671, longitude: 135.7727}\n", TestContext.Current.CancellationToken);
        var path = temp.File("x.jourfin");
        FormatSupport.Pack(source, path);
        var opened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(Provenance.Manual, opened.Document.Library[0].Position!.Provenance);
        Assert.Equal(FormatCodes.NoProvenance, Assert.Single(await ProjectFile.ValidateAsync(path, TestContext.Current.CancellationToken)).Code);
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private sealed class FailingStream(Stream inner, long failAfter) : Stream
    {
        private long _written;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count)
        {
            _written += count;
            if (_written > failAfter) throw new IOException("The disk is full (simulated).");
            inner.Write(buffer, offset, count);
        }
    }
}
