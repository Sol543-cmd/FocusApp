using System;
using System.Linq;
using Microsoft.Win32;

namespace FocusApp;

/// <summary>
/// Whether you're on a call: another app (Teams, Zoom, a browser meeting, a phone call through the PC) is using the
/// microphone or camera right now. Windows keeps this under "privacy" in the registry: an app that has started using
/// the mic or camera and not stopped has a start time and no stop time. Focus's own BMA window doesn't count.
/// Practice pop-ups wait while you're on a call, then come up 5 minutes after it ends.
/// </summary>
public static class CallDetector
{
    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

    private static DateTime _checkedAt = DateTime.MinValue;
    private static bool _onCall;
    private static DateTime _lastOnCall = DateTime.MinValue;

    /// <summary>True while another app is using the mic or camera (checked at most every 10 seconds).</summary>
    public static bool OnCall
    {
        get
        {
            if (DateTime.Now - _checkedAt < TimeSpan.FromSeconds(10)) return _onCall;
            _checkedAt = DateTime.Now;
            try { _onCall = InUse("microphone") || InUse("webcam"); }
            catch (Exception ex) { Log.Error("CallDetector", ex); _onCall = false; }
            if (_onCall) _lastOnCall = DateTime.Now;
            return _onCall;
        }
    }

    /// <summary>True while on a call, and for <paramref name="after"/> once it ends.</summary>
    public static bool OnCallOrJustEnded(TimeSpan after) => OnCall || DateTime.Now - _lastOnCall < after;

    private static bool InUse(string capability)
    {
        using var root = Registry.CurrentUser.OpenSubKey(Store + capability);
        if (root == null) return false;
        foreach (var name in root.GetSubKeyNames())
        {
            using var app = root.OpenSubKey(name);
            if (app == null) continue;
            if (name.Equals("NonPackaged", StringComparison.OrdinalIgnoreCase))
            {
                // Desktop apps: one key per program, named by its path with # for \.
                foreach (var exe in app.GetSubKeyNames())
                {
                    if (IsFocus(exe)) continue;
                    using var k = app.OpenSubKey(exe);
                    if (Active(k)) return true;
                }
            }
            else if (Active(app)) return true; // Store apps (the new Teams, Camera, Phone Link…)
        }
        return false;
    }

    /// <summary>Focus itself, and the Edge engine inside it while the BMA window is open (BMA's tutor may use the mic).</summary>
    private static bool IsFocus(string exeKey)
    {
        string path = exeKey.Replace('#', '\\');
        if (path.EndsWith("\\FocusApp.exe", StringComparison.OrdinalIgnoreCase)) return true;
        return BmaWindow.IsShowing && path.EndsWith("\\msedgewebview2.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Active(RegistryKey? k)
    {
        if (k == null) return false;
        long start = ToLong(k.GetValue("LastUsedTimeStart")), stop = ToLong(k.GetValue("LastUsedTimeStop"));
        if (start <= 0 || stop != 0) return false;
        // A program that crashed mid-call can leave a start with no stop: ignore anything older than 12 hours.
        try { return DateTime.UtcNow - DateTime.FromFileTimeUtc(start) < TimeSpan.FromHours(12); }
        catch { return false; }
    }

    private static long ToLong(object? v) => v switch { long l => l, int i => i, byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0), _ => 0 };
}
