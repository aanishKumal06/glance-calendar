namespace Deadlines.Models;

public enum ItemKind { Event, Task }

/// <summary>One item in the list: a calendar event or a Google Task.</summary>
public sealed record Deadline(
    string Id,            // unique per occurrence: "{calendarId}|{eventId}" or "task|{listId}|{taskId}"
    string Title,
    DateTime Date,        // start, local time; for all-day items, midnight of the first day
    DateTime End,         // end, local time; for all-day items, midnight after the last day (as Google gives it)
    bool IsAllDay,
    string CalendarName,  // calendar or task list name
    string ColorHex,      // e.g. "#7986cb"
    string? Link,         // the item's page in Google Calendar / Tasks
    ItemKind Kind = ItemKind.Event);

public enum Bucket { Overdue, Today, Tomorrow, Week, Later }

public enum Urgency { Overdue, Now, Soon, Near, Normal }

public static class BucketNames
{
    public static string Title(this Bucket b) => b switch
    {
        Bucket.Overdue => "Overdue",
        Bucket.Today => "Today",
        Bucket.Tomorrow => "Tomorrow",
        Bucket.Week => "Next 7 days",
        _ => "Later",
    };
}
