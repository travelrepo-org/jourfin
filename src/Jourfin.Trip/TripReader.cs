using System.Text.Json.Nodes;
using Jourfin.Core;
using Jourfin.Core.Model;
using NodaTime;
using TravelRepo.Core;
using TravelRepo.Git;
using TravelRepo.Repository;
using Model = Jourfin.Core.Model;

namespace Jourfin.Trip;

/// <summary>Where a snapshot came from: the version and variant of the trip, and whether it holds unsaved changes.</summary>
/// <param name="Snapshot">The snapshot.</param>
/// <param name="Commit">The commit it was read at, or null for a trip that has no version yet.</param>
/// <param name="Variant">The Git branch, shown to users as the variant; null on a detached head.</param>
/// <param name="Remote">The address of <c>origin</c> without any user name or password, when the trip has one.</param>
/// <param name="Unsaved">Whether the snapshot was read from changes not yet in a version.</param>
/// <param name="Attachments">The bytes of the attachments the caller asked for, with the item each is attached to (null for the trip itself).</param>
public sealed record TripRead(Model.TripSnapshot Snapshot, string? Commit, string? Variant, string? Remote, bool Unsaved, IReadOnlyList<(Guid? Item, TripFile File, byte[] Bytes)> Attachments);

/// <summary>
/// Reads a local TravelRepo trip through TravelRepo's public libraries and maps it to a Jourfin
/// <see cref="Model.TripSnapshot"/> (PROJECT_FORMAT §3.4). Read-only: it never writes into the trip.
/// </summary>
/// <param name="backend">The Git backend; the real Git command line by default.</param>
public sealed class TripReader(IGitBackend? backend = null)
{
    private readonly IGitBackend _backend = backend ?? new GitCliBackend();

    /// <summary>Whether a folder holds a TravelRepo trip.</summary>
    /// <param name="folder">The folder.</param>
    public static bool IsTrip(string folder) => File.Exists(Path.Combine(folder, "travel.yaml"));

    /// <summary>The commit the trip's current variant points at, or null when it has none or the folder is no trip.</summary>
    /// <param name="folder">The trip folder.</param>
    /// <param name="cancellation">Cancels the read.</param>
    public async Task<string?> HeadAsync(string folder, CancellationToken cancellation = default)
    {
        if (!IsTrip(folder) || !Directory.Exists(Path.Combine(folder, ".git"))) return null;
        var result = await _backend.ExecuteAsync(folder, ["rev-parse", "--verify", "--quiet", "HEAD^{commit}"], cancellationToken: cancellation);
        return result.ExitCode == 0 && result.Output.Trim() is { Length: > 0 } commit ? commit : null;
    }

    /// <summary>Whether the trip has changes not yet in a version.</summary>
    /// <param name="folder">The trip folder.</param>
    /// <param name="cancellation">Cancels the read.</param>
    public async Task<bool> HasUnsavedChangesAsync(string folder, CancellationToken cancellation = default) =>
        await HeadAsync(folder, cancellation) is null
            ? IsTrip(folder)
            : await StatusAsync(folder, cancellation) is { Length: > 0 };

    /// <summary>
    /// The trip's changes not yet in a version, as TravelRepo counts them (its trip paths), read without the optional
    /// index lock: Jourfin only looks, and must never be the Git process that stops Jourfold from creating a version.
    /// </summary>
    private async Task<string> StatusAsync(string folder, CancellationToken cancellation)
    {
        var result = await _backend.ExecuteAsync(folder, ["--no-optional-locks", "status", "--porcelain=v1", "-z", "--", .. GitRepository.TripPaths], cancellationToken: cancellation);
        return result.ExitCode == 0 ? result.Output : "";
    }

    /// <summary>
    /// Reads the trip: at its current version (the head of the current variant), or with its unsaved changes when
    /// <paramref name="unsaved"/> is set or the trip has no version yet.
    /// </summary>
    /// <param name="folder">The trip folder.</param>
    /// <param name="link">The id of the link the snapshot belongs to.</param>
    /// <param name="unsaved">Read the working files, with changes not yet in a version.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <param name="attachments">Which attachments to hand over with their bytes, by name and media type, such as track files; none by default.</param>
    public async Task<TripRead> ReadAsync(string folder, Id<TripLink> link, bool unsaved = false, CancellationToken cancellation = default, Func<TripFile, bool>? attachments = null)
    {
        if (!IsTrip(folder)) throw new DomainException("trip.missing", "This folder holds no trip.");
        var head = await HeadAsync(folder, cancellation);
        var git = Git(folder);
        string? variant = null, remote = null;
        TravelRepo.Core.TripSnapshot trip;
        if (head is null || unsaved)
        {
            trip = (await git.Repository.ReadAsync(cancellation)).Trip;
        }
        else
        {
            trip = await git.SnapshotAsync(head, cancellation);
        }
        if (head is not null)
        {
            var branch = await _backend.ExecuteAsync(folder, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken: cancellation);
            variant = branch.ExitCode == 0 ? branch.Output.Trim() : null;
            var origin = await _backend.ExecuteAsync(folder, ["remote", "get-url", "origin"], cancellationToken: cancellation);
            remote = origin.ExitCode == 0 ? WithoutCredentials(origin.Output.Trim()) : null;
        }
        var snapshot = Map(trip, link);
        var files = new List<(Guid?, TripFile, byte[])>();
        if (attachments is not null)
        {
            var onTrip = TripCommands.AttachedDocuments(trip, trip.Manifest).Select(d => Attachment(trip, d)).OfType<TripFile>().Select(f => ((Guid?)null, f));
            foreach (var (item, file) in snapshot.Items.SelectMany(i => i.Files.Select(f => ((Guid?)i.Id, f))).Concat(onTrip))
            {
                if (attachments(file) && trip.Resources.TryGetValue(file.Path, out var bytes)) files.Add((item, file, bytes));
            }
        }
        return new TripRead(snapshot, head, variant, remote, unsaved || head is null, files);
    }

    private GitRepository Git(string folder) => new(new TravelRepository(folder), _backend);

    /// <summary>An address without user name and password, so none ever reaches the project file.</summary>
    /// <param name="url">The address as Git has it.</param>
    public static string? WithoutCredentials(string url)
    {
        if (url.Length == 0) return null;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "ssh" or "git")
        {
            var user = uri.Scheme == "ssh" && uri.UserInfo.Split(':')[0] is { Length: > 0 } name ? name + "@" : "";
            return new UriBuilder(uri) { UserName = "", Password = "" }.Uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.UriEscaped)
                .Insert(uri.Scheme.Length + 3, user);
        }
        return url; // scp-like (git@host:path) carries a user name only, never a password
    }

    /// <summary>Maps a TravelRepo trip to a snapshot. Deterministic: the same trip gives the same snapshot.</summary>
    /// <param name="trip">The trip.</param>
    /// <param name="link">The id of the link.</param>
    public static Model.TripSnapshot Map(TravelRepo.Core.TripSnapshot trip, Id<TripLink> link)
    {
        var zone = ScheduleQueries.TripZone(trip);
        var participants = (trip.Manifest.Data["participants"] as JsonArray ?? []).Select(n => n?.ToString()).ToList();
        var people = trip.Entities.Values.Where(e => e.Type == "person")
            .OrderBy(p => participants.IndexOf(p.Id.ToString()) is var i and >= 0 ? i : int.MaxValue).ThenBy(p => p.Title, StringComparer.Ordinal).ThenBy(p => p.Id)
            .Select(p => new TripPerson(p.Id, p.Title)).ToValueList();
        var places = trip.Entities.Values.Where(e => e.Type == "place").OrderBy(p => p.Id)
            .Select(p => Places.Location(p) is var at ? new TripPlace(p.Id, p.Title, Places.LocalName(p), at?.Latitude, at?.Longitude, p.Data["timezone"]?.ToString()) : null!)
            .ToValueList();

        var parents = new Dictionary<Guid, Guid>();
        foreach (var item in trip.Entities.Values.Where(e => e.Type == "schedule_item"))
        {
            foreach (var child in item.Data["children"] as JsonArray ?? [])
            {
                if (Guid.TryParse(child?.ToString(), out var id)) parents.TryAdd(id, item.Id);
            }
        }

        var days = new SortedDictionary<LocalDate, List<TripItem>>();
        var unscheduled = new List<TripItem>();
        var legs = new List<TripLeg>();
        foreach (var entity in trip.Entities.Values.Where(e => e.Type == "schedule_item"))
        {
            if (entity.Data["status"]?.ToString() == "cancelled") continue;
            var span = ScheduleQueries.Span(trip, entity);
            var itemZone = span.StartZone ?? zone.Id;
            var item = new TripItem(
                entity.Id,
                entity.Title,
                Snake(ScheduleCategories.Classify(trip, entity).ToString()),
                entity.Data["category"] is JsonValue category ? category.ToString() : null,
                span.Derived ? "group" : Snake(span.Precision.ToString()),
                span.Start,
                span.End,
                span.IsPlaced ? itemZone : null,
                null,
                ScheduleQueries.PrimaryPlace(trip, entity)?.Id,
                ScheduleQueries.Participants(trip, entity).Select(p => p.Id).ToValueList(),
                TripCommands.AttachedDocuments(trip, entity).Select(d => Attachment(trip, d)).OfType<TripFile>().OrderBy(f => f.Path, StringComparer.Ordinal).ToValueList(),
                parents.TryGetValue(entity.Id, out var parent) ? parent : null);
            LocalDate? day = span.Date ?? (span.Start is { } start ? start.InZone(DateTimeZoneProviders.Tzdb.GetZoneOrNull(itemZone) ?? zone).Date : null);
            if (day is { } d && span.IsPlaced)
            {
                if (!days.TryGetValue(d, out var list)) days[d] = list = [];
                list.Add(item with { Date = d });
            }
            else
            {
                unscheduled.Add(item);
            }
            if (ScheduleCategories.TransportType(entity) is { } type && ScheduleQueries.Route(trip, entity) is ({ } from, { } to))
            {
                legs.Add(new TripLeg(entity.Id, type, from.Id, to.Id, span.Start, span.End));
            }
        }

        var stays = Stays.All(trip).Where(s => s.Place is not null && s.IsScheduled && s.Item.Data["status"]?.ToString() != "cancelled")
            .Select(s => new TripStay(s.Item.Id, s.Place!.Value, s.NightDates.ToValueList())).OrderBy(s => s.Nights.FirstOrDefault()).ThenBy(s => s.Id).ToValueList();
        var (first, last) = TripQueries.EffectiveDates(trip);
        // Every day of the trip is a day, also one without plans: it still gets a chapter.
        if (first is { } firstDay && last is { } lastDay && Period.DaysBetween(firstDay, lastDay) is >= 0 and < 366)
        {
            for (var day = firstDay; day <= lastDay; day = day.PlusDays(1)) days.TryAdd(day, []);
        }
        return new Model.TripSnapshot
        {
            Id = link,
            Trip = trip.Manifest.Id,
            Title = trip.Manifest.Title,
            Start = first,
            End = last,
            Zone = trip.Manifest.Data["default_timezone"]?.ToString(),
            People = people,
            Places = places,
            Days = days.Select(d => new TripDay(d.Key, d.Value.OrderBy(i => i.Start ?? Instant.MaxValue).ThenBy(i => i.Title, StringComparer.Ordinal).ThenBy(i => i.Id).ToValueList())).ToValueList(),
            Unscheduled = unscheduled.OrderBy(i => i.Title, StringComparer.Ordinal).ThenBy(i => i.Id).ToValueList(),
            Legs = legs.OrderBy(l => l.Start ?? Instant.MaxValue).ThenBy(l => l.Id).ToValueList(),
            Stays = stays,
        };
    }

    private static TripFile? Attachment(TravelRepo.Core.TripSnapshot trip, Entity document)
    {
        if (document.Data["blob"]?["hash"]?.ToString() is not { Length: 64 } hash) return null;
        var path = $"assets/sha256/{hash[..2]}/{hash}";
        var length = trip.Resources.TryGetValue(path, out var bytes) ? bytes.LongLength : 0;
        return new TripFile(path, document.Title, document.Data["media_type"]?.ToString() ?? "application/octet-stream", new ContentHash("sha256", hash), length);
    }

    private static string Snake(string name) =>
        string.Concat(name.Select((c, i) => char.IsUpper(c) ? (i > 0 ? "_" : "") + char.ToLowerInvariant(c) : c.ToString()));
}
