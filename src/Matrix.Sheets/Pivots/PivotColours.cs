// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Pivots;

/// <summary>
/// Colours by value that belong to a pivot table. The rules stand on the sheet as all others do, but the table says for which of its
/// cells they are ("the results of each group"), so that they can go along when it is worked out anew. The two are tied by the
/// number of the rule.
/// </summary>
internal static class PivotColours
{
    /// <summary>More single cells than are put together one by one.</summary>
    private const long Most = 300_000;

    private static EditRefusedException Cannot() => new("pivot.cannot.colours");

    private static List<XElement> FormatsOf(XElement definition) => [.. definition.Elements().Where(e => e.Name.LocalName == "conditionalFormats").Elements()];

    private static int NumberOf(XElement format) => PivotSetup.Number(format, "priority") ?? throw Cannot();

    /// <summary>The rules of a sheet that say they belong to a pivot table.</summary>
    internal static List<FormatRule> RulesOf(XElement sheet, StyleTable styles) => [.. FormatRule.Read(sheet, styles).Where(r => PivotSetup.Flag(r.Xml.Parent, "pivot", false))];

    /// <summary>Whether what is known about these colours is what the sheet has: each rule for just the cells worked out here.</summary>
    public static void Check(PivotTable table, PivotLayout layout)
    {
        var formats = FormatsOf(table.Xml);
        if (formats.Count == 0)
        {
            return;
        }
        if (formats.Select(NumberOf).Distinct().Count() != formats.Count)
        {
            throw Cannot();
        }
        var rules = RulesOf(table.Sheet.Xml, table.Sheet.Book.Styles);
        foreach (var format in formats)
        {
            var rule = rules.Where(r => r.Priority == NumberOf(format)).ToList() is [var one] ? one : throw Cannot();
            if (!Same(AreasOf(format, layout, table.Body), rule.Areas))
            {
                throw Cannot();
            }
        }
    }

    private static bool Same(List<Area> x, IReadOnlyList<Area> y)
    {
        long Count(IEnumerable<Area> areas) => areas.Sum(a => a.Count);
        if (Count(x) > Most || Count(y) > Most)
        {
            // Large ones only when they come in the same pieces.
            return RuleEdit.Join(x).Order(ByPlace).SequenceEqual(RuleEdit.Join(y).Order(ByPlace));
        }
        return Cells(x).SetEquals(Cells(y));
    }

    private static readonly Comparer<Area> ByPlace = Comparer<Area>.Create((a, b) => (a.Row1, a.Col1, a.Row2, a.Col2).CompareTo((b.Row1, b.Col1, b.Row2, b.Col2)));

    private static HashSet<CellPos> Cells(IEnumerable<Area> areas) => [.. areas.SelectMany(a => Enumerable.Range(a.Row1, a.Rows).SelectMany(r => Enumerable.Range(a.Col1, a.Cols).Select(c => new CellPos(r, c))))];

    /// <summary>The cells a rule is for.</summary>
    private static List<Area> AreasOf(XElement format, PivotLayout layout, Area body)
    {
        var areas = new List<Area>();
        foreach (var area in PivotData.Child(format, "pivotAreas")?.Elements() ?? [])
        {
            if (PivotSetup.Text(area, "type") is not (null or "normal" or "data") || PivotSetup.Flag(area, "labelOnly", false) || area.Attribute("field") is not null || area.Attribute("offset") is not null || area.Attribute("axis") is not null
                || area.Elements().Any(e => e.Name.LocalName is not ("references" or "extLst")))
            {
                throw Cannot();
            }
            HashSet<int>? values = null;
            var fields = new Dictionary<int, HashSet<int>?>();
            foreach (var r in PivotData.Child(area, "references")?.Elements() ?? [])
            {
                HashSet<int>? items = [.. r.Elements().Where(x => x.Name.LocalName == "x").Select(x => PivotSetup.Number(x, "v") ?? 0)];
                items = items.Count == 0 ? null : items;
                if (PivotSetup.Text(r, "field") is "4294967294" or "-2")
                {
                    values = items;
                }
                else if (PivotSetup.Number(r, "field") is not { } field || PivotSetup.Flag(r, "byPosition", false) || PivotSetup.Flag(r, "relative", false) || !fields.TryAdd(field, items))
                {
                    throw Cannot();
                }
            }
            if (fields.Keys.Any(f => !layout.Setup.Rows.Contains(f) && !layout.Setup.Columns.Contains(f)))
            {
                throw Cannot();
            }
            List<(int From, int To)> down = Runs(layout.Rows, true, "grandRow"), across = Runs(layout.Columns, false, "grandCol");
            areas.AddRange(down.SelectMany(r => across.Select(c => new Area(body.Row1 + layout.HeadingRows + r.From, body.Col1 + layout.LabelColumns + c.From, body.Row1 + layout.HeadingRows + r.To, body.Col1 + layout.LabelColumns + c.To))));

            List<(int, int)> Runs(IReadOnlyList<PivotLine> lines, bool isDown, string grand)
            {
                var axis = layout.Setup.Axis(isDown);
                var own = axis.Select((f, level) => (f, level)).Where(p => fields.ContainsKey(p.f)).ToList();
                var hasValues = axis.Contains(PivotTable.Values);
                var isGrand = PivotSetup.Flag(area, grand, false);
                bool Fits(PivotLine line) => (values is null || !hasValues || values.Contains(line.Value)) && (isGrand ? line.Kind == PivotLineKind.Grand
                    : own.Count == 0 || line.Kind is PivotLineKind.Item or PivotLineKind.Subtotal && Deepest(line) == own[^1].level && own.All(p => fields[p.f]?.Contains(line.Path[p.level]) != false && line.Path[p.level] != PivotLine.Skipped));
                // The last field a line is about, whichever value it shows.
                int Deepest(PivotLine line) => Enumerable.Range(0, line.Path.Length).LastOrDefault(l => axis[l] != PivotTable.Values && line.Path[l] != PivotLine.Skipped, -1);
                var runs = new List<(int From, int To)>();
                for (var i = 0; i < lines.Count; i++)
                {
                    if (!Fits(lines[i]))
                    {
                        continue;
                    }
                    if (runs.Count > 0 && runs[^1].To == i - 1)
                    {
                        runs[^1] = (runs[^1].From, i);
                    }
                    else
                    {
                        runs.Add((i, i));
                    }
                }
                return runs;
            }
        }
        return areas;
    }

    /// <summary>Takes out of a new definition what no longer has a cell.</summary>
    public static void Tidy(XElement definition, PivotLayout layout, Area body)
    {
        foreach (var format in FormatsOf(definition).Where(f => AreasOf(f, layout, body).Count == 0))
        {
            var list = format.Parent!;
            format.Remove();
            list.SetAttributeValue("count", list.Elements().Count());
            if (!list.HasElements)
            {
                list.Remove();
            }
        }
    }

    /// <summary>Gives the rules on the sheet the cells they are for by now; those of the table that are not in it any more go.</summary>
    public static void Put(Workbook book, Sheet sheet, XElement before, XElement definition, PivotLayout layout, Area body)
    {
        var had = FormatsOf(before).Select(NumberOf).ToList();
        if (had.Count == 0)
        {
            return;
        }
        var now = FormatsOf(definition).ToDictionary(NumberOf, f => RuleEdit.Join(AreasOf(f, layout, body)));
        var edit = new RuleEdit(book, sheet);
        foreach (var number in had)
        {
            edit.SetPivotAreas(number, now.GetValueOrDefault(number) ?? []);
        }
        edit.Save();
    }
}
