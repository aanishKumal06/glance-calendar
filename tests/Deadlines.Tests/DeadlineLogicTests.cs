using System.Globalization;
using Deadlines.Models;

namespace Deadlines.Tests;

public class DeadlineLogicTests
{
    // Wednesday 9 Dec 2026, 10:00
    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0);
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    private static Deadline Timed(DateTime start, DateTime end, string cal = "Work") =>
        new("e" + start.Ticks, "Meeting", start, end, false, cal, "#ff0000", null);

    private static Deadline AllDay(DateTime first, int days = 1, string cal = "") =>
        new("a" + first.Ticks, "Holiday", first.Date, first.Date.AddDays(days), true, cal, "#ff0000", null);

    private static Deadline Task(DateTime due, string list = "My Tasks") =>
        new("t" + due.Ticks, "Task", due.Date, due.Date.AddDays(1), true, list, "#1a73e8", null, ItemKind.Task);

    // MARK: Ended / now / overdue

    [Fact]
    public void Ended_event_is_hidden()
    {
        var ended = Timed(Now.AddHours(-2), Now.AddHours(-1));
        Assert.True(DeadlineLogic.IsEnded(ended, Now));
        Assert.Empty(DeadlineLogic.Visible([ended], Now));
    }

    [Fact]
    public void Past_events_are_never_overdue_but_past_tasks_are()
    {
        Assert.False(DeadlineLogic.IsOverdue(AllDay(Now.AddDays(-3)), Now));
        var task = Task(Now.AddDays(-3));
        Assert.True(DeadlineLogic.IsOverdue(task, Now));
        Assert.Equal(Bucket.Overdue, DeadlineLogic.BucketOf(task, Now));
        Assert.Equal("3d overdue", DeadlineLogic.RelativeLabel(task, Now, En));
        Assert.Equal(Urgency.Overdue, DeadlineLogic.UrgencyOf(task, Now));
        Assert.Single(DeadlineLogic.Visible([task], Now));   // tasks don't "end"
    }

    [Fact]
    public void Task_due_today_is_not_overdue()
    {
        var task = Task(Now);
        Assert.False(DeadlineLogic.IsOverdue(task, Now));
        Assert.Equal(Bucket.Today, DeadlineLogic.BucketOf(task, Now));
        Assert.Equal("today", DeadlineLogic.RelativeLabel(task, Now, En));
    }

    [Fact]
    public void Event_in_progress_shows_now_and_time_left()
    {
        var meeting = Timed(Now.AddMinutes(-15), Now.AddMinutes(20));
        Assert.True(DeadlineLogic.IsNow(meeting, Now));
        Assert.Equal(Bucket.Today, DeadlineLogic.BucketOf(meeting, Now));
        Assert.Equal(Urgency.Now, DeadlineLogic.UrgencyOf(meeting, Now));
        Assert.Equal("now · ends in 20m", DeadlineLogic.RelativeLabel(meeting, Now, En));

        var longOne = Timed(Now.AddMinutes(-15), Now.AddHours(3));
        Assert.Equal("now · ends 13:00", DeadlineLogic.RelativeLabel(longOne, Now, En));
    }

    [Fact]
    public void Multi_day_all_day_event_started_yesterday_shows_until()
    {
        // Tue 8 – Fri 11 Dec (Google end date is exclusive: Sat 12)
        var trip = AllDay(Now.AddDays(-1), days: 4);
        Assert.True(DeadlineLogic.IsNow(trip, Now));
        Assert.Equal(Bucket.Today, DeadlineLogic.BucketOf(trip, Now));
        Assert.Equal("until Fri", DeadlineLogic.RelativeLabel(trip, Now, En));
    }

    [Fact]
    public void All_day_event_today_says_today()
    {
        var holiday = AllDay(Now);
        Assert.Equal(Bucket.Today, DeadlineLogic.BucketOf(holiday, Now));
        Assert.Equal("today", DeadlineLogic.RelativeLabel(holiday, Now, En));
    }

    // MARK: Coming up

    [Fact]
    public void Later_today_counts_down()
    {
        Assert.Equal("in 25m", DeadlineLogic.RelativeLabel(Timed(Now.AddMinutes(25), Now.AddMinutes(60)), Now, En));
        Assert.Equal("in 3h 5m", DeadlineLogic.RelativeLabel(Timed(Now.AddMinutes(185), Now.AddMinutes(200)), Now, En));
    }

    [Theory]
    [InlineData(1, Bucket.Tomorrow, "tomorrow", Urgency.Soon)]
    [InlineData(2, Bucket.Week, "in 2d", Urgency.Near)]
    [InlineData(7, Bucket.Week, "in 7d", Urgency.Normal)]
    [InlineData(8, Bucket.Later, "in 8d", Urgency.Normal)]
    public void Future_tasks(int days, Bucket bucket, string label, Urgency urgency)
    {
        var d = Task(Now.AddDays(days));
        Assert.Equal(bucket, DeadlineLogic.BucketOf(d, Now));
        Assert.Equal(label, DeadlineLogic.RelativeLabel(d, Now, En));
        Assert.Equal(urgency, DeadlineLogic.UrgencyOf(d, Now));
    }

    // MARK: Labels

    [Fact]
    public void Date_labels()
    {
        var day = new DateTime(2026, 12, 10);
        Assert.Equal("Thu 10 Dec, 14:30 – 15:15 · Work",
            DeadlineLogic.DateLabel(Timed(day.AddHours(14.5), day.AddHours(15.25)), En));
        Assert.Equal("Thu 10 Dec, 22:00 – Fri 11 Dec, 02:00 · Work",
            DeadlineLogic.DateLabel(Timed(day.AddHours(22), day.AddHours(26)), En));
        Assert.Equal("Fri 11 Dec", DeadlineLogic.DateLabel(AllDay(day.AddDays(1)), En));
        Assert.Equal("Thu 10 – Sat 12 Dec · Trips", DeadlineLogic.DateLabel(AllDay(day, 3, "Trips"), En));
        Assert.Equal("Wed 30 Dec – Fri 1 Jan", DeadlineLogic.DateLabel(AllDay(new DateTime(2026, 12, 30), 3), En));
        Assert.Equal("Task · Thu 10 Dec · My Tasks", DeadlineLogic.DateLabel(Task(day), En));
    }

    [Fact]
    public void Short_title_for_the_tray()
    {
        Assert.Equal("", DeadlineLogic.ShortTitle([], Now));
        Assert.Equal("now", DeadlineLogic.ShortTitle([Timed(Now.AddMinutes(-5), Now.AddMinutes(30))], Now));
        Assert.Equal("3h", DeadlineLogic.ShortTitle([Timed(Now.AddMinutes(200), Now.AddMinutes(260))], Now));
        Assert.Equal("today", DeadlineLogic.ShortTitle([AllDay(Now)], Now));
        Assert.Equal("⚠1 · 2d", DeadlineLogic.ShortTitle([Task(Now.AddDays(-1)), Task(Now.AddDays(2))], Now));
        // Ended events don't count.
        Assert.Equal("", DeadlineLogic.ShortTitle([Timed(Now.AddHours(-2), Now.AddHours(-1))], Now));
    }
}
