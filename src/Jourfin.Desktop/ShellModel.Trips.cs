using Avalonia.Threading;
using Jourfin.Application.Trips;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Trip;

namespace Jourfin.Desktop;

/// <summary>
/// Linked trips (docs/tasks/0.2/T04): linking from a folder, from Jourfold's trips or from <c>--from-trip</c>,
/// following new versions while the project is open, "Update from trip", "Use them now" and unlinking.
/// </summary>
public sealed partial class ShellModel
{
    private TripLinks? tripLinks;
    private TripFollower? follower;

    /// <summary>The state of a linked trip, for the header and the Trips page.</summary>
    /// <param name="id">The link.</param>
    public TripState TripState(Id<TripLink> id) => follower?.State(id) ?? new TripState(TripStatus.UpToDate, false, null);

    private void AttachTrips()
    {
        DetachTrips();
        if (Workspace is not { } w) return;
        tripLinks = new TripLinks(w, Clock);
        if (w.ReadOnly) return;
        follower = new TripFollower(w, tripLinks, work => Dispatcher.UIThread.InvokeAsync(work));
        follower.StateChanged += (_, id) => Dispatcher.UIThread.Post(() =>
        {
            if (follower?.State(id) is { LastUpdate: { } changes })
            {
                Interaction.Toast(Strings["Command.UpdatedFromTrip"] + " · " + Describe(changes));
                follower.Acknowledge(id);
            }
            Refresh();
        });
    }

    private void DetachTrips()
    {
        follower?.Dispose();
        follower = null;
        tripLinks = null;
    }

    /// <summary>Links a trip: from the given folder, or one the person picks.</summary>
    /// <param name="folder">The trip folder, or null to pick one.</param>
    public async Task LinkTripAsync(string? folder = null)
    {
        if (Workspace is not { ReadOnly: false } || tripLinks is null) return;
        folder ??= await Interaction.FolderAsync(Strings["ChooseTripFolder"]);
        if (folder is null) return;
        if (!TripReader.IsTrip(folder))
        {
            Interaction.Toast(Strings["NotATrip"]);
            return;
        }
        await RunTripWorkAsync(Strings["WorkReadingTrip"], async () =>
        {
            var result = await tripLinks.LinkAsync(folder);
            if (!result.Applied && result.Problems.Count > 0) Interaction.Toast(Message(result.Problems[0]));
            else Interaction.Toast(Strings.Format("TripLinked", Workspace?.Document.TripSnapshots.FirstOrDefault(s => s.Id == result.Link.Id)?.Title ?? ""));
        });
        Navigate("Trips");
    }

    /// <summary>"Update from trip", or "Use them now" for changes not yet in a version.</summary>
    /// <param name="id">The link.</param>
    /// <param name="unsaved">Use the unsaved changes.</param>
    public async Task UpdateTripAsync(Id<TripLink> id, bool unsaved = false)
    {
        if (tripLinks is null || Workspace is not { ReadOnly: false } w) return;
        var link = w.Document.Trips.FirstOrDefault(t => t.Id == id);
        if (link is null) return;
        if (!TripReader.IsTrip(link.Path))
        {
            Interaction.Toast(Strings["TripFolderMissing"]);
            return;
        }
        await RunTripWorkAsync(Strings["WorkReadingTrip"], async () =>
        {
            var result = await tripLinks.UpdateAsync(id, unsaved);
            Interaction.Toast(result.Changes.Any ? Strings["Command.UpdatedFromTrip"] + " · " + Describe(result.Changes) : Strings["TripAlreadyUpToDate"]);
            if (follower is not null) await follower.CheckAsync(id);
        });
    }

    /// <summary>Unlinks a trip after asking; chapters someone changed stay.</summary>
    /// <param name="id">The link.</param>
    public async Task UnlinkTripAsync(Id<TripLink> id)
    {
        if (tripLinks is null || Workspace is not { ReadOnly: false } w) return;
        var title = TripTitle(w.Document, id);
        if (!await Interaction.ConfirmAsync(Strings["UnlinkTripTitle"], Strings.Format("UnlinkTripBody", title), Strings["Unlink"], danger: true)) return;
        var result = tripLinks.Unlink(id);
        if (!result.Succeeded) Interaction.Toast(Message(result.Diagnostics[0]));
    }

    /// <summary>How Jourfin follows a trip: versions, every change, or off.</summary>
    /// <param name="id">The link.</param>
    /// <param name="follow">The setting.</param>
    public async Task SetTripFollowAsync(Id<TripLink> id, TripFollow follow)
    {
        if (tripLinks is null || Workspace is not { ReadOnly: false }) return;
        tripLinks.SetFollow(id, follow);
        if (follower is not null) await follower.CheckAsync(id);
    }

    /// <summary>Opens the trip in Jourfold, when Jourfold is installed.</summary>
    /// <param name="id">The link.</param>
    public void OpenTripInJourfold(Id<TripLink> id)
    {
        if (Jourfold.Executable is not { } exe || Workspace?.Document.Trips.FirstOrDefault(t => t.Id == id) is not { } link) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { ArgumentList = { link.Path }, UseShellExecute = false });
    }

    /// <summary>A trip's title: from its snapshot, else its folder's name.</summary>
    /// <param name="document">The project.</param>
    /// <param name="id">The link.</param>
    public static string TripTitle(Project document, Id<TripLink> id) =>
        document.TripSnapshots.FirstOrDefault(s => s.Id == id)?.Title
        ?? Path.GetFileName(document.Trips.FirstOrDefault(t => t.Id == id)?.Path.TrimEnd('/', '\\') ?? "");

    /// <summary>What an update changed, in a few words: "1 place moved · 2 titles".</summary>
    /// <param name="c">The changes.</param>
    public string Describe(TripChanges c)
    {
        var parts = new List<string>();
        if (c.Days > 0) parts.Add(Strings.Format("TripChangeDays", c.Days));
        if (c.Items > 0) parts.Add(Strings.Format("TripChangeItems", c.Items));
        if (c.Times > 0) parts.Add(Strings.Format("TripChangeTimes", c.Times));
        if (c.Titles > 0) parts.Add(Strings.Format("TripChangeTitles", c.Titles));
        if (c.Places > 0) parts.Add(Strings.Format("TripChangePlaces", c.Places));
        if (c.Files > 0) parts.Add(Strings.Format("TripChangeFiles", c.Files));
        return parts.Count == 0 ? Strings["TripChangeOther"] : string.Join(" · ", parts);
    }

    private async Task RunTripWorkAsync(string title, Func<Task> work)
    {
        var key = "trip-" + Guid.NewGuid().ToString("N")[..8];
        Work.Add(new WorkItem(key, title, false));
        Refresh();
        try
        {
            await work();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TravelRepo.Core.DomainException or InvalidOperationException)
        {
            Interaction.Toast(Strings.Format("TripReadFailed", e.Message));
        }
        finally
        {
            Work.RemoveAll(x => x.Key == key);
            Refresh();
        }
    }
}
