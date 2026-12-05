using System;
using System.Collections.Generic;

namespace FocusApp;

/// <summary>
/// Biblical Mastery Academy at the times on its practice timeline (Training page), like Greek practice: never in
/// meetings, breaks, lunch or calls, and not on days with training off. At a timeline time it stays up 3 minutes before
/// Done unlocks; from the dashboard's Training menu or the Training page it opens unlocked.
/// </summary>
public partial class MainWindow
{
    /// <summary>A timeline round (<paramref name="slot"/> ≥ 0): locked for 3 minutes, and Done marks the round done.</summary>
    private void StartBmaRound(int slot)
    {
        if (BmaWindow.IsShowing) return;
        if (slot >= 0) MarkBmaSlot(slot, true);
        BmaWindow.Open(locked: slot >= 0, finished: done =>
        {
            if (slot < 0) return;
            if (done) PublishPracticeDone("bma", slot);
            else MarkBmaSlot(slot, false); // closed by the end-of-day reset: not done
            try { RefreshDayViews(); if (NavTraining.IsChecked == true) RefreshTraining(); } catch (Exception ex) { Log.Error("BMA: refresh", ex); }
        });
    }

    /// <summary>From the dashboard's Training menu or the Training page: opens BMA now, not locked.</summary>
    private void StartBma() => StartBmaRound(-1);

    private void MarkBmaSlot(int slot, bool done)
    {
        var d = DoneToday(_settings.BmaDone);
        if (done) d.Add(slot); else d.Remove(slot);
        _settings.BmaDone = DoneRecord(d);
        SaveSettingsQuietly();
    }
}
