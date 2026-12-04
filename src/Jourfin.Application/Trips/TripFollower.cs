using Jourfin.Application.Projects;
using Jourfin.Core;
using Jourfin.Core.Model;

namespace Jourfin.Application.Trips;

/// <summary>How a linked trip stands, for the header chip and the Trips page.</summary>
public enum TripStatus
{
    /// <summary>The snapshot is the trip's latest version.</summary>
    UpToDate,

    /// <summary>The trip has a newer version that is not applied, because following is off.</summary>
    Changed,

    /// <summary>The trip has changes not yet in a version ("Use them now").</summary>
    Unsaved,

    /// <summary>The trip folder is not there; the project shows its snapshot.</summary>
    Missing,
}

/// <summary>A linked trip's state.</summary>
/// <param name="Status">How it stands.</param>
/// <param name="Unsaved">Whether the trip has changes not yet in a version, whatever the status.</param>
/// <param name="LastUpdate">What the last update by the follower changed, until the user looks.</param>
public sealed record TripState(TripStatus Status, bool Unsaved, TripChanges? LastUpdate);

/// <summary>
/// Follows linked trips while a project is open (jourfold-integration.md §4a): it watches each trip's
/// <c>.git/HEAD</c>, <c>refs/heads</c> and <c>packed-refs</c>, with a polling fallback for folders where file events do
/// not arrive, and applies a new version as one undoable "Updated from trip" step after a short debounce. It also
/// watches the trip's files, only to know that there are changes not in a version yet; it applies them only when
/// the trip follows every change. Nothing is ever written into a trip.
/// </summary>
public sealed class TripFollower : IDisposable
{
    private readonly ProjectWorkspace _workspace;
    private readonly TripLinks _links;
    private readonly Func<Func<Task>, Task> _dispatch;
    private readonly TimeSpan _debounce;
    private readonly TimeSpan _poll;
    private readonly Dictionary<Id<TripLink>, Watch> _watches = [];
    private readonly Dictionary<Id<TripLink>, TripState> _states = [];
    private readonly Lock _gate = new();
    private bool _disposed;

    /// <summary>Starts following the project's trips.</summary>
    /// <param name="workspace">The open project.</param>
    /// <param name="links">Links and updates trips.</param>
    /// <param name="dispatch">Runs document changes where the window wants them; directly by default.</param>
    /// <param name="debounce">How long to wait for a burst of file events to end; half a second by default.</param>
    /// <param name="poll">How often to look at the refs when file events do not come; a second by default.</param>
    public TripFollower(ProjectWorkspace workspace, TripLinks links, Func<Func<Task>, Task>? dispatch = null, TimeSpan? debounce = null, TimeSpan? poll = null)
    {
        _workspace = workspace;
        _links = links;
        _dispatch = dispatch ?? (work => work());
        _debounce = debounce ?? TimeSpan.FromMilliseconds(500);
        _poll = poll ?? TimeSpan.FromSeconds(1);
        _workspace.Changed += (_, _) => Sync();
        Sync();
    }

    /// <summary>Raised after a trip was updated or its state changed; on any thread.</summary>
    public event EventHandler<Id<TripLink>>? StateChanged;

    /// <summary>The state of a linked trip.</summary>
    /// <param name="id">The link.</param>
    public TripState State(Id<TripLink> id)
    {
        lock (_gate) return _states.TryGetValue(id, out var state) ? state : new TripState(TripStatus.UpToDate, false, null);
    }

    /// <summary>Forgets the last update's summary once the user saw it.</summary>
    /// <param name="id">The link.</param>
    public void Acknowledge(Id<TripLink> id)
    {
        lock (_gate)
        {
            if (_states.TryGetValue(id, out var state)) _states[id] = state with { LastUpdate = null };
        }
    }

    /// <summary>Looks at a trip now, as a file event would.</summary>
    /// <param name="id">The link.</param>
    public Task CheckAsync(Id<TripLink> id) => _watches.TryGetValue(id, out var watch) ? watch.CheckAsync() : Task.CompletedTask;

    private void Sync()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var trips = _workspace.Document.Trips.ToDictionary(t => t.Id);
            foreach (var gone in _watches.Keys.Where(id => !trips.ContainsKey(id)).ToList())
            {
                _watches[gone].Dispose();
                _watches.Remove(gone);
                _states.Remove(gone);
            }
            foreach (var (id, link) in trips)
            {
                if (_watches.TryGetValue(id, out var watch) && watch.Path == link.Path) continue;
                watch?.Dispose();
                _watches[id] = new Watch(this, id, link.Path);
            }
        }
    }

    private void SetState(Id<TripLink> id, TripState state)
    {
        bool changed;
        lock (_gate)
        {
            changed = !_states.TryGetValue(id, out var old) || old != state;
            _states[id] = state;
        }
        if (changed) StateChanged?.Invoke(this, id);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var watch in _watches.Values) watch.Dispose();
            _watches.Clear();
        }
    }

    private sealed class Watch : IDisposable
    {
        private readonly TripFollower _owner;
        private readonly Id<TripLink> _id;
        private readonly List<FileSystemWatcher> _watchers = [];
        private readonly Timer _debounce;
        private readonly Timer _poll;
        private readonly SemaphoreSlim _checking = new(1, 1);
        private readonly CancellationTokenSource _stop = new();
        private string _fingerprint = "";
        private bool _filesChanged;

        public Watch(TripFollower owner, Id<TripLink> id, string path)
        {
            _owner = owner;
            _id = id;
            Path = path;
            _debounce = new Timer(_ => _ = CheckAsync(wait: false));
            _poll = new Timer(_ => Poll(), null, owner._poll, owner._poll);
            _fingerprint = Fingerprint();
            TryWatch(System.IO.Path.Combine(path, ".git"), refs: true);
            TryWatch(path, refs: false);
            _ = CheckAsync(wait: false);
        }

        public string Path { get; }

        private void TryWatch(string folder, bool refs)
        {
            try
            {
                if (!Directory.Exists(folder)) return;
                var watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.DirectoryName };
                void OnEvent(object? _, FileSystemEventArgs e)
                {
                    var name = System.IO.Path.GetRelativePath(folder, e.FullPath).Replace('\\', '/');
                    if (refs ? name is "HEAD" or "packed-refs" || name.StartsWith("refs/heads", StringComparison.Ordinal) : !name.StartsWith(".git", StringComparison.Ordinal))
                    {
                        if (!refs) _filesChanged = true;
                        Later();
                    }
                }
                watcher.Changed += OnEvent;
                watcher.Created += OnEvent;
                watcher.Deleted += OnEvent;
                watcher.Renamed += OnEvent;
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // The poll still sees new versions.
            }
        }

        private void Later()
        {
            try { _debounce.Change(_owner._debounce, Timeout.InfiniteTimeSpan); }
            catch (ObjectDisposedException) { }
        }

        private void Poll()
        {
            var now = Fingerprint();
            if (now == _fingerprint) return;
            _fingerprint = now;
            Later();
        }

        /// <summary>The refs' sizes and times: cheap to read, and it changes with every new version.</summary>
        private string Fingerprint()
        {
            try
            {
                var git = System.IO.Path.Combine(Path, ".git");
                if (!Directory.Exists(git)) return Directory.Exists(Path) ? "no-git" : "missing";
                var heads = System.IO.Path.Combine(git, "refs", "heads");
                var files = new[] { System.IO.Path.Combine(git, "HEAD"), System.IO.Path.Combine(git, "packed-refs") }
                    .Concat(Directory.Exists(heads) ? Directory.EnumerateFiles(heads, "*", SearchOption.AllDirectories) : []);
                return string.Join("|", files.Where(File.Exists).Select(f => new FileInfo(f)).Select(f => $"{f.FullName}:{f.Length}:{f.LastWriteTimeUtc.Ticks}"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return "unreadable";
            }
        }

        /// <summary>Looks at the trip. A timer does not wait for a check already running and looks again later; a caller does.</summary>
        public async Task CheckAsync(bool wait = true)
        {
            if (!wait && !await _checking.WaitAsync(0)) { Later(); return; }
            if (wait)
            {
                try { await _checking.WaitAsync(_stop.Token); }
                catch (OperationCanceledException) { return; }
            }
            try
            {
                var token = _stop.Token;
                var link = _owner._workspace.Document.Trips.FirstOrDefault(t => t.Id == _id);
                if (link is null || token.IsCancellationRequested) return;
                if (!Jourfin.Trip.TripReader.IsTrip(Path))
                {
                    _owner.SetState(_id, new TripState(TripStatus.Missing, false, null));
                    return;
                }
                var reader = _owner._links.Reader;
                var head = await reader.HeadAsync(Path, token);
                var unsaved = await reader.HasUnsavedChangesAsync(Path, token);
                var filesChanged = _filesChanged;
                _filesChanged = false;
                var newVersion = head != link.Commit || link.Unsaved && head is not null && !unsaved;
                TripChanges? applied = _owner.State(_id).LastUpdate;
                var status = TripStatus.UpToDate;
                switch (link.Follow)
                {
                    case TripFollow.Versions when newVersion:
                    case TripFollow.Changes when newVersion || unsaved && (filesChanged || !link.Unsaved):
                        TripUpdate? update = null;
                        await _owner._dispatch(async () => update = await _owner._links.UpdateAsync(_id, unsaved: link.Follow == TripFollow.Changes && unsaved, token));
                        if (update is { Applied: true, Changes.Any: true }) applied = update.Changes;
                        break;
                    case TripFollow.Off when newVersion:
                        status = TripStatus.Changed;
                        break;
                }
                if (status == TripStatus.UpToDate && unsaved && link.Follow != TripFollow.Changes) status = TripStatus.Unsaved;
                _owner.SetState(_id, new TripState(status, unsaved, applied));
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or TravelRepo.Core.DomainException or InvalidOperationException)
            {
                // A trip in the middle of being written; the next event or poll looks again.
                Later();
            }
            finally
            {
                _checking.Release();
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            foreach (var watcher in _watchers) watcher.Dispose();
            _debounce.Dispose();
            _poll.Dispose();
        }
    }
}
