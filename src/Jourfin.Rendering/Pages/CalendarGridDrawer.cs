using System.Globalization;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Templates;
using NodaTime;
using SkiaSharp;

namespace Jourfin.Rendering.Pages;

/// <summary>
/// The days of a calendar page (OUTPUTS.md §4a, T11): a month as weeks of seven days, or a week as seven rows with room
/// to write. Names come from the calendar's language, the week starts where the calendar says, ISO week numbers are
/// shown when asked for, and marks (birthdays, free text) sit under their day. Sundays are in the accent colour and
/// also set in the semi-bold weight, so they do not rely on colour alone.
/// </summary>
internal static class CalendarGridDrawer
{
    public static void Draw(SKCanvas canvas, PageRenderContext context, Page page, CalendarGridElement grid, List<RenderProblem> problems)
    {
        var settings = context.Production.Calendar;
        var culture = Culture(settings?.Locale ?? context.Project.Language);
        var weekStart = settings?.WeekStart ?? IsoDayOfWeek.Monday;
        var frame = PageRenderer.RectOf(grid.Frame);
        var unit = context.Production.Unit;
        var body = context.Theme.Role("body");
        var caption = context.Theme.Role("caption");
        var (regular, _) = context.Fonts.Resolve(body.Font, 400);
        var (strong, _) = context.Fonts.Resolve(body.Font, 600);
        var text = PageRenderer.Color(context.Theme, "@text") ?? SKColors.Black;
        var muted = PageRenderer.Color(context.Theme, "@muted") ?? SKColors.Gray;
        var accent = PageRenderer.Color(context.Theme, "@accent") ?? SKColors.Teal;
        var marks = grid.Marks.GroupBy(m => m.Date).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(m => m.Text)));

        if (Week(grid.Month, page) is { } week)
        {
            DrawWeek(canvas, frame, week, culture, settings?.WeekNumbers == true, marks, (regular, strong), (text, muted, accent), unit, caption.SizePt, body.SizePt);
        }
        else if (Month(grid.Month, page) is { } month)
        {
            DrawMonth(canvas, frame, month, weekStart, culture, settings?.WeekNumbers == true, marks, (regular, strong), (text, muted, accent), unit, caption.SizePt, body.SizePt);
        }
        else
        {
            problems.Add(new RenderProblem("calendar.no-month", grid.Id.Value, grid.Month));
        }
    }

    private static CultureInfo Culture(string locale)
    {
        try
        {
            return CultureInfo.GetCultureInfo(locale);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    /// <summary>The month the grid shows: the page's for the binding, or one written as <c>2028-01</c>.</summary>
    private static YearMonth? Month(string value, Page page)
    {
        if (value.Contains("{{page.month}}", StringComparison.Ordinal)) return page.Month ?? (page.Week is { } w ? w.ToYearMonth() : null);
        return value.Length == 7 && DateTime.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? new YearMonth(d.Year, d.Month) : null;
    }

    /// <summary>The week the grid shows: the page's for the binding, or one whose first day is written as <c>2028-01-03</c>.</summary>
    private static LocalDate? Week(string value, Page page)
    {
        if (value.Contains("{{page.week}}", StringComparison.Ordinal)) return page.Week;
        return value.Length == 10 && DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? LocalDate.FromDateTime(d) : null;
    }

    /// <summary>The first day of the week a date is in, for a week start.</summary>
    public static LocalDate StartOfWeek(LocalDate date, IsoDayOfWeek weekStart) => date.PlusDays(-(((int)date.DayOfWeek - (int)weekStart + 7) % 7));

    private static string DayName(CultureInfo culture, IsoDayOfWeek day) =>
        culture.DateTimeFormat.AbbreviatedDayNames[(int)day % 7].TrimEnd('.');

    private static void DrawMonth(SKCanvas canvas, SKRect frame, YearMonth month, IsoDayOfWeek weekStart, CultureInfo culture, bool weekNumbers,
        Dictionary<LocalDate, string> marks, (SKTypeface Regular, SKTypeface Strong) faces, (SKColor Text, SKColor Muted, SKColor Accent) colors, PageUnit unit, double captionPt, double bodyPt)
    {
        var first = month.OnDayOfMonth(1);
        var last = first.PlusMonths(1).PlusDays(-1);
        var start = StartOfWeek(first, weekStart);
        var weeks = (Period.Between(start, last, PeriodUnits.Days).Days / 7) + 1;
        var numbersWidth = weekNumbers ? frame.Width * 0.07f : 0;
        var columnWidth = (frame.Width - numbersWidth) / 7;
        var headerHeight = (float)LayoutResolver.Points(captionPt * 2.0, unit);
        var rowHeight = (frame.Height - headerHeight) / weeks;
        var small = (float)LayoutResolver.Points(captionPt, unit);
        var number = (float)Math.Min(LayoutResolver.Points(bodyPt * 1.25, unit), rowHeight * 0.42);
        using var regular = new SKFont(faces.Regular, small);
        using var strong = new SKFont(faces.Strong, small);
        using var dayFont = new SKFont(faces.Regular, number);
        using var sundayFont = new SKFont(faces.Strong, number);
        using var markFont = new SKFont(faces.Regular, small * 0.9f);
        using var ink = new SKPaint { Color = colors.Text, IsAntialias = true };
        using var quiet = new SKPaint { Color = colors.Muted, IsAntialias = true };
        using var sunday = new SKPaint { Color = colors.Accent, IsAntialias = true };
        using var rule = new SKPaint { Color = colors.Muted.WithAlpha(70), IsAntialias = true, StrokeWidth = (float)LayoutResolver.Points(0.4, unit) };

        // The weekday names, from the week's first day.
        for (var c = 0; c < 7; c++)
        {
            var day = (IsoDayOfWeek)(((int)weekStart - 1 + c) % 7 + 1);
            var x = frame.Left + numbersWidth + c * columnWidth + columnWidth * 0.08f;
            canvas.DrawText(DayName(culture, day), x, frame.Top + headerHeight * 0.65f, day == IsoDayOfWeek.Sunday ? strong : regular, day == IsoDayOfWeek.Sunday ? sunday : quiet);
        }
        if (weekNumbers)
        {
            canvas.DrawText(culture.TwoLetterISOLanguageName == "de" ? "KW" : "Wk", frame.Left, frame.Top + headerHeight * 0.65f, regular, quiet);
        }
        for (var r = 0; r < weeks; r++)
        {
            var top = frame.Top + headerHeight + r * rowHeight;
            canvas.DrawLine(frame.Left, top, frame.Right, top, rule);
            var weekFirst = start.PlusDays(7 * r);
            if (weekNumbers)
            {
                var iso = NodaTime.Calendars.WeekYearRules.Iso.GetWeekOfWeekYear(weekFirst.PlusDays(3));
                canvas.DrawText(iso.ToString(culture), frame.Left, top + small * 1.4f, regular, quiet);
            }
            for (var c = 0; c < 7; c++)
            {
                var date = weekFirst.PlusDays(c);
                if (date.Month != month.Month || date.Year != month.Year) continue;
                var x = frame.Left + numbersWidth + c * columnWidth + columnWidth * 0.08f;
                var isSunday = date.DayOfWeek == IsoDayOfWeek.Sunday;
                canvas.DrawText(date.Day.ToString(culture), x, top + number * 1.15f, isSunday ? sundayFont : dayFont, isSunday ? sunday : ink);
                if (marks.TryGetValue(date, out var note)) DrawNote(canvas, note, x, top + number * 1.15f + small * 1.2f, columnWidth * 0.88f, markFont, quiet);
            }
        }
        canvas.DrawLine(frame.Left, frame.Bottom, frame.Right, frame.Bottom, rule);
    }

    private static void DrawWeek(SKCanvas canvas, SKRect frame, LocalDate week, CultureInfo culture, bool weekNumbers, Dictionary<LocalDate, string> marks,
        (SKTypeface Regular, SKTypeface Strong) faces, (SKColor Text, SKColor Muted, SKColor Accent) colors, PageUnit unit, double captionPt, double bodyPt)
    {
        var rowHeight = frame.Height / 7;
        var small = (float)LayoutResolver.Points(captionPt, unit);
        var number = (float)Math.Min(LayoutResolver.Points(bodyPt * 1.4, unit), rowHeight * 0.5);
        using var regular = new SKFont(faces.Regular, small);
        using var dayFont = new SKFont(faces.Regular, number);
        using var sundayFont = new SKFont(faces.Strong, number);
        using var ink = new SKPaint { Color = colors.Text, IsAntialias = true };
        using var quiet = new SKPaint { Color = colors.Muted, IsAntialias = true };
        using var sunday = new SKPaint { Color = colors.Accent, IsAntialias = true };
        using var rule = new SKPaint { Color = colors.Muted.WithAlpha(70), IsAntialias = true, StrokeWidth = (float)LayoutResolver.Points(0.4, unit) };
        var labelWidth = Math.Min(frame.Width * 0.22f, number * 3.2f);
        for (var r = 0; r < 7; r++)
        {
            var top = frame.Top + r * rowHeight;
            var date = week.PlusDays(r);
            var isSunday = date.DayOfWeek == IsoDayOfWeek.Sunday;
            canvas.DrawLine(frame.Left, top, frame.Right, top, rule);
            canvas.DrawText(date.Day.ToString(culture), frame.Left, top + number * 1.15f, isSunday ? sundayFont : dayFont, isSunday ? sunday : ink);
            canvas.DrawText(DayName(culture, date.DayOfWeek), frame.Left, top + number * 1.15f + small * 1.3f, regular, isSunday ? sunday : quiet);
            if (marks.TryGetValue(date, out var note)) DrawNote(canvas, note, frame.Left + labelWidth, top + small * 1.4f, frame.Width - labelWidth, regular, quiet);
        }
        canvas.DrawLine(frame.Left, frame.Bottom, frame.Right, frame.Bottom, rule);
        if (weekNumbers)
        {
            var iso = NodaTime.Calendars.WeekYearRules.Iso.GetWeekOfWeekYear(week.PlusDays(3));
            var label = (culture.TwoLetterISOLanguageName == "de" ? "KW " : "Week ") + iso.ToString(culture);
            canvas.DrawText(label, frame.Right - regular.MeasureText(label), frame.Top - small * 0.5f, regular, quiet);
        }
    }

    /// <summary>A mark under its day, shortened with an ellipsis when it does not fit.</summary>
    private static void DrawNote(SKCanvas canvas, string note, float x, float y, float width, SKFont font, SKPaint paint)
    {
        var shown = note;
        while (shown.Length > 1 && font.MeasureText(shown) > width) shown = shown[..^2] + "…";
        // Shaped like every other text, so names in any script come out right.
        using var layout = new TextLayout(shown, font.Typeface, font.Size, width, 1.2f);
        layout.Draw(canvas, SKRect.Create(x, y - font.Size, width, font.Size * 1.5f), 0, 0, paint);
    }
}
