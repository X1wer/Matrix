// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Localization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.UI.Panels;

/// <summary>Says in words what a step of a recording does, and where.</summary>
public static class StepText
{
    private const int MostLetters = 120;
    private const int MostItems = 5;

    /// <summary>"3 steps, on the sheet in front".</summary>
    public static string About(Recording r) => Loc.F("Record_About", r.Steps.Count, Loc.Get("PlayWhere_" + r.Where));

    /// <summary>What the step does.</summary>
    public static string What(MacroStep step) => step switch
    {
        TypeStep { Text.Length: 0 } => Loc.Get("Menu_ClearContents"),
        TypeStep s => Loc.F("Step_Type", Short(s.Text)),
        ChooseStep s => Loc.F("Step_Choose", Short(s.Text)),
        ClearStep s => Loc.Get(s is { Contents: true, Formats: true } ? "Menu_ClearAll" : s.Contents ? "Menu_ClearContents" : "Menu_ClearFormats"),
        FormatStep s => Loc.F("Step_Format", List(Changes(s.Change), 12)),
        BorderStep s => Loc.F("Step_Border", Low(Loc.Get("Border_" + s.Kind))),
        WidthStep s => s.Width is { } w ? Loc.F("Step_Width", Number(w)) : Loc.Get("Step_WidthUsual"),
        FitWidthStep => Loc.Get("Menu_AutoWidth"),
        HeightStep s => s.Height is { } h ? Loc.F("Step_Height", Number(h)) : Loc.Get("Menu_AutoHeight"),
        HideStep s => Loc.Get((s.Rows, s.Hidden) switch { (true, true) => "Step_HideRows", (false, true) => "Step_HideCols", (true, false) => "Menu_ShowRows", _ => "Menu_ShowCols" }),
        MergeStep s => s.Merge ? Loc.Get(s.Center ? "Step_MergeCenter" : "Step_Merge") : Name("undo.unmerge"),
        FreezeStep { Rows: 0, Cols: 0 } => Loc.Get("Step_FreezeNone"),
        FreezeStep s => Loc.F(s.Cols == 0 ? "Step_FreezeRows" : s.Rows == 0 ? "Step_FreezeCols" : "Step_FreezeBoth", s.Rows, s.Cols),
        GridLinesStep s => Loc.Get(s.Shown ? "Step_GridLines" : "Step_NoGridLines"),
        NameStep s => Loc.F("Step_Name", s.Name),
        DeleteNameStep s => Loc.F("Step_DeleteName", s.Name),
        PasteStep s => Loc.F(s.Cut ? "Step_Move" : "Step_Copy", Cells(s.FromOn, s.From, s.On)) + (s.What == PasteWhat.All ? "" : " – " + Low(Loc.Get("Paste_" + s.What))) + (s.Turned ? " – " + Low(Loc.Get("Paste_Turned")) : ""),
        FillStep s => Loc.F(s.CopyOnly ? "Step_FillCopy" : "Step_Fill", A1.Range(s.From)),
        ReplaceStep s => Loc.F("Step_Replace", Short(s.Find.Text, 60), Short(s.With, 60)),
        LinkStep s => Loc.F("Step_Link", Short(s.Address ?? s.Target ?? "")),
        DeleteLinksStep => Name("undo.deleteLink"),
        NoteStep s => Loc.F("Step_Note", Short(s.Text)),
        DeleteNotesStep => Name("undo.deleteNote"),
        CheckStep s => Loc.F("Step_Check", CheckText.Of(s.Check)),
        DeleteCheckStep => Name("undo.checkDelete"),
        RuleStep s => Loc.F(s.Was is null ? "Step_Rule" : "Step_RuleChange", RuleText.Of(s.Rule)),
        DeleteRuleStep => Loc.Get("Step_RuleDelete"),
        MoveRuleStep s => Loc.Get(s.By < 0 ? "Step_RuleUp" : "Step_RuleDown"),
        InsertLinesStep s => Name((s.Rows, s.Insert) switch { (true, true) => "undo.insertRows", (true, false) => "undo.deleteRows", (false, true) => "undo.insertCols", _ => "undo.deleteCols" }),
        InsertCellsStep s => Loc.Get((s.Insert, s.Vertical) switch { (true, true) => "Menu_CellsDown", (true, false) => "Menu_CellsRight", (false, true) => "Menu_CellsUp", _ => "Menu_CellsLeft" }),
        GroupStep s => Name(s.Group ? "undo.group" : "undo.ungroup"),
        FoldStep s => Name(s.Fold ? "undo.fold" : "undo.unfold"),
        FoldLevelStep s => s.Level == 0 ? Loc.Get("Group_UnfoldAll") : s.Level == 1 ? Loc.Get("Group_FoldAll") : Loc.F("Step_FoldLevel", s.Level),
        PageStep => Name("undo.page"),
        AddSheetStep s => Loc.F("Step_AddSheet", s.Name ?? s.Made),
        RenameSheetStep s => Loc.F("Step_RenameSheet", s.Name),
        DeleteSheetStep => Name("undo.deleteSheet"),
        MoveSheetStep s => Loc.F(s.By < 0 ? "Step_SheetLeft" : "Step_SheetRight", Math.Abs(s.By)),
        HideSheetStep s => Name(s.Hidden ? "undo.hideSheet" : "undo.showSheet"),
        CopySheetStep s => Loc.F("Step_CopySheet", s.Made),
        TabColorStep s => s.Color is { } c ? Loc.F("Step_TabColor", Swatches.Nearest(c)) : Loc.Get("Step_NoTabColor"),
        SortStep s => Loc.F("Step_Sort", List(s.By.Select(b => Loc.F(b.Descending ? "Step_SortDown" : "Step_SortUp", Column(b.Column, s))))),
        FilterButtonsStep s => Loc.Get(s.Shown ? "Step_FilterOn" : "Step_FilterOff"),
        FilterStep s => s.Choice is { } choice ? Loc.F("Step_Filter", Column(s.Column, s), Filter(choice)) : Loc.F("Step_FilterClear", Column(s.Column, s)),
        ShowAllStep => Loc.Get("Tool_ShowAll"),
        RefilterStep => Loc.Get("Tool_Refilter"),
        SplitStep => Name("undo.split"),
        RemoveRepeatsStep s => Loc.F("Step_Repeats", List(s.Columns.Select(c => Column(c, s)))),
        CopyUniqueStep s => Loc.F("Step_RepeatsCopy", s.Name),
        SubtotalsStep s => Loc.F("Step_Subtotals", Column(s.GroupBy, s), Loc.Get("Total_" + s.Kind), List(s.Columns.Select(c => Column(c, s)))),
        RemoveSubtotalsStep => Loc.Get("Subtotal_Remove"),
        SummaryStep s => Loc.F("Step_Summary", Column(s.GroupBy, s), Loc.Get("Total_" + s.Kind) + (s.Values is { } v ? ": " + Column(v, s) : "")),
        QueryStep s => Loc.F("Step_Query", Short(s.Title)),
        TableStep => Name("undo.table"),
        PlainTableStep => Loc.Get("Step_TablePlain"),
        RenameTableStep s => Loc.F("Step_TableName", s.Name),
        DressTableStep => Name("undo.tableStyle"),
        TotalsRowStep s => Loc.Get(s.Shown ? "Step_TotalsOn" : "Step_TotalsOff"),
        TotalStep s => Loc.F("Step_Total", Column(s.Column, s), Loc.Get("Total_" + s.Kind)),
        TableRowsStep s => Loc.Get(s.Insert ? "Step_TableInsert" : "Step_TableDelete"),
        ResizeTableStep s => Loc.F("Step_TableSize", A1.Range(s.At[1])),
        PivotStep s => Loc.F("Step_Pivot", Pivot(s.Spec, s)),
        ChangePivotStep s => Loc.F("Step_PivotChange", Pivot(s.Spec, s)),
        RefreshPivotsStep => Name("undo.pivotRefresh"),
        FoldPivotStep s => s.Item is { } item ? Loc.F(s.Folded ? "Step_PivotFold" : "Step_PivotUnfold", Short(item, 40)) : Loc.F(s.Folded ? "Step_PivotFoldAll" : "Step_PivotUnfoldAll", Short(s.Field, 40)),
        DeletePivotStep => Name("undo.pivotDelete"),
        AddSlicerStep s => Loc.F(s.Timeline ? "Step_AddTimeline" : "Step_AddSlicer", Short(s.Column, 40)),
        SliceStep s => s.Items is { } items ? Loc.F("Step_Slice", Short(s.Name, 40), Short(string.Join(", ", items.Select(i => i.Length == 0 ? Loc.Get("Slicer_Blank") : i)), 60)) : Loc.F("Step_SliceAll", Short(s.Name, 40)),
        SliceDaysStep s => s.From is { } from && s.To is { } to ? Loc.F("Step_Slice", Short(s.Name, 40), Slicers.SlicerPicture.Say((from, to), System.Globalization.CultureInfo.CurrentCulture)) : Loc.F("Step_SliceAll", Short(s.Name, 40)),
        SlicerLookStep s => Loc.F("Step_SlicerLook", Short(s.Name, 40)),
        ConnectSlicerStep s => Loc.F("Step_ConnectSlicer", Short(s.Name, 40), Short(string.Join(", ", s.Pivots), 60)),
        PlainPivotStep => Loc.Get("Step_PivotPlain"),
        ChartStep s => Loc.F("Step_Chart", Low(Loc.Get("ChartForm_" + s.Form.Key)), Cells(s.Cells.On, s.Cells.Frame, s.On)),
        ChartFormStep s => Loc.F("Step_ChartForm", Low(Loc.Get("ChartForm_" + s.Form.Key))),
        ChartDataStep s => Loc.F("Step_ChartData", Cells(s.Cells.On, s.Cells.Frame, s.On)),
        ChartTitleStep s => Loc.F("Step_ChartTitle", Text(s.Title)),
        ChartAxisTitleStep s => Loc.F("Step_ChartAxisTitle", Text(s.Title)),
        ChartLimitsStep s => Loc.F("Step_ChartLimits", s.Min is { } min ? Number(min) : "–", s.Max is { } max ? Number(max) : "–"),
        ChartLegendStep s => Loc.F("Step_ChartLegend", Low(Loc.Get(s.Side is { } side ? "ChartSide_" + side : "Chart_LegendNone"))),
        ChartLabelsStep s => Loc.Get(s.Shown ? "Step_ChartLabels" : "Step_NoChartLabels"),
        ChartColorStep s => Loc.F("Step_ChartColor", s.Color is { } c ? Swatches.Nearest(c) : Low(Loc.Get("Color_Automatic"))),
        PlaceObjectStep s => Loc.Get(s.Sized ? "Step_SizeObject" : "Step_MoveObject"),
        DescribeObjectStep s => Loc.F("Step_DescribeObject", Text(s.Text)),
        DeleteObjectStep => Loc.Get("Step_DeleteObject"),
        SkippedStep s => Loc.F("Step_Skipped", Loc.Get(s.What)),
        _ => step.GetType().Name,
    };

    /// <summary>The cells, the sheet if it is not the usual one, and whether the step goes along with a list.</summary>
    /// <param name="recording">The recording it belongs to.</param>
    /// <param name="step">The step.</param>
    /// <param name="book">The workbook: a sheet is said by the name it has now.</param>
    public static string Where(Recording recording, MacroStep step, Workbook book)
    {
        var parts = new List<string>();
        switch (step)
        {
            case SkippedStep:
                return Loc.Get("Step_SkippedHint");
            case ObjectStep o:
                parts.Add(o.Name);
                break;
            case ReplaceStep { At.Count: 0, Find.AllSheets: true }:
                return Loc.Get("Step_AllSheets");
            case ReplaceStep { At.Count: 0 } or GridLinesStep or FreezeStep or FoldLevelStep or ShowAllStep or RefilterStep or PageStep or RefreshPivotsStep { At.Count: 0 }:
                parts.Add(Loc.Get("Rules_WholeSheet"));
                break;
            case TableRowsStep:
                parts.Add(RuleText.Where([step.At[1]]));
                break;
            case AddSheetStep or RenameSheetStep or DeleteSheetStep or MoveSheetStep or HideSheetStep or CopySheetStep or TabColorStep or ChartStep or DeleteNameStep:
                break;
            default:
                parts.Add(RuleText.Where(step.At.Take(MostItems)) + (step.At.Count > MostItems ? "…" : ""));
                break;
        }
        var ofSheet = parts.Count == 0 && step is not (ChartStep or DeleteNameStep or AddSheetStep);
        if (ofSheet || !string.Equals(step.On, recording.Home, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(Loc.F("Step_OnSheet", recording.FindSheet(book, step.On)?.Name ?? step.On));
        }
        if (step.Follows)
        {
            parts.Add(Loc.Get("Step_Follows"));
        }
        return string.Join(" · ", parts);
    }

    // ---- Parts of the sentences ----

    /// <summary>The name of a step of the history as the beginning of a sentence.</summary>
    private static string Name(string key) => Loc.Get(key) is { Length: > 0 } s ? char.ToUpper(s[0], Loc.Instance.Texts.Culture) + s[1..] : key;

    /// <summary>A text that begins a sentence somewhere else, within one.</summary>
    private static string Low(string s) => s.Length == 0 ? s : char.ToLower(s[0], Loc.Instance.Texts.Culture) + s[1..];

    /// <summary>In one line, and not longer than can be overlooked.</summary>
    private static string Short(string text, int most = MostLetters)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= most ? text : string.Concat(text.AsSpan(0, char.IsHighSurrogate(text[most - 1]) ? most - 1 : most), "…");
    }

    private static string Text(string text) => text.Trim().Length == 0 ? Loc.Get("Step_NoText") : Short(text);

    private static string Number(double v) => v.ToString("0.##", Loc.Instance.Texts.Culture);

    private static string List(IEnumerable<string> items, int most = MostItems)
    {
        var all = items.Take(most + 1).ToList();
        return all.Count > most ? string.Join(", ", all.Take(most)) + "…" : string.Join(", ", all);
    }

    private static string Cells(string on, Area area, string here) => (string.Equals(on, here, StringComparison.OrdinalIgnoreCase) ? "" : Printer.SheetPrefix(new SheetSpec(on))) + A1.Range(area);

    private static string Column(ColumnRef c, MacroStep step) => c.Name is { Length: > 0 } name ? Short(name, 40) : Loc.F("Rules_WholeCol", A1.Col(Math.Min(A1.MaxCols - 1, step.At[0].Col1 + c.At)));

    private static IEnumerable<string> Changes(StyleChange c)
    {
        if (c.Format is { } format)
        {
            yield return Loc.F("Step_NumberFormat", Low(Loc.Get("Format_" + FormatEdit.Read(format).Kind)));
        }
        if (c.FontName is { } font)
        {
            yield return font;
        }
        if (c.FontSize is { } size)
        {
            yield return Loc.F("Step_FontSize", Number(size));
        }
        foreach (var (value, yes, no) in new[]
        {
            (c.Bold, "Step_Bold", "Step_NotBold"), (c.Italic, "Step_Italic", "Step_NotItalic"), (c.Underline is { } u ? u != Underline.None : null, "Step_Underlined", "Step_NotUnderlined"),
            (c.Strike, "Step_Struck", "Step_NotStruck"), (c.Wrap, "Step_Wrapped", "Step_NotWrapped"), (c.Locked, "Step_Locked", "Step_NotLocked"),
        })
        {
            if (value is { } on)
            {
                yield return Loc.Get(on ? yes : no);
            }
        }
        if (c.Color is { } ink)
        {
            yield return ink < 0 ? Low(Loc.Get("Color_Automatic")) : Loc.F("Step_Ink", Swatches.Nearest(new Rgb(ink)));
        }
        if (c.Fill is { } fill)
        {
            yield return fill < 0 ? Loc.Get("Step_NoFill") : Loc.F("Step_Fills", Swatches.Nearest(new Rgb(fill)));
        }
        if (c.Left is not null || c.Right is not null || c.Top is not null || c.Bottom is not null)
        {
            yield return Loc.Get("undo.border");
        }
        if (c.HAlign is { } across)
        {
            yield return Loc.Get(across switch { HAlign.General => "Step_AlignUsual", HAlign.Left => "Step_AlignLeft", HAlign.Center or HAlign.CenterAcross => "Step_AlignCenter", HAlign.Right => "Step_AlignRight", _ => "Step_AlignOther" });
        }
        if (c.VAlign is { } down)
        {
            yield return Loc.Get(down switch { VAlign.Top => "Step_AlignTop", VAlign.Center => "Step_AlignMiddle", VAlign.Bottom => "Step_AlignBottom", _ => "Step_AlignOther" });
        }
        if (c.Indent is { } indent)
        {
            yield return Loc.F("Step_Indent", indent);
        }
        if (c.Rotation is { } turn)
        {
            yield return Loc.Get(turn == 0 ? "Step_NotTurned" : "Step_Turned");
        }
        if (c is { QuotePrefix: not null } && c == new StyleChange { QuotePrefix = c.QuotePrefix })
        {
            yield return Low(Loc.Get("Format_Text"));
        }
    }

    private static string Filter(FilterChoice choice)
    {
        if (choice.Values is { } values)
        {
            return List([.. values.Select(v => Short(v, 40)), .. choice.Blanks ? (string[])[Loc.Get("Filter_Blank")] : []]);
        }
        static string Rule(FilterRule r)
        {
            var (op, value) = (r.Operator, r.Value);
            // Texts to look for are kept with stars, the way files have them.
            if (op is "equal" or "notEqual" && value.Length > 1 && (value[0] == '*' || value[^1] == '*'))
            {
                (op, value) = (op == "notEqual" ? "lacks" : value[0] != '*' ? "begins" : value[^1] != '*' ? "ends" : "contains", value.Trim('*'));
            }
            return Loc.Get("Rule_" + op) + ": " + Short(value, 40);
        }
        return string.Join(Loc.Get(choice.And ? "Step_And" : "Step_Or"), choice.Rules.Select(Rule));
    }

    private static string Pivot(PivotSpec p, MacroStep step)
    {
        // The step stands where the list or the pivot table does; a column without a name is counted, as there is nothing better.
        static string Name(ColumnRef c) => c.Name is { Length: > 0 } n ? Short(n, 40) : Loc.F("Rules_WholeCol", c.At + 1);
        var by = List([.. p.Rows.Concat(p.Columns).Select(b => b.Unit is { } u ? Loc.F("Pivot_FilterUnit", Name(b.Column), Loc.Get("PivotUnit_" + u)) : Name(b.Column))]);
        var values = List([.. p.Values.Select(v => $"{Name(v.Column)} ({Loc.Get("PivotFn_" + v.Function)}{(v.Show == PivotShow.Plain ? "" : ", " + Loc.Get("PivotShow_" + v.Show))})")]);
        return string.Join(" – ", new[] { by, values }.Where(t => t.Length > 0));
    }
}
