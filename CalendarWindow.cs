using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace FocusApp;

/// <summary>
/// The Calendar in its own window (the ⧉ on the Calendar page): any size, any screen, its own taskbar button. Like the task
/// window, it can stay on top of other windows (the pin) or dock to the left or right edge of a screen, where it reserves
/// that strip the way the taskbar does. Made narrow, a week view turns into a day view, and back to the week when it's made
/// wide again. It shows the Calendar page itself (moved here while the window is open), so everything works the same.
/// </summary>
public sealed class CalendarWindow : Window
{
    /// <summary>Narrower than this, a week is hard to read: the window shows a day instead.</summary>
    private const double DayBelow = 720, WeekFrom = 780;

    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly Func<bool> _isWeek;
    private readonly Action<bool> _setWeek;
    private readonly Action _bringBack;
    private readonly Func<bool> _quitting;
    private readonly ContentControl _host = new();
    private readonly Button _pin = new() { Padding = new Thickness(8, 4, 8, 4), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13 };
    private readonly Button _dockBtn = new() { Padding = new Thickness(8, 4, 8, 4), FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, Margin = new Thickness(0, 0, 2, 0) };
    private readonly DispatcherTimer _resizeTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool _autoDay;

    public CalendarWindow(AppSettings settings, Action save, UIElement calendar, Func<bool> isWeek, Action<bool> setWeek, Action bringBack, Func<bool> quitting)
    {
        _settings = settings; _save = save; _isWeek = isWeek; _setWeek = setWeek; _bringBack = bringBack; _quitting = quitting;
        Title = "Focus · Calendar";
        Width = Math.Max(360, settings.CalWindowWidth); Height = Math.Max(360, settings.CalWindowHeight);
        MinWidth = 320; MinHeight = 320;
        if (!double.IsNaN(settings.CalWindowLeft) && !double.IsNaN(settings.CalWindowTop) && OnScreen(settings.CalWindowLeft, settings.CalWindowTop))
        { WindowStartupLocation = WindowStartupLocation.Manual; Left = settings.CalWindowLeft; Top = settings.CalWindowTop; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = settings.CalWindowOnTop;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 14;

        // A slim strip: back into Focus, dock, pin.
        var strip = new DockPanel { Margin = new Thickness(10, 6, 8, 0) };
        _pin.SetResourceReference(StyleProperty, "IconButton");
        _pin.Click += (_, _) => { if (_edge.Length > 0) return; Topmost = !Topmost; _settings.CalWindowOnTop = Topmost; _save(); PaintPin(); };
        DockPanel.SetDock(_pin, Dock.Right); strip.Children.Add(_pin);
        _dockBtn.SetResourceReference(StyleProperty, "IconButton");
        _dockBtn.Click += (_, _) => DockMenu();
        DockPanel.SetDock(_dockBtn, Dock.Right); strip.Children.Add(_dockBtn);
        var back = new Button { Content = "\uE73F", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 13, Padding = new Thickness(8, 4, 8, 4), ToolTip = "Put the calendar back in Focus" };
        back.SetResourceReference(StyleProperty, "IconButton");
        back.Click += (_, _) => CloseBack();
        DockPanel.SetDock(back, Dock.Right); strip.Children.Add(back);
        strip.Children.Add(new FrameworkElement()); // fills the middle
        PaintPin(); PaintDock();

        var root = new DockPanel();
        DockPanel.SetDock(strip, Dock.Top); root.Children.Add(strip);
        _host.Content = calendar;
        _host.Margin = new Thickness(8, 4, 8, 8);
        root.Children.Add(_host);
        Content = root;

        // Narrow: a day; wide again: back to the week (only when it was narrowing that switched it).
        SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width < DayBelow && _isWeek()) { _autoDay = true; _setWeek(false); }
            else if (e.NewSize.Width >= WeekFrom && _autoDay) { _autoDay = false; if (!_isWeek()) _setWeek(true); }
            if (_edge.Length > 0 && !_placing) { _resizeTimer.Stop(); _resizeTimer.Start(); }
        };
        _resizeTimer.Tick += (_, _) => { _resizeTimer.Stop(); if (_edge.Length > 0 && _registered) SetBarPos(); };

        Closing += (_, _) =>
        {
            if (_edge.Length > 0) { _settings.CalWindowWidth = ActualWidth; RemoveBar(); }
            else if (WindowState == WindowState.Normal) { _settings.CalWindowLeft = Left; _settings.CalWindowTop = Top; _settings.CalWindowWidth = Width; _settings.CalWindowHeight = Height; }
            // Closed with its ✕: the calendar goes back into Focus (and stays there next time). Focus quitting: it opens again next time.
            if (!_quitting()) _settings.CalWindowOpen = false;
            _save();
        };
        Closed += (_, _) =>
        {
            RemoveBar();
            _host.Content = null; // free the Calendar page so it can go back
            _bringBack();
        };
        if (Application.Current != null) Application.Current.Exit += (_, _) => RemoveBar();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            if (_settings.CalWindowDock is "left" or "right") Dispatcher.BeginInvoke(new Action(() => DockTo(_settings.CalWindowDock)), DispatcherPriority.Loaded);
        };
        StateChanged += (_, _) =>
        {
            if (_edge.Length == 0) return;
            if (WindowState == WindowState.Maximized) { WindowState = WindowState.Normal; return; }
            if (WindowState == WindowState.Minimized) { RemoveBar(); return; }
            Dispatcher.BeginInvoke(new Action(() => DockTo(_edge)), DispatcherPriority.Loaded);
        };
    }

    /// <summary>Closes the window and puts the calendar back on the Calendar page.</summary>
    public void CloseBack()
    {
        _settings.CalWindowOpen = false;
        Close();
    }

    private static bool OnScreen(double left, double top) =>
        left > SystemParameters.VirtualScreenLeft - 50 && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80 &&
        top > SystemParameters.VirtualScreenTop - 20 && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;

    private void PaintPin()
    {
        _pin.Content = Topmost ? "\uE840" : "\uE718";
        _pin.ToolTip = _edge.Length > 0 ? "Docked: always visible" : Topmost ? "On top of other windows (click to let it go behind)" : "Keep on top of other windows";
        _pin.Opacity = Topmost ? 1 : 0.6;
    }

    // ---------- Docking: an app bar, like the taskbar (as in the task window) ----------

    private string _edge = "";
    private bool _registered, _placing;
    private int _callback;
    private IntPtr _hwnd;

    private void PaintDock()
    {
        _dockBtn.Content = _edge == "left" ? "\uE8A0" : _edge == "right" ? "\uE89F" : "\uE8A7";
        _dockBtn.ToolTip = _edge.Length > 0 ? $"Docked to the {_edge} of the screen: click to move or undock" : "Dock to the side of the screen";
        _dockBtn.Opacity = _edge.Length > 0 ? 1 : 0.6;
    }

    private void DockMenu()
    {
        var menu = new ContextMenu { PlacementTarget = _dockBtn, Placement = PlacementMode.Bottom };
        void Add(string text, string edge, bool on)
        {
            var item = new MenuItem { Header = text, IsCheckable = true, IsChecked = on };
            item.Click += (_, _) =>
            {
                if (edge.Length == 0) { if (_edge.Length > 0) Undock(); return; }
                if (_edge.Length > 0 && _edge != edge) RemoveBar();
                DockTo(edge);
            };
            menu.Items.Add(item);
        }
        Add("Dock to the left", "left", _edge == "left");
        Add("Dock to the right", "right", _edge == "right");
        menu.Items.Add(new Separator());
        Add("Undock", "", _edge.Length == 0);
        menu.IsOpen = true;
    }

    private void DockTo(string edge)
    {
        try
        {
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            if (WindowState == WindowState.Minimized) return; // docks again when restored
            _edge = edge;
            _settings.CalWindowDock = edge;
            _save();
            Topmost = true; // a docked bar stays visible
            if (!_registered)
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (_callback == 0) _callback = RegisterWindowMessage("FocusCalendarWindowAppBar");
                var abd = NewData(hwnd);
                abd.uCallbackMessage = _callback;
                SHAppBarMessage(ABM_NEW, ref abd);
                _registered = true;
            }
            SetBarPos();
        }
        catch (Exception ex) { Log.Error("Calendar window dock", ex); }
        PaintDock(); PaintPin();
    }

    private void Undock()
    {
        string was = _edge;
        RemoveBar();
        _edge = "";
        _settings.CalWindowDock = "";
        _save();
        Topmost = _settings.CalWindowOnTop;
        Height = Math.Max(400, Math.Min(_settings.CalWindowHeight, SystemParameters.WorkArea.Height - 80));
        Top += 40;
        Left += was == "right" ? -40 : 40;
        PaintDock(); PaintPin();
    }

    private void RemoveBar()
    {
        if (!_registered) return;
        try { var abd = NewData(_hwnd != IntPtr.Zero ? _hwnd : new WindowInteropHelper(this).Handle); SHAppBarMessage(ABM_REMOVE, ref abd); }
        catch (Exception ex) { Log.Error("Calendar window undock", ex); }
        _registered = false;
    }

    /// <summary>Takes the strip at the edge of this window's screen (in the screen's own pixels) and moves the window into it.</summary>
    private void SetBarPos()
    {
        if (!_registered) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info)) return;
        var screen = info.rcMonitor;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int width = (int)Math.Round(Math.Clamp(ActualWidth > 0 ? ActualWidth : _settings.CalWindowWidth, 320, 1400) * scale);
        var abd = NewData(hwnd);
        abd.uEdge = _edge == "left" ? ABE_LEFT : ABE_RIGHT;
        abd.rc = _edge == "left" ? new RECT { left = screen.left, top = screen.top, right = screen.left + width, bottom = screen.bottom }
                                 : new RECT { left = screen.right - width, top = screen.top, right = screen.right, bottom = screen.bottom };
        SHAppBarMessage(ABM_QUERYPOS, ref abd);
        if (_edge == "left") abd.rc.right = abd.rc.left + width; else abd.rc.left = abd.rc.right - width;
        SHAppBarMessage(ABM_SETPOS, ref abd);
        _placing = true;
        SetWindowPos(hwnd, IntPtr.Zero, abd.rc.left, abd.rc.top, abd.rc.right - abd.rc.left, abd.rc.bottom - abd.rc.top, 0x0004 | 0x0010);
        Dispatcher.BeginInvoke(new Action(() => _placing = false), DispatcherPriority.Background);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_registered && _callback != 0 && msg == _callback && wParam.ToInt64() == ABN_POSCHANGED)
            Dispatcher.BeginInvoke(new Action(SetBarPos), DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    private static APPBARDATA NewData(IntPtr hwnd) => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd };

    private const int ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABE_LEFT = 0, ABE_RIGHT = 2, ABN_POSCHANGED = 1;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct APPBARDATA { public int cbSize; public IntPtr hWnd; public int uCallbackMessage; public int uEdge; public RECT rc; public IntPtr lParam; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public int dwFlags; }

    [DllImport("shell32.dll")] private static extern IntPtr SHAppBarMessage(int dwMessage, ref APPBARDATA pData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string msg);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, int flags);
}
