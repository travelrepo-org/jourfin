using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Jourfin.Application.Recordings;
using Jourfin.Core.Model;
using Jourfin.UI;
using NodaTime;

namespace Jourfin.Desktop;

/// <summary>Picking recordings and the range dialog for long histories (T05; mockup TrackImport).</summary>
public sealed partial class Dialogs
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> PickRecordingsAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = S["AddRecordings"],
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType(S["RecordingFiles"]) { Patterns = [.. Jourfin.Geo.Recordings.RecordingReaders.Extensions.Select(e => "*." + e)] },
                FilePickerFileTypes.All,
            ],
        });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    /// <inheritdoc />
    public async Task<TimeRange?> HistoryRangeAsync(HistoryFile history, IReadOnlyList<(string Label, TimeRange Range)> suggestions, Jourfin.Application.Timeline.DayZones zones)
    {
        var s = S;
        var span = history.Span!;
        // Each day is the day where the trip was: a day in Vancouver runs from midnight to midnight in Vancouver.
        LocalDate Day(Instant i) => zones.DateOf(i);
        var initial = suggestions.Count > 0 ? suggestions[0].Range : new TimeRange(span.To - Duration.FromDays(7), span.To);
        var from = new CalendarDatePicker { SelectedDate = Day(initial.From).ToDateTimeUnspecified(), DisplayDateStart = Day(span.From).ToDateTimeUnspecified(), DisplayDateEnd = Day(span.To).ToDateTimeUnspecified(), Width = 180 };
        var to = new CalendarDatePicker { SelectedDate = Day(initial.To - Duration.FromSeconds(1)).ToDateTimeUnspecified(), DisplayDateStart = Day(span.From).ToDateTimeUnspecified(), DisplayDateEnd = Day(span.To).ToDateTimeUnspecified(), Width = 180 };
        AutomationProperties.SetName(from, s["RangeFrom"]);
        AutomationProperties.SetName(to, s["RangeTo"]);
        var found = Ui.V(4);
        var summary = Ui.Text("", "muted").Also(t => t.TextWrapping = TextWrapping.Wrap);
        var ok = Ui.Button(s["Import"], null, "primary");
        ok.IsDefault = true;
        var cancel = Action("Cancel");

        TimeRange? Range()
        {
            if (from.SelectedDate is not { } a || to.SelectedDate is not { } b) return null;
            var first = LocalDate.FromDateTime(a);
            var last = LocalDate.FromDateTime(b);
            if (last < first) return null;
            return zones.Days(first, last);
        }
        void Update()
        {
            found.Children.Clear();
            if (Range() is not { } range)
            {
                summary.Text = s["RangeInvalid"];
                ok.IsEnabled = false;
                return;
            }
            var days = Period.DaysBetween(Day(range.From), Day(range.To - Duration.FromSeconds(1))) + 1;
            var points = history.Preview(range).Count;
            summary.Text = s.Format("RangeSummary", points, days);
            ok.IsEnabled = points > 0;
            ok.Content = Ui.Text(s.Format("ImportDays", days)).Also(t => t.FontWeight = FontWeight.SemiBold);
            AutomationProperties.SetName(ok, s.Format("ImportDays", days));
            foreach (var activity in history.Data.Within(range.From, range.To).Activities.Take(8))
            {
                var when = zones.Local(activity.From);
                found.Children.Add(Ui.Columns("Auto,*,Auto",
                    Ui.Icon(ActivityIcon(activity.Kind), 15, "Text.Muted").Margin(0, 0, 10, 0),
                    Ui.Text(s["Activity." + activity.Kind]),
                    Ui.Text(when.Date.ToString("d MMM", s.Culture) + " · " + when.TimeOfDay.ToString("HH:mm", s.Culture), "caption")));
            }
        }
        from.SelectedDateChanged += (_, _) => Update();
        to.SelectedDateChanged += (_, _) => Update();

        var quick = Ui.Flow(6);
        foreach (var (label, range) in suggestions)
        {
            var b = Ui.Button(label, null, "compact");
            b.Click += (_, _) =>
            {
                from.SelectedDate = Day(range.From).ToDateTimeUnspecified();
                to.SelectedDate = Day(range.To - Duration.FromSeconds(1)).ToDateTimeUnspecified();
            };
            quick.Children.Add(b);
        }
        Update();

        var years = Math.Max(1, (int)Math.Round((span.To - span.From).TotalDays / 365));
        var source = s.Format("HistorySource", history.Name, span.To - span.From > Duration.FromDays(400) ? s.Format("HistoryYears", years) : s.Format("HistoryDays", (int)(span.To - span.From).TotalDays + 1));
        var body = Ui.V(14,
            Ui.Text(source, "muted").Also(t => t.TextWrapping = TextWrapping.Wrap),
            Ui.H(12, Ui.Field(s["RangeFrom"], from), Ui.Field(s["RangeTo"], to)),
            quick.Children.Count == 0 ? null : quick,
            summary,
            found.Children.Count == 0 ? null : Ui.Section(s["FoundInRange"], found),
            Ui.H(8, Ui.Icon("shield", 16, "Success"), Ui.Text(s["HistoryPrivacy"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 520; })),
            Footer(cancel, ok));
        var sheet = new DialogSheet(s.Format("ImportHistoryTitle", s["Format." + history.Data.Format]), body, 600);
        ok.Click += (_, _) => sheet.Close(Range());
        cancel.Click += (_, _) => sheet.Close(null);
        return await sheet.ShowDialog<TimeRange?>(owner);
    }

    /// <summary>The icon for an activity kind.</summary>
    public static string ActivityIcon(string kind) => kind switch
    {
        "flight" => "plane",
        "train" => "train-front",
        "bus" => "bus",
        "car" => "car",
        "ferry" => "ship",
        "bike" => "bike",
        _ => "footprints",
    };
}
