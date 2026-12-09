using System.Globalization;

namespace Deadlines.Models;

/// <summary>
/// Grouping, labels and colours. Based on the Mac app's DeadlineStore, extended for ordinary
/// calendar events: events disappear once they end, events in progress show "now", and only
/// Google Tasks can be overdue. Pure functions of (item, now) so they're easy to test.
/// </summary>
public static class DeadlineLogic
{
    public static int DayDiff(DateTime date, DateTime now) => (date.Date - now.Date).Days;

    /// <summary>Events leave the list once they're over. Tasks stay until they're done.</summary>
    public static bool IsEnded(Deadline d, DateTime now) => d.Kind == ItemKind.Event && d.End <= now;

    public static bool IsNow(Deadline d, DateTime now) =>
        d.Kind == ItemKind.Event && d.Date <= now && now < d.End;

    /// <summary>Only tasks can be overdue; a past meeting is just over.</summary>
    public static bool IsOverdue(Deadline d, DateTime now) =>
        d.Kind == ItemKind.Task && DayDiff(d.Date, now) < 0;

    /// <summary>The items to show at this moment, in order.</summary>
    public static List<Deadline> Visible(IEnumerable<Deadline> items, DateTime now) =>
        items.Where(i => !IsEnded(i, now)).OrderBy(i => i.Date).ThenBy(i => i.Kind).ThenBy(i => i.Title).ToList();

    public static Bucket BucketOf(Deadline d, DateTime now)
    {
        if (IsOverdue(d, now)) return Bucket.Overdue;
        if (IsNow(d, now)) return Bucket.Today;
        return DayDiff(d.Date, now) switch
        {
            <= 0 => Bucket.Today,
            1 => Bucket.Tomorrow,
            <= 7 => Bucket.Week,
            _ => Bucket.Later,
        };
    }

    public static string RelativeLabel(Deadline d, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        int days = DayDiff(d.Date, now);
        if (IsOverdue(d, now)) return $"{-days}d overdue";

        if (IsNow(d, now))
        {
            if (d.IsAllDay)
            {
                var lastDay = LastDay(d);
                return lastDay <= now.Date ? "today" : $"until {lastDay.ToString("ddd", culture)}";
            }
            int left = MinutesUntil(d.End, now);
            return left < 60 ? $"now · ends in {left}m" : $"now · ends {d.End.ToString("t", culture)}";
        }

        if (days <= 0)
        {
            if (d.IsAllDay) return "today";
            int mins = MinutesUntil(d.Date, now);
            return mins < 60 ? $"in {mins}m" : $"in {mins / 60}h {mins % 60}m";
        }
        if (days == 1) return "tomorrow";
        return $"in {days}d";
    }

    public static string DateLabel(Deadline d, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        string Day(DateTime t) => t.ToString("ddd d MMM", culture);
        string text;

        if (d.Kind == ItemKind.Task)
        {
            text = $"Task · {Day(d.Date)}";
        }
        else if (d.IsAllDay)
        {
            var lastDay = LastDay(d);
            if (lastDay <= d.Date.Date) text = Day(d.Date);
            else if (lastDay.Month == d.Date.Month && lastDay.Year == d.Date.Year)
                text = $"{d.Date.ToString("ddd d", culture)} – {Day(lastDay)}";
            else text = $"{Day(d.Date)} – {Day(lastDay)}";
        }
        else
        {
            string start = $"{Day(d.Date)}, {d.Date.ToString("t", culture)}";
            if (d.End <= d.Date) text = start;
            else if (d.End.Date == d.Date.Date || d.End == d.Date.Date.AddDays(1))
                text = $"{start} – {d.End.ToString("t", culture)}";
            else text = $"{start} – {Day(d.End)}, {d.End.ToString("t", culture)}";
        }

        return string.IsNullOrEmpty(d.CalendarName) ? text : $"{text} · {d.CalendarName}";
    }

    public static Urgency UrgencyOf(Deadline d, DateTime now)
    {
        if (IsOverdue(d, now)) return Urgency.Overdue;
        if (IsNow(d, now)) return Urgency.Now;
        return DayDiff(d.Date, now) switch
        {
            <= 1 => Urgency.Soon,
            <= 3 => Urgency.Near,
            _ => Urgency.Normal,
        };
    }

    /// <summary>Short status for the tray tooltip: "now", "2d", "14h", "⚠1 · 25m".</summary>
    public static string ShortTitle(IReadOnlyList<Deadline> items, DateTime now)
    {
        var visible = Visible(items, now);
        int overdue = visible.Count(i => IsOverdue(i, now));
        string prefix = overdue > 0 ? $"⚠{overdue}" : "";

        string shortText = "";
        if (visible.Any(i => IsNow(i, now) && !i.IsAllDay))
        {
            shortText = "now";
        }
        else if (visible.FirstOrDefault(i => !IsOverdue(i, now) && !IsNow(i, now)) is { } next)
        {
            int days = DayDiff(next.Date, now);
            if (days > 0) shortText = $"{days}d";
            else if (next.IsAllDay) shortText = "today";
            else
            {
                int mins = MinutesUntil(next.Date, now);
                shortText = mins < 60 ? $"{mins}m" : $"{mins / 60}h";
            }
        }
        else if (visible.Any(i => IsNow(i, now)))
        {
            shortText = "today";   // only all-day items left, e.g. a holiday
        }

        if (prefix.Length == 0) return shortText;
        return shortText.Length == 0 ? prefix : $"{prefix} · {shortText}";
    }

    /// <summary>The last calendar day an all-day item covers (Google's end date is exclusive).</summary>
    private static DateTime LastDay(Deadline d) =>
        d.End > d.Date ? d.End.Date.AddDays(-1) : d.Date.Date;

    private static int MinutesUntil(DateTime date, DateTime now) =>
        Math.Max(1, (int)Math.Ceiling((date - now).TotalMinutes));
}
