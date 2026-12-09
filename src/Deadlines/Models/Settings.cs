namespace Deadlines.Models;

/// <summary>Saved to %AppData%\Deadlines\settings.json.</summary>
public sealed class Settings
{
    /// <summary>null means all calendars, including ones added later.</summary>
    public List<string>? SelectedCalendarIds { get; set; }

    /// <summary>null means all task lists, including ones added later.</summary>
    public List<string>? SelectedTaskListIds { get; set; }

    /// <summary>How far ahead to show tasks. Events always cover today and tomorrow.</summary>
    public int DaysAhead { get; set; } = 30;

    /// <summary>Show tasks that were due in the last 14 days and aren't done.</summary>
    public bool ShowOverdue { get; set; } = true;

    public List<string> DoneIds { get; set; } = new();
}
