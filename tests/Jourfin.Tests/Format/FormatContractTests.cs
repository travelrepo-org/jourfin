using System.Text;
using CsCheck;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Format;
using Jourfin.Format.Container;
using Jourfin.Format.Documents;
using Jourfin.Format.Yaml;
using Jourfin.Tests.Generators;
using NodaTime;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Format;

public sealed class FormatContractTests
{
    private static readonly Instant Now = Instant.FromUtc(2027, 4, 22, 20, 15);

    [Fact]
    public void EveryDocumentTheWriterProducesMatchesItsSchema()
    {
        var p = Japan();
        var documents = new Dictionary<string, UnknownMapping>
        {
            [Layout.Manifest] = Codec.WriteManifest(p),
            [Layout.Project] = Codec.WriteProject(p),
            [Layout.Media] = Codec.WriteLibrary(p),
            [Layout.Storyboard] = Codec.WriteStoryboard(p.Storyboard),
        };
        foreach (var production in p.Productions) documents[Layout.Production(production.Id)] = Codec.WriteProduction(production);
        var recording = new Recording
        {
            Id = IdOf<Recording>(71),
            Name = "Fushimi Inari hike",
            Device = "Watch",
            SourceFormat = "gpx",
            Original = new ContentHash("sha256", new string('c', 64)),
            Segments = [new RecordingSegment([new RecordedPoint(Created, 34.9671, 135.7727, 54.2), new RecordedPoint(Created.Plus(Duration.FromSeconds(5)), 34.9672, 135.7729, null)])],
        };
        var track = new Track
        {
            Id = IdOf<Track>(70),
            Name = "Fushimi Inari hike",
            Kind = "hike",
            Parts = [new RecordingPart { Id = IdOf<Track>(72).Value, Recording = recording.Id, Cuts = [new TimeRange(Created.Plus(Duration.FromSeconds(1)), Created.Plus(Duration.FromSeconds(2)))] }],
        };
        documents[Layout.Recording(recording.Id)] = Codec.WriteRecording(recording);
        documents[Layout.Track(track.Id)] = Codec.WriteTrack(track);
        Assert.Empty(Schemas.Validate(documents));
        Assert.Equal(track, Codec.ReadTrack(YamlTree.Parse(YamlTree.Write(documents[Layout.Track(track.Id)])), "t"));
        Assert.Contains("- ['2027-03-20T09:00:00Z', 34.9671, 135.7727, 54.2]", YamlTree.Write(documents[Layout.Recording(recording.Id)]), StringComparison.Ordinal);
    }

    [Fact]
    public void TextThatLooksLikeAnotherTypeIsQuoted()
    {
        var root = new Writer().Text("a", "yes").Text("b", "1234567").Text("c", "Kyoto: day 3").Text("d", "{{chapter.title}}").Text("e", "Arashiyama Bamboo Grove").Build();
        var text = YamlTree.Write(root);
        Assert.Equal("a: \"yes\"\nb: \"1234567\"\nc: \"Kyoto: day 3\"\nd: \"{{chapter.title}}\"\ne: Arashiyama Bamboo Grove\n", text);
        Assert.Equal(root.Fields.Select(f => ((UnknownScalar)f.Value).Value), YamlTree.Parse(text).Fields.Select(f => ((UnknownScalar)f.Value).Value));
    }

    [Fact]
    public void DurationsAreIso8601()
    {
        Assert.Equal("PT9H", Scalars.Str(Duration.FromHours(9)));
        Assert.Equal("PT0.8S", Scalars.Str(Duration.FromMilliseconds(800)));
        Assert.Equal("PT-9H-30M", Scalars.Str(-Duration.FromMinutes(570)));
        Assert.Equal(Duration.FromMinutes(-570), Scalars.ParseDuration("PT-9H-30M"));
        Assert.Equal(Duration.FromHours(26), Scalars.ParseDuration(Scalars.Str(Duration.FromHours(26))));
    }

    [Fact]
    public async Task RandomProjectsRoundTripThroughAFile()
    {
        using var temp = new TempFolder();
        var n = 0;
        await CommandGen.Session.SampleAsync(async session =>
        {
            var bus = new CommandBus(Japan());
            foreach (var op in session) bus.Execute(CommandGen.Make(bus.Document, op));
            var (project, assets) = FormatSupport.WithRealAssets(bus.Document);
            var path = temp.File($"p{Interlocked.Increment(ref n)}.jourfin");
            var saved = await ProjectFile.SaveAsync(project, path, new SaveOptions { Assets = assets, Now = Now });
            var opened = await ProjectFile.OpenAsync(path);
            File.Delete(path);
            return opened.Document == saved.Document;
        }, iter: 200, threads: 1);
    }

    [Fact]
    public async Task AnOlderMinorVersionIsMigratedInMemoryAndWrittenOnlyOnSave()
    {
        using var temp = new TempFolder();
        var path = temp.File("old.jourfin");
        FormatSupport.Pack(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), path);
        var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        var migrations = new Migrations(new FormatVersion(1, 2), [.. Migrations.Default.Steps, new AddsLanguageNote()]);

        var opened = ProjectFile.Open(path, migrations, TestContext.Current.CancellationToken);
        Assert.Equal(new FormatVersion(1, 2), opened.Origin.Version);
        Assert.Equal("migrated", Assert.Single(opened.Document.Extensions.Unknown).Key);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void MigrationsMustConnectAndNewerMajorVersionsAreRefused()
    {
        using var temp = new TempFolder();
        var path = temp.File("x.jourfin");
        FormatSupport.Pack(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), path);
        var gap = new Migrations(new FormatVersion(1, 3), [new AddsLanguageNote()]);
        Assert.Equal(FormatCodes.NoMigration, Assert.Throws<ProjectFileException>(() => ProjectFile.Open(path, gap, default)).Diagnostic.Code);
        var older = new Migrations(new FormatVersion(0, 9), []);
        var e = Assert.Throws<ProjectFileException>(() => ProjectFile.Open(path, older, default));
        Assert.Equal(FormatCodes.NewerMajor, e.Diagnostic.Code);
        Assert.Equal(["jourfin/1.1", "jourfin/0.9"], e.Diagnostic.Arguments);
    }

    [Fact]
    public async Task ANewerMinorVersionOpensAndKeepsItsVersionWhenSaved()
    {
        using var temp = new TempFolder();
        var source = temp.File("src");
        Directory.CreateDirectory(source);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(source, Path.GetRelativePath(Path.Combine(FormatSupport.Root, "tests/fixtures/minimal"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        var manifest = Path.Combine(source, "jourfin.yaml");
        await File.WriteAllTextAsync(manifest, (await File.ReadAllTextAsync(manifest, TestContext.Current.CancellationToken))
            .Replace("format: jourfin/1.1", "format: jourfin/1.4", StringComparison.Ordinal) + "features: [stickers]\n", TestContext.Current.CancellationToken);
        var path = temp.File("newer.jourfin");
        FormatSupport.Pack(source, path);
        var opened = await ProjectFile.OpenAsync(path, TestContext.Current.CancellationToken);
        Assert.True(opened.ReadOnly);
        Assert.Equal(FormatCodes.UnknownFeature, Assert.Single(opened.Diagnostics).Code);
        var saved = await ProjectFile.SaveAsync(opened.Document, temp.File("copy.jourfin"), new SaveOptions { Origin = opened.Origin }, TestContext.Current.CancellationToken);
        Assert.Equal("jourfin/1.4", saved.Document.Manifest.Format);
    }

    [Fact]
    public void ALockKeepsASecondWriterOutUntilReleased()
    {
        using var temp = new TempFolder();
        var path = temp.File("japan.jourfin");
        var (first, _, _) = ProjectLock.TryAcquire(path, Now);
        Assert.NotNull(first);
        var (second, heldBy, stale) = ProjectLock.TryAcquire(path, Now, takeOverStale: true);
        Assert.Null(second);
        Assert.Equal(Environment.ProcessId, heldBy!.ProcessId);
        Assert.False(stale);
        first!.Dispose();
        Assert.False(File.Exists(ProjectLock.PathOf(path)));
        using var third = ProjectLock.TryAcquire(path, Now).Lock;
        Assert.NotNull(third);
    }

    [Fact]
    public void AStaleLockOfAGoneProcessIsTakenOverOnlyWhenAsked()
    {
        using var temp = new TempFolder();
        var path = temp.File("japan.jourfin");
        var old = Now - Duration.FromDays(2);
        File.WriteAllText(ProjectLock.PathOf(path), $$"""{"Pid":{{int.MaxValue - 7}},"Host":"{{Environment.MachineName}}","Since":{{old.ToUnixTimeMilliseconds()}}}""");
        var (refused, heldBy, stale) = ProjectLock.TryAcquire(path, Now);
        Assert.Null(refused);
        Assert.True(stale);
        Assert.Equal(old, heldBy!.Since);
        using var taken = ProjectLock.TryAcquire(path, Now, takeOverStale: true).Lock;
        Assert.NotNull(taken);
        Assert.Equal(Environment.ProcessId, ProjectLock.Read(ProjectLock.PathOf(path))!.ProcessId);
    }

    [Fact]
    public void TheCommittedSamplesMatchTheirSources()
    {
        using var temp = new TempFolder();
        foreach (var name in new[] { "minimal", "unknown-extensions", "every-template" })
        {
            var packed = temp.File($"{name}.jourfin");
            FormatSupport.Pack(Path.Combine(FormatSupport.Root, "tests/fixtures", name), packed);
            var committed = Path.Combine(FormatSupport.Root, "samples", $"{name}.jourfin");
            if (Environment.GetEnvironmentVariable("JOURFIN_UPDATE_SAMPLES") == "1") File.Copy(packed, committed, overwrite: true);
            var expected = FormatSupport.Entries(packed);
            var actual = FormatSupport.Entries(committed);
            Assert.Equal(expected.Keys, actual.Keys);
            Assert.All(expected, e => Assert.True(e.Value.AsSpan().SequenceEqual(actual[e.Key]), $"{name}: {e.Key} differs; run the tests with JOURFIN_UPDATE_SAMPLES=1"));
        }
    }

    [Fact]
    public async Task TheCommittedSamplesValidate()
    {
        foreach (var name in new[] { "minimal", "unknown-extensions", "every-template" })
        {
            var found = await ProjectFile.ValidateAsync(Path.Combine(FormatSupport.Root, "samples", $"{name}.jourfin"), TestContext.Current.CancellationToken);
            Assert.Empty(found);
        }
    }

    [Fact]
    public void EveryFormatCodeHasAStringInBothLanguages()
    {
        foreach (var language in new[] { "en", "de" })
        {
            using var stream = System.Reflection.Assembly.Load("Jourfin.UI").GetManifestResourceStream($"Jourfin.UI.Strings.{language}.json")!;
            var strings = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
            Assert.All(FormatCodes.All, code => Assert.True(strings.ContainsKey(FormatCodes.Key(code)), $"{language}: {FormatCodes.Key(code)}"));
        }
    }

    [Fact]
    public async Task AVeryLargeAssetIsStreamedNotLoaded()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("JOURFIN_LARGE_TESTS") == "1", "Needs 4 GB of free disk; set JOURFIN_LARGE_TESTS=1 to run.");
        using var temp = new TempFolder();
        const long size = 2L * 1024 * 1024 * 1024 + 17;
        var hash = ContentHash.Sha256(Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(new PatternStream(size), TestContext.Current.CancellationToken)));
        var item = Japan().Library[0] with { Hash = hash, Kind = MediaKind.Video, Motion = null };
        var project = Japan() with { Library = [item], Storyboard = Storyboard.Empty, Productions = [] };
        var before = GC.GetTotalAllocatedBytes();
        await ProjectFile.SaveAsync(project, temp.File("big.jourfin"), new SaveOptions { Assets = new OneAsset(hash, size) }, TestContext.Current.CancellationToken);
        Assert.True(GC.GetTotalAllocatedBytes() - before < 512L * 1024 * 1024, "The asset was buffered in memory.");
        Assert.Empty(await ProjectFile.ValidateAsync(temp.File("big.jourfin"), TestContext.Current.CancellationToken));
    }

    private sealed class AddsLanguageNote : IMigration
    {
        public FormatVersion From => new(1, 1);

        public FormatVersion To => new(1, 2);

        public void Apply(IDictionary<string, UnknownMapping> documents)
        {
            var project = documents[Layout.Project];
            documents[Layout.Project] = project with { Fields = project.Fields.Add(new UnknownField("migrated", new UnknownScalar("1.1"))) };
        }
    }

    private sealed class OneAsset(ContentHash hash, long size) : IAssetProvider
    {
        public Stream? Open(ContentHash h) => h == hash ? new PatternStream(size) : null;
    }

    private sealed class PatternStream(long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => _position = value; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => _position = origin == SeekOrigin.Begin ? offset : origin == SeekOrigin.Current ? _position + offset : length + offset;
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - _position);
            for (var i = 0; i < n; i++) buffer[offset + i] = (byte)((_position + i) * 31 % 251);
            _position += n;
            return n;
        }
    }
}
