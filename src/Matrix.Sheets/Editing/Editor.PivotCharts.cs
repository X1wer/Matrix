// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Charts;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.Editing;

/// <summary>
/// Charts that show a pivot table. They are tied to it as Excel ties them, wherever they lie: whatever is done to the table is done to them in the same step (<see cref="ChartEdit.Fit"/>), and
/// is taken back with it.
/// </summary>
public sealed partial class Editor
{
    // ---- Which ones ----

    private static bool IsChart(OoxmlPackage package, string part) => package.TypeOf(part)?.Contains("drawingml.chart+xml", StringComparison.Ordinal) == true;

    /// <summary>The parts of all charts tied to a table, on whichever sheet they are.</summary>
    private List<(string Part, XElement Space)> TiedTo(PivotTable table, OoxmlPackage? package = null)
    {
        var from = package ?? Book.Package!;
        return [.. from.PartNames.Where(p => IsChart(from, p)).Select(p => (Part: p, Space: Chart.Space(from, p))).Where(c => c.Space is not null && ChartEdit.TieOf(c.Space) is not null && ChartEdit.TableOf(c.Space, Book) is { } t && t.Part == table.Part).Select(c => (c.Part, c.Space!))];
    }

    /// <summary>The charts that show a table, with the sheets they lie on.</summary>
    public IReadOnlyList<(Sheet Sheet, Drawing Drawing)> ChartsOf(PivotTable table)
    {
        if (Book.Package is null || TiedTo(table).Select(c => c.Part).ToHashSet(StringComparer.OrdinalIgnoreCase) is not { Count: > 0 } parts)
        {
            return [];
        }
        return [.. Book.Sheets.SelectMany(s => Drawing.Of(s).Where(d => d.ChartPart is { } p && parts.Contains(p)).Select(d => (s, d)))];
    }

    /// <summary>The kinds of charts a pivot table can be shown with: no points by two numbers, no stock charts, and none of the newer kinds; Excel has none of these either.</summary>
    public static bool CanShowPivot(ChartForm form) => !form.IsPoints && !form.IsNewer && !form.IsSurface && form.Kind != ChartKind.Stock && form.Points != true;

    private static void CheckPivotForm(ChartForm form, int series)
    {
        if (!CanShowPivot(form))
        {
            throw new EditRefusedException("refused.chartPivotKind");
        }
        CheckForm(form, series);
    }

    // ---- A new one ----

    private static XElement MakeChart(PivotTable table, Sheet sheet, ChartForm form, string? title, int number, bool bare = false, int most = int.MaxValue)
    {
        var view = PivotView.Of(table);
        view = most < view.Points.Points.Count ? view with { Points = new PivotPoints(view.Points.Layout, most) } : view;
        var made = ChartEdit.New(sheet);
        made.Fill(form, view, title, number);
        if (bare)
        {
            made.Strip();
        }
        return made.Space;
    }

    /// <summary>What a chart of a pivot table would look like; nothing is changed by it.</summary>
    /// <param name="title">Its heading; empty for none, null for the name of the only value.</param>
    /// <param name="bare">Only the marks, for a very small picture.</param>
    /// <param name="most">So many points are enough for it.</param>
    public static Chart SketchChart(PivotTable table, ChartForm form, string? title, bool bare = false, int most = int.MaxValue) => Chart.Read(MakeChart(table, table.Sheet, form, title, 0, bare, most), table.Sheet.Book)!;

    /// <summary>What a chart of the table is about: the name of its only value; empty when there are several, for then the series are called after them.</summary>
    public static string TitleOfChart(PivotTable table) => Understand(table).Setup is { Several: false } s ? s.Values[0].Name : "";

    /// <summary>How many series and points a chart of the table would have.</summary>
    /// <exception cref="EditRefusedException">The table is not understood; the reason is told.</exception>
    public static (int Series, int Points) SizeOfChart(PivotTable table) => Understand(table).Points is var p ? (p.Series.Count, p.Points.Count) : default;

    /// <summary>Makes a chart that shows a pivot table and follows it, and lays it beside the table.</summary>
    /// <param name="title">Its heading; empty for none, null for the name of the only value, which it follows.</param>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int AddPivotChart(PivotTable table, ChartForm form, string? title, DrawingPlace place)
    {
        var sheet = table.Sheet;
        CheckObjects(sheet);
        if (SizeOfChart(table) is { Series: 0 } or { Points: 0 })
        {
            throw new EditRefusedException("refused.chartPivotEmpty");
        }
        CheckPivotForm(form, Understand(table).Points.Series.Count);
        using var note = Note(sheet, table.Full, () => new PivotChartStep(form, title, place, ""));
        var index = AddDrawing("undo.addChart", sheet, place, (package, part, id) =>
        {
            var number = FreeNumber(package, table);
            var space = MakeChart(table, sheet, form, title, number);
            var definition = new XElement(table.Xml);
            new ChartEdit(space, sheet).TellLooks(definition, Understand(table).Points);
            package.Set(table.Part, definition);
            return ChartFrame(package, part, space, new XElement(Xdr + "cNvPr", new XAttribute("id", id), new XAttribute("name", (Hungarian ? "Diagram " : "Chart ") + (id - 1))), place.Size);
        });
        note?.Add<PivotChartStep>(s => s with { Made = Drawing.Of(sheet).FirstOrDefault(d => d.Index == index)?.Name ?? "" });
        return index;
    }

    /// <summary>By a number of its own the table tells the looks of each of its charts apart.</summary>
    private int FreeNumber(OoxmlPackage package, PivotTable table) => TiedTo(table, package).Select(c => ChartEdit.NumberOf(c.Space) + 1).Append(PivotSetup.Number(package.Xml(table.Part), "chartFormat") ?? 0).Max();

    // ---- What it shows ----

    /// <summary>The fields a table is arranged by, in the order in which they stand: those above it, down, and across. What each of them shows can be chosen.</summary>
    public static IReadOnlyList<PivotLever> LeversOf(PivotTable table)
    {
        if (!table.IsUnderstood)
        {
            return [];
        }
        var known = table.Understand();
        var setup = known.Setup;
        PivotLever Lever(int number, PivotLeverPlace place)
        {
            var f = setup.Fields[number];
            var one = setup.Pages.FirstOrDefault(p => p.Field == number)?.Entry;
            var there = Offered(known, f).Select(i => f.Entries[i]).ToList();
            return new PivotLever(f.Name, place, there.Count, one is null ? there.Count(e => e.Hidden) : there.Count - 1) { HasCondition = setup.Filters.Any(x => x.Field == number) };
        }
        return [.. setup.Pages.Select(p => Lever(p.Field, PivotLeverPlace.Above)), .. setup.Rows.Select(f => Lever(f, PivotLeverPlace.Down)), .. setup.Columns.Select(f => Lever(f, PivotLeverPlace.Across))];
    }

    private static PivotField LeverField(PivotCase known, string field)
    {
        var setup = known.Setup;
        return setup.Pages.Select(p => p.Field).Concat(setup.Rows).Concat(setup.Columns).Select(f => setup.Fields[f]).FirstOrDefault(f => string.Equals(f.Name, field, StringComparison.CurrentCultureIgnoreCase)) ?? throw new EditRefusedException("pivot.noLever", field);
    }

    /// <summary>Which entries of a field can be chosen: of months and other groups only those the list has something for.</summary>
    private static IEnumerable<int> Offered(PivotCase known, PivotField f)
    {
        var seen = f.Group is null ? null : known.Layout.GroupsWithData(f);
        return Enumerable.Range(0, f.Entries.Count).Where(i => !f.Entries[i].Missing && (seen is null || seen.Contains(i)));
    }

    /// <summary>The items of a field of a table, in the order in which it shows them.</summary>
    public static IReadOnlyList<PivotChoice> ItemsOf(PivotTable table, string field)
    {
        var known = Understand(table);
        var f = LeverField(known, field);
        var one = known.Setup.Pages.FirstOrDefault(p => p.Field == f.Number)?.Entry;
        return [.. Offered(known, f).Select(i => new PivotChoice(known.Layout.NameOf(f, i, inChart: true), one is { } o ? i != o : f.Entries[i].Hidden) { Place = i })];
    }

    /// <summary>
    /// Chooses which items of a field a table shows, and with it its charts. As with a slicer the numbers stay those of its last refresh, so this works even where the list has gone.
    /// </summary>
    /// <param name="hidden">The names of what is left out; null or none: everything is shown.</param>
    public PivotDone ChoosePivot(PivotTable table, string field, IReadOnlyCollection<string>? hidden)
    {
        var names = (hidden ?? []).ToHashSet(StringComparer.CurrentCulture);
        return ChoosePivotAt(table, field, [.. ItemsOf(table, field).Where(i => names.Contains(i.Name)).Select(i => i.Place)]);
    }

    /// <summary>The same with the places of the items (<see cref="PivotChoice.Place"/>): two times of one day may look alike.</summary>
    public PivotDone ChoosePivotAt(PivotTable table, string field, IReadOnlyCollection<int> hidden)
    {
        var first = Understand(table);
        var of = LeverField(first, field);
        // Every table names an item in its own way; what they share is its number in the data.
        var (offered, items) = (Offered(first, of).Select(i => of.Entries[i].Item).ToHashSet(), hidden.Select(i => of.Entries[i].Item).ToHashSet());
        var names = hidden.Select(i => first.Layout.NameOf(of, i, inChart: true)).ToHashSet(StringComparer.CurrentCulture);
        using var note = Note(table.Sheet, table.Full, () => new ChoosePivotStep(field, names.Count == 0 ? null : [.. names.Order(StringComparer.Ordinal)]));
        // What a slicer goes by is the same in all of its tables.
        var slicer = Book.Slicers.Of(table).FirstOrDefault(s => !s.IsTimeline && string.Equals(s.Field, of.Source, StringComparison.OrdinalIgnoreCase));
        IReadOnlyList<PivotTable> tables = slicer is null ? [table] : slicer.Pivots;
        Resliced("undo.pivotChoose", [table, .. tables.Where(t => t.Part != table.Part)], (known, setup) =>
        {
            var f = known == first ? of : FieldOf(known, of.Source) ?? throw new EditRefusedException("pivot.noLever", field);
            // What is not there at the moment stays as it was, unless everything is to be shown.
            var entries = f.Entries.Select(e => e with { Hidden = items.Contains(e.Item) || items.Count > 0 && e.Hidden && !offered.Contains(e.Item) }).ToList();
            var left = Enumerable.Range(0, entries.Count).Where(i => entries[i] is { Hidden: false, Missing: false }).ToList();
            if (left.Count == 0)
            {
                throw new EditRefusedException("pivot.allHidden", f.Name);
            }
            // Above the table a single one is chosen by itself, unless a slicer chooses.
            var one = slicer is null && setup.Pages.Any(p => p.Field == f.Number) && left.Count == 1 && entries.Count(e => !e.Missing) > 1 ? left[0] : (int?)null;
            var now = setup with
            {
                Fields = [.. setup.Fields.Select(x => x.Number != f.Number ? x : x with { Entries = one is null ? entries : [.. entries.Select(e => e with { Hidden = false })] })],
                Pages = [.. setup.Pages.Select(p => p.Field == f.Number ? p with { Entry = one } : p)],
            };
            var hasItems = PivotData.Child(known.Table.Cache, "calculatedItems") is not null;
            if (PivotSetup.Oddities(now, hasItems).Except(PivotSetup.Oddities(setup, hasItems)).FirstOrDefault() is { } odd)
            {
                throw new EditRefusedException(odd.Split('|')[0]);
            }
            return now;
        }, needsRows: true);
        return new PivotDone(table.Sheet.Pivots.All.First(p => p.Part == table.Part), 0);
    }

    // ---- Changing one ----

    /// <summary>Whether the buttons for what the pivot table shows stand on the chart.</summary>
    public void SetChartButtons(Sheet sheet, Drawing drawing, bool shown) => ChangeChart("undo.chartButtons", sheet, drawing, e => (e as ChartEdit)?.SetButtons(shown), n => new ChartButtonsStep(n, shown));

    // ---- Along with the table ----

    private readonly Dictionary<string, (Sheet Sheet, Area Was)> _stood = [];

    /// <summary>
    /// The tables that have been worked out anew since this was asked the last time, and the cells they had before. A chart that was clear of them can so be told from one that has been laid over its table.
    /// </summary>
    public IReadOnlyList<(PivotTable Table, Area Was)> TakeStood()
    {
        List<(PivotTable, Area)> all = [.. _stood.Select(s => (Table: Book.Sheets.Contains(s.Value.Sheet) ? s.Value.Sheet.Pivots.All.FirstOrDefault(p => p.Part == s.Key) : null, s.Value.Was)).Where(s => s.Table is not null).Select(s => (s.Table!, s.Was))];
        _stood.Clear();
        return all;
    }

    /// <summary>
    /// Brings the charts of tables that have been worked out anew to what these show now. Runs after the cells have been written, because the formats of the numbers are looked up there.
    /// </summary>
    /// <param name="charts">Those of each table, as they were before.</param>
    private void FitCharts(List<PivotDraft> drafts, List<Area> places, List<XElement> definitions, List<List<(string Part, XElement Space)>> charts)
    {
        OoxmlPackage? package = null;
        for (var i = 0; i < drafts.Count; i++)
        {
            if (charts[i].Count == 0)
            {
                continue;
            }
            var (d, old) = (drafts[i], drafts[i].Before!);
            var (was, setup) = (old.Points, old.Layout.Setup);
            var view = new PivotView(new PivotPoints(d.Layout), old.Table.Sheet, old.Table.Name, places[i])
            {
                Before = (PivotPoints.Follow(was.Series, d.Fields, d.Moved), PivotPoints.Follow(was.Points, d.Fields, d.Moved)), OldValueCell = was.ValueCell(old.Table.Body), HadSeveral = setup.Several, Definition = definitions[i],
            };
            package ??= Book.Package!.Clone();
            foreach (var (part, space) in charts[i])
            {
                WorkGuard.Tick();
                var edit = new ChartEdit(space, old.Table.Sheet);
                edit.Fit(view);
                edit.TellLooks(definitions[i], view.Points);
                package.Set(part, space);
            }
            package.Set(old.Table.Part, definitions[i]);
        }
        if (package is not null)
        {
            Book.SetPackage(package);
        }
    }

    /// <summary>What is special about the looks of a chart is written down in its table as well.</summary>
    private void TellTable(OoxmlPackage package, XElement space, Sheet sheet)
    {
        if (ChartEdit.TableOf(space, Book) is { IsUnderstood: true } table)
        {
            var definition = new XElement(table.Xml);
            new ChartEdit(space, sheet).TellLooks(definition, table.Understand().Points);
            if (!XNode.DeepEquals(definition, table.Xml))
            {
                package.Set(table.Part, definition);
            }
        }
    }

    /// <summary>The charts of a table that goes stay, as ordinary ones.</summary>
    /// <param name="asCells">Its cells stay, and the charts go on showing them; otherwise they keep the numbers they have.</param>
    /// <param name="except">The sheet that goes with everything on it.</param>
    private void UntieCharts(OoxmlPackage package, PivotTable table, bool asCells, Sheet? except = null)
    {
        var there = except is null ? null : ChartPartsOf(except);
        foreach (var (part, space) in TiedTo(table, package).Where(c => there?.Contains(c.Part) != true))
        {
            var now = ChartEdit.Current(space, table.Sheet);
            new ChartEdit(now, table.Sheet).Untie(asCells && table.IsUnderstood ? PivotView.Of(table) : null);
            package.Set(part, now);
        }
    }

    private static HashSet<string> ChartPartsOf(Sheet sheet) => Drawing.Of(sheet).Select(d => d.ChartPart).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>A sheet has got another name: the charts of its pivot tables find them by it.</summary>
    /// <param name="charts">Those it had before.</param>
    private void RenameTies(Sheet sheet, List<(PivotTable Table, List<string> Parts)> charts)
    {
        if (charts.TrueForAll(c => c.Parts.Count == 0))
        {
            return;
        }
        var package = Book.Package!.Clone();
        foreach (var (table, parts) in charts)
        {
            foreach (var part in parts)
            {
                var space = package.Xml(part)!;
                ChartEdit.NameTie(space, sheet.Name, table.Name);
                package.Set(part, space);
            }
        }
        Book.SetPackage(package);
    }

    /// <summary>A copy of a chart shows the same table under a number of its own, or that on the copy of the sheet; where there is no table it becomes an ordinary one.</summary>
    /// <param name="package">The file it has been put into; it is changed.</param>
    private void SettleTie(XElement space, OoxmlPackage package, string part, (Sheet From, Sheet To)? sheets)
    {
        if (ChartEdit.TieOf(space) is null)
        {
            return;
        }
        var table = ChartEdit.TableOf(space, Book);
        if (table is not null && sheets is var (from, to) && table.Sheet == from)
        {
            if (to.Pivots.All.FirstOrDefault(p => p.Name == table.Name) is { } copy)
            {
                // It has all the looks of the first one, too.
                ChartEdit.NameTie(space, to.Name, copy.Name);
                return;
            }
            table = null;
        }
        if (table is null)
        {
            new ChartEdit(space, Book.Sheets[0]).Untie(null);
            return;
        }
        var number = ChartEdit.NumberOf(space);
        if (TiedTo(table, package).Any(c => !string.Equals(c.Part, part, StringComparison.OrdinalIgnoreCase) && ChartEdit.NumberOf(c.Space) == number))
        {
            var free = FreeNumber(package, table);
            var definition = package.Xml(table.Part)!;
            ChartEdit.CopyLooks(definition, number, free);
            package.Set(table.Part, definition);
            ChartEdit.SetNumber(space, free);
        }
        if (table.IsUnderstood)
        {
            // It may have been copied before the table was changed.
            new ChartEdit(space, table.Sheet).Fit(PivotView.Of(table));
        }
    }
}
