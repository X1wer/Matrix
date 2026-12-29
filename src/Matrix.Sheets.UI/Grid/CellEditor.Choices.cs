// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>
/// The list of a cell to choose from, and the message beside it. The list opens with the arrow beside the cell or with
/// Alt+Down, and while something is typed it shows what the typed letters are in.
/// </summary>
public sealed partial class CellEditor
{
    private const double TallestPick = 330;

    private readonly ListBox _pick = new() { Visibility = Visibility.Collapsed, Focusable = false };
    private readonly Border _note = new() { Visibility = Visibility.Collapsed, IsHitTestVisible = false, CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 9), BorderThickness = new Thickness(2) };
    private readonly TextBlock _noteTitle = new() { FontSize = 17, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _noteText = new() { FontSize = 17, TextWrapping = TextWrapping.Wrap };
    private Choices? _choices;
    private bool _opened;
    private bool _pickMoved;
    private bool _narrowed;
    private (bool Down, bool Back)? _after;
    private (Sheet Sheet, CellPos At)? _noteClosed;

    private void MakePick()
    {
        _pick.SetResourceReference(FrameworkElement.StyleProperty, "BigList");
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(Choice.Text)));
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        text.SetValue(TextBlock.FontSizeProperty, 19.0);
        _pick.ItemTemplate = new DataTemplate { VisualTree = text };
        _pick.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemUnder(_pick, e) is { } item)
            {
                _pick.SelectedItem = item.DataContext;
                TakePick();
            }
        };
        _note.SetResourceReference(Border.BackgroundProperty, "MxCardBrush");
        _note.SetResourceReference(Border.BorderBrushProperty, "MxAccentBrush");
        _noteTitle.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        _noteText.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        _note.Child = new StackPanel { Children = { _noteTitle, _noteText } };
    }

    /// <summary>The line of a list the mouse is on; null on its scroll bar.</summary>
    private static ListBoxItem? ItemUnder(ListBox list, MouseEventArgs e) => e.OriginalSource is DependencyObject o ? ItemsControl.ContainerFromElement(list, o) as ListBoxItem : null;

    public bool IsPickOpen => _pick.Visibility == Visibility.Visible;

    /// <summary>The list was opened by itself, not by typing.</summary>
    public bool IsOpened => _opened && Session is not null;

    public IReadOnlyList<Choice> Offered => IsPickOpen ? [.. _pick.Items.Cast<Choice>()] : [];

    public Choice? Picked => IsPickOpen ? _pick.SelectedItem as Choice : null;

    public ListBox Pick => _pick;

    /// <summary>The message beside the cell.</summary>
    public string Note => _note.Visibility == Visibility.Visible ? string.Join("\n", ((string[])[_noteTitle.Text, _noteText.Text]).Where(t => t.Length > 0)) : "";

    public FrameworkElement NoteBox => _note;

    /// <summary>What the cell typed into can be chosen from, when it has an arrow.</summary>
    private void ReadChoices()
    {
        _opened = false;
        _after = null;
        _choices = Session is { } s && s.Sheet.Checks.At(s.Row, s.Col) is { HasArrow: true } ? s.Sheet.Checks.ChoicesAt(s.Row, s.Col) : null;
    }

    /// <summary>Opens the list of the active cell, or closes it.</summary>
    public void OpenChoices()
    {
        if (Session is not null)
        {
            if (IsPickOpen)
            {
                LeavePick();
            }
            else
            {
                ShowPick(all: true);
            }
            return;
        }
        var at = Vm.Place.Active;
        if (!Vm.HasChoices)
        {
            return;
        }
        if (Vm.Sheet.Checks.ChoicesAt(at.Row, at.Col) is not { Shown.Count: > 0 })
        {
            Vm.Shell.ShowToast(Loc.Get("Check_NoChoices"));
            return;
        }
        if (Begin(null, enterMode: false))
        {
            _opened = true;
            Box.SelectAll();
            ShowPick(all: true);
        }
    }

    /// <summary>Without having chosen: a list opened by itself leaves the cell as it was.</summary>
    private void LeavePick()
    {
        if (_opened && Text == Session?.Before)
        {
            Cancel();
            return;
        }
        ClosePick();
        _grid.RedrawOverlay();
    }

    private void ClosePick() => _pick.Visibility = Visibility.Collapsed;

    private void ShowPick(bool all)
    {
        if (_choices is not { Shown.Count: > 0 } choices || Session is not { } s)
        {
            ClosePick();
            return;
        }
        var text = Text.Trim();
        var narrowed = !all && text.Length > 0;
        var found = narrowed ? Narrow(choices.Shown, text) : choices.Shown;
        if (found.Count == 0)
        {
            ClosePick();
            return;
        }
        Close();
        _pick.ItemsSource = found;
        var same = narrowed ? found.FirstOrDefault(c => string.Equals(c.Text, text, StringComparison.OrdinalIgnoreCase)) : all ? choices.Find(s.Sheet.ValueAt(s.Row, s.Col)) : null;
        _pick.SelectedIndex = same is not null ? IndexOf(found, same) : narrowed && IsStrict(s) && !IsNumber(text) ? 0 : -1;
        (_pickMoved, _narrowed) = (false, narrowed);
        // The width cannot be left to the list: it only knows the lines that can be seen.
        var longest = 0;
        foreach (var c in found)
        {
            longest = Math.Max(longest, c.Text.Length);
        }
        _pick.Width = Math.Clamp(longest * 10.5 + 60, 170, 440);
        _pick.Visibility = Visibility.Visible;
        Arrange();
        _pick.UpdateLayout();
        if (_pick.SelectedItem is { } chosen)
        {
            _pick.ScrollIntoView(chosen);
        }
        else
        {
            _pick.ScrollIntoView(found[0]);
        }
        _grid.RedrawOverlay();
    }

    /// <summary>Under the cell or over it, where there is more room, and never larger than that.</summary>
    private void PlacePick(Rect cell)
    {
        if (VisualTreeHelper.GetParent(_pick) is not Canvas over || !_grid.IsVisible)
        {
            return;
        }
        var room = over.RenderSize;
        cell = _grid.TransformToVisual(over).TransformBounds(cell);
        double below = room.Height - cell.Bottom - 7, above = cell.Top - 7;
        _pick.MaxHeight = Math.Max(60, Math.Min(TallestPick, below >= TallestPick ? below : Math.Max(below, above)));
        _pick.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _pick.DesiredSize;
        Canvas.SetLeft(_pick, Math.Max(4, Math.Min(cell.Left, room.Width - size.Width - 4)));
        Canvas.SetTop(_pick, size.Height <= below || below >= above ? cell.Bottom + 3 : cell.Top - size.Height - 3);
    }

    private static int IndexOf(IReadOnlyList<Choice> list, Choice choice)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], choice))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>Those that begin with the text, then those that have it inside; accents may be left out.</summary>
    private static List<Choice> Narrow(IReadOnlyList<Choice> all, string text)
    {
        const CompareOptions Loosely = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        List<Choice> first = [], inside = [];
        foreach (var c in all)
        {
            if (compare.IsPrefix(c.Text, text, Loosely))
            {
                first.Add(c);
            }
            else if (compare.IndexOf(c.Text, text, Loosely) >= 0)
            {
                inside.Add(c);
            }
        }
        first.AddRange(inside);
        return first;
    }

    /// <summary>Nothing but a choice is let in, so the letters typed can only mean one of them.</summary>
    private static bool IsStrict(EditSession s) => s.Sheet.Checks.At(s.Row, s.Col) is { IsEnforced: true, Level: CheckLevel.Stop };

    /// <summary>"1" must not become "10" by itself.</summary>
    private bool IsNumber(string text) => InputParser.Parse(text, Vm.Book.Culture, Vm.Book.Date1904, Vm.Book.Now()).Value.IsNumber;

    /// <summary>Enter and Tab take the marked line: when the user has moved to it, or when only a line of the list can be meant.</summary>
    private bool TakesPick => IsPickOpen && _pick.SelectedItem is Choice c && (_pickMoved || _narrowed && Session is { } s && IsStrict(s) && !IsNumber(Text) && !string.Equals(c.Text, Text.Trim(), StringComparison.Ordinal));

    private bool TakePick()
    {
        if (_pick.SelectedItem is not Choice choice || Session is not { } s)
        {
            return false;
        }
        End();
        _grid.Focus();
        return Vm.Choose(s, choice);
    }

    /// <summary>A key while the list is open; null when it is not for the list.</summary>
    private bool? OnPickKey(Key key, bool shift, bool ctrl, bool alt)
    {
        if (key is Key.Down or Key.Up && alt && _choices is not null)
        {
            OpenChoices();
            return true;
        }
        if (!IsPickOpen || alt)
        {
            return null;
        }
        switch (key)
        {
            case Key.Enter when ctrl && TakesPick:
                // The same choice for all selected cells: it goes the way of a typed text.
                SetText(((Choice)_pick.SelectedItem).Text);
                return null;
            case Key.Enter or Key.Tab when TakesPick:
                var stay = _opened && key == Key.Enter;
                if (TakePick() && !stay)
                {
                    _grid.AfterEntry(down: key == Key.Enter, back: shift);
                }
                return true;
            case Key.Enter when _opened && Text == Session?.Before:
                Cancel();
                return true;
            case Key.Escape:
                LeavePick();
                return true;
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown when !ctrl:
                var by = key switch { Key.Up => -1, Key.Down => 1, Key.PageUp => -7, _ => 7 };
                _pickMoved = true;
                _pick.SelectedIndex = _pick.SelectedIndex < 0 ? by > 0 ? 0 : _pick.Items.Count - 1 : Math.Clamp(_pick.SelectedIndex + by, 0, _pick.Items.Count - 1);
                _pick.ScrollIntoView(_pick.SelectedItem);
                return true;
        }
        return null;
    }

    /// <summary>The user has answered a question about other cells: typing ends now, or goes on where it was.</summary>
    internal void GoOnTyping(bool finish)
    {
        var after = _after;
        if (!finish)
        {
            Active.Focus();
        }
        else if (Finish(_everywhere) && after is { } a)
        {
            _grid.AfterEntry(a.Down, a.Back);
        }
    }

    /// <summary>The user has answered whether something unsuitable should stay.</summary>
    internal void GoOn(bool keep)
    {
        var after = _after;
        if (keep && Finish(_everywhere, accept: true))
        {
            if (after is { } a)
            {
                _grid.AfterEntry(a.Down, a.Back);
            }
            return;
        }
        Reject();
    }

    /// <summary>All of the text is wrong: typing replaces it, and a list shows what there is.</summary>
    private void Reject()
    {
        Active.Focus();
        Active.SelectAll();
        if (!IsFormulaText)
        {
            ShowPick(all: true);
        }
    }

    // ---- The message beside the cell ----

    /// <summary>Hides the message until the user comes to the cell again; false when there is none.</summary>
    internal bool CloseNote()
    {
        if (_note.Visibility != Visibility.Visible)
        {
            return false;
        }
        _noteClosed = (Vm.Sheet, Vm.Place.Active);
        _note.Visibility = Visibility.Collapsed;
        return true;
    }

    /// <summary>Shows what the maker of the sheet wants to be known about the active cell, where it covers neither the cell nor its arrow.</summary>
    internal void ArrangeNote()
    {
        var at = Vm.Place.Active;
        if (_noteClosed is { } closed && closed != (Vm.Sheet, at))
        {
            _noteClosed = null;
        }
        var check = Vm.IsWorksheet && _noteClosed is null && !IsPickOpen && !IsListOpen && _hint.Visibility != Visibility.Visible && (Session is not { } s || s.Sheet == Vm.Sheet && s.Row == at.Row && s.Col == at.Col) ? Vm.Sheet.Checks.At(at.Row, at.Col) : null;
        if (check is null || check.Prompt.Length + check.PromptTitle.Length == 0 || _grid.RectOf(at.Row, at.Col) is not { } cell)
        {
            _note.Visibility = Visibility.Collapsed;
            return;
        }
        if (Session is not null)
        {
            cell.Union(new Rect(cell.TopLeft, Box.RenderSize));
        }
        (_noteTitle.Text, _noteText.Text) = (check.PromptTitle, check.Prompt);
        _noteTitle.Visibility = check.PromptTitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _noteText.Visibility = check.Prompt.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _note.Visibility = Visibility.Visible;
        var room = _grid.RenderSize;
        _note.MaxWidth = Math.Max(120, Math.Min(340, room.Width - 12));
        _note.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _note.DesiredSize;
        var right = Math.Max(cell.Right, _grid.ChoiceArrow?.Right ?? 0) + 10;
        Point place;
        if (right + size.Width + 4 <= room.Width)
        {
            place = new Point(right, Math.Max(4, Math.Min(cell.Top, room.Height - size.Height - 4)));
        }
        else
        {
            var left = Math.Max(4, Math.Min(cell.Left, room.Width - size.Width - 4));
            var below = Math.Max(cell.Bottom, _grid.ChoiceArrow?.Bottom ?? 0) + 8;
            place = new Point(left, below + size.Height + 4 <= room.Height || cell.Top < room.Height - below ? below : cell.Top - size.Height - 8);
        }
        Canvas.SetLeft(_note, place.X);
        Canvas.SetTop(_note, place.Y);
    }
}
