using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Deadlines.ViewModels;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace Deadlines;

public partial class App : Application
{
    private const string InstanceName = "Deadlines.SingleInstance.6f1c2a";
    private const string ShowEventName = "Deadlines.ShowPopup.6f1c2a";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private WinForms.NotifyIcon? _tray;
    private System.Drawing.Icon? _trayIcon;
    private int _trayBadge = -1;
    private DeadlineStore? _store;
    private PopupWindow? _popup;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Developer helper: `Deadlines.exe --make-icon path\icon.ico` writes the app icon and exits.
        if (e.Args.Length == 2 && e.Args[0] == "--make-icon")
        {
            TrayIconRenderer.WriteIco(e.Args[1]);
            Shutdown();
            return;
        }

        // Only one copy at a time: a second launch just opens the first one's popup.
        _mutex = new Mutex(true, InstanceName, out bool isFirst);
        if (!isFirst)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        new Thread(() =>
        {
            while (_showEvent.WaitOne())
                Dispatcher.InvokeAsync(ShowPopup);
        }) { IsBackground = true }.Start();

        ApplyTheme();
        SystemEvents.UserPreferenceChanged += (_, args) =>
        {
            if (args.Category == UserPreferenceCategory.General) Dispatcher.InvokeAsync(ApplyTheme);
        };

        _store = new DeadlineStore();
        _popup = new PopupWindow { DataContext = _store };
        CreateTray();
        _store.TrayChanged += UpdateTray;

        await _store.StartAsync();

        // First run (or signed out): open the popup so the Connect button is right there.
        if (!_store.IsConnected) ShowPopup();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
        _mutex?.Dispose();
        base.OnExit(e);
    }

    // MARK: Tray

    private void CreateTray()
    {
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Open Deadlines", null, (_, _) => ShowPopup());
        menu.Items.Add("Refresh", null, (_, _) => _store?.RefreshCommand.Execute(null));
        menu.Items.Add("Open Google Calendar", null, (_, _) => OpenUrl("https://calendar.google.com/"));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Shutdown());

        _tray = new WinForms.NotifyIcon { ContextMenuStrip = menu, Visible = true };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left) TogglePopup();
        };
        UpdateTray();
    }

    private void UpdateTray()
    {
        if (_tray is null || _store is null) return;
        int badge = _store.OverdueCount;
        if (badge != _trayBadge)
        {
            var old = _trayIcon;
            _trayIcon = TrayIconRenderer.CreateIcon(WinForms.SystemInformation.SmallIconSize.Width * 2, badge);
            _tray.Icon = _trayIcon;
            old?.Dispose();
            _trayBadge = badge;
        }
        _tray.Text = _store.TrayTooltip;
    }

    private void TogglePopup()
    {
        if (_popup is null) return;
        if (_popup.IsVisible || _popup.JustHidden) _popup.Hide();
        else ShowPopup();
    }

    private void ShowPopup()
    {
        if (_popup is null || _store is null) return;
        _popup.ShowNearTray();
        _store.Rebuild();
        if (_store.IsConnected) _ = _store.ReloadAsync();
    }

    internal static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    // MARK: Light / dark

    private void ApplyTheme()
    {
        bool light = true;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            light = key?.GetValue("AppsUseLightTheme") is not int v || v != 0;
        }
        catch { }

        void Put(string name, string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            Resources[name] = b;
        }

        if (light)
        {
            Put("Bg", "#F9F9F9"); Put("Fg", "#1B1B1B"); Put("Fg2", "#6B6B6B");
            Put("Line", "#E3E3E3"); Put("Hover", "#0F000000"); Put("Chip", "#1A000000");
            Put("Accent", "#2F6FEB"); Put("Red", "#D13438"); Put("Orange", "#CA5010"); Put("Yellow", "#A37800");
        }
        else
        {
            Put("Bg", "#2B2B2B"); Put("Fg", "#F2F2F2"); Put("Fg2", "#A8A8A8");
            Put("Line", "#3D3D3D"); Put("Hover", "#14FFFFFF"); Put("Chip", "#26FFFFFF");
            Put("Accent", "#5B9BFF"); Put("Red", "#FF6B6B"); Put("Orange", "#FF9F43"); Put("Yellow", "#F5C518");
        }
    }
}
