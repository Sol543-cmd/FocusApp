using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace FocusApp;

/// <summary>
/// While practice is on screen (Greek words, alphabet, concepts, BMA, Books practice, Book flashcards, Timeline), every
/// other screen is dimmed and can't be clicked, so practice can't be put off by working on another monitor. Each dimmed
/// screen says "Click to practice here": one click moves the practice there (and the screen it left is dimmed instead).
/// Practice never pops up during a call (see <see cref="CallDetector"/>), so this never blocks a meeting.
/// </summary>
public sealed class PracticeScreens
{
    private static PracticeScreens? _active;

    private readonly Window _practice;
    private readonly Action<System.Drawing.Rectangle> _move;
    private System.Drawing.Rectangle _current;
    private readonly List<Window> _shades = new();
    private bool _ended;

    /// <summary>Dims every screen but <paramref name="current"/> until <paramref name="practice"/> closes.</summary>
    /// <param name="move">Moves the practice onto a screen (its bounds in pixels).</param>
    public static void Begin(Window practice, System.Drawing.Rectangle current, Action<System.Drawing.Rectangle> move)
    {
        try
        {
            _active?.End();
            var s = new PracticeScreens(practice, current, move);
            _active = s;
            practice.Closed += (_, _) => s.End();
            s.Rebuild();
        }
        catch (Exception ex) { Log.Error("PracticeScreens.Begin", ex); }
    }

    private PracticeScreens(Window practice, System.Drawing.Rectangle current, Action<System.Drawing.Rectangle> move)
    {
        _practice = practice; _current = current; _move = move;
    }

    private void End()
    {
        if (_ended) return;
        _ended = true;
        if (_active == this) _active = null;
        CloseShades();
    }

    private void CloseShades()
    {
        foreach (var w in _shades) { try { w.Close(); } catch { } }
        _shades.Clear();
    }

    /// <summary>A shade on every screen except the practice's.</summary>
    private void Rebuild()
    {
        CloseShades();
        if (_ended) return;
        foreach (var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var bounds = screen.Bounds;
            if (bounds == _current || bounds.Contains(Center(_current))) continue;
            _shades.Add(Shade(bounds));
        }
    }

    private static System.Drawing.Point Center(System.Drawing.Rectangle r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);

    private Window Shade(System.Drawing.Rectangle bounds)
    {
        var label = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(14), Padding = new Thickness(26, 16, 26, 18), BorderThickness = new Thickness(1)
        };
        label.SetResourceReference(Border.BackgroundProperty, "Panel");
        label.SetResourceReference(Border.BorderBrushProperty, "Line");
        var text = new StackPanel();
        var title = new TextBlock { Text = "Click to practice here", FontSize = 20, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        var sub = new TextBlock { Text = "Practice is open on another screen", FontSize = 13, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        text.Children.Add(title); text.Children.Add(sub);
        label.Child = text;

        var w = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, ResizeMode = ResizeMode.NoResize, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, Title = "Focus", Cursor = Cursors.Hand, Content = new Grid { Children = { label } }
        };
        w.SetResourceReference(Window.BackgroundProperty, "Shade");
        w.SourceInitialized += (_, _) => Place(w, bounds, activate: false);
        w.MouseLeftButtonUp += (_, _) => MoveHere(bounds);
        w.Show();
        Place(w, bounds, activate: false);
        return w;
    }

    private void MoveHere(System.Drawing.Rectangle bounds)
    {
        if (_ended) return;
        try
        {
            _current = bounds;
            _move(bounds);
            Rebuild();
            _practice.Activate();
        }
        catch (Exception ex) { Log.Error("PracticeScreens.Move", ex); }
    }

    // ---------- Placing windows in screen pixels (right on screens with different scaling) ----------

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static readonly IntPtr TopMost = new(-1);
    private const uint NoActivate = 0x0010;

    /// <summary>Puts a window exactly on a rectangle of the screen (in pixels), on top.</summary>
    public static void Place(Window w, System.Drawing.Rectangle r, bool activate = true)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return;
        SetWindowPos(hwnd, TopMost, r.Left, r.Top, r.Width, r.Height, activate ? 0u : NoActivate);
    }

    /// <summary>A rectangle of <paramref name="share"/> of a screen (at most max pixels × scale), centered on it.</summary>
    public static System.Drawing.Rectangle Centered(System.Drawing.Rectangle screen, double share, int maxWidthDip, int maxHeightDip, double scale)
    {
        int w = (int)Math.Min(screen.Width * share, maxWidthDip * scale), h = (int)Math.Min(screen.Height * share, maxHeightDip * scale);
        return new System.Drawing.Rectangle(screen.Left + (screen.Width - w) / 2, screen.Top + (screen.Height - h) / 2, w, h);
    }

    /// <summary>How many pixels a screen has per WPF unit (its Windows scaling: 1.0, 1.25, 1.5…).</summary>
    public static double ScaleOf(System.Drawing.Rectangle screen)
    {
        try
        {
            var mon = MonitorFromPoint(new PointStruct { X = screen.Left + screen.Width / 2, Y = screen.Top + screen.Height / 2 }, 2);
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out uint dpi, out _) == 0 && dpi > 0) return dpi / 96.0;
        }
        catch { }
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(PointStruct pt, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
}
