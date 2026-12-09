using System.Windows;
using System.Windows.Input;
using Deadlines.ViewModels;

namespace Deadlines;

/// <summary>The list that pops up above the tray icon. Hides itself when you click elsewhere.</summary>
public partial class PopupWindow : Window
{
    private DateTime _hiddenAt = DateTime.MinValue;

    public PopupWindow()
    {
        InitializeComponent();
        LookAhead.ItemsSource = DeadlineStore.LookAheadChoices;
        Deactivated += (_, _) => HidePopup();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) HidePopup(); };
    }

    /// <summary>
    /// True for a moment after the popup closed itself because focus moved away. Clicking the
    /// tray icon while it's open does exactly that, and the click shouldn't then reopen it.
    /// </summary>
    public bool JustHidden => (DateTime.Now - _hiddenAt).TotalMilliseconds < 300;

    private void HidePopup()
    {
        if (!IsVisible) return;
        _hiddenAt = DateTime.Now;
        Hide();
    }

    /// <summary>Places the popup in the corner next to the taskbar, wherever the taskbar is.</summary>
    public void ShowNearTray()
    {
        var work = SystemParameters.WorkArea;   // the screen minus the taskbar
        bool taskbarTop = work.Top > 0;
        bool taskbarLeft = work.Left > 0;

        Left = taskbarLeft ? work.Left : work.Right - Width;
        Top = taskbarTop ? work.Top : work.Bottom - Height;

        Show();
        Activate();
        Focus();
    }

    private void OpenGoogleCalendar_Click(object sender, RoutedEventArgs e)
    {
        App.OpenUrl("https://calendar.google.com/");
        HidePopup();
    }

    private void Quit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
