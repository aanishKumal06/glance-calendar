using System.Globalization;
using Deadlines.Models;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;
using Google.Apis.Tasks.v1;
using GTask = Google.Apis.Tasks.v1.Data.Task;
using GTaskList = Google.Apis.Tasks.v1.Data.TaskList;

namespace Deadlines.Services;

public sealed record CalendarInfo(string Id, string Name, string ColorHex, bool IsPrimary, bool IsOwner);

public sealed record TaskListInfo(string Id, string Name);

/// <summary>
/// Signs in to Google (browser popup, one click on "Allow") and reads calendars, events and tasks.
/// Read-only: nothing in the user's Google account is ever changed.
/// </summary>
public sealed class GoogleCalendarService
{
    public const string TaskColor = "#1a73e8";   // Google Tasks blue

    private const string UserKey = "user";
    private static readonly string[] Scopes =
    {
        CalendarService.Scope.CalendarReadonly,
        TasksService.Scope.TasksReadonly,
    };

    private readonly ProtectedDataStore _store = new(SettingsStore.DataDir);
    private UserCredential? _credential;
    private CalendarService? _calendar;
    private TasksService? _tasks;

    public bool IsConnected => _calendar is not null;

    private GoogleAuthorizationCodeFlow CreateFlow() => new(new GoogleAuthorizationCodeFlow.Initializer
    {
        ClientSecrets = GoogleClient.Secrets ?? throw new InvalidOperationException($"{GoogleClient.FileName} not found"),
        Scopes = Scopes,
        DataStore = _store,
    });

    /// <summary>Uses a saved sign-in if there is one. Never opens the browser.</summary>
    public async Task<bool> TryRestoreAsync(CancellationToken ct = default)
    {
        if (!GoogleClient.IsConfigured) return false;
        var flow = CreateFlow();
        var token = await flow.LoadTokenAsync(UserKey, ct);
        if (token?.RefreshToken is null) return false;
        UseCredential(new UserCredential(flow, UserKey, token));
        return true;
    }

    /// <summary>Opens Google sign-in in the browser and waits for the user to click Allow.</summary>
    public async Task ConnectAsync(CancellationToken ct)
    {
        var flow = CreateFlow();
        var app = new AuthorizationCodeInstalledApp(flow, new LocalServerCodeReceiver(
            "<html><body style=\"font-family:Segoe UI,sans-serif;text-align:center;margin-top:20vh\">" +
            "<h2>Deadlines is connected to Google Calendar ✓</h2><p>You can close this tab.</p></body></html>"));
        UseCredential(await app.AuthorizeAsync(UserKey, ct));
    }

    public async Task DisconnectAsync()
    {
        try
        {
            if (_credential is not null) await _credential.RevokeTokenAsync(CancellationToken.None);
        }
        catch
        {
            // Offline or already revoked: still forget it locally.
        }
        await _store.ClearAsync();
        _calendar?.Dispose();
        _tasks?.Dispose();
        _calendar = null;
        _tasks = null;
        _credential = null;
    }

    private void UseCredential(UserCredential credential)
    {
        _credential = credential;
        _calendar?.Dispose();
        _tasks?.Dispose();
        var init = new BaseClientService.Initializer { HttpClientInitializer = credential, ApplicationName = "Deadlines" };
        _calendar = new CalendarService(init);
        _tasks = new TasksService(init);
    }

    // MARK: Calendars and events

    public async Task<List<CalendarInfo>> ListCalendarsAsync(CancellationToken ct)
    {
        var svc = _calendar ?? throw new InvalidOperationException("Not connected");
        var result = new List<CalendarInfo>();
        string? page = null;
        do
        {
            var req = svc.CalendarList.List();
            req.PageToken = page;
            var resp = await req.ExecuteAsync(ct);
            foreach (var c in resp.Items ?? [])
            {
                if (c.Deleted == true) continue;
                result.Add(new CalendarInfo(
                    c.Id,
                    c.SummaryOverride ?? c.Summary ?? c.Id,
                    c.BackgroundColor ?? "#808080",
                    c.Primary == true,
                    c.AccessRole == "owner"));
            }
            page = resp.NextPageToken;
        } while (page is not null);

        return result
            .OrderByDescending(c => c.IsPrimary)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Events that overlap [start, end), including ones that began earlier and are still running.</summary>
    public async Task<List<Deadline>> ListEventsAsync(CalendarInfo cal, DateTime start, DateTime end, CancellationToken ct)
    {
        var svc = _calendar ?? throw new InvalidOperationException("Not connected");
        var result = new List<Deadline>();
        string? page = null;
        do
        {
            var req = svc.Events.List(cal.Id);
            req.TimeMinDateTimeOffset = start;   // Google compares this with each event's END time
            req.TimeMaxDateTimeOffset = end;
            req.SingleEvents = true;             // expand repeating events into one item per date
            req.OrderBy = EventsResource.ListRequest.OrderByEnum.StartTime;
            req.MaxResults = 250;
            req.PageToken = page;
            var resp = await req.ExecuteAsync(ct);
            foreach (var ev in resp.Items ?? [])
                if (ToDeadline(ev, cal) is { } d) result.Add(d);
            page = resp.NextPageToken;
        } while (page is not null);
        return result;
    }

    /// <summary>Turns a Google event into a list item, or null if it should be skipped.</summary>
    internal static Deadline? ToDeadline(Event ev, CalendarInfo cal)
    {
        if (ev.Status == "cancelled" || ev.Start is null) return null;
        if (ev.EventType == "workingLocation") return null;   // the "Home" / "Office" markers
        if (ev.Attendees?.Any(a => a.Self == true && a.ResponseStatus == "declined") == true) return null;

        if (!TryReadTime(ev.Start, out var start, out bool allDay)) return null;
        DateTime end = ev.End is not null && TryReadTime(ev.End, out var e, out _) ? e
            : allDay ? start.AddDays(1) : start;

        return new Deadline(
            Id: $"{cal.Id}|{ev.Id}",
            Title: string.IsNullOrWhiteSpace(ev.Summary) ? "Untitled" : ev.Summary.Trim(),
            Date: start,
            End: end,
            IsAllDay: allDay,
            CalendarName: cal.Name,
            ColorHex: cal.ColorHex,
            Link: ev.HtmlLink);
    }

    private static bool TryReadTime(EventDateTime t, out DateTime value, out bool allDay)
    {
        if (t.DateTimeDateTimeOffset is { } dto)
        {
            value = dto.LocalDateTime;
            allDay = false;
            return true;
        }
        allDay = true;
        return DateTime.TryParseExact(t.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    // MARK: Tasks

    public async Task<List<TaskListInfo>> ListTaskListsAsync(CancellationToken ct)
    {
        var svc = _tasks ?? throw new InvalidOperationException("Not connected");
        var result = new List<TaskListInfo>();
        string? page = null;
        do
        {
            var req = svc.Tasklists.List();
            req.MaxResults = 100;
            req.PageToken = page;
            var resp = await req.ExecuteAsync(ct);
            foreach (GTaskList l in resp.Items ?? [])
                result.Add(new TaskListInfo(l.Id, string.IsNullOrWhiteSpace(l.Title) ? "Tasks" : l.Title));
            page = resp.NextPageToken;
        } while (page is not null);
        return result;
    }

    /// <summary>Unfinished tasks with a due date in [dueFrom, dueTo).</summary>
    public async Task<List<Deadline>> ListTasksAsync(TaskListInfo list, DateTime dueFrom, DateTime dueTo, CancellationToken ct)
    {
        var svc = _tasks ?? throw new InvalidOperationException("Not connected");
        var result = new List<Deadline>();
        string? page = null;
        do
        {
            var req = svc.Tasks.List(list.Id);
            req.ShowCompleted = false;
            req.ShowHidden = false;
            req.ShowDeleted = false;
            // Google stores due dates as midnight UTC of the chosen day.
            req.DueMin = dueFrom.ToString("yyyy-MM-dd'T'00:00:00.000'Z'", CultureInfo.InvariantCulture);
            req.DueMax = dueTo.ToString("yyyy-MM-dd'T'00:00:00.000'Z'", CultureInfo.InvariantCulture);
            req.MaxResults = 100;
            req.PageToken = page;
            var resp = await req.ExecuteAsync(ct);
            foreach (var t in resp.Items ?? [])
                if (ToTaskDeadline(t, list) is { } d) result.Add(d);
            page = resp.NextPageToken;
        } while (page is not null);
        return result;
    }

    /// <summary>Turns a Google Task into an all-day list item (Google keeps only the date of a task's due time).</summary>
    internal static Deadline? ToTaskDeadline(GTask t, TaskListInfo list)
    {
        if (t.Status == "completed" || t.Deleted == true || string.IsNullOrEmpty(t.Due) || t.Due.Length < 10) return null;
        if (!DateTime.TryParseExact(t.Due[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var due))
            return null;

        return new Deadline(
            Id: $"task|{list.Id}|{t.Id}",
            Title: string.IsNullOrWhiteSpace(t.Title) ? "Untitled task" : t.Title.Trim(),
            Date: due,
            End: due.AddDays(1),
            IsAllDay: true,
            CalendarName: list.Name,
            ColorHex: TaskColor,
            Link: string.IsNullOrEmpty(t.WebViewLink) ? "https://tasks.google.com/" : t.WebViewLink,
            Kind: ItemKind.Task);
    }
}
