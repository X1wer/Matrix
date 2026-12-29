// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Grid;

/// <summary>Typing in progress in one cell.</summary>
public sealed class EditSession(Sheet sheet, int row, int col, string before)
{
    /// <summary>What was in the cell when typing began, as it can be typed.</summary>
    public string Before { get; } = before;

    public Sheet Sheet { get; } = sheet;

    public int Row { get; } = row;

    public int Col { get; } = col;

    /// <summary>Typing over a cell: the arrow keys finish it. After F2 or a double click they move in the text.</summary>
    public bool EnterMode { get; set; }

    /// <summary>What was in the cell was opened to be changed; nothing was typed over it.</summary>
    public bool IsOpened { get; init; }

    /// <summary>What the user wants to keep although it does not suit the check of the cell; it is not asked again about just that.</summary>
    public string? Unchecked { get; set; }

    /// <summary>What the user wants on all sheets that are together, whatever stands there: in this cell, or in all that are selected.</summary>
    public (string Text, bool Everywhere)? ForAll { get; set; }
}

public sealed record Suggestion(FunctionInfo Function, string Name, string OtherName, string Text)
{
    /// <summary>What a screen reader says of it.</summary>
    public override string ToString() => $"{Name}. {Text}";
}

/// <summary>
/// Typing into a cell, in the cell itself or in the bar above the sheet; both show the same text. While a formula is
/// typed, clicking on cells puts their address into it, the cells it uses are framed in colours, and functions are offered.
/// </summary>
public sealed partial class CellEditor
{
    private static readonly int[] LightColors = [0x0B57D0, 0xC2185B, 0x7B1FA2, 0x2E7D32, 0xD84315, 0x00838F];
    private static readonly int[] DarkColors = [0x82B1FF, 0xFF80AB, 0xCE93D8, 0xA5D6A7, 0xFFAB91, 0x80DEEA];

    private readonly SheetGrid _grid;
    private readonly ListBox _list = new() { MaxHeight = 280, Width = 520, Visibility = Visibility.Collapsed, Focusable = false };
    private readonly Border _hint = new() { Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), MaxWidth = 720, BorderThickness = new Thickness(2) };
    private readonly TextBlock _hintText = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap };
    private TextBox? _bar;
    private bool _syncing;
    private bool _moved;
    private bool _everywhere;
    private (int Start, int Length, CellPos Anchor, CellPos Lead)? _point;

    [GeneratedRegex(@"(?<![\p{L}\p{N}_.$'!])(?:(?<s>'(?:[^']|'')+'|[\p{L}_][\p{L}\p{N}_.]*)!)?(?<r>\$?[A-Za-z]{1,3}\$?\d{1,7}(?::\$?[A-Za-z]{1,3}\$?\d{1,7})?|\$?[A-Za-z]{1,3}:\$?[A-Za-z]{1,3}|\$?\d{1,7}:\$?\d{1,7})(?![\p{L}\p{N}_(!.])")]
    private static partial Regex ReferencePattern();

    [GeneratedRegex(@"(?<![\p{L}\p{N}_.$'!])[\p{L}_][\p{L}\p{N}_.]*$")]
    private static partial Regex WordPattern();

    public CellEditor(SheetGrid grid)
    {
        _grid = grid;
        Box = new TextBox { Visibility = Visibility.Collapsed, AcceptsReturn = true, AcceptsTab = false, Padding = new Thickness(0), ContextMenu = null, FocusVisualStyle = null, UndoLimit = 100 };
        Box.SetResourceReference(FrameworkElement.StyleProperty, "CellBox");
        Attach(Box);
        _list.SetResourceReference(FrameworkElement.StyleProperty, "BigList");
        var row = new FrameworkElementFactory(typeof(StackPanel));
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding(nameof(Suggestion.OtherName)));
        name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(Suggestion.Text)));
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        text.SetValue(TextBlock.FontSizeProperty, 15.0);
        row.AppendChild(name);
        row.AppendChild(text);
        _list.ItemTemplate = new DataTemplate { VisualTree = row };
        _list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemUnder(_list, e) is { } item)
            {
                _list.SelectedItem = item.DataContext;
                TakeSuggestion();
            }
        };
        _hint.SetResourceReference(Border.BackgroundProperty, "MxCardBrush");
        _hint.SetResourceReference(Border.BorderBrushProperty, "MxBorderBrush");
        _hintText.SetResourceReference(TextBlock.ForegroundProperty, "MxTextBrush");
        _hint.Child = _hintText;
        MakePick();
    }

    public TextBox Box { get; }

    /// <summary>All the boxes somebody can type into a cell with.</summary>
    internal IEnumerable<TextBox> Boxes => _bar is null ? [Box] : [Box, _bar];

    /// <summary>The offered functions, the hint and the message; they lie on the sheet.</summary>
    public IEnumerable<UIElement> Extras => [_note, _list, _hint];

    public EditSession? Session { get; private set; }

    public event Action? SessionChanged;

    public string Text => Active.Text;

    /// <summary>The same as it gets into the cell.</summary>
    internal string Typed => Text.Replace("\r\n", "\n");

    /// <summary>Some of the letters of a text that is being typed are chosen; counted from 0.</summary>
    public (int Start, int Length)? ChosenLetters
    {
        get
        {
            if (Session is null || Active.SelectionLength == 0 || IsFormula(Text))
            {
                return null;
            }
            int Count(int from, int length) => Text.Substring(from, length).Replace("\r\n", "\n", StringComparison.Ordinal).Length;
            return (Count(0, Active.SelectionStart), Count(Active.SelectionStart, Active.SelectionLength));
        }
    }

    private static bool IsFormula(string text) => Matrix.Sheets.Editing.Editor.IsFormula(text);

    /// <summary>The keyboard goes back to where something is being typed, in the cell or in the bar above.</summary>
    public void Resume() => Active.Focus();

    private TextBox Active { get => field ?? Box; set; }

    public bool IsListOpen => _list.Visibility == Visibility.Visible;

    public IReadOnlyList<Suggestion> Suggestions => IsListOpen ? [.. _list.Items.Cast<Suggestion>()] : [];

    public string Hint => _hint.Visibility == Visibility.Visible ? _hintText.Text : "";

    private WorkbookViewModel Vm => _grid.ViewModel;

    private FormulaSyntax Syntax => Vm.Editor.Syntax;

    /// <summary>The formula bar joins in.</summary>
    public void UseBar(TextBox bar)
    {
        _bar = bar;
        Attach(bar);
        WordLines.SetHelp(bar, Vm.CellWordHelp);
        bar.GotKeyboardFocus += (_, _) =>
        {
            if (Session is null)
            {
                Begin(null, enterMode: false, inBar: true);
            }
            else
            {
                Active = bar;
            }
        };
    }

    private void Attach(TextBox box)
    {
        box.PreviewKeyDown += (_, e) => e.Handled = OnKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers) || e.Handled;
        box.TextChanged += (_, _) => OnTextChanged(box);
        box.SelectionChanged += (_, _) =>
        {
            if (!_syncing && Session is not null && box == Active)
            {
                if (_point is { } p && box.CaretIndex != p.Start + p.Length)
                {
                    _point = null;
                }
                ShowHelp(false);
            }
        };
        box.GotKeyboardFocus += (_, _) =>
        {
            if (Session is not null)
            {
                Active = box;
            }
        };
    }

    // ---- Beginning and end ----

    /// <summary>Starts typing. "text" replaces what is in the cell; null keeps it.</summary>
    public bool Begin(string? text, bool enterMode, bool inBar = false)
    {
        Vm.ChoosePicture(null);
        if (Session is not null || !Vm.MayType())
        {
            return false;
        }
        var active = _grid.ViewModel.Place.Active;
        _grid.BringIntoView(active.Row, active.Col);
        var before = Vm.Editor.EditText(Vm.Sheet, active.Row, active.Col);
        Session = new EditSession(Vm.Sheet, active.Row, active.Col, before) { EnterMode = enterMode, IsOpened = text is null };
        ReadChoices();
        Active = inBar && _bar is not null ? _bar : Box;
        _point = null;
        SetText(text ?? before);
        Dress();
        Box.Visibility = Visibility.Visible;
        SessionChanged?.Invoke();
        if (!inBar)
        {
            Arrange();
            Box.UpdateLayout();
            Box.Focus();
            Box.CaretIndex = Box.Text.Length;
        }
        ShowHelp(text is not null || IsFormulaText);
        _grid.RedrawOverlay();
        // The words of the cell are in the box now, and in the cell again at the end: the sheet may have been drawn before that.
        _grid.RedrawWords();
        return true;
    }

    private void SetText(string text)
    {
        _syncing = true;
        Box.Text = text;
        if (_bar is not null)
        {
            _bar.Text = text;
        }
        _syncing = false;
    }

    /// <summary>The box looks like the cell under it.</summary>
    private void Dress()
    {
        var s = Session!.Sheet.BaseLook(Session.Row, Session.Col);
        Box.FontFamily = FontNames.Family(s.FontName);
        Box.FontSize = Math.Max(9, s.FontSize * TextMaker.Point * _grid.CellZoom);
        Box.FontWeight = s.Bold ? FontWeights.Bold : FontWeights.Normal;
        Box.FontStyle = s.Italic ? FontStyles.Italic : FontStyles.Normal;
        Box.VerticalContentAlignment = s.VAlign switch { VAlign.Top or VAlign.Justify => VerticalAlignment.Top, VAlign.Center or VAlign.Distributed => VerticalAlignment.Center, _ => VerticalAlignment.Bottom };
        Box.TextWrapping = s.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
    }

    /// <summary>Takes what was typed into the cell; false when it cannot be accepted (typing goes on).</summary>
    public bool Finish(bool everywhere = false, bool accept = false)
    {
        if (Session is not { } s)
        {
            return true;
        }
        var text = Typed;
        if (_opened && text == s.Before && !everywhere)
        {
            // The list was only looked at.
            End();
            return true;
        }
        _everywhere = everywhere;
        if (!Vm.Enter(s, text, everywhere, accept, out var wrongAt))
        {
            if (wrongAt < 0)
            {
                Reject();
                return false;
            }
            Active.Focus();
            if (wrongAt is { } at)
            {
                Active.Select(Math.Clamp(at, 0, Active.Text.Length), at < Active.Text.Length ? 1 : 0);
            }
            return false;
        }
        End();
        return true;
    }

    public void Cancel() => End();

    private void End()
    {
        if (Session is not { } s)
        {
            return;
        }
        Session = null;
        _point = null;
        ReadChoices();
        ClosePick();
        Close();
        var focused = Box.IsKeyboardFocused || _bar?.IsKeyboardFocused == true || _pick.IsKeyboardFocusWithin;
        Box.Visibility = Visibility.Collapsed;
        Vm.ReturnTo(s);
        if (focused)
        {
            _grid.Focus();
        }
        SessionChanged?.Invoke();
        _grid.RedrawOverlay();
        _grid.RedrawWords();
    }

    /// <summary>Keeps the box on its cell.</summary>
    public void Arrange()
    {
        if (_grid.ViewModel is { Shell: { IsAway: true } shell })
        {
            // Where the cell is cannot be asked while another thread is changing the workbook.
            shell.WhenBack(Arrange);
            return;
        }
        if (Session is not { } s)
        {
            return;
        }
        if (s.Sheet != Vm.Sheet || _grid.RectOf(s.Row, s.Col) is not { } r)
        {
            // Out of sight: typing goes on in the bar.
            Canvas.SetLeft(Box, -10000);
            PlaceExtras(new Rect(60, 0, 100, 0));
            return;
        }
        Canvas.SetLeft(Box, r.Left - 2);
        Canvas.SetTop(Box, r.Top - 2);
        Box.MinWidth = r.Width + 3;
        Box.MinHeight = r.Height + 3;
        Box.MaxWidth = Box.TextWrapping == TextWrapping.Wrap ? Math.Max(r.Width + 3, 60) : Math.Max(r.Width + 3, _grid.RenderSize.Width - r.Left - 4);
        PlaceExtras(Active == _bar ? new Rect(60, 0, 100, 0) : new Rect(r.Left, r.Top - 2, r.Width, Math.Max(r.Height, Box.ActualHeight) + 4));
    }

    private void PlaceExtras(Rect under)
    {
        if (IsPickOpen)
        {
            PlacePick(under);
        }
        foreach (var e in new FrameworkElement[] { _list, _hint })
        {
            if (e.Visibility != Visibility.Visible)
            {
                continue;
            }
            e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = e.DesiredSize;
            var room = _grid.RenderSize;
            Canvas.SetLeft(e, Math.Max(4, Math.Min(under.Left, room.Width - size.Width - 4)));
            Canvas.SetTop(e, under.Bottom + size.Height + 4 <= room.Height || under.Top < size.Height ? under.Bottom + 3 : under.Top - size.Height - 3);
        }
    }

    // ---- Keys ----

    /// <summary>A key while typing (tests call it as well); true when it is dealt with.</summary>
    internal bool OnKey(Key key, ModifierKeys keys)
    {
        if (Session is not { } session)
        {
            if (key == Key.Escape)
            {
                _grid.Focus();
                return true;
            }
            return false;
        }
        var shift = keys.HasFlag(ModifierKeys.Shift);
        var ctrl = keys.HasFlag(ModifierKeys.Control);
        var alt = keys.HasFlag(ModifierKeys.Alt);
        _after = key is Key.Enter or Key.Tab && !ctrl ? (key == Key.Enter, shift) : null;
        if (OnPickKey(key, shift, ctrl, alt) is { } dealt)
        {
            return dealt;
        }
        switch (key)
        {
            case Key.Enter when alt:
                Insert("\n");
                return true;
            case Key.Enter when IsListOpen && _moved:
            case Key.Tab when IsListOpen && !shift:
                TakeSuggestion();
                return true;
            case Key.Enter:
                if (Finish(everywhere: ctrl) && !ctrl)
                {
                    _grid.AfterEntry(down: true, back: shift);
                }
                return true;
            case Key.Tab:
                if (Finish())
                {
                    _grid.AfterEntry(down: false, back: shift);
                }
                return true;
            case Key.Escape when IsListOpen:
                CloseList();
                return true;
            case Key.Escape:
                Cancel();
                return true;
            case Key.F2:
                session.EnterMode = !session.EnterMode;
                return true;
            case Key.F3 when shift:
                _grid.ViewModel?.FunctionsCommand.Execute(null);
                return true;
            case Key.F4:
                return ToggleAbsolute();
            case Key.Up or Key.Down when IsListOpen && !ctrl:
                _moved = true;
                _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + (key == Key.Down ? 1 : -1), 0, _list.Items.Count - 1);
                _list.ScrollIntoView(_list.SelectedItem);
                return true;
            // Of chosen letters only those change.
            case Key.B when ctrl && ChosenLetters is not null:
                Vm.BoldCommand.Execute(null);
                return true;
            case Key.I when ctrl && ChosenLetters is not null:
                Vm.ItalicCommand.Execute(null);
                return true;
            case Key.U when ctrl && ChosenLetters is not null:
                Vm.UnderlineCommand.Execute(null);
                return true;
            case Key.D5 when ctrl && ChosenLetters is not null:
                Vm.StrikeCommand.Execute(null);
                return true;
            case Key.Z when ctrl && !Active.CanUndo:
            case Key.Y when ctrl && !Active.CanRedo:
                return true;
        }
        var (down, right) = key switch { Key.Up => (-1, 0), Key.Down => (1, 0), Key.Left => (0, -1), Key.Right => (0, 1), _ => (0, 0) };
        if (down == 0 && right == 0 || Active != Box || !session.EnterMode)
        {
            return false;
        }
        if (CanPoint)
        {
            var from = _point is { } p ? shift ? p.Lead : p.Anchor : Vm.Place.Active;
            var to = new CellPos(Math.Clamp(from.Row + down, 0, A1.MaxRows - 1), Math.Clamp(from.Col + right, 0, A1.MaxCols - 1));
            PointTo(to, shift && _point is not null);
            _grid.BringIntoView(to.Row, to.Col);
            return true;
        }
        if (Finish())
        {
            _grid.Step(down, right, false, ctrl, isEntry: true);
        }
        return true;
    }

    private void Insert(string text)
    {
        var box = Active;
        var at = box.SelectionStart;
        box.Text = box.Text.Remove(at, box.SelectionLength).Insert(at, text);
        box.CaretIndex = at + text.Length;
    }

    private void OnTextChanged(TextBox box)
    {
        if (_syncing)
        {
            return;
        }
        if (Session is null)
        {
            return;
        }
        _syncing = true;
        var other = box == Box ? _bar : Box;
        if (other is not null)
        {
            other.Text = box.Text;
        }
        _syncing = false;
        _point = null;
        ShowHelp(true);
        _grid.RedrawOverlay();
    }

    // ---- Addresses by clicking ----

    private bool IsFormulaText => Text.Length > 0 && Text[0] is '=' or '+' or '-';

    /// <summary>The caret stands where an address could come, so a click on a cell means that cell.</summary>
    public bool CanPoint
    {
        get
        {
            if (Session is null || !IsFormulaText)
            {
                return false;
            }
            if (_point is not null)
            {
                return true;
            }
            var before = Text[..Math.Min(Active.SelectionStart, Text.Length)].TrimEnd();
            return before.Length > 0 && !InQuotes(before) && (before[^1] is '=' or '(' or '+' or '-' or '*' or '/' or '^' or '&' or '<' or '>' or ':' || before[^1] == Syntax.Argument);
        }
    }

    private static bool InQuotes(string text) => text.Count(c => c == '"') % 2 == 1;

    public void PointTo(CellPos to, bool extend)
    {
        if (Session is not { } s)
        {
            return;
        }
        var sheet = Vm.Sheet;
        if (sheet.MergeAt(to.Row, to.Col) is { } m)
        {
            to = m.TopLeft;
        }
        var old = _point;
        if (old is { } o && extend && o.Lead == to)
        {
            return;
        }
        var anchor = extend && old is not null ? old.Value.Anchor : to;
        var area = Area.Between(anchor, to);
        var text = (sheet == s.Sheet ? "" : Printer.SheetPrefix(new SheetSpec(sheet.Name))) + A1.Range(area);
        var start = old?.Start ?? Active.SelectionStart;
        var length = old?.Length ?? Active.SelectionLength;
        SetText(Text.Remove(start, length).Insert(start, text));
        _syncing = true;
        Active.CaretIndex = start + text.Length;
        _syncing = false;
        _point = (start, text.Length, anchor, to);
        ShowHelp(false);
        _grid.RedrawOverlay();
        Active.Focus();
    }

    private static string Mask(string text)
    {
        var chars = text.ToCharArray();
        var quoted = false;
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] == '"')
            {
                quoted = !quoted;
            }
            else if (quoted)
            {
                chars[i] = ' ';
            }
        }
        return new string(chars);
    }

    /// <summary>The cells the formula being typed uses on a sheet, each with its colour.</summary>
    public IEnumerable<(Area Area, Color Color)> References(Sheet sheet)
    {
        if (Session is not { } s || !IsFormulaText)
        {
            yield break;
        }
        var colors = Appearance.IsDark ? DarkColors : LightColors;
        var known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in ReferencePattern().Matches(Mask(Text)))
        {
            if (!A1.TryRange(m.Groups["r"].Value, out var area))
            {
                continue;
            }
            var name = m.Groups["s"].Success ? m.Groups["s"].Value.Trim('\'').Replace("''", "'") : null;
            var key = (name ?? s.Sheet.Name) + "!" + A1.Range(area);
            if (!known.TryGetValue(key, out var i))
            {
                known[key] = i = known.Count;
            }
            if (sheet == (name is null ? s.Sheet : s.Sheet.Book.FindSheet(name)))
            {
                yield return (area, CellPainter.ToColor(new Rgb(colors[i % colors.Length])));
            }
        }
    }

    /// <summary>F4: A1 → $A$1 → A$1 → $A1 → A1.</summary>
    private bool ToggleAbsolute()
    {
        if (!IsFormulaText)
        {
            return true;
        }
        var caret = Active.SelectionStart;
        var hit = ReferencePattern().Matches(Mask(Text)).FirstOrDefault(m => caret >= m.Index && caret <= m.Index + m.Length);
        if (hit is null)
        {
            return true;
        }
        var g = hit.Groups["r"];
        var parts = g.Value.Split(':');
        static (string Col, string Row, bool AbsCol, bool AbsRow) Read(string x)
        {
            var absCol = x.StartsWith('$');
            var rest = absCol ? x[1..] : x;
            var letters = new string([.. rest.TakeWhile(char.IsLetter)]);
            rest = rest[letters.Length..];
            var absRow = rest.StartsWith('$');
            return letters.Length == 0 ? ("", absRow ? rest[1..] : rest, false, absCol) : (letters, absRow ? rest[1..] : rest, absCol, absRow);
        }
        var first = Read(parts[0]);
        var (c, r) = first.Col.Length == 0 ? (false, !first.AbsRow) : first.Row.Length == 0 ? (!first.AbsCol, false) : (first.AbsCol, first.AbsRow) switch
        {
            (false, false) => (true, true),
            (true, true) => (false, true),
            (false, true) => (true, false),
            _ => (false, false),
        };
        var text = string.Join(':', parts.Select(Read).Select(x => (c && x.Col.Length > 0 ? "$" : "") + x.Col + (r && x.Row.Length > 0 ? "$" : "") + x.Row));
        var keep = _point;
        SetText(Text.Remove(g.Index, g.Length).Insert(g.Index, text));
        _syncing = true;
        Active.CaretIndex = g.Index + text.Length;
        _syncing = false;
        _point = keep is { } k && k.Start == hit.Index ? (k.Start, k.Length + text.Length - g.Length, k.Anchor, k.Lead) : null;
        _grid.RedrawOverlay();
        return true;
    }

    // ---- Offered functions ----

    private void ShowHelp(bool withList)
    {
        if (Session is null || !IsFormulaText)
        {
            Close();
            // Moving in the text does not touch an open list.
            if (withList && Session is not null)
            {
                ShowPick(all: false);
            }
            return;
        }
        ClosePick();
        var before = Text[..Math.Min(Active.SelectionStart, Text.Length)];
        var word = withList && !InQuotes(before) ? WordPattern().Match(before) : Match.Empty;
        var found = word.Length > 0 ? FunctionHelp.Search(word.Value, Syntax.Hungarian, 12) : [];
        // A finished address (B12) is no function name.
        if (found.Count > 0 && !A1.TryCell(word.Value, out _, out _))
        {
            _list.ItemsSource = found;
            _list.SelectedIndex = 0;
            _moved = false;
            _list.Visibility = Visibility.Visible;
            _hint.Visibility = Visibility.Collapsed;
        }
        else
        {
            CloseList();
            _hintText.Text = FunctionHelp.HintFor(before, Syntax);
            _hint.Visibility = _hintText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        _grid.Dispatcher.BeginInvoke(Arrange, System.Windows.Threading.DispatcherPriority.Render);
    }

    private void CloseList() => _list.Visibility = Visibility.Collapsed;

    private void Close()
    {
        CloseList();
        _hint.Visibility = Visibility.Collapsed;
    }

    /// <summary>Puts the chosen function in place of the word being typed.</summary>
    private void TakeSuggestion()
    {
        if (_list.SelectedItem is not Suggestion s)
        {
            return;
        }
        var caret = Active.SelectionStart;
        var word = WordPattern().Match(Text[..caret]);
        var at = word.Success ? word.Index : caret;
        var open = caret < Text.Length && Text[caret] == '(' ? "" : FunctionHelp.WantsName(Text[..at], Syntax, s.Function) ? null : "(";
        SetText(Text.Remove(at, caret - at).Insert(at, s.Name + open));
        _syncing = true;
        Active.CaretIndex = at + s.Name.Length + (open is null ? 0 : 1);
        _syncing = false;
        _point = null;
        Active.Focus();
        ShowHelp(false);
        _grid.RedrawOverlay();
    }

    /// <summary>Puts a function into the formula at the caret, or begins one with it.</summary>
    public void InsertFunction(string name)
    {
        if (Session is null && !Begin("=", enterMode: true))
        {
            return;
        }
        if (!IsFormulaText)
        {
            SetText("=");
            Active.CaretIndex = 1;
        }
        var at = Active.SelectionStart;
        var open = FunctionTable.Find(name, Syntax.Hungarian) is { } f && FunctionHelp.WantsName(Text[..at], Syntax, f) ? "" : "(";
        SetText(Text.Remove(at, Active.SelectionLength).Insert(at, name + open));
        _syncing = true;
        Active.CaretIndex = at + name.Length + open.Length;
        _syncing = false;
        _point = null;
        Active.Focus();
        ShowHelp(false);
        _grid.RedrawOverlay();
    }
}
