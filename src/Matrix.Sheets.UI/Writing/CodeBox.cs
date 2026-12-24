// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Matrix.Sheets.Macros;

namespace Matrix.Sheets.UI.Writing;

/// <summary>The colours of the parts of a macro. All of them can be read well on the colour of the field.</summary>
internal static class MacroColors
{
    private static readonly Dictionary<MacroPart, (int Light, int Dark)> All = new()
    {
        [MacroPart.Command] = (0x7B1FA2, 0xDDAEFF), [MacroPart.Link] = (0x7B1FA2, 0xDDAEFF), [MacroPart.Text] = (0xA33A12, 0xFFB794), [MacroPart.Number] = (0x0B57D0, 0x9CC8FF),
        [MacroPart.Comment] = (0x4A6350, 0xA9C2AD), [MacroPart.Function] = (0x006374, 0x7FE3F2), [MacroPart.Place] = (0x1B6B2F, 0xA5E6A9),
    };

    private static readonly Dictionary<int, Brush> Brushes = [];

    public static Brush Of(MacroPart part)
    {
        var rgb = Appearance.IsDark ? All[part].Dark : All[part].Light;
        if (!Brushes.TryGetValue(rgb, out var brush))
        {
            brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            Brushes[rgb] = brush;
        }
        return brush;
    }

    /// <summary>Lines to be read only, in the same colours.</summary>
    public static void Write(TextBlock block, string text)
    {
        block.Inlines.Clear();
        var lines = Macro.Clean(text).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var (line, at) = (lines[i], 0);
            foreach (var (start, length, part) in MacroScanner.Parts(line))
            {
                block.Inlines.Add(new Run(line[at..start]));
                block.Inlines.Add(new Run(line.Substring(start, length)) { Foreground = Of(part), FontWeight = part == MacroPart.Command ? FontWeights.Bold : FontWeights.Normal });
                at = start + length;
            }
            block.Inlines.Add(new Run(line[at..]));
            if (i < lines.Length - 1)
            {
                block.Inlines.Add(new LineBreak());
            }
        }
    }
}

/// <summary>
/// The field a macro is written in. It is an ordinary text field, so typing, selecting and reading aloud work as everywhere;
/// only its letters are transparent, and the same letters are drawn over it in colours, with the numbers of the lines beside
/// them and a line under what is wrong.
/// </summary>
public sealed class CodeBox : Border
{
    public const string Font = "Consolas, Courier New";
    private const double Size = 19;
    private const int Indent = 2;

    private readonly ColumnDefinition _gutter = new() { Width = new GridLength(44) };
    private readonly Ink _ink;
    private IReadOnlyList<MacroProblem> _problems = [];
    private string[] _checked = [];
    private object? _drawn;
    private bool _stale = true;
    private string[]? _lines;
    private int[] _starts = [];
    private IReadOnlySet<int> _flagged = new HashSet<int>();
    private Func<string, Func<int, string?>, List<(int Start, int Length, MacroPart Part)>> _parts = (line, _) => MacroScanner.Parts(line);

    public CodeBox()
    {
        Box = new TextBox
        {
            AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily(Font), FontSize = Size, MaxLength = Macro.MaxText,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Box.SetResourceReference(StyleProperty, "CodeField");
        Box.SetBinding(AutomationProperties.NameProperty, Ui.Text("Macro_TextLabel"));
        _ink = new Ink { IsHitTestVisible = false };
        var grid = new System.Windows.Controls.Grid();
        grid.ColumnDefinitions.Add(_gutter);
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        System.Windows.Controls.Grid.SetColumn(Box, 1);
        System.Windows.Controls.Grid.SetColumnSpan(_ink, 2);
        grid.Children.Add(Box);
        grid.Children.Add(_ink);
        Child = grid;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(2);
        SetResourceReference(BackgroundProperty, "MxCardBrush");
        SetResourceReference(BorderBrushProperty, "MxBorderBrush");
        Box.IsKeyboardFocusedChanged += (_, _) => SetResourceReference(BorderBrushProperty, Box.IsKeyboardFocused ? "MxAccentBrush" : "MxBorderBrush");
        Box.TextChanged += (_, _) => Refresh();
        Box.SelectionChanged += (_, _) => Refresh();
        Box.PreviewKeyDown += OnKey;
        DataObject.AddPastingHandler(Box, OnPasting);
        Loaded += (_, _) =>
        {
            LayoutUpdated -= OnLayout;
            LayoutUpdated += OnLayout;
            Appearance.Changed -= Refresh;
            Appearance.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            LayoutUpdated -= OnLayout;
            Appearance.Changed -= Refresh;
        };
    }

    public TextBox Box { get; }

    /// <summary>The lines as a macro keeps them.</summary>
    public string Text => Macro.Clean(Box.Text);

    /// <summary>What is marked as wrong. The marks of a line go away as soon as something is typed in it.</summary>
    public void Mark(IReadOnlyList<MacroProblem> problems)
    {
        _problems = problems;
        _checked = Text.Split('\n');
        Refresh();
    }

    /// <summary>The lines that are marked now (tests look at them).</summary>
    public IReadOnlyList<int> MarkedLines { get; private set; } = [];

    /// <summary>Where what was found is drawn, and the number of that line (tests look at them).</summary>
    internal Rect FoundAt { get; private set; } = Rect.Empty;

    internal int FoundLine { get; private set; } = -1;

    /// <summary>Selects what is wrong, and brings it into sight.</summary>
    public void GoTo(int line, int start, int length)
    {
        Box.UpdateLayout();
        line = Math.Clamp(line, 0, Math.Max(0, Box.LineCount - 1));
        var from = Math.Max(0, Box.GetCharacterIndexFromLineIndex(line));
        var most = Box.GetLineText(line).TrimEnd('\r', '\n').Length;
        start = Math.Clamp(start, 0, most);
        Box.Focus();
        Box.Select(from + start, Math.Clamp(length, 0, most - start));
        Box.ScrollToLine(line);
    }

    /// <summary>Puts lines in below the line the keyboard is in, or in its place when it is empty.</summary>
    public void Insert(string text)
    {
        Box.UpdateLayout();
        var line = Math.Max(0, Box.GetLineIndexFromCharacterIndex(Box.CaretIndex));
        var start = Math.Max(0, Box.GetCharacterIndexFromLineIndex(line));
        var now = Box.GetLineText(line).TrimEnd('\r', '\n');
        var indent = now[..^now.TrimStart().Length];
        var lines = string.Join("\r\n", Macro.Clean(text).TrimEnd('\n').Split('\n').Select(l => indent + l));
        if (string.IsNullOrWhiteSpace(now))
        {
            Box.Select(start, now.Length);
            Box.SelectedText = lines;
            Box.Select(start + lines.Length, 0);
        }
        else
        {
            Box.Select(start + now.Length, 0);
            Box.SelectedText = "\r\n" + lines;
            Box.Select(start + now.Length + 2 + lines.Length, 0);
        }
        Box.Focus();
        Box.ScrollToLine(Math.Max(0, Box.GetLineIndexFromCharacterIndex(Box.CaretIndex)));
    }

    // ---- Reading ----

    /// <summary>A line longer than this is only shown in part: the text field of Windows takes for ever over such a line.</summary>
    internal const int MostShown = 2_000;

    /// <summary>From now on it only shows a text, in the colours of another language.</summary>
    /// <param name="parts">The parts of a line; the second one gives the lines before it.</param>
    internal void ReadOnly(Func<string, Func<int, string?>, List<(int Start, int Length, MacroPart Part)>> parts)
    {
        _parts = parts;
        (Box.IsReadOnly, Box.IsReadOnlyCaretVisible, Box.MaxLength, Box.IsUndoEnabled) = (true, true, 0, false);
        Box.IsKeyboardFocusedChanged += (_, _) => Refresh();
        Box.PreviewKeyDown -= OnKey;
    }

    /// <summary>Shows a text to be read.</summary>
    /// <param name="text">Its lines end with "\n".</param>
    /// <param name="flagged">The lines to which attention is drawn.</param>
    /// <param name="more">What stands at the end of a line that is too long to be shown.</param>
    internal void Show(string text, IReadOnlySet<int> flagged, string more)
    {
        var lines = text.Split('\n');
        _starts = new int[lines.Length];
        var at = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            lines[i] = lines[i].Length > MostShown ? lines[i][..MostShown] + more : lines[i];
            _starts[i] = at;
            at += lines[i].Length + 1;
        }
        (_lines, _flagged) = (lines, flagged);
        Box.Text = string.Join('\n', lines);
        Box.Select(0, 0);
        Box.ScrollToHome();
    }

    /// <summary>
    /// The line a letter is in. The text field itself takes a line for the height of all before it divided by that of one: after some ten
    /// thousand lines that is a line too few. So a text to be read is counted here.
    /// </summary>
    private int LineAt(int at)
    {
        var line = Array.BinarySearch(_starts, Math.Max(0, at));
        return line < 0 ? ~line - 1 : line;
    }

    /// <summary>What is marked, as it is in the text itself: a line marked beyond what is shown of it is given to its end.</summary>
    internal string Marked(string text)
    {
        if (_lines is null || Box.SelectionLength == 0)
        {
            return Box.SelectedText;
        }
        (int Line, int Column) Place(int at) => (LineAt(at), at - _starts[LineAt(at)]);
        var (from, to) = (Place(Box.SelectionStart), Place(Box.SelectionStart + Box.SelectionLength));
        var lines = text.Split('\n');
        var marked = lines[from.Line..(to.Line + 1)];
        marked[^1] = marked[^1].Length > MostShown && to.Column > MostShown ? marked[^1] : marked[^1][..Math.Min(to.Column, marked[^1].Length)];
        marked[0] = marked[0][Math.Min(from.Column, Math.Min(MostShown, marked[0].Length))..];
        return string.Join('\n', marked);
    }

    /// <summary>Selects a place in the text that is shown and brings it into sight, with some lines above it.</summary>
    internal void Find(int line, int start, int length)
    {
        if (_lines is null || _lines.Length == 0)
        {
            return;
        }
        line = Math.Clamp(line, 0, _lines.Length - 1);
        start = Math.Clamp(start, 0, _lines[line].Length);
        var from = _starts[line] + start;
        Box.UpdateLayout();
        Box.Select(from, Math.Clamp(length, 0, _lines[line].Length - start));
        var height = Box.GetRectFromCharacterIndex(0) is { IsEmpty: false } first ? first.Height : Size * 1.2;
        Box.ScrollToVerticalOffset(Math.Max(0, (line * height) - (Box.ViewportHeight / 4)));
        Box.UpdateLayout();
        if (Box.GetRectFromCharacterIndex(from + Box.SelectionLength) is { IsEmpty: false } end)
        {
            var right = end.X + Box.HorizontalOffset;
            Box.ScrollToHorizontalOffset(right < Box.ViewportWidth - 20 ? 0 : right - (Box.ViewportWidth * 0.6));
        }
    }

    // ---- Typing ----

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            NewLine();
            e.Handled = true;
        }
        else if (e.Key == Key.Back && Keyboard.Modifiers == ModifierKeys.None && Box.SelectionLength == 0 && BlanksBefore() is >= Indent and var blanks)
        {
            // One level back, not one space.
            var by = blanks % Indent == 0 ? Indent : 1;
            Box.Select(Box.CaretIndex - by, by);
            Box.SelectedText = "";
            e.Handled = true;
        }
    }

    /// <summary>How many spaces stand before the caret, when there is nothing else in the line before it.</summary>
    private int BlanksBefore()
    {
        var (text, at) = (Box.Text, Box.CaretIndex);
        var n = 0;
        while (at - n > 0 && text[at - n - 1] == ' ')
        {
            n++;
        }
        return at - n == 0 || text[at - n - 1] == '\n' ? n : 0;
    }

    /// <summary>The next line begins where it belongs: further to the right after "if", and "end" goes back below its "if".</summary>
    internal void NewLine()
    {
        var at = Box.SelectionStart;
        var lines = Box.Text[..at].Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var line = lines[^1];
        var levels = MacroScanner.Levels([.. lines, ""]);
        // Where a line of no importance would stand in its place: further to the right than "end" and "else".
        var closes = MacroScanner.Levels([.. lines[..^1], "x"])[^1] > levels[^2];
        var own = line.Length - line.TrimStart().Length;
        var fixedOwn = closes ? Math.Min(own, levels[^2] * Indent) : own;
        var next = Math.Max(0, fixedOwn + ((levels[^1] - levels[^2]) * Indent));
        var text = new string(' ', fixedOwn) + line.TrimStart() + "\r\n" + new string(' ', next);
        if (fixedOwn == own)
        {
            // Only the break is typed: undoing takes back only that.
            Box.SelectedText = "\r\n" + new string(' ', next);
            Box.Select(at + 2 + next, 0);
        }
        else
        {
            var start = at - line.Length;
            Box.Select(start, line.Length + Box.SelectionLength);
            Box.SelectedText = text;
            Box.Select(start + text.Length, 0);
        }
        if (Box.GetLineIndexFromCharacterIndex(Box.CaretIndex) is >= 0 and var now)
        {
            Box.ScrollToLine(now);
        }
    }

    /// <summary>From another program only the plain text is taken, with spaces for its tabs and without what cannot be seen.</summary>
    private static void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, true) && e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is string text)
        {
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, Macro.Clean(text).Replace("\t", "  ", StringComparison.Ordinal).Replace((char)0xA0, ' ').Replace("\n", "\r\n", StringComparison.Ordinal));
            e.DataObject = data;
        }
        else
        {
            e.CancelCommand();
        }
    }

    // ---- Drawing ----

    private void Refresh()
    {
        _stale = true;
        // Drawn when everything has its place, before it is seen.
        _ink.InvalidateArrange();
    }

    private void OnLayout(object? sender, EventArgs e)
    {
        var now = (Box.HorizontalOffset, Box.VerticalOffset, Box.ViewportWidth, Box.ViewportHeight, _ink.RenderSize, Box.LineCount);
        if ((_stale || !now.Equals(_drawn)) && _ink.RenderSize.Width > 0 && Box.LineCount > 0)
        {
            _stale = false;
            _drawn = now;
            Draw();
        }
    }

    private FormattedText Letters(string text, Brush brush, FontWeight weight) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Box.FontFamily, Box.FontStyle, weight, Box.FontStretch), Size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    /// <summary>Where a character of a line is, from the left edge of the field; what the drawn letters have to agree with (tests compare them).</summary>
    internal double LeftOf(int line, int column) => Box.GetRectFromCharacterIndex(Math.Min(Box.Text.Length, Box.GetCharacterIndexFromLineIndex(line) + column)).X;

    internal double DrawnWidth(string text) => Letters(text, Brushes.Black, Box.FontWeight).WidthIncludingTrailingWhitespace;

    private void Draw()
    {
        var digits = Math.Max(2, (_lines?.Length ?? Box.LineCount).ToString(CultureInfo.InvariantCulture).Length);
        var width = new GridLength(Math.Ceiling((digits * DrawnWidth("0")) + 18));
        if (_gutter.Width != width)
        {
            // The layout comes again, and this with it.
            _gutter.Width = width;
            _stale = true;
        }
        var marked = new List<int>();
        (FoundAt, FoundLine) = (Rect.Empty, -1);
        using (var dc = _ink.Open())
        {
            var left = Box.TranslatePoint(default, _ink).X;
            dc.DrawRectangle(Appearance.Brush("MxHeadBrush"), null, new Rect(0, 0, Math.Max(0, left - 6), _ink.ActualHeight));
            var (first, last) = _lines is null ? (Box.GetFirstVisibleLineIndex(), Box.GetLastVisibleLineIndex())
                : (LineAt(Box.GetCharacterIndexFromPoint(new Point(0, 0), true)), LineAt(Box.GetCharacterIndexFromPoint(new Point(0, Math.Max(0, Box.ViewportHeight - 1)), true)));
            if (first >= 0)
            {
                var current = _lines is null ? Box.GetLineIndexFromCharacterIndex(Box.CaretIndex) : LineAt(Box.CaretIndex);
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, left + Box.ViewportWidth, Math.Min(Box.ViewportHeight, _ink.ActualHeight))));
                for (var i = first; i <= Math.Min(last + 1, (_lines?.Length ?? Box.LineCount) - 1); i++)
                {
                    DrawLine(dc, i, left, i == current, marked);
                }
                dc.Pop();
            }
        }
        MarkedLines = marked;
    }

    private string LineText(int index) => _lines is null ? Box.GetLineText(index).TrimEnd('\r', '\n') : _lines[index];

    private void DrawLine(DrawingContext dc, int index, double left, bool isCurrent, List<int> marked)
    {
        var start = _lines is null ? Box.GetCharacterIndexFromLineIndex(index) : _starts[index];
        var at = Box.GetRectFromCharacterIndex(start);
        if (at.IsEmpty)
        {
            return;
        }
        var line = LineText(index);
        var problems = index < _checked.Length && _checked[index] == line ? _problems.Where(p => p.Line == index).ToList() : [];
        var critical = Appearance.Brush("MxCriticalBrush");
        var isMarked = problems.Count > 0 || _flagged.Contains(index);
        // The number of the line. One with a mistake is not only red but framed as well.
        if (isMarked)
        {
            marked.Add(index);
            dc.DrawRoundedRectangle(critical, null, new Rect(2, at.Y, Math.Max(0, left - 10), at.Height), 4, 4);
        }
        var number = Letters((index + 1).ToString(CultureInfo.InvariantCulture), Appearance.Brush(isMarked ? "MxCardBrush" : "MxHeadTextBrush"), isCurrent || isMarked ? FontWeights.Bold : FontWeights.Normal);
        dc.DrawText(number, new Point(left - 12 - number.Width, at.Y));

        dc.PushClip(new RectangleGeometry(new Rect(left, 0, Box.ViewportWidth, Math.Min(Box.ViewportHeight, _ink.ActualHeight))));
        // What was found has to be seen while the keyboard is still in the search field; the field itself only shows it when it has the keyboard.
        if (_lines is not null && !Box.IsKeyboardFocused && Math.Max(Box.SelectionStart, start) is var a1 && Math.Min(Box.SelectionStart + Box.SelectionLength, start + line.Length) is var a2 && a1 < a2)
        {
            var (x1, x2) = (Box.GetRectFromCharacterIndex(a1).X, Box.GetRectFromCharacterIndex(a2).X);
            dc.PushOpacity(0.35);
            dc.DrawRectangle(Appearance.Brush("MxAccentBrush"), null, new Rect(left + x1, at.Y, Math.Max(2, x2 - x1), at.Height));
            dc.Pop();
            (FoundAt, FoundLine) = (new Rect(left + x1, at.Y, Math.Max(2, x2 - x1), at.Height), index);
        }
        if (line.Length > 0)
        {
            // Of a very long line only what is in sight.
            var (from, to) = (0, line.Length);
            if (line.Length > 400)
            {
                var y = at.Y + (at.Height / 2);
                from = Math.Clamp(Box.GetCharacterIndexFromPoint(new Point(1, y), true) - start - 2, 0, line.Length);
                to = Math.Clamp(Box.GetCharacterIndexFromPoint(new Point(Box.ViewportWidth, y), true) - start + 3, from, line.Length);
            }
            var text = Letters(line[from..to], Appearance.Brush("MxTextBrush"), Box.FontWeight);
            foreach (var (begin, length, part) in _parts(line, n => index - n >= 0 ? LineText(index - n) : null))
            {
                var (a, b) = (Math.Max(begin, from), Math.Min(begin + length, to));
                if (a < b)
                {
                    text.SetForegroundBrush(MacroColors.Of(part), a - from, b - a);
                    if (part == MacroPart.Command)
                    {
                        text.SetFontWeight(FontWeights.Bold, a - from, b - a);
                    }
                }
            }
            dc.DrawText(text, new Point(left + Box.GetRectFromCharacterIndex(start + from).X, at.Y));
        }
        foreach (var p in problems)
        {
            var begin = Math.Clamp(p.Start, 0, line.Length);
            var x1 = Box.GetRectFromCharacterIndex(start + begin).X;
            var x2 = Box.GetRectFromCharacterIndex(start + Math.Clamp(begin + p.Length, begin, line.Length)).X;
            dc.DrawRectangle(critical, null, new Rect(left + x1, at.Bottom - 2, Math.Max(10, x2 - x1), 3));
        }
        dc.Pop();
    }

    private sealed class Ink : FrameworkElement
    {
        private readonly DrawingVisual _visual = new();

        public Ink() => AddVisualChild(_visual);

        protected override int VisualChildrenCount => 1;

        protected override Visual GetVisualChild(int index) => _visual;

        public DrawingContext Open() => _visual.RenderOpen();
    }
}
