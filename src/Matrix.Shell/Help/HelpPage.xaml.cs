// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Common.Help;

namespace Matrix.Shell.Help;

/// <summary>The manual and the notices, inside the program: chapters on the left, their text beside them, and a field to search all of it.</summary>
public partial class HelpPage : UserControl, IPage
{
    public const string Manual = "MANUAL", Privacy = "PRIVACY", Disclaimer = "DISCLAIMER";

    /// <summary>In less width than this the contents and the text take turns.</summary>
    private const double Narrow = 820;

    private readonly Dictionary<HelpChapter, string> _documents = [];
    private IReadOnlyList<HelpChapter> _all = [];
    private IReadOnlyList<string> _words = [];
    private bool _isReading;
    private bool _filling;

    /// <param name="document">What is opened: the manual from its beginning, or one of the notices.</param>
    public HelpPage(string document = Manual)
    {
        InitializeComponent();
        Fill(document, 0);
        Box.TextChanged += (_, _) => Search();
        Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Down or Key.Enter && List.Items.Count > 0)
            {
                FocusList();
                e.Handled = true;
            }
        };
        ClearButton.Click += (_, _) =>
        {
            Box.Clear();
            Box.Focus();
        };
        List.SelectionChanged += (_, _) =>
        {
            if (!_filling)
            {
                ShowChapter();
            }
        };
        // In a small window a chapter is opened by a click or Enter: going about in the list with the arrows must not lead away from it.
        List.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem)
            {
                Read();
            }
        };
        List.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                Read();
                Scroll.Focus();
                e.Handled = true;
            }
        };
        ToContents.Click += (_, _) => ToList();
        SizeChanged += (_, _) => Arrange();
        Loaded += (_, _) =>
        {
            Loc.Instance.PropertyChanged += OnLanguage;
            Arrange();
            if (_isReading && IsNarrow)
            {
                Scroll.Focus();
            }
            else
            {
                FocusList();
            }
        };
        Unloaded += (_, _) => Loc.Instance.PropertyChanged -= OnLanguage;
        _isReading = document != Manual;
    }

    public string Title => Loc.Get("Help_Title");

    /// <summary>The chapters that are offered now (tests look at them).</summary>
    public IReadOnlyList<HelpChapter> Offered => [.. List.Items.Cast<HelpChapter>()];

    public HelpChapter? Shown { get; private set; }

    public void Leave()
    {
    }

    public bool Escape()
    {
        if (IsNarrow && _isReading)
        {
            ToList();
            return true;
        }
        if (Box.Text.Length > 0)
        {
            Box.Clear();
            return true;
        }
        return false;
    }

    private bool IsNarrow => ActualWidth > 0 && ActualWidth < Narrow;

    /// <summary>The texts of the language in use; they are in the program file.</summary>
    internal static IReadOnlyList<HelpChapter> ReadDocument(string name, string language)
    {
        using var stream = Assembly.GetEntryAssembly()?.GetManifestResourceStream($"Matrix.Help.{name}{(language == "hu" ? ".hu" : "")}.md");
        if (stream is null)
        {
            return [];
        }
        using var reader = new StreamReader(stream);
        var chapters = HelpText.Read(reader.ReadToEnd());
        // A notice is one chapter with its headings in it.
        return name == Manual || chapters.Count == 0 ? chapters
            : [new HelpChapter(chapters[0].Title, [.. chapters[0].Blocks, .. chapters.Skip(1).SelectMany(c => c.Blocks.Prepend(new HelpBlock(HelpKind.Heading, [[new HelpRun(c.Title)]], 3)))])];
    }

    private void Fill(string document, int number)
    {
        var language = Loc.Instance.Texts.Culture.TwoLetterISOLanguageName;
        _documents.Clear();
        foreach (var name in (string[])[Manual, Privacy, Disclaimer])
        {
            foreach (var c in ReadDocument(name, language))
            {
                _documents[c] = name;
            }
        }
        _all = [.. _documents.Keys];
        _filling = true;
        List.ItemsSource = _all;
        List.SelectedItem = _all.Where(c => _documents[c] == document).ElementAtOrDefault(number) ?? _all.FirstOrDefault();
        _filling = false;
        ShowChapter();
    }

    private void OnLanguage(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "Item[]")
        {
            var (document, number) = Shown is { } now ? (_documents[now], _all.Where(c => _documents[c] == _documents[now]).ToList().IndexOf(now)) : (Manual, 0);
            Fill(document, number);
            Search();
        }
    }

    private void Search()
    {
        _words = HelpText.Words(Box.Text);
        ClearButton.Visibility = Box.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var found = _words.Count == 0 ? _all : [.. _all.Where(c => c.Find(_words) is not null)];
        var now = List.SelectedItem as HelpChapter;
        _filling = true;
        List.ItemsSource = found;
        List.SelectedItem = now is not null && found.Contains(now) ? now : found.FirstOrDefault();
        _filling = false;
        Said.Text = _words.Count == 0 ? Loc.Get("Help_Contents") : found.Count == 0 ? Loc.Get("Help_None") : Loc.F("Help_Found", found.Count);
        ShowChapter();
    }

    private void FocusList()
    {
        if (List.SelectedItem is { } chosen)
        {
            List.ScrollIntoView(chosen);
        }
        List.UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromItem(List.SelectedItem) is ListBoxItem item)
        {
            item.Focus();
        }
        else
        {
            List.Focus();
        }
    }

    private void Read()
    {
        _isReading = true;
        Arrange();
    }

    private void ToList()
    {
        _isReading = false;
        Arrange();
        FocusList();
    }

    private void Arrange()
    {
        var narrow = IsNarrow;
        Contents.Visibility = narrow && _isReading ? Visibility.Collapsed : Visibility.Visible;
        Reading.Visibility = narrow && !_isReading ? Visibility.Collapsed : Visibility.Visible;
        ToContents.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        ListColumn.Width = narrow ? _isReading ? new GridLength(0) : new GridLength(1, GridUnitType.Star) : new GridLength(Math.Clamp(ActualWidth * 0.32, 300, 420));
        System.Windows.Controls.Grid.SetColumnSpan(Contents, narrow ? 2 : 1);
        Contents.Margin = new Thickness(0, 0, narrow ? 0 : 18, 0);
    }

    // ---- The text ----

    private void ShowChapter()
    {
        Shown = List.SelectedItem as HelpChapter;
        Page.Children.Clear();
        if (Shown is not { } chapter)
        {
            return;
        }
        AutomationProperties.SetName(Scroll, chapter.Title);
        var title = new TextBlock { Text = chapter.Title, Margin = new Thickness(0, 0, 0, 12) };
        title.SetResourceReference(StyleProperty, "PageTitle");
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        Page.Children.Add(title);
        FrameworkElement? first = null;
        var hit = _words.Count > 0 ? chapter.Find(_words) : null;
        System.Windows.Controls.Grid? table = null;
        for (var i = 0; i < chapter.Blocks.Count; i++)
        {
            var b = chapter.Blocks[i];
            FrameworkElement made;
            if (b.Kind is HelpKind.Row or HelpKind.HeadRow)
            {
                if (table is null || b.Kind == HelpKind.HeadRow)
                {
                    table = NewTable(b.Cells.Count);
                    Page.Children.Add(table);
                }
                made = AddRow(table, b);
            }
            else
            {
                table = null;
                made = Make(b);
                Page.Children.Add(made);
            }
            if (i == hit)
            {
                first = made;
            }
        }
        Scroll.ScrollToTop();
        if (first is not null)
        {
            Dispatcher.BeginInvoke(() => first.BringIntoView(new Rect(0, -60, 10, Math.Max(200, Scroll.ViewportHeight * 0.6))), DispatcherPriority.Loaded);
        }
    }

    private FrameworkElement Make(HelpBlock b)
    {
        switch (b.Kind)
        {
            case HelpKind.Heading:
                var heading = Text(b.Cells[0]);
                heading.SetResourceReference(StyleProperty, "Heading");
                heading.Margin = new Thickness(0, 18, 0, 8);
                AutomationProperties.SetHeadingLevel(heading, b.Level <= 3 ? AutomationHeadingLevel.Level2 : AutomationHeadingLevel.Level3);
                return heading;
            case HelpKind.Point or HelpKind.Numbered:
                var line = new DockPanel { Margin = new Thickness(6 + (b.Level * 26), 0, 0, 8) };
                var mark = new TextBlock { Text = b.Kind == HelpKind.Point ? ((char)0x2022).ToString() : b.Mark, MinWidth = b.Kind == HelpKind.Point ? 22 : 38 };
                mark.SetResourceReference(StyleProperty, "Body");
                mark.FontWeight = FontWeights.Bold;
                DockPanel.SetDock(mark, Dock.Left);
                line.Children.Add(mark);
                line.Children.Add(Text(b.Cells[0]));
                return line;
            case HelpKind.Code:
                var frame = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 2, 0, 14) };
                frame.SetResourceReference(Border.BackgroundProperty, "MxCardBrush");
                frame.SetResourceReference(Border.BorderBrushProperty, "MxSoftBorderBrush");
                frame.Child = Text(b.Cells[0]);
                return frame;
            default:
                var text = Text(b.Cells[0]);
                text.Margin = new Thickness(0, 0, 0, 12);
                return text;
        }
    }

    private static System.Windows.Controls.Grid NewTable(int columns)
    {
        var table = new System.Windows.Controls.Grid { Margin = new Thickness(0, 2, 0, 16) };
        for (var c = 0; c < columns; c++)
        {
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(1.8, GridUnitType.Star) });
        }
        return table;
    }

    private Border AddRow(System.Windows.Controls.Grid table, HelpBlock row)
    {
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1) };
        line.SetResourceReference(Border.BorderBrushProperty, "MxSoftBorderBrush");
        System.Windows.Controls.Grid.SetRow(line, table.RowDefinitions.Count - 1);
        System.Windows.Controls.Grid.SetColumnSpan(line, table.ColumnDefinitions.Count);
        table.Children.Add(line);
        for (var c = 0; c < Math.Min(row.Cells.Count, table.ColumnDefinitions.Count); c++)
        {
            var text = Text(row.Cells[c]);
            text.Margin = new Thickness(4, 7, 12, 7);
            if (row.Kind == HelpKind.HeadRow)
            {
                text.FontWeight = FontWeights.Bold;
            }
            System.Windows.Controls.Grid.SetRow(text, table.RowDefinitions.Count - 1);
            System.Windows.Controls.Grid.SetColumn(text, c);
            table.Children.Add(text);
        }
        return line;
    }

    private TextBlock Text(IReadOnlyList<HelpRun> runs)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(StyleProperty, "Body");
        text.Margin = new Thickness(0);
        foreach (var r in runs)
        {
            foreach (var (piece, isHit) in Pieces(r.Text))
            {
                var run = new Run(piece);
                if (r.Bold)
                {
                    run.FontWeight = FontWeights.Bold;
                }
                if (r.Code)
                {
                    run.FontFamily = new FontFamily("Consolas");
                    run.FontWeight = FontWeights.SemiBold;
                }
                if (isHit)
                {
                    run.TextDecorations = TextDecorations.Underline;
                    run.SetResourceReference(TextElement.BackgroundProperty, "MxCautionBackBrush");
                }
                text.Inlines.Add(run);
            }
        }
        return text;
    }

    /// <summary>What was searched stands out: underlined as well, so it does not depend on colours.</summary>
    private IEnumerable<(string Text, bool IsHit)> Pieces(string text)
    {
        var plain = HelpText.Plain(text);
        var at = 0;
        while (at < text.Length)
        {
            var (next, length) = (-1, 0);
            foreach (var w in _words.Where(w => w.Length > 1))
            {
                if (plain.IndexOf(w, at, StringComparison.Ordinal) is >= 0 and var i && (next < 0 || i < next || i == next && w.Length > length))
                {
                    (next, length) = (i, w.Length);
                }
            }
            if (next < 0)
            {
                break;
            }
            if (next > at)
            {
                yield return (text[at..next], false);
            }
            yield return (text.Substring(next, length), true);
            at = next + length;
        }
        if (at < text.Length)
        {
            yield return (text[at..], false);
        }
    }
}
