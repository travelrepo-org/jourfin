using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format.Documents;
using Jourfin.Format.Yaml;
using NodaTime;

namespace Jourfin.Format.Container;

/// <summary>A problem that stops a file from being opened or saved, with its diagnostic.</summary>
/// <param name="diagnostic">What is wrong.</param>
public sealed class ProjectFileException(Diagnostic diagnostic) : Exception($"{diagnostic.Code}: {string.Join(", ", diagnostic.Arguments)}")
{
    /// <summary>What is wrong.</summary>
    public Diagnostic Diagnostic { get; } = diagnostic;
}

/// <summary>
/// What was read from a file, kept for the next save of the same project: the version, and each document's
/// bytes with the part of the model they hold. A document whose part is unchanged is written back with its
/// exact bytes, so a save does not churn documents nobody touched.
/// </summary>
public sealed class ProjectOrigin
{
    internal ProjectOrigin(string path, FormatVersion version, IReadOnlyDictionary<string, (byte[] Bytes, object Section)> documents)
    {
        Path = path;
        Version = version;
        Documents = documents;
    }

    /// <summary>The file it was read from or saved to.</summary>
    public string Path { get; }

    /// <summary>The format version of that file.</summary>
    public FormatVersion Version { get; }

    internal IReadOnlyDictionary<string, (byte[] Bytes, object Section)> Documents { get; }
}

/// <summary>A project as opened.</summary>
/// <param name="Document">The project.</param>
/// <param name="Origin">What the next save compares with.</param>
/// <param name="ReadOnly">Whether the file needs a newer Jourfin to be edited without loss.</param>
/// <param name="Diagnostics">Warnings found while reading, such as unknown features.</param>
public sealed record OpenedProject(Project Document, ProjectOrigin Origin, bool ReadOnly, ValueList<Diagnostic> Diagnostics);

/// <summary>Bytes for assets the file does not hold yet, such as a photo just added.</summary>
public interface IAssetProvider
{
    /// <summary>Opens the bytes of a hash, or returns null when this provider does not have them.</summary>
    /// <param name="hash">The hash.</param>
    Stream? Open(ContentHash hash);
}

/// <summary>How to save.</summary>
public sealed record SaveOptions
{
    /// <summary>What the project was opened from; its assets and unknown entries are carried over.</summary>
    public ProjectOrigin? Origin { get; init; }

    /// <summary>Where to get assets the origin does not have.</summary>
    public IAssetProvider? Assets { get; init; }

    /// <summary>The time written as the manifest's <c>modified</c>.</summary>
    public Instant? Now { get; init; }

    /// <summary>Progress from 0 to 1 by bytes written.</summary>
    public IProgress<double>? Progress { get; init; }

    /// <summary>For tests: wraps the stream the new archive is written to.</summary>
    internal Func<Stream, Stream>? WrapOutput { get; init; }
}

/// <summary>A project as saved.</summary>
/// <param name="Document">The project with its new <c>modified</c> time.</param>
/// <param name="Origin">What the next save compares with.</param>
public sealed record SavedProject(Project Document, ProjectOrigin Origin);

/// <summary>Manifest data and counts, read without loading any asset.</summary>
/// <param name="Id">The project's id.</param>
/// <param name="Title">Its name.</param>
/// <param name="Format">The format version.</param>
/// <param name="CreatedWith">The creating application.</param>
/// <param name="Created">When it was created.</param>
/// <param name="Modified">When it was last saved.</param>
/// <param name="Mode">Portable or linked.</param>
/// <param name="Trips">The linked trips' folders.</param>
/// <param name="Outputs">Productions per kind.</param>
/// <param name="Photos">Photos in the library.</param>
/// <param name="Videos">Videos in the library.</param>
/// <param name="Tracks">GPS tracks.</param>
/// <param name="Chapters">Storyboard chapters.</param>
/// <param name="Assets">Asset entries.</param>
/// <param name="Size">The file's size in bytes.</param>
public sealed record ProjectInfo(
    Guid Id, string Title, string Format, string CreatedWith, Instant Created, Instant Modified, StorageMode Mode,
    ValueList<string> Trips, IReadOnlyDictionary<string, int> Outputs, int Photos, int Videos, int Tracks, int Chapters, int Assets, long Size);

/// <summary>
/// Opens, saves, validates and describes <c>.jourfin</c> files (PROJECT_FORMAT.md). Saving is atomic: the new
/// archive is written beside the target and renamed over it, so a failed save leaves the previous file.
/// </summary>
public static class ProjectFile
{
    private static readonly DateTimeOffset EntryTime = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Opens a project.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Stops the read.</param>
    /// <exception cref="ProjectFileException">The file is missing, not a Jourfin project, damaged or too new.</exception>
    public static Task<OpenedProject> OpenAsync(string path, CancellationToken cancellation = default) =>
        Task.Run(() => Open(path, Migrations.Default, cancellation), cancellation);

    internal static OpenedProject Open(string path, Migrations migrations, CancellationToken cancellation)
    {
        using var archive = OpenArchive(path);
        var (version, docs, raw) = ReadDocuments(archive, migrations, cancellation);
        var diagnostics = new List<Diagnostic>();
        var project = Read(docs, path) with { Templates = ReadTemplates(archive, path) };
        var unknownFeatures = project.Manifest.Features.Where(f => !KnownFeatures.Contains(f)).ToList();
        if (unknownFeatures.Count > 0) diagnostics.Add(Diagnostic.Warning(FormatCodes.UnknownFeature, project.Id.Value, FormatCodes.Key(FormatCodes.UnknownFeature), string.Join(", ", unknownFeatures)));
        var origin = new ProjectOrigin(path, version, raw is null ? new Dictionary<string, (byte[], object)>() : Sections(project, raw));
        return new OpenedProject(project, origin, unknownFeatures.Count > 0, diagnostics.ToValueList());
    }

    /// <summary>
    /// Opens the bytes of an asset stored in the file, such as a photo of a portable project, or returns null when
    /// the file does not hold it. The stream reads the archive entry; dispose it to close the file.
    /// </summary>
    /// <param name="path">The project file.</param>
    /// <param name="hash">The asset's hash.</param>
    public static Stream? OpenAsset(string path, ContentHash hash)
    {
        var archive = OpenArchive(path);
        if (archive.GetEntry(Layout.Asset(hash)) is not { } entry)
        {
            archive.Dispose();
            return null;
        }
        return new OwningStream(entry.Open(), archive);
    }

    /// <summary>A stream that closes its archive with it.</summary>
    private sealed class OwningStream(Stream inner, IDisposable owner) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                owner.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>Features this version understands; a file listing another opens read-only.</summary>
    public static IReadOnlySet<string> KnownFeatures { get; } = new HashSet<string>([Feature.Tracks], StringComparer.Ordinal);

    /// <summary>The features this version writes.</summary>
    public static class Feature
    {
        /// <summary>Tracks as recipes of parts (format 1.1); a version that does not know them must not write over them.</summary>
        public const string Tracks = "tracks";
    }

    /// <summary>Saves a project atomically.</summary>
    /// <param name="project">The project.</param>
    /// <param name="path">The target file; it may be the file the project was opened from.</param>
    /// <param name="options">Origin, assets, time and progress.</param>
    /// <param name="cancellation">Stops the save; the previous file stays.</param>
    /// <exception cref="ProjectFileException">An asset is missing or does not match its hash.</exception>
    public static Task<SavedProject> SaveAsync(Project project, string path, SaveOptions? options = null, CancellationToken cancellation = default) =>
        Task.Run(() => Save(project, path, options ?? new SaveOptions(), cancellation), cancellation);

    /// <summary>Validates a file: container, manifest, schemas, then the meaning of the documents.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Stops the check.</param>
    public static Task<ValueList<Diagnostic>> ValidateAsync(string path, CancellationToken cancellation = default) =>
        Task.Run(() => Validate(path, Migrations.Default, cancellation), cancellation);

    /// <summary>Manifest data and counts, without loading assets.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellation">Stops the read.</param>
    /// <exception cref="ProjectFileException">The file is missing, not a Jourfin project, damaged or too new.</exception>
    public static Task<ProjectInfo> InfoAsync(string path, CancellationToken cancellation = default) => Task.Run(() =>
    {
        using var archive = OpenArchive(path);
        var (version, docs, _) = ReadDocuments(archive, Migrations.Default, cancellation);
        var p = Read(docs, path);
        return new ProjectInfo(p.Id.Value, p.Title, p.Manifest.Format, p.Manifest.CreatedWith, p.Manifest.Created, p.Manifest.Modified, p.Mode,
            p.Trips.Select(t => t.Path).ToValueList(),
            p.Productions.GroupBy(x => x.Kind.Value).ToDictionary(g => g.Key, g => g.Count()),
            p.Library.Count(m => m.Kind == MediaKind.Photo), p.Library.Count(m => m.Kind == MediaKind.Video),
            p.Tracks.Count, p.Storyboard.Chapters.Count, archive.Entries.Count(e => Layout.AssetHash(e.FullName) is not null),
            new FileInfo(path).Length);
    }, cancellation);

    // ---- reading ----

    private static ZipArchive OpenArchive(string path)
    {
        if (!File.Exists(path)) throw Fail(FormatCodes.FileNotFound, path);
        ZipArchive archive;
        try
        {
            archive = ZipFile.OpenRead(path);
        }
        catch (InvalidDataException)
        {
            throw Fail(FormatCodes.NotZip, path);
        }
        var first = archive.Entries.FirstOrDefault();
        if (first?.FullName != Layout.MimeType || ReadText(first) != Layout.MediaType || first.CompressedLength != first.Length)
        {
            archive.Dispose();
            throw Fail(FormatCodes.NotJourfin, path);
        }
        if (archive.Entries.FirstOrDefault(e => !Layout.IsSafe(e.FullName)) is { } unsafeEntry)
        {
            archive.Dispose();
            throw Fail(FormatCodes.UnsafePath, unsafeEntry.FullName);
        }
        return archive;
    }

    /// <summary>All YAML documents as trees, migrated to the current version; the raw bytes when nothing was migrated.</summary>
    private static (FormatVersion Version, Dictionary<string, UnknownMapping> Docs, Dictionary<string, byte[]>? Raw) ReadDocuments(
        ZipArchive archive, Migrations migrations, CancellationToken cancellation)
    {
        var raw = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var docs = new Dictionary<string, UnknownMapping>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!IsDocument(entry.FullName)) continue;
            var bytes = ReadBytes(entry);
            raw[entry.FullName] = bytes;
            try
            {
                docs[entry.FullName] = YamlTree.Parse(Encoding.UTF8.GetString(bytes));
            }
            catch (ProjectFormatException e)
            {
                throw Fail(e.Code, entry.FullName, e.Message);
            }
        }
        if (!docs.TryGetValue(Layout.Manifest, out var manifest)) throw Fail(FormatCodes.NoManifest, Layout.Manifest);
        var text = manifest.Fields.FirstOrDefault(f => f.Key == "format")?.Value as UnknownScalar;
        var version = FormatVersion.Parse(text?.Value) ?? throw Fail(FormatCodes.BadVersion, text?.Value ?? "");
        if (version.Major > migrations.Current.Major) throw Fail(FormatCodes.NewerMajor, version.ToString(), migrations.Current.ToString());
        if (version < migrations.Current)
        {
            var path = migrations.Path(version) ?? throw Fail(FormatCodes.NoMigration, version.ToString(), migrations.Current.ToString());
            foreach (var step in path) step.Apply(docs);
            return (migrations.Current, docs, null);
        }
        return (version, docs, raw);
    }

    private static bool IsDocument(string name) =>
        name == Layout.Manifest || name.StartsWith("document/", StringComparison.Ordinal) && name.EndsWith(".yaml", StringComparison.Ordinal);

    private static Project Read(Dictionary<string, UnknownMapping> docs, string path)
    {
        try
        {
            var (manifest, id, title, mode) = Codec.ReadManifest(docs[Layout.Manifest]);
            var project = new Project { Id = id, Title = title, Mode = mode, Manifest = manifest };
            var outputs = new List<Guid>();
            if (docs.TryGetValue(Layout.Project, out var projectDoc)) (project, outputs) = Codec.ReadProject(projectDoc, project);
            if (docs.TryGetValue(Layout.Media, out var media))
            {
                var (items, extensions) = Codec.ReadLibrary(media);
                project = project with { Library = items, LibraryExtensions = extensions };
            }
            if (docs.TryGetValue(Layout.Storyboard, out var storyboard)) project = project with { Storyboard = Codec.ReadStoryboard(storyboard) };
            project = project with
            {
                Recordings = docs.Where(d => IsIn(d.Key, Layout.Recordings)).Select(d => Codec.ReadRecording(d.Value, d.Key)).OrderBy(r => r.Id).ToValueList(),
                TripSnapshots = docs.Where(d => IsIn(d.Key, Layout.Trips)).Select(d => Codec.ReadTripSnapshot(d.Value, d.Key)).OrderBy(t => t.Id.Value).ToValueList(),
                Tracks = docs.Where(d => IsIn(d.Key, Layout.Tracks)).Select(d => Codec.ReadTrack(d.Value, d.Key)).OrderBy(t => t.Id).ToValueList(),
                Productions = docs.Where(d => IsIn(d.Key, Layout.Productions)).Select(d => Codec.ReadProduction(d.Value, d.Key))
                    .OrderBy(x => outputs.IndexOf(x.Id.Value) is var i and >= 0 ? i : int.MaxValue).ThenBy(x => x.Id).ToValueList(),
            };
            return project;
        }
        catch (ProjectFormatException e)
        {
            throw Fail(e.Code, path, e.Message);
        }
    }

    /// <summary>
    /// The embedded template packages: every entry under <c>templates/&lt;id&gt;/</c>, read as UTF-8 text, grouped by id. They are
    /// kept as they are; one Jourfin cannot read (another tool's) is simply not used.
    /// </summary>
    private static ValueList<EmbeddedTemplate> ReadTemplates(ZipArchive archive, string path)
    {
        var groups = archive.Entries
            .Where(e => e.FullName.StartsWith(Layout.Templates, StringComparison.Ordinal) && !e.FullName.EndsWith('/') && e.FullName.IndexOf('/', Layout.Templates.Length) > Layout.Templates.Length)
            .GroupBy(e => e.FullName[Layout.Templates.Length..e.FullName.IndexOf('/', Layout.Templates.Length)], StringComparer.Ordinal);
        var result = new List<EmbeddedTemplate>();
        foreach (var group in groups.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var prefix = Layout.Templates + group.Key + "/";
            var files = group.Select(e => new TemplateFile(e.FullName[prefix.Length..], Encoding.UTF8.GetString(ReadBytes(e))))
                .OrderBy(f => f.Path == "template.yaml" ? 0 : 1).ThenBy(f => f.Path, StringComparer.Ordinal).ToValueList();
            result.Add(new EmbeddedTemplate(group.Key, files));
        }
        return result.ToValueList();
    }

    private static bool IsIn(string name, string folder) =>
        name.StartsWith(folder, StringComparison.Ordinal) && name.IndexOf('/', folder.Length) < 0;

    // ---- writing ----

    private static Dictionary<string, (byte[], object)> Sections(Project project, Dictionary<string, byte[]> raw)
    {
        var sections = new Dictionary<string, (byte[], object)>(StringComparer.Ordinal);
        foreach (var (name, section) in SectionsOf(project))
        {
            if (raw.TryGetValue(name, out var bytes)) sections[name] = (bytes, section);
        }
        return sections;
    }

    /// <summary>Each document's part of the model, which decides whether the document changed.</summary>
    private static IEnumerable<(string Name, object Section)> SectionsOf(Project p)
    {
        yield return (Layout.Project, new ProjectSection(p.Id, p.Title, p.Language, p.Trips, p.Sources, p.Clocks, p.Themes, p.Fonts, p.Privacy, p.Extensions, p.Productions.Select(x => x.Id).ToValueList(), p.DeclinedTracks));
        yield return (Layout.Media, new LibrarySection(p.Library, p.LibraryExtensions));
        yield return (Layout.Storyboard, p.Storyboard);
        foreach (var trip in p.TripSnapshots) yield return (Layout.Trip(trip.Id), trip);
        foreach (var recording in p.Recordings) yield return (Layout.Recording(recording.Id), recording);
        foreach (var track in p.Tracks) yield return (Layout.Track(track.Id), track);
        foreach (var production in p.Productions) yield return (Layout.Production(production.Id), production);
    }

    private sealed record ProjectSection(Id<Project> Id, string Title, string Language, ValueList<TripLink> Trips, ValueList<MediaSource> Sources,
        ValueList<ClockOffset> Clocks, ValueList<Theme> Themes, ValueList<FontFile> Fonts, PrivacySettings Privacy, Extensions Extensions, ValueList<Id<Production>> Outputs, ValueList<string> DeclinedTracks);

    private sealed record LibrarySection(ValueList<MediaItem> Library, Extensions Extensions);

    private static byte[] Render(string name, Project p)
    {
        var tree = name switch
        {
            Layout.Manifest => Codec.WriteManifest(p),
            Layout.Project => Codec.WriteProject(p),
            Layout.Media => Codec.WriteLibrary(p),
            Layout.Storyboard => Codec.WriteStoryboard(p.Storyboard),
            _ when IsIn(name, Layout.Recordings) => Codec.WriteRecording(p.Recordings.First(r => Layout.Recording(r.Id) == name)),
            _ when IsIn(name, Layout.Trips) => Codec.WriteTripSnapshot(p.TripSnapshots.First(t => Layout.Trip(t.Id) == name)),
            _ when IsIn(name, Layout.Tracks) => Codec.WriteTrack(p.Tracks.First(t => Layout.Track(t.Id) == name)),
            _ => Codec.WriteProduction(p.Productions.First(x => Layout.Production(x.Id) == name)),
        };
        return Encoding.UTF8.GetBytes(YamlTree.Write(tree));
    }

    private static SavedProject Save(Project project, string path, SaveOptions options, CancellationToken cancellation)
    {
        var now = options.Now ?? SystemClock.Instance.GetCurrentInstant();
        var origin = options.Origin;
        var version = origin is { } o && o.Version > FormatVersion.Current && o.Version.Major == FormatVersion.Current.Major ? o.Version : FormatVersion.Current;
        // Track recipes are a feature: Jourfin 0.1 opens a file that uses them read-only and says why.
        var features = project.Manifest.Features.Where(f => f != Feature.Tracks).Concat(project.Tracks.Count > 0 ? [Feature.Tracks] : []).ToValueList();
        project = project with { Manifest = project.Manifest with { Modified = now, Format = version.ToString(), Features = features } };

        var documents = new List<(string Name, byte[] Bytes)> { (Layout.Manifest, Render(Layout.Manifest, project)) };
        var sections = new Dictionary<string, (byte[], object)>(StringComparer.Ordinal);
        foreach (var (name, section) in SectionsOf(project))
        {
            var bytes = origin?.Documents.TryGetValue(name, out var before) == true && Equals(before.Section, section) ? before.Bytes : Render(name, project);
            documents.Add((name, bytes));
            sections[name] = (bytes, section);
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temp = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.saving");
        ZipArchive? source = null;
        try
        {
            source = origin is not null && File.Exists(origin.Path) ? ZipFile.OpenRead(origin.Path) : null;
            var mentioned = string.Join("\n", documents.Select(d => Encoding.UTF8.GetString(d.Bytes))
                .Concat(UnknownDocuments(source, documents).Select(e => Encoding.UTF8.GetString(ReadBytes(e)))));
            var assets = PlanAssets(project, source, mentioned, options.Assets);
            var total = Math.Max(1, assets.Sum(a => a.Length) + documents.Sum(d => d.Bytes.Length));
            long written = 0;

            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                var output = options.WrapOutput?.Invoke(file) ?? file;
                using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8))
                {
                    WriteEntry(archive, Layout.MimeType, CompressionLevel.NoCompression, Encoding.ASCII.GetBytes(Layout.MediaType));
                    foreach (var (name, bytes) in documents)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        WriteEntry(archive, name, CompressionLevel.Optimal, bytes);
                        written += bytes.Length;
                        options.Progress?.Report((double)written / total);
                    }
                    foreach (var template in project.Templates)
                    {
                        foreach (var part in template.Files)
                        {
                            var bytes = Encoding.UTF8.GetBytes(part.Text);
                            WriteEntry(archive, Layout.Templates + template.Id + "/" + part.Path, CompressionLevel.Optimal, bytes);
                            written += bytes.Length;
                        }
                    }
                    foreach (var entry in UnknownDocuments(source, documents).Concat(UnknownEntries(source)))
                    {
                        using var input = entry.Open();
                        Copy(archive, entry.FullName, entry.CompressedLength == entry.Length ? CompressionLevel.NoCompression : CompressionLevel.Optimal, input, null, cancellation);
                    }
                    foreach (var asset in assets)
                    {
                        using var input = asset.Open();
                        Copy(archive, Layout.Asset(asset.Hash), CompressionLevel.NoCompression, input, asset.Hash, cancellation);
                        written += asset.Length;
                        options.Progress?.Report((double)written / total);
                    }
                }
                output.Flush();
                file.Flush(flushToDisk: true);
            }
            source?.Dispose();
            source = null;
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            source?.Dispose();
            TryDelete(temp);
            throw;
        }
        var saved = new ProjectOrigin(path, version, sections);
        return new SavedProject(project, saved);
    }

    private static IEnumerable<ZipArchiveEntry> UnknownDocuments(ZipArchive? source, List<(string Name, byte[] Bytes)> written) =>
        source is null ? [] : source.Entries.Where(e => IsDocument(e.FullName) && written.All(d => d.Name != e.FullName) && !IsIn(e.FullName, Layout.Trips) && !IsIn(e.FullName, Layout.Recordings) && !IsIn(e.FullName, Layout.Tracks) && !IsIn(e.FullName, Layout.Productions) && !IsKnownDocument(e.FullName));

    private static bool IsKnownDocument(string name) => name is Layout.Manifest or Layout.Project or Layout.Media or Layout.Storyboard;

    /// <summary>Entries this version does not write and does not know, such as a tool's files: copied as they are.</summary>
    private static IEnumerable<ZipArchiveEntry> UnknownEntries(ZipArchive? source) =>
        source is null ? [] : source.Entries.Where(e => e.FullName != Layout.MimeType && !IsDocument(e.FullName)
            && !e.FullName.StartsWith(Layout.Assets, StringComparison.Ordinal) && !e.FullName.StartsWith(Layout.Cache, StringComparison.Ordinal)
            && !e.FullName.StartsWith(Layout.Templates, StringComparison.Ordinal));

    private sealed record PlannedAsset(ContentHash Hash, long Length, Func<Stream> Open);

    /// <summary>
    /// The assets of the new file: every one the model requires (originals of items stored in the file,
    /// motion clips, track originals, fonts) and every other one some document mentions by its hash, so data
    /// of a newer version keeps its assets. Others are dropped.
    /// </summary>
    private static List<PlannedAsset> PlanAssets(Project project, ZipArchive? source, string mentioned, IAssetProvider? provider)
    {
        var required = project.Library.Where(m => m.Stored == StoredForm.Original).Select(m => m.Hash)
            .Concat(project.Library.Where(m => m.Stored == StoredForm.Original && m.Motion is not null).Select(m => m.Motion!.Hash))
            .Concat(project.Recordings.Where(r => r.Original is not null).Select(r => r.Original!))
            .Concat(project.Fonts.Select(f => f.File))
            .Distinct().ToList();
        var existing = new Dictionary<ContentHash, ZipArchiveEntry>();
        foreach (var entry in source?.Entries ?? [])
        {
            if (Layout.AssetHash(entry.FullName) is { } hash) existing[hash] = entry;
        }
        var planned = new Dictionary<ContentHash, PlannedAsset>();
        foreach (var hash in required)
        {
            if (existing.TryGetValue(hash, out var entry))
            {
                planned[hash] = new PlannedAsset(hash, entry.Length, entry.Open);
                continue;
            }
            using var probe = provider?.Open(hash) ?? throw Fail(FormatCodes.AssetMissing, hash.Value);
            planned[hash] = new PlannedAsset(hash, probe.CanSeek ? probe.Length : 0, () => provider.Open(hash) ?? throw Fail(FormatCodes.AssetMissing, hash.Value));
        }
        foreach (var (hash, entry) in existing)
        {
            if (!planned.ContainsKey(hash) && mentioned.Contains(hash.Value, StringComparison.Ordinal)) planned[hash] = new PlannedAsset(hash, entry.Length, entry.Open);
        }
        return [.. planned.Values.OrderBy(a => a.Hash.Algorithm, StringComparer.Ordinal).ThenBy(a => a.Hash.Value, StringComparer.Ordinal)];
    }

    private static void WriteEntry(ZipArchive archive, string name, CompressionLevel level, byte[] bytes)
    {
        var entry = archive.CreateEntry(name, level);
        entry.LastWriteTime = EntryTime;
        using var stream = entry.Open();
        stream.Write(bytes);
    }

    private static void Copy(ZipArchive archive, string name, CompressionLevel level, Stream input, ContentHash? expected, CancellationToken cancellation)
    {
        var entry = archive.CreateEntry(name, level);
        entry.LastWriteTime = EntryTime;
        using var output = entry.Open();
        using var sha = expected is null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 20];
        int read;
        while ((read = input.Read(buffer)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            output.Write(buffer, 0, read);
            sha?.AppendData(buffer, 0, read);
        }
        if (expected is { Algorithm: "sha256" } && sha is not null && Convert.ToHexStringLower(sha.GetHashAndReset()) != expected.Value)
        {
            throw Fail(FormatCodes.AssetHashMismatch, expected.Value);
        }
    }

    private static byte[] ReadBytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static string ReadText(ZipArchiveEntry entry) => Encoding.UTF8.GetString(ReadBytes(entry));

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    internal static ProjectFileException Fail(string code, params string[] arguments) =>
        new(Diagnostic.Error(code, null, FormatCodes.Key(code), arguments));

    // ---- validation ----

    internal static ValueList<Diagnostic> Validate(string path, Migrations migrations, CancellationToken cancellation)
    {
        try
        {
            using var archive = OpenArchive(path);
            var (_, docs, _) = ReadDocuments(archive, migrations, cancellation);
            var templates = ReadTemplates(archive, path);
            var schemaProblems = Schemas.Validate(docs);
            if (schemaProblems.Any(d => d.Severity == Severity.Error)) return schemaProblems;
            var project = Read(docs, path) with { Templates = templates };
            var assets = archive.Entries.Select(e => Layout.AssetHash(e.FullName)).OfType<ContentHash>().ToHashSet();
            return [.. schemaProblems, .. Semantics.Check(project, assets, docs)];
        }
        catch (ProjectFileException e)
        {
            return [e.Diagnostic];
        }
    }
}
