using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FocusApp;

/// <summary>
/// The Calendar in its own window (⧉ on the Calendar page). The Calendar page itself moves into the window, so it works
/// exactly the same there; the Calendar page in Focus then says where it is ("Show it", "Bring it back here").
/// </summary>
public partial class MainWindow
{
    private CalendarWindow? _calWindow;
    private Panel? _calHome;
    private int _calHomeIndex;
    private Border? _calAway;

    private bool CalendarPoppedOut => _calWindow != null;

    private void CalPop_Click(object sender, RoutedEventArgs e) => PopOutCalendar();

    private void PopOutCalendar()
    {
        if (_calWindow != null) { ShowCalendarWindow(); return; }
        try
        {
            if (CalendarPanel.Parent is not Panel home) return;
            _calHome = home;
            _calHomeIndex = home.Children.IndexOf(CalendarPanel);
            home.Children.Remove(CalendarPanel);
            _calAway ??= CalendarAwayNote();
            Grid.SetColumn(_calAway, Grid.GetColumn(CalendarPanel));
            Grid.SetRow(_calAway, Grid.GetRow(CalendarPanel));
            home.Children.Insert(_calHomeIndex, _calAway);
            _calAway.Visibility = NavCalendar.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            CalendarPanel.Visibility = Visibility.Visible;
            CalPopBtn.Visibility = Visibility.Collapsed;

            _settings.CalWindowOpen = true;
            SaveSettingsQuietly();
            _calWindow = new CalendarWindow(_settings, SaveSettingsQuietly, CalendarPanel,
                isWeek: () => CalWeekView.IsChecked == true,
                setWeek: week => { if (week) CalWeekView.IsChecked = true; else CalDayView.IsChecked = true; },
                bringBack: CalendarBack,
                quitting: () => _quitting);
            _calWindow.Show();
            RefreshCalendarTab();
        }
        catch (Exception ex) { Log.Error("Calendar pop out", ex); CalendarBack(); }
    }

    /// <summary>The window closed: the Calendar page goes back where it was.</summary>
    private void CalendarBack()
    {
        _calWindow = null;
        try
        {
            if (_calHome == null || CalendarPanel.Parent != null) return;
            if (_calAway != null) _calHome.Children.Remove(_calAway);
            _calHome.Children.Insert(Math.Min(_calHomeIndex, _calHome.Children.Count), CalendarPanel);
            CalendarPanel.Visibility = NavCalendar.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            CalPopBtn.Visibility = Visibility.Visible;
            RefreshCalendarTab();
        }
        catch (Exception ex) { Log.Error("Calendar back", ex); }
    }

    private void ShowCalendarWindow()
    {
        if (_calWindow == null) return;
        if (_calWindow.WindowState == WindowState.Minimized) _calWindow.WindowState = WindowState.Normal;
        WindowFront.Bring(_calWindow);
    }

    /// <summary>What the Calendar page shows while the calendar is in its own window.</summary>
    private Border CalendarAwayNote()
    {
        var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(24) };
        b.SetResourceReference(Border.BackgroundProperty, "Panel");
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        s.Children.Add(new TextBlock { Text = "The calendar is open in its own window", FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        var sub = new TextBlock { Text = "Move it to any screen, keep it on top, or dock it to a side.", Margin = new Thickness(0, 6, 0, 14), HorizontalAlignment = HorizontalAlignment.Center };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        s.Children.Add(sub);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var show = new Button { Content = "Show it", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
        show.SetResourceReference(StyleProperty, "PrimaryButton");
        show.Click += (_, _) => ShowCalendarWindow();
        var back = new Button { Content = "Bring it back here", Padding = new Thickness(14, 5, 14, 5) };
        back.Click += (_, _) => _calWindow?.CloseBack();
        row.Children.Add(show); row.Children.Add(back);
        s.Children.Add(row);
        b.Child = s;
        return b;
    }

    /// <summary>At start: the calendar opens in its own window again if it was when Focus last closed.</summary>
    private void RestoreCalendarWindow()
    {
        if (_settings.CalWindowOpen) Dispatcher.BeginInvoke(new Action(PopOutCalendar), DispatcherPriority.ApplicationIdle);
    }
}
