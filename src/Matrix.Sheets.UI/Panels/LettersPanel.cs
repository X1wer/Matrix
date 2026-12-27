// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;
using Raised = Matrix.Sheets.Model.Raise;
using Underline = Matrix.Sheets.Model.Underline;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A text and the look of its cell, for the field that shows them.</summary>
public sealed record LettersShown(RichText Text, CellStyle Cell);

/// <summary>
/// The text of a cell with the looks of its letters, large enough to choose some of them; nothing can be typed here. The keyboard chooses with Shift and the arrows, as in every
/// field, and a screen reader reads it as an ordinary text.
/// </summary>
public sealed class LettersBox : RichTextBox
{
    public static readonly DependencyProperty ShownProperty = DependencyProperty.Register(nameof(Shown), typeof(LettersShown), typeof(LettersBox), new PropertyMetadata(null, (d, _) => ((LettersBox)d).Build()));

    public static readonly DependencyProperty ChosenProperty = DependencyProperty.Register(nameof(Chosen), typeof((int Start, int Length)), typeof(LettersBox),
        new FrameworkPropertyMetadata(default((int, int)), FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((LettersBox)d).Choose()));

    private bool _busy;

    public LettersBox()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = true;
        IsUndoEnabled = false;
        AcceptsTab = false;
        IsInactiveSelectionHighlightEnabled = true;
        ContextMenu = null;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        SetResourceReference(BackgroundProperty, "MxSheetBrush");
        SetResourceReference(ForegroundProperty, "MxSheetTextBrush");
        SetResourceReference(CaretBrushProperty, "MxSheetTextBrush");
        SetResourceReference(SelectionBrushProperty, "MxAccentBrush");
        SelectionChanged += (_, _) =>
        {
            if (!_busy)
            {
                var start = Index(Selection.Start);
                SetCurrentValue(ChosenProperty, (start, Index(Selection.End) - start));
            }
        };
    }

    public LettersShown? Shown { get => (LettersShown?)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }

    /// <summary>The first of the chosen letters, and how many there are.</summary>
    public (int Start, int Length) Chosen { get => ((int, int))GetValue(ChosenProperty); set => SetValue(ChosenProperty, value); }

    private void Build()
    {
        _busy = true;
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        if (Shown is { } shown)
        {
            // Small letters are shown larger, all of them by as much, so that they can be told apart.
            var scale = Math.Max(1, 22 / (shown.Cell.FontSize * TextMaker.Point));
            var paper = Background is SolidColorBrush { Color: var c } ? c : Colors.White;
            foreach (var (start, length, look) in shown.Text.Parts(shown.Cell))
            {
                foreach (var (line, i) in shown.Text.Text.Substring(start, length).Split('\n').Select((x, i) => (x, i)))
                {
                    if (i > 0)
                    {
                        paragraph.Inlines.Add(new LineBreak());
                    }
                    if (line.Length > 0)
                    {
                        paragraph.Inlines.Add(Dress(new Run(line), look, scale, paper));
                    }
                }
            }
        }
        Document = new FlowDocument(paragraph) { PagePadding = new Thickness(6), PageWidth = double.NaN };
        _busy = false;
        Choose();
    }

    private Run Dress(Run run, CellStyle s, double scale, Color paper)
    {
        run.FontFamily = FontNames.Family(s.FontName);
        run.FontSize = Math.Clamp(s.FontSize * TextMaker.Point * scale * (s.Raise == Raised.None ? 1 : RaisedText.Share), 8, 120);
        run.FontWeight = s.Bold ? FontWeights.Bold : FontWeights.Normal;
        run.FontStyle = s.Italic ? FontStyles.Italic : FontStyles.Normal;
        run.BaselineAlignment = s.Raise switch { Raised.Super => BaselineAlignment.Superscript, Raised.Sub => BaselineAlignment.Subscript, _ => BaselineAlignment.Baseline };
        if (s.Underline != Underline.None || s.Strike)
        {
            run.TextDecorations = [.. s.Underline != Underline.None ? TextDecorations.Underline : [], .. s.Strike ? TextDecorations.Strikethrough : []];
        }
        if (s.Color is { } ink)
        {
            var color = CellPainter.ToColor(ink);
            run.Foreground = new SolidColorBrush(CellPainter.Contrast(color, paper) >= 3 ? color : CellPainter.Readable(color, paper));
        }
        return run;
    }

    private int Index(TextPointer at) => new TextRange(Document.ContentStart, at).Text.Replace("\r\n", "\n", StringComparison.Ordinal).Length;

    /// <summary>The place before a letter.</summary>
    private TextPointer At(int index)
    {
        var left = index;
        for (var p = Document.ContentStart; p is not null; p = p.GetNextContextPosition(LogicalDirection.Forward))
        {
            switch (p.GetPointerContext(LogicalDirection.Forward))
            {
                case TextPointerContext.Text when p.GetTextRunLength(LogicalDirection.Forward) is var n:
                    if (left <= n)
                    {
                        return p.GetPositionAtOffset(left) ?? p;
                    }
                    left -= n;
                    break;
                case TextPointerContext.ElementStart when p.GetAdjacentElement(LogicalDirection.Forward) is LineBreak:
                    if (left == 0)
                    {
                        return p;
                    }
                    left--;
                    break;
            }
        }
        return Document.ContentEnd;
    }

    private void Choose()
    {
        if (_busy)
        {
            return;
        }
        var start = Index(Selection.Start);
        if ((start, Index(Selection.End) - start) == Chosen)
        {
            return;
        }
        _busy = true;
        Selection.Select(At(Chosen.Start), At(Chosen.Start + Chosen.Length));
        _busy = false;
    }
}

/// <summary>Letters inside one cell with looks of their own: they are chosen in the panel, and every button is seen in the sheet at once.</summary>
public sealed class LettersPanel : PanelViewModel
{
    private (int Start, int Length) _chosen;
    private RichText? _text;
    private (Sheet, CellPos) _at;

    public LettersPanel(WorkbookViewModel book)
        : base(book, "Letters_Title")
    {
        RelayCommand Change(Func<CellStyle, StyleChange> change) => new(() => Apply(change(Look)), () => HasChosen);
        BoldCommand = Change(l => new StyleChange { Bold = !l.Bold });
        ItalicCommand = Change(l => new StyleChange { Italic = !l.Italic });
        UnderlineCommand = Change(l => new StyleChange { Underline = l.Underline == Underline.None ? Underline.Single : Underline.None });
        StrikeCommand = Change(l => new StyleChange { Strike = !l.Strike });
        SuperCommand = Change(l => new StyleChange { Raise = l.Raise == Raised.Super ? Raised.None : Raised.Super });
        SubCommand = Change(l => new StyleChange { Raise = l.Raise == Raised.Sub ? Raised.None : Raised.Sub });
        LargerCommand = Change(l => new StyleChange { FontSize = WorkbookViewModel.NextSize(l.FontSize, 1) });
        SmallerCommand = Change(l => new StyleChange { FontSize = WorkbookViewModel.NextSize(l.FontSize, -1) });
        ColorCommand = new RelayCommand(c => Apply(new StyleChange { Color = Convert.ToInt32(c, CultureInfo.InvariantCulture) }), _ => HasChosen);
        AllCommand = new RelayCommand(() => Chosen = (0, _text?.Text.Length ?? 0), () => HasText);
        AlikeCommand = new RelayCommand(() =>
        {
            if (_text is { } text)
            {
                Apply(StyleChange.Of(text.LookAt(0)).Letters, (0, text.Text.Length));
            }
        }, () => _text?.IsMixed == true);
        Read();
    }

    public ICommand BoldCommand { get; }

    public ICommand ItalicCommand { get; }

    public ICommand UnderlineCommand { get; }

    public ICommand StrikeCommand { get; }

    public ICommand SuperCommand { get; }

    public ICommand SubCommand { get; }

    public ICommand LargerCommand { get; }

    public ICommand SmallerCommand { get; }

    public ICommand ColorCommand { get; }

    public ICommand AllCommand { get; }

    /// <summary>All letters look like the first one again.</summary>
    public ICommand AlikeCommand { get; }

    private CellPos At => Book.Place.Active;

    public LettersShown? Shown => _text is { } text ? new LettersShown(text, Book.Look) : null;

    public bool HasText => _text is not null;

    public string? Problem => HasText || !Book.IsWorksheet ? null : Loc.Get(Book.Sheet.ValueAt(At.Row, At.Col).IsEmpty ? "Letters_Empty" : "Letters_OnlyTexts");

    public (int Start, int Length) Chosen
    {
        get => _chosen;
        set
        {
            if (_chosen != value)
            {
                _chosen = value;
                Raise();
                RaiseLook();
            }
        }
    }

    public bool HasChosen => HasText && _chosen.Length > 0;

    /// <summary>The chosen letters, for whoever cannot see the field.</summary>
    public string ChosenText => HasChosen && _chosen.Start < _text!.Text.Length ? Loc.F("Letters_Chosen", _text.Text.Substring(_chosen.Start, Math.Min(_chosen.Length, _text.Text.Length - _chosen.Start))) : Loc.Get("Letters_Choose");

    private CellStyle Look => _text is { Text.Length: > 0 } text ? text.LookAt(Math.Min(_chosen.Start, text.Text.Length - 1)) : Book.Look;

    public bool IsBold => HasChosen && Look.Bold;

    public bool IsItalic => HasChosen && Look.Italic;

    public bool IsUnderlined => HasChosen && Look.Underline != Underline.None;

    public bool IsStruck => HasChosen && Look.Strike;

    public bool IsSuper => HasChosen && Look.Raise == Raised.Super;

    public bool IsSub => HasChosen && Look.Raise == Raised.Sub;

    public string SizeText => Look.FontSize.ToString("0.##", Book.Book.Culture);

    private void Apply(StyleChange change, (int Start, int Length)? part = null)
    {
        var ((start, length), at) = (part ?? _chosen, At);
        Book.Do(() => Editor.SetLetters(Book.Sheet, at.Row, at.Col, start, length, change));
        Read();
    }

    private void Read()
    {
        _at = (Book.Sheet, At);
        _text = Book.IsWorksheet && Editor.LettersProblem(Book.Sheet, At.Row, At.Col) is null ? Editor.LettersOf(Book.Sheet, At.Row, At.Col) : null;
        var length = _text?.Text.Length ?? 0;
        _chosen = (Math.Min(_chosen.Start, length), Math.Min(_chosen.Length, length - Math.Min(_chosen.Start, length)));
        Raise(nameof(Shown));
        Raise(nameof(HasText));
        Raise(nameof(Problem));
        Raise(nameof(Chosen));
        RaiseLook();
    }

    private void RaiseLook()
    {
        foreach (var name in new[] { nameof(HasChosen), nameof(ChosenText), nameof(IsBold), nameof(IsItalic), nameof(IsUnderlined), nameof(IsStruck), nameof(IsSuper), nameof(IsSub), nameof(SizeText) })
        {
            Raise(name);
        }
        CommandManager.InvalidateRequerySuggested();
    }

    public override void PlaceChanged()
    {
        // This is told after every change, too: the letters stay chosen as long as it is the same cell.
        if (_at != (Book.Sheet, At))
        {
            _chosen = default;
        }
        Read();
    }

    public override void ContentChanged() => Read();
}
