using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Windows.Input;
using System.Windows.Threading;
using Deadlines.Models;
using Deadlines.Services;
using Google;
using Google.Apis.Auth.OAuth2.Responses;

namespace Deadlines.ViewModels;

public enum ConnectionState { NeedsSetup, NotConnected, Connecting, Connected }

/// <summary>
/// The app's state, based on the Mac app's DeadlineStore. Shows every event from the chosen
/// calendars for today and tomorrow, plus unfinished Google Tasks up to the look-ahead setting.
/// Events drop off once they end; countdowns stay fresh; settings and hidden items are remembered.
/// </summary>
public sealed class DeadlineStore : ObservableObject
{
    public static readonly int[] LookAheadChoices = { 7, 14, 30, 60, 90, 180 };

    /// <summary>Events are shown for today and tomorrow only.</summary>
    public const int EventDays = 2;

    private readonly GoogleCalendarService _google = new();
    private readonly Settings _settings = SettingsStore.Load();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(60) };
    private readonly DispatcherTimer _fetch = new() { Interval = TimeSpan.FromMinutes(2) };

    private List<CalendarInfo> _calendarInfos = new();
    private List<TaskListInfo> _taskListInfos = new();
    private List<Deadline> _items = new();     // everything fetched
    private List<Deadline> _visible = new();   // minus events that have ended, as of the last Rebuild
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _connectCts;
    private int _loadToken;

    private ConnectionState _state;
    private IReadOnlyList<DeadlineGroup> _groups = Array.Empty<DeadlineGroup>();
    private bool _isRefreshing;
    private string? _error;
    private bool _showingSettings;

    /// <summary>Raised whenever the tray icon or tooltip should change.</summary>
    public event Action? TrayChanged;

    public DeadlineStore()
    {
        _tick.Tick += (_, _) => Rebuild();   // countdowns and ended events, no network
        _fetch.Tick += (_, _) => _ = ReloadAsync();
        _state = GoogleClient.IsConfigured ? ConnectionState.NotConnected : ConnectionState.NeedsSetup;

        ConnectCommand = new RelayCommand(() => _ = ConnectAsync());
        CancelConnectCommand = new RelayCommand(() => _connectCts?.Cancel());
        DisconnectCommand = new RelayCommand(() => _ = DisconnectAsync());
        SwitchAccountCommand = new RelayCommand(() => _ = SwitchAccountAsync());
        RefreshCommand = new RelayCommand(() => _ = ReloadAsync());
        ToggleSettingsCommand = new RelayCommand(() => ShowingSettings = !ShowingSettings);
        RestoreDoneCommand = new RelayCommand(RestoreDone);
    }

    // MARK: Bindable state

    public ConnectionState State
    {
        get => _state;
        private set { if (Set(ref _state, value)) { Raise(nameof(IsConnected)); Rebuild(); } }
    }

    public bool IsConnected => State == ConnectionState.Connected;
    public IReadOnlyList<DeadlineGroup> Groups { get => _groups; private set => Set(ref _groups, value); }
    public int Count => _visible.Count;
    public bool HasItems => _visible.Count > 0;
    public bool IsRefreshing { get => _isRefreshing; private set => Set(ref _isRefreshing, value); }
    public string? Error { get => _error; private set { if (Set(ref _error, value)) Raise(nameof(HasError)); } }
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool ShowingSettings
    {
        get => _showingSettings;
        set { if (Set(ref _showingSettings, value)) RaiseViews(); }
    }

    // Which part of the popup is showing.
    public bool ShowSetupView => State == ConnectionState.NeedsSetup;
    public bool ShowConnectView => State is ConnectionState.NotConnected or ConnectionState.Connecting;
    public bool IsConnecting => State == ConnectionState.Connecting;
    public bool IsNotConnecting => State == ConnectionState.NotConnected;
    public bool ShowList => IsConnected && !ShowingSettings && HasItems;
    public bool ShowEmpty => IsConnected && !ShowingSettings && !HasItems;
    public bool ShowSettings => IsConnected && ShowingSettings;
    public string SettingsButtonLabel => ShowingSettings ? "Back" : "Settings";
    public bool HasDone => DoneCount > 0;
    public bool HasTaskLists => TaskLists.Count > 0;

    private void RaiseViews()
    {
        foreach (var name in new[] { nameof(ShowSetupView), nameof(ShowConnectView), nameof(IsConnecting),
                     nameof(IsNotConnecting), nameof(ShowList), nameof(ShowEmpty), nameof(ShowSettings),
                     nameof(SettingsButtonLabel), nameof(HasDone), nameof(Count), nameof(HasItems),
                     nameof(DoneCount), nameof(RestoreDoneLabel), nameof(HasTaskLists) })
            Raise(name);
    }

    public ObservableCollection<SourceToggle> Calendars { get; } = new();
    public ObservableCollection<SourceToggle> TaskLists { get; } = new();
    public string EmptyHint => $"Events for today and tomorrow, and tasks for the next {DaysAhead} days.";

    /// <summary>How far ahead to show tasks.</summary>
    public int DaysAhead
    {
        get => _settings.DaysAhead;
        set
        {
            if (_settings.DaysAhead == value) return;
            _settings.DaysAhead = value;
            SaveAndReload();
            Raise();
            Raise(nameof(EmptyHint));
        }
    }

    /// <summary>Show unfinished tasks that were due in the last 14 days.</summary>
    public bool ShowOverdue
    {
        get => _settings.ShowOverdue;
        set
        {
            if (_settings.ShowOverdue == value) return;
            _settings.ShowOverdue = value;
            SaveAndReload();
            Raise();
        }
    }

    public bool LaunchAtLogin
    {
        get => StartupService.IsEnabled;
        set
        {
            try { StartupService.Set(value); }
            catch (Exception ex) { Error = $"Couldn't change launch at login: {ex.Message}"; }
            Raise();
        }
    }

    public int DoneCount => _settings.DoneIds.Count;
    public string RestoreDoneLabel => $"Show {DoneCount} hidden item(s) again";

    public ICommand ConnectCommand { get; }
    public ICommand CancelConnectCommand { get; }
    public ICommand DisconnectCommand { get; }
    public ICommand SwitchAccountCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ToggleSettingsCommand { get; }
    public ICommand RestoreDoneCommand { get; }

    // MARK: Tray text

    public int OverdueCount => _visible.Count(i => DeadlineLogic.IsOverdue(i, DateTime.Now));

    public string TrayTooltip
    {
        get
        {
            if (State == ConnectionState.NeedsSetup) return "Deadlines: Google sign-in not set up yet";
            if (!IsConnected) return "Deadlines: click to connect Google Calendar";
            var now = DateTime.Now;
            string text = "Deadlines";
            string shortTitle = DeadlineLogic.ShortTitle(_visible, now);
            if (shortTitle.Length > 0) text += $" · {shortTitle}";
            var current = _visible.FirstOrDefault(i => DeadlineLogic.IsNow(i, now) && !i.IsAllDay);
            var next = _visible.FirstOrDefault(i => !DeadlineLogic.IsOverdue(i, now) && !DeadlineLogic.IsNow(i, now));
            if (current is not null) text += $"\nNow: {current.Title}";
            if (next is not null) text += $"\nNext: {next.Title}";
            return text.Length > 120 ? text[..119] + "…" : text;   // Windows caps tooltips at 127 chars
        }
    }

    // MARK: Start-up

    /// <summary>DEADLINES_DEMO=1 shows sample items without Google (for screenshots and trying the UI).</summary>
    private static readonly bool Demo = Environment.GetEnvironmentVariable("DEADLINES_DEMO") == "1";

    public async Task StartAsync()
    {
        if (Demo) { LoadDemo(); return; }
        if (State == ConnectionState.NeedsSetup) return;
        try
        {
            if (await _google.TryRestoreAsync())
            {
                State = ConnectionState.Connected;
                StartTimers();
                await ReloadAsync();
            }
        }
        catch
        {
            State = ConnectionState.NotConnected;
        }
    }

    private void StartTimers()
    {
        _tick.Start();
        _fetch.Start();
    }

    // MARK: Connect

    private async Task ConnectAsync()
    {
        if (State is ConnectionState.Connecting or ConnectionState.NeedsSetup) return;
        Error = null;
        State = ConnectionState.Connecting;
        _connectCts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        try
        {
            await _google.ConnectAsync(_connectCts.Token);
            State = ConnectionState.Connected;
            StartTimers();
            await ReloadAsync();
        }
        catch (OperationCanceledException)
        {
            State = ConnectionState.NotConnected;
        }
        catch (TokenResponseException)
        {
            State = ConnectionState.NotConnected;
            Error = "Google sign-in was cancelled or denied.";
        }
        catch (Exception ex)
        {
            State = ConnectionState.NotConnected;
            Error = $"Couldn't connect: {ex.Message}";
        }
    }

    private async Task DisconnectAsync()
    {
        _loadCts?.Cancel();
        _tick.Stop();
        _fetch.Stop();
        await _google.DisconnectAsync();
        _items = new();
        _calendarInfos = new();
        _taskListInfos = new();
        Calendars.Clear();
        TaskLists.Clear();
        _settings.SelectedCalendarIds = null;
        _settings.SelectedTaskListIds = null;
        Save();
        ShowingSettings = false;
        State = ConnectionState.NotConnected;
    }

    private async Task SwitchAccountAsync()
    {
        await DisconnectAsync();
        await ConnectAsync();
    }

    // MARK: Loading

    public async Task ReloadAsync()
    {
        Rebuild();
        if (Demo || !IsConnected) return;

        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        int token = ++_loadToken;
        IsRefreshing = true;
        try
        {
            var today = DateTime.Today;
            var eventsTask = LoadEventsAsync(today, today.AddDays(EventDays), cts.Token);
            var tasksTask = LoadTasksAsync(ShowOverdue ? today.AddDays(-14) : today, today.AddDays(DaysAhead + 1), cts.Token);
            await Task.WhenAll(eventsTask, tasksTask);
            if (token != _loadToken) return;

            var (calendars, events) = eventsTask.Result;
            var (taskLists, tasks, tasksProblem) = tasksTask.Result;
            UpdateToggles(Calendars, ref _calendarInfos, calendars,
                c => new SourceToggle(c.Id, c.Name, c.ColorHex, IsSelected(_settings.SelectedCalendarIds, c.Id), OnCalendarToggled));
            UpdateToggles(TaskLists, ref _taskListInfos, taskLists,
                l => new SourceToggle(l.Id, l.Name, GoogleCalendarService.TaskColor, IsSelected(_settings.SelectedTaskListIds, l.Id), OnTaskListToggled));

            var done = _settings.DoneIds.ToHashSet();
            var seen = new HashSet<string>();
            _items = events.Concat(tasks)
                .Where(d => !done.Contains(d.Id) && seen.Add(d.Id))
                .ToList();
            Error = tasksProblem;
            Rebuild();
        }
        catch (OperationCanceledException) when (token != _loadToken)
        {
            // Superseded by a newer reload.
        }
        catch (Exception ex) when (IsSignedOut(ex))
        {
            await SignedOutByGoogle();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            if (token == _loadToken) Error = "Can't reach Google right now. Showing the last list.";
        }
        catch (Exception ex)
        {
            if (token == _loadToken) Error = $"Couldn't load your calendar: {ex.Message}";
        }
        finally
        {
            // Keep the spinner up briefly so it doesn't just flash, like the Mac app.
            await Task.Delay(600);
            if (token == _loadToken) IsRefreshing = false;
        }
    }

    private async Task<(List<CalendarInfo>, List<Deadline>)> LoadEventsAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var calendars = await _google.ListCalendarsAsync(ct);
        var chosen = calendars.Where(c => IsSelected(_settings.SelectedCalendarIds, c.Id));
        var lists = await Task.WhenAll(chosen.Select(c => _google.ListEventsAsync(c, from, to, ct)));
        return (calendars, lists.SelectMany(l => l).ToList());
    }

    /// <summary>
    /// Tasks are extra: if they fail (for example a sign-in from before Tasks were added, which
    /// Google refuses with 403), events still show and a short note explains.
    /// </summary>
    private async Task<(List<TaskListInfo>, List<Deadline>, string?)> LoadTasksAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        try
        {
            var lists = await _google.ListTaskListsAsync(ct);
            var chosen = lists.Where(l => IsSelected(_settings.SelectedTaskListIds, l.Id));
            var tasks = await Task.WhenAll(chosen.Select(l => _google.ListTasksAsync(l, from, to, ct)));
            return (lists, tasks.SelectMany(t => t).ToList(), null);
        }
        catch (GoogleApiException ex) when (ex.HttpStatusCode == HttpStatusCode.Forbidden)
        {
            return (new(), new(), "To also show Google Tasks, open Settings → Switch account and allow Tasks.");
        }
    }

    private static bool IsSignedOut(Exception ex) =>
        ex is TokenResponseException
        || ex is GoogleApiException { HttpStatusCode: HttpStatusCode.Unauthorized };

    private async Task SignedOutByGoogle()
    {
        await DisconnectAsync();
        Error = "Google sign-in expired or access was removed. Connect again.";
    }

    // MARK: Choosing calendars and task lists

    /// <summary>null means everything is selected, including calendars added later (same as the Mac app).</summary>
    private static bool IsSelected(List<string>? selected, string id) => selected?.Contains(id) ?? true;

    private static void UpdateToggles<T>(ObservableCollection<SourceToggle> target, ref List<T> current, List<T> fresh,
        Func<T, SourceToggle> make)
    {
        if (fresh.SequenceEqual(current)) return;
        current = fresh;
        target.Clear();
        foreach (var item in fresh) target.Add(make(item));
    }

    private void OnCalendarToggled(SourceToggle t)
    {
        _settings.SelectedCalendarIds = Toggled(_settings.SelectedCalendarIds, Calendars, t);
        SaveAndReload();
    }

    private void OnTaskListToggled(SourceToggle t)
    {
        _settings.SelectedTaskListIds = Toggled(_settings.SelectedTaskListIds, TaskLists, t);
        SaveAndReload();
    }

    /// <summary>The first untick turns "all" into an explicit list, like the Mac app's toggle().</summary>
    private static List<string> Toggled(List<string>? selected, IEnumerable<SourceToggle> all, SourceToggle t)
    {
        var set = (selected ?? all.Select(a => a.Id).ToList()).ToHashSet();
        if (t.IsSelected) set.Add(t.Id); else set.Remove(t.Id);
        return set.ToList();
    }

    /// <summary>Saves settings, except in demo mode, which never touches the real settings file.</summary>
    private void Save()
    {
        if (!Demo) SettingsStore.Save(_settings);
    }

    private void SaveAndReload()
    {
        Save();
        _ = ReloadAsync();
    }

    // MARK: Hiding items

    private void MarkDone(Deadline d)
    {
        if (!_settings.DoneIds.Contains(d.Id)) _settings.DoneIds.Add(d.Id);
        PruneDone();
        Save();
        _items.RemoveAll(i => i.Id == d.Id);
        Rebuild();
    }

    /// <summary>Keep the hidden list from growing forever (the Mac app never trims it).</summary>
    private void PruneDone()
    {
        const int max = 500;
        if (_settings.DoneIds.Count > max)
            _settings.DoneIds.RemoveRange(0, _settings.DoneIds.Count - max);
    }

    private void RestoreDone()
    {
        _settings.DoneIds.Clear();
        SaveAndReload();
    }

    private static void Open(Deadline d)
    {
        var url = string.IsNullOrEmpty(d.Link) ? "https://calendar.google.com/" : d.Link;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* no browser set up; nothing sensible to do */ }
    }

    // MARK: Building the list

    /// <summary>Recompute what's visible, the groups and the labels from the current time (no network).</summary>
    public void Rebuild()
    {
        var now = DateTime.Now;
        _visible = DeadlineLogic.Visible(_items, now);
        var groups = new List<DeadlineGroup>();
        foreach (Bucket bucket in Enum.GetValues<Bucket>())
        {
            var rows = _visible
                .Where(i => DeadlineLogic.BucketOf(i, now) == bucket)
                .Select(i => new DeadlineRow
                {
                    Item = i,
                    DateLabel = DeadlineLogic.DateLabel(i),
                    RelativeLabel = DeadlineLogic.RelativeLabel(i, now),
                    Urgency = DeadlineLogic.UrgencyOf(i, now),
                    Dot = BrushCache.FromHex(i.ColorHex),
                    Open = new RelayCommand(() => Open(i)),
                    Done = new RelayCommand(() => MarkDone(i)),
                })
                .ToList();
            if (rows.Count > 0)
                groups.Add(new DeadlineGroup { Title = bucket.Title().ToUpperInvariant(), IsOverdue = bucket == Bucket.Overdue, Rows = rows });
        }
        Groups = groups;
        RaiseViews();
        TrayChanged?.Invoke();
    }

    // MARK: Demo

    private void LoadDemo()
    {
        var t = DateTime.Today;
        var now = DateTime.Now;
        var me = new CalendarInfo("demo-1", "Personal", "#7986cb", true, true);
        var work = new CalendarInfo("demo-2", "Work", "#33b679", false, true);
        var bday = new CalendarInfo("demo-3", "Birthdays", "#f6bf26", false, false);
        var hol = new CalendarInfo("demo-4", "Holidays", "#e67c73", false, false);
        var myTasks = new TaskListInfo("demo-t1", "My Tasks");
        var shopping = new TaskListInfo("demo-t2", "Shopping");

        Deadline Ev(string id, string title, DateTime start, DateTime end, bool allDay, CalendarInfo c) =>
            new(id, title, start, end, allDay, c.Name, c.ColorHex, null);
        Deadline TaskItem(string id, string title, DateTime due, TaskListInfo l) =>
            new(id, title, due, due.AddDays(1), true, l.Name, GoogleCalendarService.TaskColor, null, ItemKind.Task);

        var nowStart = now.AddMinutes(-20);
        _items = new List<Deadline>
        {
            TaskItem("t1", "Submit tax form", t.AddDays(-2), myTasks),
            Ev("e1", "Design review", nowStart, nowStart.AddMinutes(45), false, work),
            Ev("e2", "Trip to Pokhara", t.AddDays(-1), t.AddDays(2), true, me),
            Ev("e3", "Gym", now.AddMinutes(95), now.AddMinutes(155), false, me),
            Ev("e4", "Team dinner", t.AddHours(19), t.AddHours(21), false, work),
            Ev("e5", "Earlier standup (ended, hidden)", now.AddHours(-3), now.AddHours(-2.5), false, work),
            Ev("e6", "Sita's birthday", t.AddDays(1), t.AddDays(2), true, bday),
            Ev("e7", "Public holiday", t.AddDays(1), t.AddDays(2), true, hol),
            Ev("e8", "Dentist", t.AddDays(1).AddHours(10), t.AddDays(1).AddHours(10.5), false, me),
            TaskItem("t2", "Buy groceries", t.AddDays(1), shopping),
            TaskItem("t3", "Finish project report", t.AddDays(4), myTasks),
            TaskItem("t4", "Renew passport", t.AddDays(20), myTasks),
        };
        UpdateToggles(Calendars, ref _calendarInfos, new List<CalendarInfo> { me, work, bday, hol },
            c => new SourceToggle(c.Id, c.Name, c.ColorHex, true, _ => { }));
        UpdateToggles(TaskLists, ref _taskListInfos, new List<TaskListInfo> { myTasks, shopping },
            l => new SourceToggle(l.Id, l.Name, GoogleCalendarService.TaskColor, true, _ => { }));
        State = ConnectionState.Connected;
        _tick.Start();
    }
}
