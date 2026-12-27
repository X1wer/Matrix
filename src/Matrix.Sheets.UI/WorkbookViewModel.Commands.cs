// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows.Input;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Panels;
using SortKey = Matrix.Sheets.Editing.SortKey;

namespace Matrix.Sheets.UI;

/// <summary>What the buttons, menus and keys do.</summary>
public sealed partial class WorkbookViewModel
{
    // Cells copied in any window; they can be pasted into another workbook as well.
    private static Clip? _shared;
    private static uint _sharedNumber;

    private Clip? _copied;
    private Clip? _painting;
    private bool _keepCopy;

    public ICommand CutCommand { get; private set; } = null!;

    public ICommand CopyCommand { get; private set; } = null!;

    public ICommand PasteCommand { get; private set; } = null!;

    public ICommand PasteValuesCommand { get; private set; } = null!;

    public ICommand PasteFormulasCommand { get; private set; } = null!;

    public ICommand PasteFormatsCommand { get; private set; } = null!;

    public ICommand PasteTurnedCommand { get; private set; } = null!;

    /// <summary>Pastes in one of many ways: takes a <see cref="PasteHow"/>.</summary>
    public ICommand PasteWithCommand { get; private set; } = null!;

    public ICommand PastePanelCommand { get; private set; } = null!;

    public ICommand PaintFormatCommand { get; private set; } = null!;

    public ICommand BoldCommand { get; private set; } = null!;

    public ICommand ItalicCommand { get; private set; } = null!;

    public ICommand UnderlineCommand { get; private set; } = null!;

    public ICommand StrikeCommand { get; private set; } = null!;

    public ICommand LargerFontCommand { get; private set; } = null!;

    public ICommand SmallerFontCommand { get; private set; } = null!;

    public ICommand TextColorCommand { get; private set; } = null!;

    public ICommand FillColorCommand { get; private set; } = null!;

    public ICommand BorderCommand { get; private set; } = null!;

    public ICommand AlignCommand { get; private set; } = null!;

    public ICommand VerticalCommand { get; private set; } = null!;

    public ICommand WrapCommand { get; private set; } = null!;

    public ICommand IndentCommand { get; private set; } = null!;

    public ICommand MergeCommand { get; private set; } = null!;

    public ICommand FormatCommand { get; private set; } = null!;

    public ICommand DecimalsCommand { get; private set; } = null!;

    public ICommand InsertRowsCommand { get; private set; } = null!;

    public ICommand InsertColsCommand { get; private set; } = null!;

    public ICommand DeleteRowsCommand { get; private set; } = null!;

    public ICommand DeleteColsCommand { get; private set; } = null!;

    public ICommand InsertCommand { get; private set; } = null!;

    public ICommand DeleteCommand { get; private set; } = null!;

    public ICommand HideCommand { get; private set; } = null!;

    public ICommand AutoSizeCommand { get; private set; } = null!;

    public ICommand SizeCommand { get; private set; } = null!;

    public ICommand ClearCommand { get; private set; } = null!;

    public ICommand ClearFormatsCommand { get; private set; } = null!;

    public ICommand ClearAllCommand { get; private set; } = null!;

    public ICommand SumCommand { get; private set; } = null!;

    public ICommand FillDownCommand { get; private set; } = null!;

    public ICommand FillRightCommand { get; private set; } = null!;

    public ICommand GoOnCommand { get; private set; } = null!;

    public ICommand SortCommand { get; private set; } = null!;

    public ICommand SortPanelCommand { get; private set; } = null!;

    public ICommand ToggleFilterCommand { get; private set; } = null!;

    public ICommand ShowAllCommand { get; private set; } = null!;

    public ICommand RefilterCommand { get; private set; } = null!;

    public ICommand FindCommand { get; private set; } = null!;

    public ICommand ReplaceCommand { get; private set; } = null!;

    public ICommand FormatCellsCommand { get; private set; } = null!;

    public ICommand RulesCommand { get; private set; } = null!;

    public ICommand ChecksCommand { get; private set; } = null!;

    public ICommand ChooseCommand { get; private set; } = null!;

    public ICommand TableCommand { get; private set; } = null!;

    public ICommand TableRowsCommand { get; private set; } = null!;

    public ICommand FunctionsCommand { get; private set; } = null!;

    public ICommand NamesCommand { get; private set; } = null!;

    /// <summary>What must a number be for a result to be the wanted one?</summary>
    public ICommand GoalCommand { get; private set; } = null!;

    /// <summary>Where does this number come from?</summary>
    public ICommand TraceCommand { get; private set; } = null!;

    /// <summary>A formula worked out a part at a time.</summary>
    public ICommand StepsCommand { get; private set; } = null!;

    public ICommand RecalculateCommand { get; private set; } = null!;

    public ICommand CompareCommand { get; private set; } = null!;

    public ICommand FreezeCommand { get; private set; } = null!;

    public ICommand GridLinesCommand { get; private set; } = null!;

    public ICommand ZoomCommand { get; private set; } = null!;

    public ICommand PrintAreaCommand { get; private set; } = null!;

    /// <summary>"row", "col": a new page begins there; "none": not any more; "clear": nowhere.</summary>
    public ICommand BreakCommand { get; private set; } = null!;

    public ICommand ShowPagesCommand { get; private set; } = null!;

    public ICommand AddSheetCommand { get; private set; } = null!;

    public ICommand SheetCommand { get; private set; } = null!;

    public ICommand ClosePanelCommand { get; private set; } = null!;

    private void MakeCommands()
    {
        // A screen reader can press what lies behind the notice that something is going on.
        RelayCommand On(Action a) => new(() => Unless(a), () => IsWorksheet);
        RelayCommand With(Action<object?> a) => new(x => Unless(() => a(x)), _ => IsWorksheet);
        void Unless(Action a)
        {
            if (!Shell.IsBusy)
            {
                a();
            }
        }

        CloseNoticeCommand = new RelayCommand(() => Notice = null);
        ClosePanelCommand = new RelayCommand(ClosePanel);

        CutCommand = On(() => Copy(true));
        CopyCommand = On(() => Copy(false));
        PasteCommand = On(() => PasteWith(new PasteHow()));
        PasteValuesCommand = On(() => PasteWith(new PasteHow(PasteWhat.Values)));
        PasteFormulasCommand = On(() => PasteWith(new PasteHow(PasteWhat.Formulas)));
        PasteFormatsCommand = On(() => PasteWith(new PasteHow(PasteWhat.Formats)));
        PasteTurnedCommand = On(() => PasteWith(new PasteHow { Turned = true }));
        PasteWithCommand = With(how => PasteWith((PasteHow)how!));
        PastePanelCommand = On(() => Open(new PastePanel(this)));
        PaintFormatCommand = On(PaintFormat);

        BoldCommand = On(() => Style(new StyleChange { Bold = !LetterLook.Bold }));
        ItalicCommand = On(() => Style(new StyleChange { Italic = !LetterLook.Italic }));
        UnderlineCommand = On(() => Style(new StyleChange { Underline = LetterLook.Underline == Underline.None ? Underline.Single : Underline.None }));
        StrikeCommand = On(() => Style(new StyleChange { Strike = !LetterLook.Strike }));
        LargerFontCommand = On(() => Style(new StyleChange { FontSize = NextSize(LetterLook.FontSize, 1) }));
        SmallerFontCommand = On(() => Style(new StyleChange { FontSize = NextSize(LetterLook.FontSize, -1) }));
        TextColorCommand = With(c => Style(new StyleChange { Color = Convert.ToInt32(c, CultureInfo.InvariantCulture) }));
        FillColorCommand = With(c => Style(new StyleChange { Fill = Convert.ToInt32(c, CultureInfo.InvariantCulture) }));
        BorderCommand = With(k => Do(() => Editor.SetBorders(Sheet, Place.Areas, (BorderKind)k!)));
        AlignCommand = With(a => Style(new StyleChange { HAlign = Look.HAlign == (HAlign)a! ? HAlign.General : (HAlign)a! }));
        VerticalCommand = With(a => Style(new StyleChange { VAlign = (VAlign)a! }));
        WrapCommand = On(() => Style(new StyleChange { Wrap = !Look.Wrap }));
        IndentCommand = With(by => Style(new StyleChange { Indent = Math.Clamp(Look.Indent + (int)by!, 0, 15) }));
        MergeCommand = new AsyncCommand(MergeAsync, () => IsWorksheet);
        FormatCommand = With(c => Style(new StyleChange { Format = (string)c! }));
        DecimalsCommand = With(by => ChangeDecimals((int)by!));

        InsertRowsCommand = On(() => Do(() => Editor.InsertRows(Sheet, Lines.Row1, Lines.Rows)));
        InsertColsCommand = On(() => Do(() => Editor.InsertCols(Sheet, Lines.Col1, Lines.Cols)));
        DeleteRowsCommand = On(() => Do(() => Editor.DeleteRows(Sheet, Lines.Row1, Lines.Rows)));
        DeleteColsCommand = On(() => Do(() => Editor.DeleteCols(Sheet, Lines.Col1, Lines.Cols)));
        // Inside a table the rows of the table are meant: what stands beside it stays where it is.
        InsertCommand = On(() => ChangeLines(InsertColsCommand, InsertRowsCommand, "above"));
        DeleteCommand = On(() => ChangeLines(DeleteColsCommand, DeleteRowsCommand, "delete"));
        HideCommand = With(w => HideOrShow((string)w!));
        AutoSizeCommand = With(w => AutoSize((string)w!));
        SizeCommand = With(w => Open(new SizePanel(this, (string)w! == "rows")));

        ClearCommand = On(() => Do(() => Editor.Clear(Sheet, Place.Areas)));
        ClearFormatsCommand = On(() => Do(() => Editor.Clear(Sheet, Place.Areas, contents: false, formats: true)));
        ClearAllCommand = On(() => Do(() => Editor.Clear(Sheet, Place.Areas, contents: true, formats: true)));
        SumCommand = With(f => Sum(f as string ?? "SUM"));
        FillDownCommand = On(() => FillInside(down: true));
        FillRightCommand = On(() => FillInside(down: false));
        GoOnCommand = With(d => GoOn((string)d! != "right", (string)d! switch { "weekdays" => FillHow.Weekdays, "months" => FillHow.Months, "years" => FillHow.Years, _ => FillHow.Usual }));

        SortCommand = new AsyncCommand(d => SortAsync((string)d! == "down"), _ => IsWorksheet);
        SortPanelCommand = On(() => Open(new SortPanel(this)));
        ToggleFilterCommand = On(() => Do(() => Editor.ToggleFilter(Sheet, Place.Area)));
        ShowAllCommand = new RelayCommand(ShowAll, () => IsWorksheet && Sheet.Filters.Any(f => f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn")));
        RefilterCommand = new RelayCommand(() => Do(() => Editor.Refilter(Sheet)), () => ShowAllCommand.CanExecute(null));
        FindCommand = On(() => Open(new FindPanel(this, replacing: false)));
        ReplaceCommand = On(() => Open(new FindPanel(this, replacing: true)));
        FormatCellsCommand = On(() => Open(new FormatPanel(this)));
        // Where there is no rule yet, the first one can be made at once.
        RulesCommand = On(() => Open(Sheet.Rules.IsEmpty ? new RulePanel(this, null) : new RulesPanel(this)));
        ChecksCommand = On(() => Open(Sheet.Checks.IsEmpty ? new CheckPanel(this, null) : new ChecksPanel(this)));
        TableCommand = On(MakeOrShowTable);
        TableRowsCommand = new RelayCommand(w => ChangeTableRows((string)w!), _ => CurrentTable is not null);
        ChooseCommand = new RelayCommand(() => _view?.Grid.Editor.OpenChoices(), () => HasChoices);
        FunctionsCommand = On(OpenFunctions);
        NamesCommand = On(() => Open(new NamesPanel(this)));
        GoalCommand = On(() => Open(new GoalPanel(this)));
        TraceCommand = On(() => Open(new TracePanel(this)));
        StepsCommand = On(() => Open(new StepsPanel(this)));
        RecalculateCommand = new RelayCommand(() =>
        {
            if (Do(() =>
            {
                Book.History.BeforeChanging();
                Book.Calculator.RecalculateAll();
            }, canStop: false))
            {
                ContentChanged?.Invoke();
                OnPlaceChanged();
            }
        });
        CompareCommand = new AsyncCommand(CompareAsync);

        FreezeCommand = With(w => Do(() => Freeze((string)w!), here: true));
        GridLinesCommand = On(() => Do(() => Editor.ShowGridLines(Sheet, !Sheet.ShowGridLines)));
        ZoomCommand = new RelayCommand(by => Zoom = (int)by! == 0 ? 1 : Math.Round((Zoom * 10) + (int)by!) / 10, _ => IsWorksheet || SheetChart is not null);
        PrintAreaCommand = With(set => Do(() => Editor.SetPage(Sheet, PageSettings.Of(Sheet).Print((bool)set! ? Place.Areas : []))));
        BreakCommand = With(what => BreakPage((string)what!));
        ShowPagesCommand = On(() => ShowsPages = !ShowsPages);

        MakeObjectCommands();

        AddSheetCommand = new RelayCommand(() => Do(() =>
        {
            var made = Editor.AddSheet(Book.Sheets.IndexOf(_sheet) + 1);
            OnScreen(() => Show(made));
        }));
        SheetCommand = new RelayCommand(w => ChangeSheet((string)w!));
    }

    // ---- Tables ----

    /// <summary>The table the active cell is in.</summary>
    public TableInfo? CurrentTable => IsWorksheet ? Book.TableAt(_sheet, Place.Active.Row, Place.Active.Col) : null;

    public bool IsInTable => CurrentTable is not null;

    /// <summary>Rows of the table are selected, and nothing outside it.</summary>
    public bool AreTableRows => CurrentTable is { } t && t.DataArea.Contains(Place.Area);

    /// <summary>One press makes a table of a list whose first row is surely one of names; otherwise the panel asks.</summary>
    private void MakeOrShowTable()
    {
        var made = CurrentTable is null;
        if (made && Editor.TableAreaFor(Sheet, Place.Area) is { Rows: > 1 } area && Editor.LooksLikeHeader(Sheet, area))
        {
            if (!DoInTable(() => Editor.MakeTable(Sheet, Place.Area, true)))
            {
                return;
            }
            SayTableMade();
        }
        Open(new TablePanel(this) { LeavesKeyboard = made && CurrentTable is not null });
    }

    internal void SayTableMade() => Shell.ShowToast(Loc.Get("Table_Made"));

    private void ChangeLines(ICommand cols, ICommand rows, string inTable)
    {
        if (Place.Area.IsWholeCols)
        {
            cols.Execute(null);
        }
        else if (AreTableRows)
        {
            ChangeTableRows(inTable);
        }
        else
        {
            rows.Execute(null);
        }
    }

    private void ChangeTableRows(string what)
    {
        if (CurrentTable is not { } t)
        {
            return;
        }
        var a = Place.Area.Intersect(t.DataArea) ?? t.DataArea with { Row1 = t.DataArea.Row2 };
        switch (what)
        {
            case "above":
                Do(() => Editor.InsertTableRows(t, a.Row1, a.Rows));
                break;
            case "below":
                if (Do(() => Editor.InsertTableRows(t, a.Row2 + 1, a.Rows)))
                {
                    Place.Go(a.Row2 + 1, Place.Active.Col);
                }
                break;
            default:
                Do(() => Editor.DeleteTableRows(t, a.Row1, a.Row2));
                break;
        }
    }

    /// <summary>Puts an empty row at the end of the table and goes to its first cell.</summary>
    internal bool AddTableRow()
    {
        if (CurrentTable is not { } t || !Do(() => Editor.InsertTableRows(t, t.DataArea.Row2 + 1, 1)))
        {
            return false;
        }
        Place.Go(t.DataArea.Row2 + 1, t.Area.Col1);
        Reveal?.Invoke();
        return true;
    }

    // ---- The look of the active cell ----

    public CellStyle Look { get; private set; } = new();

    private void ReadLook()
    {
        Look = IsWorksheet ? Book.Styles[_sheet.StyleAt(Place.Active.Row, Place.Active.Col)] : Book.Styles[0];
        foreach (var name in new[] { nameof(IsBold), nameof(IsItalic), nameof(IsUnderlined), nameof(IsStruck), nameof(IsLeft), nameof(IsCenter), nameof(IsRight), nameof(IsTop), nameof(IsMiddle), nameof(IsBottom), nameof(IsWrapped), nameof(IsMerged), nameof(FontName), nameof(FontSize), nameof(FormatName), nameof(IsFiltered), nameof(IsInTable), nameof(IsInPivot), nameof(IsFrozen), nameof(HasGridLines), nameof(ShowsPages), nameof(IsPainting), nameof(IsProtected), nameof(AreCellsOpen) })
        {
            Raise(name);
        }
    }

    public bool IsBold => Look.Bold;

    public bool IsItalic => Look.Italic;

    public bool IsUnderlined => Look.Underline != Underline.None;

    public bool IsStruck => Look.Strike;

    public bool IsLeft => Look.HAlign == HAlign.Left;

    public bool IsCenter => Look.HAlign == HAlign.Center;

    public bool IsRight => Look.HAlign == HAlign.Right;

    public bool IsTop => Look.VAlign == VAlign.Top;

    public bool IsMiddle => Look.VAlign == VAlign.Center;

    public bool IsBottom => Look.VAlign == VAlign.Bottom;

    public bool IsWrapped => Look.Wrap;

    public bool IsMerged => IsWorksheet && _sheet.MergeAt(Place.Active.Row, Place.Active.Col) is not null;

    /// <summary>In a table its own filter counts, elsewhere that of the sheet.</summary>
    public bool IsFiltered => IsWorksheet && (CurrentTable is { } t ? t.Filter is not null : _sheet.FilterArea is not null);

    public bool IsFrozen => IsWorksheet && (_sheet.FrozenRows > 0 || _sheet.FrozenCols > 0);

    public bool HasGridLines => IsWorksheet && _sheet.ShowGridLines;

    public bool IsPainting => _painting is not null;

    public string FormatName => Loc.Get("Format_" + FormatEdit.Read(Look.Format).Kind);

    private static readonly double[] Sizes = [8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72, 96];

    public static IReadOnlyList<string> SizeChoices { get; } = [.. Sizes.Select(s => s.ToString(CultureInfo.InvariantCulture))];

    internal static double NextSize(double now, int by) => by > 0 ? Sizes.FirstOrDefault(s => s > now, Math.Min(400, now + 10)) : Sizes.LastOrDefault(s => s < now, Math.Max(1, now - 1));

    public string FontName
    {
        get => Look.FontName;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value != Look.FontName)
            {
                Style(new StyleChange { FontName = value });
            }
        }
    }

    public string FontSize
    {
        get => Look.FontSize.ToString("0.##", Book.Culture);
        set
        {
            if (double.TryParse(value?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var size) && size is >= 1 and <= 409 && Math.Abs(size - Look.FontSize) > 0.001)
            {
                Style(new StyleChange { FontSize = Math.Round(size * 2) / 2 });
            }
            else
            {
                Raise();
            }
        }
    }

    public void Style(StyleChange change)
    {
        if (StyleLetters(change))
        {
            return;
        }
        Do(() => Editor.SetStyle(Sheet, Place.Areas, change));
        // A button that was pressed in vain must not stay pressed.
        ReadLook();
    }

    private void ChangeDecimals(int by)
    {
        var (row, col) = (Place.Active.Row, Place.Active.Col);
        Style(new StyleChange { Format = FormatEdit.ChangeDecimals(Look.Format, by, Editor.Shown(Sheet, row, col), Book.Culture) });
    }

    private async Task MergeAsync()
    {
        var a = Place.Area;
        if (IsMerged && (_sheet.MergeAt(Place.Active.Row, Place.Active.Col) == a || a.Count <= 1))
        {
            Do(() => Editor.Unmerge(Sheet, a));
            ReadLook();
            return;
        }
        if (a.IsSingle)
        {
            Shell.ShowToast(Loc.Get("Merge_SelectMore"));
            ReadLook();
            return;
        }
        if (FinishTyping() && Sheet.Cells.In(a).Count(c => !c.Cell.IsBlank) > 1 && await Shell.AskAsync(Loc.Get("Merge_Title"), Loc.Get("Merge_Text"), [Loc.Get("Merge_Go")]) != 0)
        {
            ReadLook();
            return;
        }
        Do(() => Editor.Merge(Sheet, a, center: true));
        ReadLook();
    }

    // ---- Copying ----

    public Area? CopiedArea => _copied?.Area ?? _painting?.Area;

    public Sheet? CopiedSheet => (_copied ?? _painting)?.Sheet;

    private void Copy(bool cut)
    {
        if (ChosenPicture is { } picture)
        {
            Do(() => CopyPicture(picture, cut), here: true);
            return;
        }
        Do(() =>
        {
            if (Place.Areas.Count > 1)
            {
                Shell.ShowToast(Loc.Get("Copy_OneArea"));
                return;
            }
            var clip = cut ? Editor.Cut(Sheet, Place.Area) : Editor.Copy(Sheet, Place.Area);
            var html = Editor.CopyHtml(Sheet, Place.Area) is { } table ? Common.Files.ClipboardHtml.Write(table, Files.HtmlTable.Namespaces) : null;
            var text = Editor.CopyText(Sheet, Place.Area);
            // The clipboard is the window's.
            OnScreen(() =>
            {
                if (!Shell.Host.Clipboard.Set(text, html))
                {
                    Shell.ShowToast(Loc.Get("Copy_Held"));
                    return;
                }
                _painting = null;
                _copied = _shared = clip;
                _sharedNumber = Shell.Host.Clipboard.Number;
                PlaceChanged?.Invoke();
            });
        });
    }

    /// <summary>The frame around copied cells goes.</summary>
    public void ForgetCopy()
    {
        if (_copied is null && _painting is null)
        {
            return;
        }
        // What was copied can still be pasted (it is kept as it was); cut cells may have changed since.
        if (_copied is { IsCut: true } && _shared == _copied)
        {
            _shared = null;
        }
        _copied = _painting = null;
        PlaceChanged?.Invoke();
        Raise(nameof(IsPainting));
    }

    /// <summary>What is on the clipboard are cells copied in this program: only those can be pasted in every way.</summary>
    public bool CanPasteWith => _shared is { IsCut: false } && _sharedNumber == Shell.Host.Clipboard.Number;

    /// <summary>Where the copied cells are from.</summary>
    public string CopiedText => _shared is not { } clip ? "" : (clip.Sheet == Sheet ? "" : Printer.SheetPrefix(new SheetSpec(clip.Sheet.Name))) + A1.Range(clip.Area);

    /// <summary>Pastes what is on the clipboard into the selected cells.</summary>
    public void PasteWith(PasteHow how)
    {
        var what = how.What;
        if (what == PasteWhat.All && how == new PasteHow())
        {
            var isObject = false;
            if (!Do(() => isObject = PasteChart() || PasteShape(), here: true) || isObject)
            {
                return;
            }
        }
        var clipboard = Shell.Host.Clipboard;
        if (_shared is { } clip && _sharedNumber == clipboard.Number)
        {
            if (clip.Sheet.Book != Book && clip.Sheet.Book.IsHeld)
            {
                // Another window is still changing the workbook the cells are from.
                Shell.ShowToast(Loc.Get("Paste_SourceBusy"));
                return;
            }
            _keepCopy = !clip.IsCut;
            try
            {
                Do(() =>
                {
                    if (clip.IsCut && clip.Sheet.Book != Book)
                    {
                        // Between two workbooks cells are copied; the original stays until the user clears it.
                        Shell.ShowToast(Loc.Get("Paste_CutElsewhere"));
                    }
                    var target = Editor.Paste(how.Linked ? clip : clip.For(Book), Sheet, Place.Area, how);
                    OnScreen(() =>
                    {
                        if (clip.IsCut)
                        {
                            ForgetCopy();
                            _shared = null;
                        }
                        ChoosePicture(null);
                        Place.Select(target);
                    });
                }, cells: clip.Area.Count);
            }
            finally
            {
                _keepCopy = false;
            }
            return;
        }
        if (!FinishTyping())
        {
            return;
        }
        if (how.Sum != PasteSum.None || how.Linked || how.SkipBlanks || what is not (PasteWhat.All or PasteWhat.Values or PasteWhat.Formulas or PasteWhat.Formats))
        {
            Shell.ShowToast(Loc.Get("Paste_OnlyCells"));
            return;
        }
        var text = clipboard.GetText();
        if (what == PasteWhat.Formats && text is { Length: > 0 })
        {
            Shell.ShowToast(Loc.Get("Paste_NoFormats"));
            return;
        }
        var html = what == PasteWhat.All ? clipboard.GetHtml() : null;
        if (html is not null || text is { Length: > 0 })
        {
            var isThere = false;
            if (!Do(() =>
            {
                if (PasteForeign(html, text) is { } pasted)
                {
                    isThere = true;
                    OnScreen(() =>
                    {
                        ChoosePicture(null);
                        Place.Select(pasted);
                    });
                }
            }, cells: Math.Max(html?.Length ?? 0, text?.Length ?? 0) / 10) || isThere)
            {
                return;
            }
        }
        if (what == PasteWhat.All && clipboard.GetPicture() is { } picture)
        {
            Do(() => AddPicture(picture), here: true);
            return;
        }
        Shell.ShowToast(Loc.Get("Paste_Nothing"));
    }

    /// <summary>The selected cells were dragged to another place, or copied there; the clipboard has no part in it.</summary>
    public async Task MoveCellsAsync(Area from, Area to, bool copy)
    {
        if (from == to || !IsWorksheet || !FinishTyping())
        {
            return;
        }
        // Cells that go away themselves are in nobody's way.
        var used = to.Intersect(Sheet.UsedArea);
        if (used is { } u && Sheet.Cells.In(u).Any(c => !c.Cell.IsBlank && (copy || !from.Contains(c.Row, c.Col))) && await Shell.AskAsync(Loc.Get("Move_Title"), Loc.F("Move_Text", A1.Range(to)), [Loc.Get("Move_Go")]) != 0)
        {
            return;
        }
        if (Do(() => Editor.Paste(copy ? Editor.Copy(Sheet, from) : Editor.Cut(Sheet, from), Sheet, to)))
        {
            ChoosePicture(null);
            Place.Select(to);
            Shell.ShowToast(Loc.F(copy ? "Move_Copied" : "Move_Done", A1.Range(from), A1.Range(to)));
        }
    }

    private void PaintFormat()
    {
        if (_painting is not null)
        {
            ForgetCopy();
            return;
        }
        Do(() =>
        {
            var clip = Editor.Copy(Sheet, Place.Area);
            OnScreen(() =>
            {
                _copied = null;
                _painting = clip;
                PlaceChanged?.Invoke();
                Raise(nameof(IsPainting));
                Shell.ShowToast(Loc.Get("Paint_Hint"));
            });
        });
    }

    /// <summary>The user has finished selecting with the mouse: a format picked up before is applied.</summary>
    public void SelectionMade()
    {
        if (_painting is not { } clip)
        {
            return;
        }
        _painting = null;
        Do(() => Editor.Paste(clip, Sheet, Place.Area, PasteWhat.Formats));
        PlaceChanged?.Invoke();
        ReadLook();
    }

    // ---- Rows and columns ----

    /// <summary>The selection for work on whole rows or columns.</summary>
    private Area Lines => Place.Area;

    public void SetWidth((int From, int To) cols, double width) => Do(() => Editor.SetWidth(Sheet, cols.From, cols.To, width));

    public void SetHeight((int From, int To) rows, double height) => Do(() => Editor.SetHeight(Sheet, rows.From, rows.To, height));

    public void AutoWidth((int From, int To) cols)
    {
        var metrics = SheetView.Grid.Metrics;
        Do(() =>
        {
            var used = Sheet.UsedArea;
            Editor.FitWidth(Sheet, cols.From, cols.To, c => metrics.BestWidth(c, 0, used.Row2));
        });
    }

    public void AutoHeight((int From, int To) rows) => Do(() => Editor.SetHeight(Sheet, rows.From, Math.Min(rows.To, Math.Max(rows.From, Sheet.UsedArea.Row2)), null));

    private void AutoSize(string what)
    {
        if (what == "rows")
        {
            AutoHeight((Lines.Row1, Lines.Row2));
        }
        else
        {
            AutoWidth((Lines.Col1, Lines.Col2));
        }
    }

    private void HideOrShow(string what) => Do(() =>
    {
        var a = Lines;
        switch (what)
        {
            case "hideRows": Editor.HideRows(Sheet, a.Row1, a.Row2, true); break;
            case "hideCols": Editor.HideCols(Sheet, a.Col1, a.Col2, true); break;
            // Hidden rows between two neighbours, also when only one of them is selected.
            case "showRows": Editor.HideRows(Sheet, Math.Max(0, a.Row1 - (a.Rows == 1 ? 1 : 0)), Math.Min(A1.MaxRows - 1, a.Row2 + (a.Rows == 1 ? 1 : 0)), false); ShowAround(rows: true, a); break;
            case "showCols": Editor.HideCols(Sheet, Math.Max(0, a.Col1 - (a.Cols == 1 ? 1 : 0)), Math.Min(A1.MaxCols - 1, a.Col2 + (a.Cols == 1 ? 1 : 0)), false); ShowAround(rows: false, a); break;
        }
    });

    /// <summary>A single row was selected: the whole hidden block beside it is shown, not just its first row.</summary>
    private void ShowAround(bool rows, Area a)
    {
        if (rows ? a.Rows > 1 : a.Cols > 1)
        {
            return;
        }
        bool Hidden(int i) => i >= 0 && i < (rows ? A1.MaxRows : A1.MaxCols) && (rows ? Sheet.Cells.Props(i).Hidden : Sheet.ColumnAt(i)?.Hidden == true);
        foreach (var by in (int[])[-1, 1])
        {
            var first = (rows ? a.Row1 : a.Col1) + (2 * by);
            var last = first;
            while (Hidden(last))
            {
                last += by;
            }
            if (last == first)
            {
                continue;
            }
            var (from, to) = by > 0 ? (first, last - 1) : (last + 1, first);
            if (rows)
            {
                Editor.HideRows(Sheet, from, to, false);
            }
            else
            {
                Editor.HideCols(Sheet, from, to, false);
            }
        }
    }

    // ---- Filling, sums ----

    public void FillTo(Area target, bool copyOnly)
    {
        if (Do(() => Editor.Fill(Sheet, Place.Area, target, copyOnly), cells: target.Count))
        {
            Place.Select(target);
        }
    }

    private void FillInside(bool down) => Do(() =>
    {
        var a = Place.Area;
        if (down ? a.Rows == 1 : a.Cols == 1)
        {
            // One row: it takes over what is above it.
            if (down ? a.Row1 == 0 : a.Col1 == 0)
            {
                return;
            }
            var above = a.Row1 - 1;
            while (down && above > 0 && Sheet.Cells.Props(above).Hidden && Sheet.IsFilteredRow(above))
            {
                // What is meant is what is to be seen above it.
                above--;
            }
            a = down ? a with { Row1 = above } : a with { Col1 = a.Col1 - 1 };
        }
        Editor.Fill(Sheet, down ? a with { Row2 = a.Row1 } : a with { Col2 = a.Col1 }, a, copyOnly: true);
    });

    /// <summary>What the first rows (or columns) of the selection have goes on in the others: 1, 2 is followed by 3. As with the handle at the corner of the selection.</summary>
    private void GoOn(bool down, FillHow how)
    {
        var (a, used) = (Place.Area, Sheet.UsedArea);
        // Of whole columns or rows only as much as is used: a million numbers are not what is meant.
        a = a.IsWholeCols ? a with { Row2 = used.Row2, Col2 = Math.Min(a.Col2, Math.Max(a.Col1, used.Col2)) } : a.IsWholeRows ? a with { Col2 = used.Col2 } : a;
        var filled = 0;
        while (filled < (down ? a.Rows : a.Cols) && Book.Calculator.ValuesIn(Sheet, down ? a with { Row1 = a.Row1 + filled, Row2 = a.Row1 + filled } : a with { Col1 = a.Col1 + filled, Col2 = a.Col1 + filled }).Any())
        {
            filled++;
        }
        if (filled == 0 || filled == (down ? a.Rows : a.Cols))
        {
            Shell.ShowToast(Loc.Get(down ? "GoOn_DownHow" : "GoOn_RightHow"));
            return;
        }
        Do(() => Editor.Fill(Sheet, down ? a with { Row2 = a.Row1 + filled - 1 } : a with { Col2 = a.Col1 + filled - 1 }, a, how));
    }

    private void Sum(string function)
    {
        var typing = SheetView.Grid.Editor;
        var name = FunctionTable.Find(function, false)!;
        var shown = Editor.Syntax.Hungarian ? name.Hungarian : name.Name;
        if (typing.Session is not null)
        {
            typing.InsertFunction(shown);
            return;
        }
        var a = Place.Area;
        if (a.Count == 1 || IsMerged && _sheet.MergeAt(Place.Active.Row, Place.Active.Col) == a)
        {
            typing.Begin(Editor.SumFormula(Sheet, Place.Active.Row, Place.Active.Col, function) ?? $"={shown}(", enterMode: true);
            return;
        }
        a = a.IsWholeCols || a.IsWholeRows ? a.Intersect(Sheet.UsedArea) ?? a with { Row2 = a.Row1, Col2 = a.Col1 } : a;
        bool Empty(Area x) => !Book.Calculator.ValuesIn(Sheet, x).Any();
        // Under the numbers, or beside them when a single row is selected.
        var sideways = a.Rows == 1;
        var inside = sideways ? a with { Col1 = a.Col2 } : a with { Row1 = a.Row2 };
        Area numbers, results;
        if (Empty(inside) && a.Count > inside.Count)
        {
            (numbers, results) = (sideways ? a with { Col2 = a.Col2 - 1 } : a with { Row2 = a.Row2 - 1 }, inside);
        }
        else
        {
            (numbers, results) = (a, sideways ? inside.Move(0, 1) : inside.Move(1, 0));
            if (results.Row2 >= A1.MaxRows || results.Col2 >= A1.MaxCols || !Empty(results))
            {
                Shell.ShowToast(Loc.Get("Sum_NoRoom"));
                return;
            }
        }
        Do(() =>
        {
            Book.History.Run("undo.type", () =>
            {
                for (var i = 0; i < (sideways ? 1 : a.Cols); i++)
                {
                    var from = sideways ? numbers : numbers with { Col1 = numbers.Col1 + i, Col2 = numbers.Col1 + i };
                    if (!Empty(from))
                    {
                        Editor.SetInput(Sheet, results.Row1, results.Col1 + i, $"={shown}({A1.Range(from)})", accept: true);
                    }
                }
            }, new Editor.Place(Sheet, results));
            OnScreen(() => Place.Select(results));
        });
    }

    // ---- Order and filter ----

    /// <summary>The list around the active cell; when some of its columns are selected, asks which is meant.</summary>
    private async Task SortAsync(bool down)
    {
        if (!FinishTyping())
        {
            return;
        }
        var a = Place.Area;
        var region = Editor.ListRegion(Sheet, a);
        if (a.Count > 1 && !a.IsWholeCols && !IsMerged)
        {
            if (region.Contains(a) && region.Cols > a.Cols)
            {
                switch (await Shell.AskAsync(Loc.Get("Sort_Title"), Loc.Get("Sort_Text"), [Loc.F("Sort_Whole", A1.Range(region)), Loc.F("Sort_Only", A1.Range(a))]))
                {
                    case 0: break;
                    case 1: region = a; break;
                    default: return;
                }
            }
            else
            {
                region = a;
            }
        }
        if (region.Rows < 2)
        {
            Shell.ShowToast(Loc.Get("Sort_Nothing"));
            return;
        }
        Do(() =>
        {
            var header = Editor.LooksLikeHeader(Sheet, region);
            var column = Math.Clamp(Place.Active.Col, region.Col1, region.Col2);
            Editor.Sort(Sheet, region, [new SortKey(column - region.Col1, down)], header);
            Shell.ShowToast(Loc.F(header ? "Sort_DoneHeader" : "Sort_Done", A1.Range(region), A1.Col(column)));
        });
    }

    private void ShowAll() => Do(() => Editor.ShowAll(Sheet));

    public void ShowFilter(int row, int col)
    {
        if (Editor.FilterAt(Sheet, row, col) is not null && FinishTyping())
        {
            Open(new FilterPanel(this, row, col));
        }
    }

    // ---- Formulas ----

    private void OpenFunctions()
    {
        // The formula being typed stays open: the chosen function goes into it.
        var typing = _view?.Grid.Editor.Session is not null;
        if (typing)
        {
            Panel?.Closed();
            Panel = new FunctionsPanel(this);
        }
        else
        {
            Open(new FunctionsPanel(this));
        }
    }

    private async Task CompareAsync()
    {
        if (!FinishTyping())
        {
            return;
        }
        var (found, compared) = await Shell.WhileBusyAsync(Loc.Get("Compare_Busy"), () => (Book.Calculator.Compare(out var count), count));
        Open(new ComparePanel(this, found, compared));
    }

    // ---- View ----

    private void Freeze(string what)
    {
        var (row, col) = (Place.Active.Row, Place.Active.Col);
        var (rows, cols) = what switch { "row" => (1, 0), "col" => (0, 1), "here" => (row, col), _ => (0, 0) };
        if (what == "here" && rows == 0 && cols == 0)
        {
            Shell.ShowToast(Loc.Get("Freeze_Here"));
            return;
        }
        // Many frozen rows would leave no room for the rest.
        if (rows > 100 || cols > 50)
        {
            Shell.ShowToast(Loc.Get("Freeze_TooMany"));
            return;
        }
        Editor.Freeze(Sheet, rows, cols);
        Place.Top = Math.Max(rows, what is "none" ? 0 : Place.Top);
        Place.Left = Math.Max(cols, what is "none" ? 0 : Place.Left);
        ReadLook();
        ContentChanged?.Invoke();
    }

    // ---- Sheets ----

    public IReadOnlyList<Sheet> HiddenSheets => [.. Book.Sheets.Where(s => s.State == SheetState.Hidden)];

    private void ChangeSheet(string what) => Do(() =>
    {
        var visible = Book.Sheets.Where(s => s.State == SheetState.Visible).ToList();
        var i = visible.IndexOf(_sheet);
        switch (what)
        {
            case "rename":
                OnScreen(() => Open(new SheetPanel(this)));
                break;
            case "copy":
                var (copy, incomplete) = Editor.DuplicateSheet(_sheet);
                OnScreen(() =>
                {
                    Show(copy);
                    if (incomplete)
                    {
                        Shell.ShowToast(Loc.Get("Sheet_CopyIncomplete"));
                    }
                });
                break;
            case "delete":
                var name = _sheet.Name;
                Editor.DeleteSheet(_sheet);
                Shell.ShowToast(Loc.F("Sheet_Deleted", name));
                break;
            case "hide":
                Editor.SetSheetHidden(_sheet, true);
                break;
            case "left" when i > 0:
                Editor.MoveSheet(_sheet, Book.Sheets.IndexOf(visible[i - 1]));
                break;
            case "right" when i >= 0 && i < visible.Count - 1:
                Editor.MoveSheet(_sheet, Book.Sheets.IndexOf(visible[i + 1]));
                break;
        }
    });

    public void Unhide(Sheet sheet)
    {
        if (Do(() => Editor.SetSheetHidden(sheet, false)))
        {
            Show(sheet);
        }
    }
}
