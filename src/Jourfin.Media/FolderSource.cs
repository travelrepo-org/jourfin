using System.Runtime.CompilerServices;
using Jourfin.Core.Abstractions;
using Jourfin.Core.Model;
using Microsoft.Extensions.FileSystemGlobbing;
using NodaTime;

namespace Jourfin.Media;

/// <summary>
/// Photos and videos in a folder and its subfolders (docs/MEDIA_SOURCES.md §2). Lists by include and exclude
/// patterns (all photos and videos when there are none), never follows a link out of the root, and never writes.
/// </summary>
public sealed class FolderSource : IMediaSource
{
    /// <inheritdoc />
    public SourceKind Kind => SourceKind.Folder;

    /// <inheritdoc />
    public SourceCapabilities Capabilities => SourceCapabilities.ChangeDetection;

    /// <inheritdoc />
    public async IAsyncEnumerable<SourceEntry> ListAsync(MediaSource source, [EnumeratorCancellation] CancellationToken cancellation)
    {
        if (source.Root is not { } root || !Directory.Exists(root)) yield break;
        var full = Path.GetFullPath(root);
        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        if (source.Include.Count == 0) matcher.AddInclude("**/*");
        foreach (var pattern in source.Include)
        {
            if (pattern.StartsWith('!')) matcher.AddExclude(pattern[1..]);
            else matcher.AddInclude(pattern.Contains('/') ? pattern : "**/" + pattern);
        }
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        foreach (var path in Directory.EnumerateFiles(full, "*", options).Order(StringComparer.Ordinal))
        {
            cancellation.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(full, path).Replace('\\', '/');
            if (!MediaTypes.IsMedia(path) || !matcher.Match(relative).HasMatches) continue;
            var info = new FileInfo(path);
            if (info.LinkTarget is not null && !Path.GetFullPath(info.ResolveLinkTarget(true)!.FullName).StartsWith(full, StringComparison.Ordinal)) continue;
            yield return new SourceEntry(relative, info.Name, MediaTypes.Of(path)!.Value.Type, info.Length, Instant.FromDateTimeUtc(info.LastWriteTimeUtc));
            await Task.Yield();
        }
    }

    /// <inheritdoc />
    public Task<Stream> OpenAsync(MediaSource source, string sourceRef, CancellationToken cancellation)
    {
        var root = Path.GetFullPath(source.Root ?? throw new InvalidOperationException("The folder source has no root."));
        var path = Path.GetFullPath(Path.Combine(root, sourceRef));
        if (!path.StartsWith(root, StringComparison.Ordinal)) throw new UnauthorizedAccessException("Outside the folder.");
        return Task.FromResult<Stream>(File.OpenRead(path));
    }
}
