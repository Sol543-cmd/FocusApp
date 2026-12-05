using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace FocusApp;

/// <summary>
/// Biblical Mastery Academy (tutor.biblicalmastery.academy) inside Focus: large and centered on the screen you're working
/// on, with the rest of that screen dimmed, the way Greek practice comes up. Its own browser profile keeps you signed in.
/// At a timeline time it's locked for 3 minutes: Done unlocks after that, and Done marks the round done. Opened from the
/// menu it isn't locked. If a call starts while it's locked, it can close straight away and comes back after the call. Two windows: a dimming layer, and BMA above it (the Edge engine can't draw in a see-through window).
/// </summary>
public sealed class BmaWindow : Window
{
    public const string Home = "https://tutor.biblicalmastery.academy/";
    public static readonly TimeSpan LockTime = TimeSpan.FromMinutes(3);

    private static BmaWindow? _open;
    public static bool IsShowing => _open != null;
    /// <summary>When the window on screen opened (for the end-of-day reset).</summary>
    public static DateTime OpenedAt { get; private set; } = DateTime.MinValue;

    private static CoreWebView2Environment? _env;
    private static string ProfileFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FocusApp", "BMA");

    private readonly Window _shade;
    private System.Drawing.Rectangle _screen;
    private readonly Action<bool> _finished;
    private readonly DateTime _unlockAt;
    private readonly Button _done = new() { Padding = new Thickness(18, 6, 18, 6), FontSize = 14, MinWidth = 150 };
    private readonly TextBlock _note = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
    private readonly Microsoft.Web.WebView2.Wpf.WebView2 _web = new();
    private readonly Grid _body = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _closing, _wasDone, _callOpen;

    /// <summary>Opens BMA (does nothing if it's already open). <paramref name="locked"/>: Done waits 3 minutes.</summary>
    public static void Open(bool locked, Action<bool> finished)
    {
        if (_open != null) { _open.Activate(); return; }
        var screen = VocabWindow.WorkingScreenBounds();
        Window? shade = null;
        try
        {
            shade = new Window
            {
                WindowStyle = WindowStyle.None, AllowsTransparency = true, ResizeMode = ResizeMode.NoResize, Topmost = true,
                ShowInTaskbar = false, Title = "Focus", ShowActivated = false
            };
            shade.SetResourceReference(BackgroundProperty, "Shade");
            shade.SourceInitialized += (_, _) => Fit(shade, screen);
            shade.Show();
            Fit(shade, screen);
            var w = new BmaWindow(shade, screen, locked, finished);
            _open = w;
            OpenedAt = DateTime.Now;
            w.Show();
            WindowFront.Bring(w);
        }
        catch (Exception ex)
        {
            Log.Error("BmaWindow.Open", ex);
            _open = null;
            try { shade?.Close(); } catch { }
            finished(false);
        }
    }

    /// <summary>The practice day ended while BMA was left open with nobody at the computer: it closes, not done.</summary>
    public static void CloseForToday() => _open?.Finish(done: false);

    private static void Fit(Window w, System.Drawing.Rectangle r)
    {
        var source = PresentationSource.FromVisual(w);
        double sx = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1, sy = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1;
        w.Left = r.Left * sx; w.Top = r.Top * sy; w.Width = r.Width * sx; w.Height = r.Height * sy;
    }

    private BmaWindow(Window shade, System.Drawing.Rectangle screen, bool locked, Action<bool> finished)
    {
        _shade = shade;
        _screen = screen;
        _finished = finished;
        _unlockAt = locked ? DateTime.Now + LockTime : DateTime.MinValue;
        Owner = shade; // always just above the dimming layer
        Title = "Biblical Mastery Academy";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        SetResourceReference(BorderBrushProperty, "Line");
        BorderThickness = new Thickness(1);

        var bar = new DockPanel { Margin = new Thickness(18, 10, 14, 10) };
        _done.Click += (_, _) =>
        {
            if (DateTime.Now >= _unlockAt) Finish(done: true);
            else if (_callOpen) Finish(done: false); // a call started: it comes back 5 minutes after the call
        };
        DockPanel.SetDock(_done, Dock.Right);
        bar.Children.Add(_done);
        _note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        DockPanel.SetDock(_note, Dock.Right);
        bar.Children.Add(_note);
        var reload = new Button { Content = "⟳", ToolTip = "Reload", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        reload.Click += (_, _) => { try { _web.CoreWebView2?.Reload(); } catch { } };
        DockPanel.SetDock(reload, Dock.Left);
        var back = new Button { Content = "‹", ToolTip = "Back", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 0) };
        back.Click += (_, _) => { try { if (_web.CoreWebView2?.CanGoBack == true) _web.CoreWebView2.GoBack(); } catch { } };
        DockPanel.SetDock(back, Dock.Left);
        bar.Children.Add(back);
        bar.Children.Add(reload);
        bar.Children.Add(new TextBlock { Text = "Biblical Mastery Academy", FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        _body.Children.Add(_web);
        root.Children.Add(_body);
        Content = root;

        SourceInitialized += (_, _) => Place();
        Loaded += async (_, _) =>
        {
            Place(); Activate();
            PracticeScreens.Begin(this, _screen, MoveTo); // other screens dimmed; click one to do BMA there
            await StartBrowser();
        };
        Closing += (_, e) => { if (!_closing) e.Cancel = true; }; // only Done (or the end-of-day reset) closes it
        PreviewKeyDown += (_, e) => { if (e.Key == Key.System && e.SystemKey == Key.F4) e.Handled = true; };
        _tick.Tick += (_, _) => PaintDone();
        _tick.Start();
        PaintDone();
    }

    /// <summary>Moves BMA (and its dimming) onto another screen.</summary>
    private void MoveTo(System.Drawing.Rectangle screen)
    {
        _screen = screen;
        PracticeScreens.Place(_shade, screen, activate: false);
        PracticeScreens.Place(this, PracticeScreens.Centered(screen, 0.9, 1500, 1000, PracticeScreens.ScaleOf(screen)));
    }

    /// <summary>Large and centered: 90% of the screen, at most 1500 × 1000.</summary>
    private void Place()
    {
        var source = PresentationSource.FromVisual(_shade) ?? PresentationSource.FromVisual(this);
        double sx = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1, sy = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1;
        double sw = _screen.Width * sx, sh = _screen.Height * sy;
        Width = Math.Min(1500, sw * 0.9); Height = Math.Min(1000, sh * 0.9);
        Left = _screen.Left * sx + (sw - Width) / 2; Top = _screen.Top * sy + (sh - Height) / 2;
    }

    private void PaintDone()
    {
        var left = _unlockAt - DateTime.Now;
        // A call started (Teams, Zoom… using the mic or camera): BMA can close right away and comes back after the call.
        _callOpen = left > TimeSpan.Zero && CallDetector.OnCall;
        if (_callOpen)
        {
            _done.IsEnabled = true;
            _done.Content = "Close for the call";
            _done.ClearValue(StyleProperty);
            _note.Text = "It comes back 5 minutes after your call";
        }
        else if (left > TimeSpan.Zero)
        {
            _done.IsEnabled = false;
            _done.Content = $"Done in {(int)left.TotalMinutes}:{left.Seconds:00}";
            _done.ClearValue(StyleProperty);
            _note.Text = "Practice for at least 3 minutes";
        }
        else
        {
            _done.IsEnabled = true;
            _done.Content = "Done";
            _done.SetResourceReference(StyleProperty, "PrimaryButton");
            _note.Text = "";
            _tick.Stop();
        }
    }

    private async System.Threading.Tasks.Task StartBrowser()
    {
        try
        {
            Directory.CreateDirectory(ProfileFolder);
            _env ??= await CoreWebView2Environment.CreateAsync(null, ProfileFolder);
            await _web.EnsureCoreWebView2Async(_env);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            // The tutor may use your microphone: allow it for BMA only.
            core.PermissionRequested += (_, e) =>
            {
                bool bma = Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Host.EndsWith("biblicalmastery.academy", StringComparison.OrdinalIgnoreCase);
                if (bma && e.PermissionKind is CoreWebView2PermissionKind.Microphone or CoreWebView2PermissionKind.ClipboardRead or CoreWebView2PermissionKind.Notifications)
                    e.State = e.PermissionKind == CoreWebView2PermissionKind.Notifications ? CoreWebView2PermissionState.Deny : CoreWebView2PermissionState.Allow;
            };
            // Sign-in windows (Google, Microsoft…) open as small windows above BMA, sharing the same signed-in profile.
            core.NewWindowRequested += async (_, e) =>
            {
                var deferral = e.GetDeferral();
                try
                {
                    var popup = new Window { Owner = this, Width = 560, Height = 720, Topmost = true, ShowInTaskbar = false, Title = "Sign in", WindowStartupLocation = WindowStartupLocation.CenterOwner };
                    var view = new Microsoft.Web.WebView2.Wpf.WebView2();
                    popup.Content = view;
                    popup.Show();
                    await view.EnsureCoreWebView2Async(_env);
                    view.CoreWebView2.WindowCloseRequested += (_, _) => popup.Close();
                    e.NewWindow = view.CoreWebView2;
                    e.Handled = true;
                }
                catch (Exception ex) { Log.Error("BMA sign-in window", ex); e.Handled = true; core.Navigate(e.Uri); }
                finally { deferral.Complete(); }
            };
            core.Navigate(Home);
        }
        catch (Exception ex)
        {
            Log.Error("BMA browser", ex);
            _body.Children.Clear();
            var help = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 520 };
            help.Children.Add(new TextBlock { Text = "BMA couldn't open here", FontSize = 22, FontWeight = FontWeights.SemiBold });
            help.Children.Add(new TextBlock
            {
                Text = "Focus shows BMA with Microsoft Edge WebView2, which comes with Windows 10 and 11. If it's missing, install \"WebView2 Runtime\" from Microsoft, " +
                       "or open BMA in your browser for now.",
                TextWrapping = TextWrapping.Wrap, FontSize = 14, Margin = new Thickness(0, 10, 0, 14)
            });
            var open = new Button { Content = "Open BMA in my browser", HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(16, 6, 16, 6) };
            open.SetResourceReference(StyleProperty, "PrimaryButton");
            open.Click += (_, _) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Home) { UseShellExecute = true }); } catch { } };
            help.Children.Add(open);
            _body.Children.Add(help);
        }
    }

    private void Finish(bool done)
    {
        if (_closing) return;
        _closing = true;
        _wasDone = done;
        _tick.Stop();
        _open = null;
        try { _web.Dispose(); } catch { }
        try { Close(); } catch { }
        try { _shade.Close(); } catch { }
        try { _finished(_wasDone); } catch (Exception ex) { Log.Error("BmaWindow finished", ex); }
    }
}
