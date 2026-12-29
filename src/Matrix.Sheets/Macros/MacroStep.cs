// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Serialization;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>A list a step has to do with, as it was when the step was recorded: played again, the step goes as far as the list then goes.</summary>
/// <param name="On">The sheet.</param>
/// <param name="Area">The list with its header, without a row of totals below it.</param>
public sealed record KnownList(string On, Area Area);

/// <summary>A table a formula speaks of by its name; on another sheet the one in the same place is meant.</summary>
public sealed record KnownTable(string Name, string On, CellPos At);

/// <summary>A column of a list, counted from its first one, and what it is called. The name counts when there is one.</summary>
public readonly record struct ColumnRef(int At, string? Name = null);

/// <summary>
/// One thing done with a workbook, as a name with what belongs to it: it can be read, kept in the file and done again.
/// The steps are the commands of the program; there is one for everything the <see cref="Editing.Editor"/> changes, except
/// for what brings something in from outside. None of them reaches anything but the workbook.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "do")]
[JsonDerivedType(typeof(TypeStep), "type")]
[JsonDerivedType(typeof(ChooseStep), "choose")]
[JsonDerivedType(typeof(ClearStep), "clear")]
[JsonDerivedType(typeof(FormatStep), "format")]
[JsonDerivedType(typeof(BorderStep), "border")]
[JsonDerivedType(typeof(WidthStep), "width")]
[JsonDerivedType(typeof(FitWidthStep), "fitWidth")]
[JsonDerivedType(typeof(HeightStep), "height")]
[JsonDerivedType(typeof(HideStep), "hide")]
[JsonDerivedType(typeof(MergeStep), "merge")]
[JsonDerivedType(typeof(FreezeStep), "freeze")]
[JsonDerivedType(typeof(GridLinesStep), "gridLines")]
[JsonDerivedType(typeof(CutWindowStep), "cutWindow")]
[JsonDerivedType(typeof(LookAtStep), "lookAt")]
[JsonDerivedType(typeof(NameStep), "name")]
[JsonDerivedType(typeof(DeleteNameStep), "deleteName")]
[JsonDerivedType(typeof(NameFormulaStep), "nameFormula")]
[JsonDerivedType(typeof(GoalStep), "goal")]
[JsonDerivedType(typeof(CaseStep), "case")]
[JsonDerivedType(typeof(DropCaseStep), "dropCase")]
[JsonDerivedType(typeof(ShowCaseStep), "showCase")]
[JsonDerivedType(typeof(CaseResultsStep), "caseResults")]
[JsonDerivedType(typeof(ReportCasesStep), "reportCases")]
[JsonDerivedType(typeof(WhatIfTableStep), "whatIfTable")]
[JsonDerivedType(typeof(ForecastStep), "forecast")]
[JsonDerivedType(typeof(PasteStep), "paste")]
[JsonDerivedType(typeof(FillStep), "fill")]
[JsonDerivedType(typeof(ExampleFillStep), "fillByExample")]
[JsonDerivedType(typeof(ReplaceStep), "replace")]
[JsonDerivedType(typeof(LinkStep), "link")]
[JsonDerivedType(typeof(DeleteLinksStep), "deleteLinks")]
[JsonDerivedType(typeof(NoteStep), "note")]
[JsonDerivedType(typeof(DeleteNotesStep), "deleteNotes")]
[JsonDerivedType(typeof(CheckStep), "check")]
[JsonDerivedType(typeof(DeleteCheckStep), "deleteCheck")]
[JsonDerivedType(typeof(RuleStep), "rule")]
[JsonDerivedType(typeof(DeleteRuleStep), "deleteRule")]
[JsonDerivedType(typeof(MoveRuleStep), "moveRule")]
[JsonDerivedType(typeof(InsertLinesStep), "insertLines")]
[JsonDerivedType(typeof(InsertCellsStep), "insertCells")]
[JsonDerivedType(typeof(GroupStep), "group")]
[JsonDerivedType(typeof(FoldStep), "fold")]
[JsonDerivedType(typeof(FoldLevelStep), "foldLevel")]
[JsonDerivedType(typeof(PageStep), "page")]
[JsonDerivedType(typeof(PageBreakStep), "pageBreak")]
[JsonDerivedType(typeof(ClearBreaksStep), "clearBreaks")]
[JsonDerivedType(typeof(MoveBreakStep), "moveBreak")]
[JsonDerivedType(typeof(SortStep), "sort")]
[JsonDerivedType(typeof(FilterButtonsStep), "filterButtons")]
[JsonDerivedType(typeof(FilterStep), "filter")]
[JsonDerivedType(typeof(ShowAllStep), "showAll")]
[JsonDerivedType(typeof(RefilterStep), "refilter")]
[JsonDerivedType(typeof(SplitStep), "split")]
[JsonDerivedType(typeof(RemoveRepeatsStep), "removeRepeats")]
[JsonDerivedType(typeof(CopyUniqueStep), "copyUnique")]
[JsonDerivedType(typeof(SubtotalsStep), "subtotals")]
[JsonDerivedType(typeof(RemoveSubtotalsStep), "removeSubtotals")]
[JsonDerivedType(typeof(SummaryStep), "summary")]
[JsonDerivedType(typeof(QueryStep), "query")]
[JsonDerivedType(typeof(TableStep), "table")]
[JsonDerivedType(typeof(PlainTableStep), "plainTable")]
[JsonDerivedType(typeof(RenameTableStep), "renameTable")]
[JsonDerivedType(typeof(DressTableStep), "dressTable")]
[JsonDerivedType(typeof(TotalsRowStep), "totalsRow")]
[JsonDerivedType(typeof(TotalStep), "total")]
[JsonDerivedType(typeof(TableRowsStep), "tableRows")]
[JsonDerivedType(typeof(ResizeTableStep), "resizeTable")]
[JsonDerivedType(typeof(AddSheetStep), "addSheet")]
[JsonDerivedType(typeof(GatherStep), "gather")]
[JsonDerivedType(typeof(RenameSheetStep), "renameSheet")]
[JsonDerivedType(typeof(DeleteSheetStep), "deleteSheet")]
[JsonDerivedType(typeof(MoveSheetStep), "moveSheet")]
[JsonDerivedType(typeof(HideSheetStep), "hideSheet")]
[JsonDerivedType(typeof(CopySheetStep), "copySheet")]
[JsonDerivedType(typeof(TabColorStep), "tabColor")]
[JsonDerivedType(typeof(ChartStep), "chart")]
[JsonDerivedType(typeof(ChartFormStep), "chartForm")]
[JsonDerivedType(typeof(ChartErrorsStep), "chartErrors")]
[JsonDerivedType(typeof(ChartTableStep), "chartTable")]
[JsonDerivedType(typeof(ChartBoxStep), "chartBox")]
[JsonDerivedType(typeof(ChartDataStep), "chartData")]
[JsonDerivedType(typeof(ChartTitleStep), "chartTitle")]
[JsonDerivedType(typeof(ChartAxisTitleStep), "chartAxisTitle")]
[JsonDerivedType(typeof(ChartLimitsStep), "chartLimits")]
[JsonDerivedType(typeof(ChartLegendStep), "chartLegend")]
[JsonDerivedType(typeof(ChartLabelsStep), "chartLabels")]
[JsonDerivedType(typeof(ChartColorStep), "chartColor")]
[JsonDerivedType(typeof(ChartSeriesStep), "chartSeries")]
[JsonDerivedType(typeof(ChartTrendStep), "chartTrend")]
[JsonDerivedType(typeof(ChartBinsStep), "chartBins")]
[JsonDerivedType(typeof(ChartTotalsStep), "chartTotals")]
[JsonDerivedType(typeof(PasteChartStep), "pasteChart")]
[JsonDerivedType(typeof(PlaceObjectStep), "placeObject")]
[JsonDerivedType(typeof(DescribeObjectStep), "describeObject")]
[JsonDerivedType(typeof(DeleteObjectStep), "deleteObject")]
[JsonDerivedType(typeof(ShapeStep), "shape")]
[JsonDerivedType(typeof(DressShapeStep), "dressShape")]
[JsonDerivedType(typeof(ShapeTextStep), "shapeText")]
[JsonDerivedType(typeof(ShapeKindStep), "shapeKind")]
[JsonDerivedType(typeof(TurnObjectStep), "turnObject")]
[JsonDerivedType(typeof(OrderObjectStep), "orderObject")]
[JsonDerivedType(typeof(PasteShapeStep), "pasteShape")]
[JsonDerivedType(typeof(ConnectStep), "connect")]
[JsonDerivedType(typeof(TieStep), "tieLine")]
[JsonDerivedType(typeof(GroupShapesStep), "groupShapes")]
[JsonDerivedType(typeof(UngroupShapeStep), "ungroupShape")]
[JsonDerivedType(typeof(IconStep), "icon")]
[JsonDerivedType(typeof(DiagramStep), "diagram")]
[JsonDerivedType(typeof(ChangeDiagramStep), "changeDiagram")]
[JsonDerivedType(typeof(PivotStep), "pivot")]
[JsonDerivedType(typeof(ChangePivotStep), "changePivot")]
[JsonDerivedType(typeof(RefreshPivotsStep), "refreshPivots")]
[JsonDerivedType(typeof(FoldPivotStep), "foldPivot")]
[JsonDerivedType(typeof(GroupPivotStep), "groupPivot")]
[JsonDerivedType(typeof(UngroupPivotStep), "ungroupPivot")]
[JsonDerivedType(typeof(RenamePivotGroupStep), "renamePivotGroup")]
[JsonDerivedType(typeof(PivotFieldStep), "pivotField")]
[JsonDerivedType(typeof(RemovePivotFieldStep), "removePivotField")]
[JsonDerivedType(typeof(PivotChartStep), "pivotChart")]
[JsonDerivedType(typeof(ChoosePivotStep), "choosePivot")]
[JsonDerivedType(typeof(ChartButtonsStep), "chartButtons")]
[JsonDerivedType(typeof(DeletePivotStep), "deletePivot")]
[JsonDerivedType(typeof(PlainPivotStep), "plainPivot")]
[JsonDerivedType(typeof(AddSlicerStep), "addSlicer")]
[JsonDerivedType(typeof(SliceStep), "slice")]
[JsonDerivedType(typeof(SliceDaysStep), "sliceDays")]
[JsonDerivedType(typeof(SlicerLookStep), "slicerLook")]
[JsonDerivedType(typeof(ConnectSlicerStep), "connectSlicer")]
[JsonDerivedType(typeof(SparksStep), "sparks")]
[JsonDerivedType(typeof(SparkLookStep), "sparkLook")]
[JsonDerivedType(typeof(DeleteSparksStep), "deleteSparks")]
[JsonDerivedType(typeof(ProtectStep), "protect")]
[JsonDerivedType(typeof(UnprotectStep), "unprotect")]
[JsonDerivedType(typeof(ProtectBookStep), "protectBook")]
[JsonDerivedType(typeof(LettersStep), "letters")]
[JsonDerivedType(typeof(NamedStyleStep), "namedStyle")]
[JsonDerivedType(typeof(NewStyleStep), "newStyle")]
[JsonDerivedType(typeof(DeleteStyleStep), "deleteStyle")]
[JsonDerivedType(typeof(BoxStep), "box")]
[JsonDerivedType(typeof(TickStep), "tick")]
[JsonDerivedType(typeof(QuietStep), "quiet")]
[JsonDerivedType(typeof(MakeNumbersStep), "makeNumbers")]
[JsonDerivedType(typeof(SkippedStep), "skipped")]
public abstract record MacroStep
{
    /// <summary>As long as the text of a cell can be.</summary>
    protected const int MaxText = 32_767;

    /// <summary>More separate areas than this nobody selects.</summary>
    private const int MaxAreas = 2000;

    /// <summary>The sheet it was done on.</summary>
    public string On { get; init; } = "";

    /// <summary>The cells it was done with.</summary>
    public IReadOnlyList<Area> At { get; init; } = [];

    /// <summary>The lists it follows when they have become longer or shorter.</summary>
    public IReadOnlyList<KnownList> Lists { get; init; } = [];

    /// <summary>The tables its formulas name.</summary>
    public IReadOnlyList<KnownTable> Tables { get; init; } = [];

    /// <summary>The user wants exactly these cells, however long the lists are.</summary>
    public bool Exact { get; init; }

    /// <summary>The language what was typed is written in: "1,5" and "=SZUM(A1:A3)" mean something else in another one.</summary>
    public string Language { get; init; } = "hu";

    /// <summary>It goes along with the lists: whether there is a choice at all, see <see cref="Lists"/>.</summary>
    [JsonIgnore]
    public bool Follows => Lists.Count > 0 && !Exact;

    /// <summary>Does it again.</summary>
    internal abstract void Play(Player p);

    /// <summary>The names of the program for what it makes, noted once it is made; see <see cref="Player.Made"/>.</summary>
    [JsonIgnore]
    internal virtual bool NeedsPlace => true;

    /// <summary>It puts something into cells that may be filled: how many of them were is worth saying.</summary>
    [JsonIgnore]
    internal virtual bool Overwrites => false;

    /// <summary>Cells it takes something from.</summary>
    internal virtual IEnumerable<(string On, Area Area)> Sources() => [];

    /// <summary>The formulas in it, with the cell they are written for.</summary>
    internal virtual IEnumerable<(string Text, CellPos At)> Formulas() => [];

    /// <summary>
    /// A step may come from a file of someone else, so nothing in it is taken for granted: what cannot be is refused
    /// before anything is done. The reader has seen to the kinds of the values already.
    /// </summary>
    internal virtual bool IsSound() => On.Length is > 0 and <= 31 && At.Count <= MaxAreas && (At.Count > 0 || !NeedsPlace) && Language is "hu" or "en"
        && Lists.Count <= 100 && Lists.All(l => l is { On.Length: > 0 and <= 31 }) && Tables.Count <= 100 && Tables.All(t => t is { Name.Length: > 0 and <= 255, On.Length: > 0 and <= 31 });

    protected static bool IsColumn(ColumnRef c) => c.At is >= 0 and < A1.MaxCols && c.Name is not { Length: 0 or > MaxText };
}
