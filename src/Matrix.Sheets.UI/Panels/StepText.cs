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

    /// <summary>The name of a kind of shape; those that are only known from files have none.</summary>
    private static string ShapeWord(string kind) => Loc.Has("Shape_" + kind) ? Low(Loc.Get("Shape_" + kind)) : Low(Loc.Get(Matrix.Sheets.Shapes.ShapeKinds.IsLine(kind) ? "Grid_Kind_Line" : "Grid_Kind_Shape"));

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
        CutWindowStep s => Loc.Get(s.Down > 0 ? s.Across > 0 ? "Step_CutBoth" : "Step_CutRows" : s.Across > 0 ? "Step_CutCols" : "Step_CutNone"),
        LookAtStep s => Loc.Get(s.Kind switch { ViewKind.Breaks => "Step_LookBreaks", ViewKind.Pages => "Step_LookPages", _ => "Step_LookNormal" }),
        MoveBreakStep s => s.Rows ? Loc.F("Step_MoveBreakRow", s.To + 1) : Loc.F("Step_MoveBreakCol", A1.Col(s.To)),
        GridLinesStep s => Loc.Get(s.Shown ? "Step_GridLines" : "Step_NoGridLines"),
        NameStep s => Loc.F("Step_Name", s.Name),
        DeleteNameStep s => Loc.F("Step_DeleteName", s.Name),
        NameFormulaStep { Old: null } s => Loc.F("Step_NameFormula", Short(s.Name, 60), Short(s.Text ?? "", 60)),
        NameFormulaStep s => string.Equals(s.Old, s.Name, StringComparison.OrdinalIgnoreCase) ? Loc.F("Step_NameChange", Short(s.Name, 60)) : Loc.F("Step_NameRename", Short(s.Old!, 60), Short(s.Name, 60)),
        GoalStep s => Loc.F("Step_Goal", s.Goal.ToString("G10", Loc.Instance.Texts.Culture), (string.Equals(s.ChangingOn, s.On, StringComparison.OrdinalIgnoreCase) ? "" : s.ChangingOn + ": ") + s.Changing),
        CaseStep s => Loc.F("Step_Case", Short(s.Name, 60), List(s.Cells.Select(c => c.At.ToString()))),
        DropCaseStep s => Loc.F("Step_DropCase", Short(s.Name, 60)),
        ShowCaseStep s => Loc.F(s.OverFormulas == true ? "Step_ShowCaseOver" : "Step_ShowCase", Short(s.Name, 60)),
        CaseResultsStep s => Loc.F("Step_CaseResults", s.Results.Count == 0 ? "–" : List(s.Results.Select(r => r.ToString()))),
        ReportCasesStep s => Loc.F("Step_ReportCases", s.Made),
        WhatIfTableStep s => s.Second is { } second ? Loc.F("Step_WhatIfTwo", s.First.At, second.At) : Loc.F("Step_WhatIf", s.First.At, s.First.Values.Count),
        ForecastStep s => Loc.F("Step_Forecast", s.Ahead, s.Made),
        PasteStep s => Paste(s),
        ExampleFillStep => Loc.Get("Flash_Title"),
        FillStep s => Loc.F(s.CopyOnly ? "Step_FillCopy" : "Step_Fill", A1.Range(s.From)) + (s.How is { } how ? " – " + Low(Loc.Get("FillHow_" + how)) : ""),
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
        PageBreakStep s => Loc.Get((s.Set, s.Rows) switch { (true, true) => "Break_Row", (true, _) => "Break_Col", _ => "Break_None" }),
        ClearBreaksStep => Loc.Get("Break_Clear"),
        AddSheetStep s => Loc.F("Step_AddSheet", s.Name ?? s.Made),
        GatherStep s => Loc.F("Step_Gather", s.From.Count, Loc.Get("GatherKind_" + s.Kind), s.Made),
        RenameSheetStep s => Loc.F("Step_RenameSheet", s.Name),
        DeleteSheetStep => Name("undo.deleteSheet"),
        MoveSheetStep s => Loc.F(s.By < 0 ? "Step_SheetLeft" : "Step_SheetRight", Math.Abs(s.By)),
        HideSheetStep s => Name(s.Hidden ? "undo.hideSheet" : "undo.showSheet"),
        CopySheetStep s => Loc.F("Step_CopySheet", s.Made),
        TabColorStep s => s.Color is { } c ? Loc.F("Step_TabColor", Swatches.Nearest(c)) : Loc.Get("Step_NoTabColor"),
        SortStep s => Loc.F("Step_Sort", List(s.By.Select(b => By(b, s)))),
        FilterButtonsStep s => Loc.Get(s.Shown ? "Step_FilterOn" : "Step_FilterOff"),
        FilterStep s => s.Choice is { } choice ? Loc.F("Step_Filter", Column(s.Column, s), Of(choice)) : Loc.F("Step_FilterClear", Column(s.Column, s)),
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
        GroupPivotStep s => Loc.F("Step_PivotGroup", Short(s.Name, 40), Short(string.Join(", ", s.Items), 60)),
        UngroupPivotStep s => Loc.F("Step_PivotUngroup", Short(s.Group ?? s.Column, 40)),
        RenamePivotGroupStep s => Loc.F("Step_PivotGroupName", Short(s.Group, 40), Short(s.Name, 40)),
        PivotFieldStep s => Loc.F("Step_PivotField", Short(s.Name, 40), Short(Editor.ShownPivotFormula(s.Formula, System.Globalization.CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "hu"), 60)),
        RemovePivotFieldStep s => Loc.F("Step_PivotFieldRemove", Short(s.Name, 40)),
        DeletePivotStep => Name("undo.pivotDelete"),
        PivotChartStep s => Loc.F("Step_PivotChart", Loc.Get("ChartForm_" + s.Form.Key)),
        ChartButtonsStep s => Loc.Get(s.Shown ? "Step_ChartButtonsOn" : "Step_ChartButtonsOff"),
        ChoosePivotStep s => s.Hidden is { Count: > 0 } hidden ? Loc.F("Step_PivotChoose", Short(s.Field, 40), Short(string.Join(", ", hidden), 60)) : Loc.F("Step_PivotChooseAll", Short(s.Field, 40)),
        AddSlicerStep s => Loc.F(s.Timeline ? "Step_AddTimeline" : "Step_AddSlicer", Short(s.Column, 40)),
        SliceStep s => s.Items is { } items ? Loc.F("Step_Slice", Short(s.Name, 40), Short(string.Join(", ", items.Select(i => i.Length == 0 ? Loc.Get("Slicer_Blank") : i)), 60)) : Loc.F("Step_SliceAll", Short(s.Name, 40)),
        SliceDaysStep s => s.From is { } from && s.To is { } to ? Loc.F("Step_Slice", Short(s.Name, 40), Slicers.SlicerPicture.Say((from, to), System.Globalization.CultureInfo.CurrentCulture)) : Loc.F("Step_SliceAll", Short(s.Name, 40)),
        SlicerLookStep s => Loc.F("Step_SlicerLook", Short(s.Name, 40)),
        ConnectSlicerStep s => Loc.F("Step_ConnectSlicer", Short(s.Name, 40), Short(string.Join(", ", s.Pivots), 60)),
        PlainPivotStep => Loc.Get("Step_PivotPlain"),
        ChartStep s => Loc.F("Step_Chart", Low(Loc.Get("ChartForm_" + s.Form.Key)), Cells(s.Cells.On, s.Cells.Frame, s.On)),
        ChartFormStep s => Loc.F("Step_ChartForm", Low(Loc.Get("ChartForm_" + s.Form.Key))),
        ChartErrorsStep s => s.Look is { } look ? Loc.F("Step_ChartErrors", Low(Loc.Get("Error_" + look.Kind))) : Loc.Get("Step_NoChartErrors"),
        ChartTableStep s => Loc.Get(s.Shown ? "Step_ChartTable" : "Step_NoChartTable"),
        ChartBoxStep => Loc.Get("Step_ChartBox"),
        ChartDataStep s => Loc.F("Step_ChartData", Cells(s.Cells.On, s.Cells.Frame, s.On)),
        ChartTitleStep s => Loc.F("Step_ChartTitle", Text(s.Title)),
        ChartAxisTitleStep s => Loc.F("Step_ChartAxisTitle", Text(s.Title)),
        ChartLimitsStep s => Loc.F("Step_ChartLimits", s.Min is { } min ? Number(min) : "–", s.Max is { } max ? Number(max) : "–"),
        ChartLegendStep s => Loc.F("Step_ChartLegend", Low(Loc.Get(s.Side is { } side ? "ChartSide_" + side : "Chart_LegendNone"))),
        ChartLabelsStep s => Loc.Get(s.Shown ? "Step_ChartLabels" : "Step_NoChartLabels"),
        ChartColorStep s => Loc.F("Step_ChartColor", s.Color is { } c ? Swatches.Nearest(c) : Low(Loc.Get("Color_Automatic"))),
        ChartSeriesStep s => Loc.F("Step_ChartSeries", Low(Loc.Get("ChartMark_" + s.Kind)), Loc.Get(s.Second ? "Step_OwnAxis" : "Step_SharedAxis")),
        ChartTrendStep s => s.Look is { } look ? Loc.F("Step_ChartTrend", Low(Loc.Get("Trend_" + look.Kind))) : Loc.Get("Step_NoChartTrend"),
        ChartBinsStep s => s.Width is { } width ? Loc.F("Step_BinsWidth", Number(width)) : s.Count is { } count ? Loc.F("Step_BinsCount", count) : Loc.Get("Step_BinsAutomatic"),
        ChartTotalsStep s => Loc.F("Step_ChartTotals", s.Points.Count),
        PasteChartStep s => Loc.Get(s.Cut ? "Step_MoveChart" : "Step_PasteChart"),
        SparksStep s => Loc.F("Step_Sparks", Low(Loc.Get("Spark_" + s.Look.Kind)), Cells(s.Of, s.From, s.On)),
        SparkLookStep s => Loc.F("Step_SparkLook", Low(Loc.Get("Spark_" + s.Look.Kind))),
        DeleteSparksStep => Loc.Get("Spark_Delete"),
        ShapeStep s => Loc.F(s.Text.Length > 0 ? "Step_ShapeText" : "Step_Shape", ShapeWord(s.Kind), Short(s.Text, 60)),
        DressShapeStep => Loc.Get("Step_DressShape"),
        ShapeTextStep s => Loc.F("Step_ShapeWords", Text(s.Text)),
        ShapeKindStep s => Loc.F("Step_ShapeKind", ShapeWord(s.Kind)),
        TurnObjectStep s => Loc.F("Step_TurnObject", Number(s.Turn)),
        OrderObjectStep s => Loc.Get("Shape_Order" + s.Way),
        ConnectStep s => s.Begin.Shape.Length > 0 && s.End.Shape.Length > 0 ? Loc.F("Step_Connect", Short(s.Begin.Shape, 40), Short(s.End.Shape, 40)) : Name("undo.connect"),
        TieStep s => s.Begin.Shape.Length + s.End.Shape.Length > 0 ? Loc.F("Step_TieLine", string.Join(", ", new[] { s.Begin.Shape, s.End.Shape }.Where(n => n.Length > 0).Select(n => Short(n, 40)))) : Name("undo.tieLine"),
        GroupShapesStep s => Loc.F("Step_GroupShapes", Short(string.Join(", ", s.Names), 80)),
        UngroupShapeStep => Name("undo.ungroupShapes"),
        IconStep s => Loc.F("Step_Icon", Loc.Get("Icon_" + s.Icon).Split('|')[0]),
        DiagramStep s => Loc.F("Step_Diagram", Low(Loc.Get("Diagram_" + s.Form.Kind)), Short(s.List.ReplaceLineEndings(" "), 60)),
        ChangeDiagramStep s => s.List is { } list ? Loc.F("Step_DiagramList", Short(list.ReplaceLineEndings(" "), 60)) : Name("undo.changeDiagram"),
        PasteShapeStep s => Loc.Get(s.Cut ? "Step_MoveShape" : "Step_PasteShape"),
        PlaceObjectStep s => Loc.Get(s.Sized ? "Step_SizeObject" : "Step_MoveObject"),
        DescribeObjectStep s => Loc.F("Step_DescribeObject", Text(s.Text)),
        DeleteObjectStep => Loc.Get("Step_DeleteObject"),
        ProtectStep => Name("undo.protect"),
        UnprotectStep => Name("undo.unprotect"),
        ProtectBookStep s => Name(s.Set ? "undo.protectBook" : "undo.unprotectBook"),
        LettersStep s => Loc.F("Step_Letters", s.Start + 1, s.Start + s.Length, List(Changes(s.Change), 12)),
        NamedStyleStep s => Loc.F("Step_NamedStyle", s.BuiltIn is { } id && BuiltInCellStyles.Find(id) is { } own ? Loc.Instance.Texts.Culture.TwoLetterISOLanguageName == "hu" ? own.Hungarian : own.English : s.Name),
        NewStyleStep s => Loc.F(s.Replace == true ? "Step_ChangeStyle" : "Step_NewStyle", s.Name),
        DeleteStyleStep s => Loc.F("Step_DeleteStyle", s.Name),
        BoxStep s => Name(s.Set ? "undo.boxes" : "undo.noBoxes"),
        TickStep s => Loc.Get(s.Ticked ? "Step_Tick" : "Step_NoTick"),
        QuietStep s => Loc.F(s.Quiet ? "Step_Quiet" : "Step_Loud", Loc.Get("Suspect_" + s.Kind)),
        MakeNumbersStep => Name("undo.numbers"),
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
            case ReplaceStep { At.Count: 0 } or GridLinesStep or FreezeStep or CutWindowStep or LookAtStep or MoveBreakStep or FoldLevelStep or ShowAllStep or RefilterStep or PageStep or ClearBreaksStep or ProtectStep or UnprotectStep or RefreshPivotsStep { At.Count: 0 }:
                parts.Add(Loc.Get("Rules_WholeSheet"));
                break;
            case TableRowsStep:
                parts.Add(RuleText.Where([step.At[1]]));
                break;
            case ForecastStep f:
                parts.Add(A1.Range(f.Values));
                break;
            case CaseStep or DropCaseStep or ShowCaseStep or CaseResultsStep or ReportCasesStep:
                break;
            case AddSheetStep or GatherStep or RenameSheetStep or DeleteSheetStep or MoveSheetStep or HideSheetStep or CopySheetStep or TabColorStep or ChartStep or DeleteNameStep or NameFormulaStep or ProtectBookStep or DeleteStyleStep:
                break;
            default:
                parts.Add(RuleText.Where(step.At.Take(MostItems)) + (step.At.Count > MostItems ? "…" : ""));
                break;
        }
        var ofSheet = parts.Count == 0 && step is not (ChartStep or DeleteNameStep or NameFormulaStep or AddSheetStep or GatherStep or ProtectBookStep or DeleteStyleStep);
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
            (c.Strike, "Step_Struck", "Step_NotStruck"), (c.Wrap, "Step_Wrapped", "Step_NotWrapped"), (c.Locked, "Step_Locked", "Step_NotLocked"), (c.HidesFormula, "Step_HidesFormula", "Step_ShowsFormula"),
        })
        {
            if (value is { } on)
            {
                yield return Loc.Get(on ? yes : no);
            }
        }
        if (c.Raise is { } raise)
        {
            yield return Low(Loc.Get(raise switch { Raise.Super => "Letters_Super", Raise.Sub => "Letters_Sub", _ => "Letters_OnLine" }));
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

    /// <summary>What a filter lets through.</summary>
    public static string Of(FilterChoice choice)
    {
        if (choice.Values is { } values)
        {
            return List([.. values.Select(v => Short(v, 40)), .. (choice.Days ?? []).Select(Day), .. choice.Blanks ? (string[])[Loc.Get("Filter_Blank")] : []]);
        }
        if (choice.Top is { } top)
        {
            return Loc.F((top.Smallest, top.Percent) switch { (false, false) => "Step_Largest", (true, false) => "Step_Smallest", (false, true) => "Step_LargestPercent", _ => "Step_SmallestPercent" }, top.Count);
        }
        if (choice.Period is { } period)
        {
            return period == FilterChoice.AboveAverage ? Low(Loc.Get("Filter_Above")) : period == FilterChoice.BelowAverage ? Low(Loc.Get("Filter_Below")) : PeriodText.Of(period);
        }
        if (choice.Color is { } color)
        {
            return Low(new ColorItem(color).Text);
        }
        static string Rule(FilterRule r)
        {
            var (op, value) = Parts(r);
            return Loc.Get("Rule_" + op) + ": " + Short(value, 40);
        }
        return string.Join(Loc.Get(choice.And ? "Step_And" : "Step_Or"), choice.Rules.Select(Rule));
    }

    /// <summary>A condition in the words of the panel. Texts to look for are kept with stars, the way files have them.</summary>
    internal static (string Operator, string Value) Parts(FilterRule r) => r.Operator is "equal" or "notEqual" && r.Value.Length > 1 && (r.Value[0] == '*' || r.Value[^1] == '*')
        ? (r.Operator == "notEqual" ? "lacks" : r.Value[0] != '*' ? "begins" : r.Value[^1] != '*' ? "ends" : "contains", r.Value.Trim('*')) : (r.Operator, r.Value);

    private static string Day(DayPart p)
    {
        var culture = Loc.Instance.Texts.Culture;
        return p.Month is not { } month ? p.Year.ToString(culture) : p.Day is not { } day ? new DateTime(p.Year, month, 1).ToString("Y", culture)
            : new DateTime(p.Year, month, Math.Clamp(day, 1, DateTime.DaysInMonth(p.Year, month)), p.Hour ?? 0, p.Minute ?? 0, p.Second ?? 0).ToString(p.Hour is null ? "d" : "g", culture);
    }

    private static string By(SortBy b, SortStep s)
    {
        var name = s.Across == true ? Loc.F("Row_Name", s.At[0].Row1 + b.Column.At + 1) : Column(b.Column, s);
        var on = b.On is SortOn.Fill or SortOn.Text ? new ColorItem(new ColorChoice(b.Color, b.On == SortOn.Text)).Text : b.Order is { } order ? List(order, 3) : null;
        return on is null ? Loc.F(b.Descending ? "Step_SortDown" : "Step_SortUp", name) : $"{name} ({Low(on)}, {Low(Loc.Get(b.On is null ? b.Descending ? "Sort_Down" : "Sort_Up" : b.Descending ? "Sort_AtBottom" : "Sort_OnTop"))})";
    }

    private static string Paste(PasteStep s) => Loc.F(s.Cut ? "Step_Move" : "Step_Copy", Cells(s.FromOn, s.From, s.On))
        + string.Concat(new[] { s.What == PasteWhat.All || s.Linked == true ? null : "Paste_" + s.What, s.Turned ? "Paste_Turned" : null, s.Linked == true ? "Paste_Linked" : null, s.Sum is { } sum ? "PasteSum_" + sum : null, s.SkipBlanks == true ? "Paste_SkipBlanks" : null }
            .OfType<string>().Select(k => " – " + Low(Loc.Get(k))));

    private static string Pivot(PivotSpec p, MacroStep step)
    {
        // The step stands where the list or the pivot table does; a column without a name is counted, as there is nothing better.
        static string Name(ColumnRef c) => c.Name is { Length: > 0 } n ? Short(n, 40) : Loc.F("Rules_WholeCol", c.At + 1);
        var by = List([.. p.Rows.Concat(p.Columns).Select(b => b.Hand is { } hand ? Short(hand, 40) : b.Unit is { } u ? Loc.F("Pivot_FilterUnit", Name(b.Column), Loc.Get(u == PivotUnit.Days && b.Step != 7 ? "PivotUnit_Day" : "PivotUnit_" + u)) : Name(b.Column))]);
        var values = List([.. p.Values.Select(v => v.Own is { } own ? Short(own, 40) : $"{Name(v.Column)} ({Loc.Get("PivotFn_" + v.Function)}{(v.Show == PivotShow.Plain ? "" : ", " + Loc.Get("PivotShow_" + v.Show))})")]);
        return string.Join(" – ", new[] { by, values }.Where(t => t.Length > 0));
    }
}
