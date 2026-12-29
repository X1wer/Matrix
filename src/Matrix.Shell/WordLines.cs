// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Matrix.Shell;

/// <summary>What a box for typing asks about its words.</summary>
public interface IWordHelp
{
    /// <summary>The words that look wrong; null when not all of the text has been looked at yet: then <see cref="Changed"/> tells later.</summary>
    /// <param name="who">Who asks.</param>
    /// <param name="text">The text.</param>
    IReadOnlyList<(int Start, int Length)>? Wrong(object who, string text);

    /// <summary>More is known, or something else counts as wrong now.</summary>
    event Action? Changed;

    /// <summary>Opens the menu of a word that looks wrong.</summary>
    /// <param name="box">Where it stands.</param>
    /// <param name="word">The word.</param>
    /// <param name="at">Under this place; null: at the mouse.</param>
    /// <param name="replace">Writes something else in its place.</param>
    void OpenMenu(TextBox box, string word, Rect? at, Action<string> replace);

    /// <summary>Writes something else in the place of a word where the box only shows a text that stands elsewhere; false when it is to be done in the box, as if it had been typed.</summary>
    bool PutRight(string text, int start, string word, string with);
}

/// <summary>
/// The wavy lines under wrong words in a box for typing. It lies in the template of the box (PART_Words), and draws nothing until the box is told whom to ask (<see cref="HelpProperty"/>).
/// </summary>
public sealed class WordLines : FrameworkElement
{
    public static readonly DependencyProperty HelpProperty = DependencyProperty.RegisterAttached("Help", typeof(IWordHelp), typeof(WordLines), new PropertyMetadata(null, OnHelp));

    private static readonly DependencyProperty WatcherProperty = DependencyProperty.RegisterAttached("Watcher", typeof(Watcher), typeof(WordLines));

    public WordLines() => IsHitTestVisible = false;

    public static void SetHelp(TextBox box, IWordHelp? help) => box.SetValue(HelpProperty, help);

    public static IWordHelp? GetHelp(TextBox box) => (IWordHelp?)box.GetValue(HelpProperty);

    /// <summary>The words that have a line in a box at the moment.</summary>
    public static IReadOnlyList<string> In(TextBox box) => (box.GetValue(WatcherProperty) as Watcher)?.Lined ?? [];

    /// <summary>Opens the menu for a letter of a box as the right button does; false when no wrong word is there.</summary>
    public static bool OpenAt(TextBox box, int letter) => (box.GetValue(WatcherProperty) as Watcher)?.OpenAt(letter, null) == true;

    private static void OnHelp(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBox box)
        {
            (box.GetValue(WatcherProperty) as Watcher)?.End();
            box.SetValue(WatcherProperty, e.NewValue is IWordHelp help ? new Watcher(box, help) : null);
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (TemplatedParent is TextBox box && box.GetValue(WatcherProperty) is Watcher watcher)
        {
            watcher.Draw(drawingContext, this);
        }
    }

    /// <summary>A wavy line: also those who do not see its colour see that it is no ordinary one.</summary>
    /// <param name="dc">Where to.</param>
    /// <param name="brush">Its colour.</param>
    /// <param name="from">Where it begins.</param>
    /// <param name="to">Where it ends.</param>
    /// <param name="y">Its middle.</param>
    /// <param name="size">1 for letters of ordinary size.</param>
    public static void Wave(DrawingContext dc, Brush brush, double from, double to, double y, double size)
    {
        double step = 2.6 * size, high = 1.35 * size;
        if (to - from < 1)
        {
            return;
        }
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(new Point(from, y + high), false, false);
            var up = true;
            for (var x = from + step; x < to + (step / 2); x += step)
            {
                g.LineTo(new Point(Math.Min(x, to), up ? y - high : y + high), true, true);
                up = !up;
            }
        }
        line.Freeze();
        var pen = new Pen(brush, Math.Max(1.4, 1.5 * size)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
    }

    /// <summary>Follows what is typed into one box.</summary>
    private sealed class Watcher
    {
        private readonly TextBox _box;
        private readonly IWordHelp _help;
        private IReadOnlyList<(int Start, int Length)> _wrong = [];
        private string _text = "";
        private bool _isHeard;

        public Watcher(TextBox box, IWordHelp help)
        {
            (_box, _help) = (box, help);
            box.TextChanged += OnText;
            box.SelectionChanged += OnMoved;
            box.SizeChanged += OnSize;
            box.GotFocus += OnMoved;
            box.LostFocus += OnMoved;
            box.IsVisibleChanged += OnSeen;
            box.PreviewMouseRightButtonUp += OnRight;
            box.PreviewKeyDown += OnKey;
            box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScroll));
            box.Unloaded += OnGone;
            Look();
        }

        public void End()
        {
            _box.TextChanged -= OnText;
            _box.SelectionChanged -= OnMoved;
            _box.SizeChanged -= OnSize;
            _box.GotFocus -= OnMoved;
            _box.LostFocus -= OnMoved;
            _box.IsVisibleChanged -= OnSeen;
            _box.PreviewMouseRightButtonUp -= OnRight;
            _box.PreviewKeyDown -= OnKey;
            _box.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScroll));
            _box.Unloaded -= OnGone;
            Hear(false);
            Redraw();
        }

        private WordLines? Lines => _box.Template?.FindName("PART_Words", _box) as WordLines;

        private void Redraw() => Lines?.InvalidateVisual();

        private void OnText(object sender, TextChangedEventArgs e) => Look();

        private void OnMoved(object sender, RoutedEventArgs e) => Redraw();

        private void OnSize(object sender, SizeChangedEventArgs e) => Redraw();

        private void OnScroll(object sender, ScrollChangedEventArgs e) => Redraw();

        private void OnSeen(object sender, DependencyPropertyChangedEventArgs e) => Look();

        private void OnGone(object sender, RoutedEventArgs e) => Hear(false);

        /// <summary>A box that is not to be seen does not hold on to the program, and asks nothing.</summary>
        private void Hear(bool on)
        {
            if (on != _isHeard)
            {
                _isHeard = on;
                if (on)
                {
                    _help.Changed += Look;
                }
                else
                {
                    _help.Changed -= Look;
                    _ = _help.Wrong(this, "");
                }
            }
        }

        private void Look()
        {
            Hear(_box.IsVisible);
            var text = _box.Text;
            _wrong = !_isHeard ? [] : _help.Wrong(this, text) ?? Moved(text);
            _text = text;
            Redraw();
        }

        /// <summary>Until the new text has been looked at, the lines stay under the words that have not changed: at every key they would flicker otherwise.</summary>
        private List<(int Start, int Length)> Moved(string text)
        {
            int most = Math.Min(text.Length, _text.Length), same = 0, after = 0;
            while (same < most && text[same] == _text[same])
            {
                same++;
            }
            while (after < most - same && text[^(after + 1)] == _text[^(after + 1)])
            {
                after++;
            }
            var by = text.Length - _text.Length;
            return [.. _wrong.Where(w => w.Start + w.Length < same || w.Start > _text.Length - after).Select(w => w.Start + w.Length < same ? w : (w.Start + by, w.Length))];
        }

        /// <summary>The word the user is in the middle of is not finished: it gets no line yet.</summary>
        private IEnumerable<(int Start, int Length)> Shown()
        {
            var caret = _box.IsFocused && _box.SelectionLength == 0 ? _box.CaretIndex : -1;
            return _text != _box.Text ? [] : _wrong.Where(w => w.Start + w.Length <= _text.Length && (caret <= w.Start || caret > w.Start + w.Length));
        }

        public IReadOnlyList<string> Lined => [.. Shown().Select(w => _text.Substring(w.Start, w.Length))];

        public void Draw(DrawingContext dc, WordLines lines)
        {
            if (_wrong.Count == 0 || !_box.IsVisible || _box.LineCount < 1)
            {
                return;
            }
            // Of a long text only what is to be seen is measured; one line more on both sides, because in very long ones the box counts them a little wrong.
            var (first, last) = (Math.Max(0, _box.GetFirstVisibleLineIndex() - 1), Math.Min(_box.LineCount - 1, _box.GetLastVisibleLineIndex() + 1));
            if (last < first || _box.GetCharacterIndexFromLineIndex(first) is not (>= 0 and var from) || _box.GetCharacterIndexFromLineIndex(last) is not (>= 0 and var begin))
            {
                return;
            }
            var to = begin + _box.GetLineLength(last);
            var place = _box.TransformToVisual(lines);
            var brush = Appearance.Brush("MxCriticalBrush");
            var size = Math.Clamp(_box.FontSize / 14.7, 0.8, 4);
            dc.PushClip(new RectangleGeometry(new Rect(lines.RenderSize)));
            foreach (var (start, length) in Shown())
            {
                if (start + length < from || start > to)
                {
                    continue;
                }
                var a = _box.GetRectFromCharacterIndex(start);
                var b = _box.GetRectFromCharacterIndex(start + length - 1, true);
                if (a.IsEmpty || b.IsEmpty)
                {
                    continue;
                }
                // A word broken in two has its line under what stands in the first one.
                var right = Math.Abs(a.Top - b.Top) < 1 ? b.Right : _box.ActualWidth;
                var family = _box.FontFamily;
                var y = a.Top + (a.Height * family.Baseline / family.LineSpacing) + (2.6 * size);
                var (p, q) = (place.Transform(new Point(a.Left, y)), place.Transform(new Point(right, y)));
                Wave(dc, brush, p.X, q.X, Math.Min(p.Y, lines.RenderSize.Height - (2 * size)), size);
            }
            dc.Pop();
        }

        // ---- The menu ----

        private void OnRight(object sender, MouseButtonEventArgs e)
        {
            var letter = _box.GetCharacterIndexFromPoint(e.GetPosition(_box), true);
            e.Handled = letter >= 0 && OpenAt(letter, null) || e.Handled;
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (!e.Handled && (key == Key.Apps || key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
            {
                // Without a mouse the word at the caret is meant, or else the last one before it, or the first of all.
                var caret = _box.CaretIndex;
                var word = _wrong.LastOrDefault(w => w.Start <= caret) is { Length: > 0 } before ? before : _wrong.FirstOrDefault();
                e.Handled = word.Length > 0 && OpenAt(word.Start, _box.GetRectFromCharacterIndex(word.Start));
            }
        }

        public bool OpenAt(int letter, Rect? at)
        {
            if (_box.IsReadOnly || _text != _box.Text || _wrong.FirstOrDefault(w => letter >= w.Start && letter <= w.Start + w.Length) is not { Length: > 0 } word)
            {
                return false;
            }
            var text = _text;
            _help.OpenMenu(_box, text.Substring(word.Start, word.Length), at, with =>
            {
                if (_help.PutRight(text, word.Start, text.Substring(word.Start, word.Length), with))
                {
                    return;
                }
                if (_box.Text == text && !_box.IsReadOnly)
                {
                    // As if it had been typed: the box itself can take it back.
                    _box.Select(word.Start, word.Length);
                    _box.SelectedText = with;
                    _box.Select(word.Start + with.Length, 0);
                }
                _box.Focus();
            });
            return true;
        }
    }
}
