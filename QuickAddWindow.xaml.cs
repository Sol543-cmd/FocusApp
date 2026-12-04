using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;

namespace FocusApp;

/// <summary>The small "add a task" box that the quick-add key opens over whatever you're doing.</summary>
public partial class QuickAddWindow : Window
{
    private readonly Action<string> _add;
    private readonly Action<DateTime>? _goToDate;
    private bool _closing, _hintShown;

    /// <param name="goToDate">When given, "d" and a date (d dec 11, D next friday, d 12/25) opens the calendar there instead of adding a task.</param>
    public QuickAddWindow(Action<string> add, Action<DateTime>? goToDate = null)
    {
        InitializeComponent();
        _add = add;
        _goToDate = goToDate;
        Loaded += (_, _) =>
        {
            Activate();
            InputBox.Focus();
        };
        Deactivated += (_, _) => CloseOnce();
        Closing += (_, _) => _closing = true;
    }

    /// <summary>Closes the box (safe to call more than once, for example when clicking away while closing).</summary>
    private void CloseOnce()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseOnce();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            string text = InputBox.Text.Trim();
            if (TryDate(text, out var date))
            {
                CloseOnce();
                _goToDate!(date);
                return;
            }
            if (text.Length == 0)
            {
                CloseOnce();
                return;
            }
            _add(text);
            _hintShown = false;
            AddedText.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
            AddedText.Text = "Added. Type another, or press Esc.";
            InputBox.Text = "";
        }
    }

    /// <summary>"d" (or "D"), a space and a date Focus can read; anything else is a task as usual.</summary>
    private bool TryDate(string text, out DateTime date)
    {
        date = default;
        if (_goToDate == null) return false;
        var m = Regex.Match(text.Trim(), @"^[dD]\s+(.+)$");
        return m.Success && DateGuess.TryParse(m.Groups[1].Value, DateTime.Today, out date);
    }

    /// <summary>While you type "d" and a date, a line under the box says which day Enter will open.</summary>
    private void InputBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (TryDate(InputBox.Text, out var date))
        {
            AddedText.Text = $"Enter: open your calendar on {date:dddd, MMMM d, yyyy}";
            AddedText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "FocusBrush");
            _hintShown = true;
        }
        else if (_hintShown)
        {
            AddedText.Text = "";
            AddedText.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
            _hintShown = false;
        }
    }

    /// <summary>The line at the top (the personal quick-add box says "Add a personal task").</summary>
    public void SetHeading(string text) => HeadingText.Text = text;
}
