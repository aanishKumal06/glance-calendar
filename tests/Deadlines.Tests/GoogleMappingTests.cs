using Deadlines.Models;
using Deadlines.Services;
using Google.Apis.Calendar.v3.Data;
using GTask = Google.Apis.Tasks.v1.Data.Task;

namespace Deadlines.Tests;

public class GoogleMappingTests
{
    private static readonly CalendarInfo Cal = new("cal@group", "Work", "#7986cb", false, true);
    private static readonly TaskListInfo List = new("list1", "My Tasks");

    private static EventDateTime At(DateTimeOffset t) => new() { DateTimeDateTimeOffset = t };
    private static EventDateTime OnDay(string date) => new() { Date = date };

    [Fact]
    public void Timed_event_reads_start_and_end_in_local_time()
    {
        var start = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        var ev = new Event { Id = "abc", Summary = " Standup ", HtmlLink = "https://calendar.google.com/x",
                             Start = At(start), End = At(start.AddMinutes(30)) };

        var d = GoogleCalendarService.ToDeadline(ev, Cal)!;

        Assert.Equal("cal@group|abc", d.Id);
        Assert.Equal("Standup", d.Title);
        Assert.Equal(start.LocalDateTime, d.Date);
        Assert.Equal(start.AddMinutes(30).LocalDateTime, d.End);
        Assert.False(d.IsAllDay);
        Assert.Equal(ItemKind.Event, d.Kind);
        Assert.Equal("Work", d.CalendarName);
        Assert.Equal("https://calendar.google.com/x", d.Link);
    }

    [Fact]
    public void All_day_event_end_is_exclusive_next_day()
    {
        var ev = new Event { Id = "x", Summary = "Holiday", Start = OnDay("2026-12-12"), End = OnDay("2026-12-13") };
        var d = GoogleCalendarService.ToDeadline(ev, Cal)!;
        Assert.True(d.IsAllDay);
        Assert.Equal(new DateTime(2026, 12, 12), d.Date);
        Assert.Equal(new DateTime(2026, 12, 13), d.End);
    }

    [Fact]
    public void Event_that_started_earlier_is_kept()
    {
        // A trip that began last week and is still going: Google returns it, and we keep it.
        var ev = new Event { Id = "trip", Summary = "Trip", Start = OnDay("2026-12-01"), End = OnDay("2026-12-20") };
        Assert.NotNull(GoogleCalendarService.ToDeadline(ev, Cal));
    }

    [Fact]
    public void Missing_end_falls_back_sensibly()
    {
        var allDay = GoogleCalendarService.ToDeadline(new Event { Id = "a", Start = OnDay("2026-12-12") }, Cal)!;
        Assert.Equal(new DateTime(2026, 12, 13), allDay.End);
        Assert.Equal("Untitled", allDay.Title);
    }

    [Fact]
    public void Repeating_event_instances_get_separate_ids()
    {
        var a = new Event { Id = "base_20261210", Start = OnDay("2026-12-10") };
        var b = new Event { Id = "base_20261217", Start = OnDay("2026-12-17") };
        Assert.NotEqual(GoogleCalendarService.ToDeadline(a, Cal)!.Id, GoogleCalendarService.ToDeadline(b, Cal)!.Id);
    }

    [Fact]
    public void Skips_cancelled_declined_and_working_location()
    {
        var cancelled = new Event { Id = "c", Status = "cancelled", Start = OnDay("2026-12-12") };
        Assert.Null(GoogleCalendarService.ToDeadline(cancelled, Cal));

        var declined = new Event
        {
            Id = "d", Start = OnDay("2026-12-12"),
            Attendees = [new EventAttendee { Self = true, ResponseStatus = "declined" }],
        };
        Assert.Null(GoogleCalendarService.ToDeadline(declined, Cal));

        var someoneElseDeclined = new Event
        {
            Id = "o", Start = OnDay("2026-12-12"),
            Attendees = [new EventAttendee { Self = true, ResponseStatus = "accepted" },
                         new EventAttendee { ResponseStatus = "declined" }],
        };
        Assert.NotNull(GoogleCalendarService.ToDeadline(someoneElseDeclined, Cal));

        var office = new Event { Id = "w", EventType = "workingLocation", Start = OnDay("2026-12-12") };
        Assert.Null(GoogleCalendarService.ToDeadline(office, Cal));
    }

    [Fact]
    public void Task_due_date_becomes_all_day_task()
    {
        var t = new GTask { Id = "t1", Title = " Pay rent ", Due = "2026-12-15T00:00:00.000Z", Status = "needsAction",
                            WebViewLink = "https://tasks.google.com/task/t1" };
        var d = GoogleCalendarService.ToTaskDeadline(t, List)!;

        Assert.Equal("task|list1|t1", d.Id);
        Assert.Equal("Pay rent", d.Title);
        Assert.Equal(new DateTime(2026, 12, 15), d.Date);
        Assert.True(d.IsAllDay);
        Assert.Equal(ItemKind.Task, d.Kind);
        Assert.Equal("My Tasks", d.CalendarName);
        Assert.Equal(GoogleCalendarService.TaskColor, d.ColorHex);
        Assert.Equal("https://tasks.google.com/task/t1", d.Link);
    }

    [Fact]
    public void Skips_completed_and_undated_tasks()
    {
        Assert.Null(GoogleCalendarService.ToTaskDeadline(new GTask { Id = "a", Status = "completed", Due = "2026-12-15T00:00:00.000Z" }, List));
        Assert.Null(GoogleCalendarService.ToTaskDeadline(new GTask { Id = "b", Status = "needsAction" }, List));
        var noLink = GoogleCalendarService.ToTaskDeadline(new GTask { Id = "c", Due = "2026-12-15T00:00:00.000Z" }, List)!;
        Assert.Equal("https://tasks.google.com/", noLink.Link);
    }
}
