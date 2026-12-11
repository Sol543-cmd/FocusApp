using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace FocusApp;

/// <summary>The two Bibles in the Scripture popup (BSB, KJV), built into Focus: [book][chapter][verse].</summary>
public static class Bible
{
    public static readonly string[] Translations = { "BSB", "KJV" };
    private static readonly Dictionary<string, string[][][]> Loaded = new();

    /// <summary>Genesis … Revelation, in order (numbered books with their number).</summary>
    public static readonly string[] Names =
    {
        "Genesis", "Exodus", "Leviticus", "Numbers", "Deuteronomy", "Joshua", "Judges", "Ruth", "1 Samuel", "2 Samuel", "1 Kings", "2 Kings",
        "1 Chronicles", "2 Chronicles", "Ezra", "Nehemiah", "Esther", "Job", "Psalms", "Proverbs", "Ecclesiastes", "Song of Songs", "Isaiah",
        "Jeremiah", "Lamentations", "Ezekiel", "Daniel", "Hosea", "Joel", "Amos", "Obadiah", "Jonah", "Micah", "Nahum", "Habakkuk", "Zephaniah",
        "Haggai", "Zechariah", "Malachi", "Matthew", "Mark", "Luke", "John", "Acts", "Romans", "1 Corinthians", "2 Corinthians", "Galatians",
        "Ephesians", "Philippians", "Colossians", "1 Thessalonians", "2 Thessalonians", "1 Timothy", "2 Timothy", "Titus", "Philemon", "Hebrews",
        "James", "1 Peter", "2 Peter", "1 John", "2 John", "3 John", "Jude", "Revelation"
    };

    /// <summary>The Bible to show (BSB unless you picked KJV), remembered on this computer.</summary>
    public static string Chosen
    {
        get { try { var v = File.ReadAllText(ChoiceFile).Trim(); return Translations.Contains(v) ? v : "BSB"; } catch { return "BSB"; } }
        set { try { Directory.CreateDirectory(Path.GetDirectoryName(ChoiceFile)!); File.WriteAllText(ChoiceFile, value); } catch { } }
    }
    private static string ChoiceFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FocusApp", "bible.txt");

    public static string[][][] Get(string translation)
    {
        if (Loaded.TryGetValue(translation, out var b)) return b;
        using var raw = typeof(Bible).Assembly.GetManifestResourceStream($"FocusApp.Bible.{translation.ToLowerInvariant()}.json.gz")
                        ?? throw new InvalidOperationException("Bible not found: " + translation);
        using var gz = new GZipStream(raw, CompressionMode.Decompress);
        b = JsonSerializer.Deserialize<string[][][]>(gz) ?? throw new InvalidOperationException("Bible unreadable: " + translation);
        Loaded[translation] = b;
        return b;
    }
}

/// <summary>
/// A Scripture reference clicked anywhere in Focus: the whole chapter (BSB or KJV), the referenced verses marked and the rest
/// a little grey, scrolled to the verses. "Open in Logos" at the bottom opens the passage in your default Logos Bible.
/// Esc or clicking outside closes it.
/// </summary>
public sealed class ScripturePopup : Window
{
    private static ScripturePopup? _open;

    private readonly string _logos;
    private readonly int _book;
    private readonly List<(int C1, int V1, int C2, int V2)> _parts;
    private readonly FlowDocumentScrollViewer _viewer = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, IsToolBarVisible = false, IsSelectionEnabled = true };
    private readonly StackPanel _toggle = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _which = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
    private bool _closing;

    /// <summary>Shows a passage given in Logos form ("Jn3.16-18", "1Co13", "Ro8.1,5"). Falls back to Logos if it can't be read.</summary>
    public static void Show(string logos)
    {
        try
        {
            _open?.CloseNow();
            if (!TryParse(logos, out int book, out var parts)) { ScriptureLinks.OpenInLogos(logos); return; }
            var owner = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w is not ScripturePopup) ?? Application.Current?.MainWindow;
            var w = new ScripturePopup(logos, book, parts, Label(book, logos));
            if (owner != null && owner.IsVisible) { w.Owner = owner; w.Topmost = owner.Topmost; }
            _open = w;
            w.Show();
            w.Activate();
        }
        catch (Exception ex) { Log.Error("ScripturePopup", ex); ScriptureLinks.OpenInLogos(logos); }
    }

    /// <summary>"John 3:16–18, 20" from "Jn3.16-18,20".</summary>
    private static string Label(int book, string logos)
    {
        string spec = Regex.Replace(logos, @"^[1-3]?[A-Za-z]+", "").Replace('.', ':').Replace("-", "\u2013").Replace(",", ", ");
        string name = book == 18 && !spec.Contains('\u2013') && !spec.Contains(',') ? "Psalm" : Bible.Names[book];
        return name + " " + spec;
    }

    /// <summary>"Jn3.16-18,20" → book index and parts (verse 0 = the whole chapter).</summary>
    private static bool TryParse(string logos, out int book, out List<(int, int, int, int)> parts)
    {
        book = -1; parts = new();
        var m = Regex.Match(logos, @"^([1-3]?[A-Za-z]+)(\d.*)$");
        if (!m.Success || (book = ScriptureLinks.BookIndex(m.Groups[1].Value)) < 0) return false;
        int chapters = Bible.Get("BSB")[book].Length;
        var pieces = m.Groups[2].Value.Split(',');
        var first = Regex.Match(pieces[0], @"^(\d+)(?:\.(\d+)[a-c]?)?(?:-(\d+)(?:\.(\d+))?[a-c]?)?$");
        if (!first.Success) return false;
        int c = int.Parse(first.Groups[1].Value);
        bool hasVerse = first.Groups[2].Success;
        if (!hasVerse && chapters == 1)
        {
            // Jude 3 is verse 3.
            int v = c, v2 = first.Groups[3].Success ? int.Parse(first.Groups[3].Value) : v;
            parts.Add((1, v, 1, v2));
        }
        else if (!hasVerse)
        {
            int c2 = first.Groups[3].Success ? int.Parse(first.Groups[3].Value) : c;
            parts.Add((c, 0, c2, 0));
        }
        else
        {
            int v = int.Parse(first.Groups[2].Value);
            if (first.Groups[4].Success) parts.Add((c, v, int.Parse(first.Groups[3].Value), int.Parse(first.Groups[4].Value)));
            else parts.Add((c, v, c, first.Groups[3].Success ? int.Parse(first.Groups[3].Value) : v));
            foreach (var p in pieces.Skip(1))
            {
                var x = Regex.Match(p, @"^(\d+)[a-c]?(?:-(\d+)[a-c]?)?$");
                if (x.Success) parts.Add((parts[0].Item3, int.Parse(x.Groups[1].Value), parts[0].Item3, x.Groups[2].Success ? int.Parse(x.Groups[2].Value) : int.Parse(x.Groups[1].Value)));
            }
        }
        return parts.All(p => p.Item1 >= 1 && p.Item3 <= chapters && p.Item3 >= p.Item1);
    }

    private ScripturePopup(string logos, int book, List<(int, int, int, int)> parts, string shown)
    {
        _logos = logos; _book = book; _parts = parts;
        Title = shown;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false; Width = 640; Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var card = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Margin = new Thickness(16),
                                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.35 } };
        card.SetResourceReference(Border.BackgroundProperty, "Panel");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        card.SetResourceReference(TextElement.ForegroundProperty, "Text");

        var head = new DockPanel { Margin = new Thickness(20, 12, 12, 10), LastChildFill = true };
        var x = new Button { Content = "✕", Padding = new Thickness(10, 3, 10, 4), ToolTip = "Close (Esc)", Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        x.Click += (_, _) => CloseNow();
        DockPanel.SetDock(x, Dock.Right); head.Children.Add(x);
        DockPanel.SetDock(_toggle, Dock.Right); head.Children.Add(_toggle);
        head.Children.Add(new TextBlock { Text = shown, FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

        var foot = new DockPanel { Margin = new Thickness(18, 8, 14, 12) };
        var logosBtn = new Button { Padding = new Thickness(12, 5, 12, 6), ToolTip = "Opens in your default Bible in Logos" };
        var lp = new StackPanel { Orientation = Orientation.Horizontal };
        lp.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromRgb(0xC8, 0x10, 0x2E)), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
        lp.Children.Add(new TextBlock { Text = "Open in Logos", FontWeight = FontWeights.SemiBold });
        logosBtn.Content = lp;
        logosBtn.Click += (_, _) => { ScriptureLinks.OpenInLogos(_logos); CloseNow(); };
        DockPanel.SetDock(logosBtn, Dock.Right); foot.Children.Add(logosBtn);
        _which.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        foot.Children.Add(_which);

        var lineTop = new Border { Height = 1 }; lineTop.SetResourceReference(Border.BackgroundProperty, "Line");
        var lineBottom = new Border { Height = 1 }; lineBottom.SetResourceReference(Border.BackgroundProperty, "Line");
        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        DockPanel.SetDock(lineTop, Dock.Top); root.Children.Add(lineTop);
        DockPanel.SetDock(foot, Dock.Bottom); root.Children.Add(foot);
        DockPanel.SetDock(lineBottom, Dock.Bottom); root.Children.Add(lineBottom);
        root.Children.Add(_viewer);
        card.Child = root;
        Content = card;

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; CloseNow(); } };
        Deactivated += (_, _) => { if (!_closing) Dispatcher.BeginInvoke(new Action(CloseNow)); }; // clicking outside
        Closed += (_, _) => { if (_open == this) _open = null; };
        Paint();
    }

    private void CloseNow()
    {
        if (_closing) return;
        _closing = true;
        if (_open == this) _open = null;
        try { Close(); } catch { }
        try { Owner?.Activate(); } catch { }
    }

    private bool Marked(int c, int v) => _parts.Any(p => p.Item2 == 0
        ? c >= p.Item1 && c <= p.Item3
        : c * 1000 + v >= p.Item1 * 1000 + p.Item2 && c * 1000 + v <= p.Item3 * 1000 + p.Item4);

    private void Paint()
    {
        string t = Bible.Chosen;
        _toggle.Children.Clear();
        foreach (var name in Bible.Translations)
        {
            var b = new Button { Content = name, Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(2, 0, 0, 0), FontSize = 12.5 };
            if (name == t) { b.SetResourceReference(StyleProperty, "PrimaryButton"); }
            string pick = name;
            b.Click += (_, _) => { Bible.Chosen = pick; Paint(); };
            _toggle.Children.Add(b);
        }

        var bible = Bible.Get(t)[_book];
        int c1 = _parts.Min(p => p.Item1), c2 = Math.Min(_parts.Max(p => p.Item3), c1 + 4);
        bool whole = _parts.All(p => p.Item2 == 0);
        var doc = new FlowDocument { PagePadding = new Thickness(22, 10, 22, 22), FontFamily = new FontFamily("Georgia"), FontSize = 17, LineHeight = 27, TextAlignment = TextAlignment.Left };
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Text");
        doc.SetResourceReference(FlowDocument.BackgroundProperty, "Panel");
        var mark = new SolidColorBrush(Color.FromArgb(0x55, 0xF0, 0xC4, 0x3C));
        Run? first = null;
        for (int c = c1; c <= c2; c++)
        {
            if (c - 1 >= bible.Length) break;
            if (c2 > c1 || bible.Length > 1)
            {
                var h = new Paragraph(new Run($"{Bible.Names[_book]} {c}".ToUpperInvariant())) { FontFamily = new FontFamily("Segoe UI"), FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) };
                h.SetResourceReference(TextElement.ForegroundProperty, "Muted");
                doc.Blocks.Add(h);
            }
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
            var verses = bible[c - 1];
            for (int i = 0; i < verses.Length; i++)
            {
                if (string.IsNullOrEmpty(verses[i])) continue;
                bool on = whole || Marked(c, i + 1);
                var num = new Run((i + 1) + " ") { FontFamily = new FontFamily("Segoe UI"), FontSize = 11, FontWeight = FontWeights.SemiBold, BaselineAlignment = BaselineAlignment.Superscript };
                num.SetResourceReference(TextElement.ForegroundProperty, "Muted");
                var text = new Run(verses[i] + " ");
                if (!on) text.SetResourceReference(TextElement.ForegroundProperty, "Muted");
                else if (!whole) { text.Background = mark; num.Background = mark; first ??= num; }
                p.Inlines.Add(num); p.Inlines.Add(text);
            }
            doc.Blocks.Add(p);
        }
        if (c2 < _parts.Max(p => p.Item3))
        {
            var more = new Paragraph(new Run("The rest of this passage is in Logos.")) { FontFamily = new FontFamily("Segoe UI"), FontSize = 13 };
            more.SetResourceReference(TextElement.ForegroundProperty, "Muted");
            doc.Blocks.Add(more);
        }
        _viewer.Document = doc;
        _which.Text = $"{Bible.Names[_book]} {(c1 == c2 ? c1.ToString() : $"{c1}–{c2}")} · {t}";
        // Scroll so the marked verses start near the top.
        var target = first;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (target == null) return;
                var sv = FindScroll(_viewer);
                var rect = target.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                if (sv != null && !rect.IsEmpty) sv.ScrollToVerticalOffset(Math.Max(0, sv.VerticalOffset + rect.Top - 40));
                else target.BringIntoView();
            }
            catch { }
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static ScrollViewer? FindScroll(DependencyObject d)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is ScrollViewer s) return s;
            if (FindScroll(c) is ScrollViewer found) return found;
        }
        return null;
    }
}
