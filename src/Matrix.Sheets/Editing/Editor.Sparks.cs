// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Small charts in cells: made for every row (or column) of a list at once, and going along with their cells.</summary>
public sealed partial class Editor
{
    /// <summary>More than this at once nobody could look at.</summary>
    private const int MostSparks = 20_000;

    /// <summary>
    /// What small charts of the selected cells would show: the numbers of a list without its headings and names. A single cell
    /// stands for the list around it.
    /// </summary>
    public Area SparkSourceFor(Sheet sheet, Area selection)
    {
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        var area = selection.IsSingle || sheet.MergeAt(selection.Row1, selection.Col1) == selection ? ListRegion(sheet, selection) : selection.Intersect(sheet.UsedArea) ?? throw new EditRefusedException("refused.sparkEmpty");
        try
        {
            // What is a heading and what a name is found out as for a large chart.
            var s = ChartSourceFor(sheet, [area]);
            List<int> rows = [.. s.Rows.Skip(s.Top)], cols = [.. s.Cols.Skip(s.Left)];
            // The columns next to each other, from the first one on.
            var end = 1;
            while (end < cols.Count && cols[end] == cols[end - 1] + 1)
            {
                end++;
            }
            return new Area(rows[0], cols[0], rows[^1], cols[end - 1]);
        }
        catch (EditRefusedException e) when (e.Key is "refused.chartEmpty" or "refused.chartAreas")
        {
            throw new EditRefusedException("refused.sparkEmpty");
        }
    }

    /// <summary>Where they would stand: in the first free column at the right side of the numbers, or in the first free row under them.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="source">The numbers.</param>
    /// <param name="byRow">One for every row; otherwise one for every column.</param>
    public Area SparkPlaceFor(Sheet sheet, Area source, bool byRow)
    {
        for (var i = 0; ; i++)
        {
            var place = byRow ? new Area(source.Row1, source.Col2 + 1 + i, source.Row2, source.Col2 + 1 + i) : new Area(source.Row2 + 1 + i, source.Col1, source.Row2 + 1 + i, source.Col2);
            if ((byRow ? place.Col2 >= A1.MaxCols : place.Row2 >= A1.MaxRows) || i > 2000)
            {
                throw new EditRefusedException("refused.sparkPlace");
            }
            if (IsFree(place))
            {
                return place;
            }
        }

        bool IsFree(Area a) => !sheet.Cells.In(a).Any(c => !c.Cell.IsBlank) && !sheet.Merges.Any(m => m.Overlaps(a)) && !sheet.Sparks.All.Any(s => a.Contains(s.At.Row, s.At.Col)) && !sheet.Spills.Keys.Any(k => a.Contains((int)(k >> 14), (int)(k & 16383)));
    }

    /// <summary>Puts a small chart into every cell of a column (one for each row of the numbers), or of a row (one for each column).</summary>
    /// <param name="sheet">The sheet they stand on.</param>
    /// <param name="from">The sheet of the numbers.</param>
    /// <param name="source">The numbers.</param>
    /// <param name="target">The cells they are put into.</param>
    /// <param name="look">What they look like.</param>
    public void AddSparks(Sheet sheet, Sheet from, Area source, Area target, SparkLook look)
    {
        CheckOpen(sheet);
        if (!from.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        // As many cells as there are rows or columns; a single row or column of numbers makes a single one.
        bool byRow = target.Cols == 1 && target.Rows == source.Rows, byCol = target.Rows == 1 && target.Cols == source.Cols;
        if (!byRow && !byCol && !(target.IsSingle && (source.Rows == 1 || source.Cols == 1)))
        {
            throw new EditRefusedException("refused.sparkPlace");
        }
        if (target.Count > MostSparks)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        if (from == sheet && source.Overlaps(target))
        {
            throw new EditRefusedException("refused.sparkOver");
        }
        var prefix = Printer.SheetPrefix(new SheetSpec(from.Name));
        List<(string, CellPos)> all = byRow && (!byCol || source.Cols > 1)
            ? [.. Enumerable.Range(0, target.Rows).Select(i => (prefix + A1.Range(new Area(source.Row1 + i, source.Col1, source.Row1 + i, source.Col2)), new CellPos(target.Row1 + i, target.Col1)))]
            : byCol ? [.. Enumerable.Range(0, target.Cols).Select(i => (prefix + A1.Range(new Area(source.Row1, source.Col1 + i, source.Row2, source.Col1 + i)), new CellPos(target.Row1, target.Col1 + i)))]
            : [(prefix + A1.Range(source), target.TopLeft)];
        using var note = Note(sheet, target, () => new SparksStep(from.Name, source, look));
        Do("undo.addSparks", sheet, target, () =>
        {
            var edit = new SparkEdit(Book, sheet);
            edit.Add(look, all);
            edit.Save();
        });
    }

    /// <summary>Another look for the small charts in some cells, and for all that were made together with them.</summary>
    public void ChangeSparks(Sheet sheet, IReadOnlyList<Area> areas, SparkLook look)
    {
        CheckOpen(sheet);
        using var note = Note(sheet, areas, () => new SparkLookStep(look));
        Do("undo.changeSparks", sheet, areas[0], () =>
        {
            var edit = new SparkEdit(Book, sheet);
            edit.Change(p => areas.Any(a => a.Contains(p.Row, p.Col)), g => SparkEdit.Dress(g, look));
            edit.Save();
        });
    }

    public void DeleteSparks(Sheet sheet, IReadOnlyList<Area> areas)
    {
        CheckOpen(sheet);
        using var note = Note(sheet, areas, () => new DeleteSparksStep());
        Do("undo.deleteSparks", sheet, areas[0], () => ClearSparks(sheet, p => areas.Any(a => a.Contains(p.Row, p.Col))));
    }

    // ---- They go with their cells ----

    private void ClearSparks(Sheet sheet, Func<CellPos, bool> where)
    {
        if (sheet.Sparks.IsEmpty)
        {
            return;
        }
        var edit = new SparkEdit(Book, sheet);
        edit.Clear(where);
        edit.Save();
    }

    /// <summary>Copies of the small charts of some cells for other cells; what each of them shows is as far away from it as before.</summary>
    /// <param name="xml">The sheet they are taken from, as it was.</param>
    /// <param name="source">The cells.</param>
    /// <param name="sheet">The sheet they get to.</param>
    /// <param name="places">Where a cell of the source gets to.</param>
    /// <param name="over">Cells whose own small charts give way.</param>
    private void CopySparks(XElement xml, Area source, Sheet sheet, Func<CellPos, IEnumerable<CellPos>> places, Func<CellPos, bool> over)
    {
        var taken = SparkEdit.Sparks(xml).Select(s => (Xml: s, At: SparkEdit.At(s))).Where(s => s.At is { } at && source.Contains(at.Row, at.Col)).ToList();
        if (taken.Count == 0 && sheet.Sparks.IsEmpty)
        {
            return;
        }
        var edit = new SparkEdit(Book, sheet);
        edit.Clear(over);
        foreach (var group in taken.GroupBy(s => SparkEdit.GroupOf(s.Xml)))
        {
            var all = group.SelectMany(s => places(s.At!.Value).Select(p => (Source: SparkEdit.Moved(SparkEdit.Source(s.Xml), p.Row - s.At.Value.Row, p.Col - s.At.Value.Col), At: p))).Where(s => s.Source is not null).Take(MostSparks).ToList();
            edit.AddLike(group.Key, all.Select(s => (s.Source!, s.At)));
        }
        edit.Save();
    }

    /// <summary>On the copy of a sheet they show the cells of the copy.</summary>
    private void ResettleSparks(Sheet from, Sheet to)
    {
        var xml = new XElement(to.Xml);
        var changed = false;
        foreach (var f in SparkEdit.Sparks(xml).Concat(xml.Descendants().Where(e => e.Name.LocalName == "sparklineGroup")).SelectMany(e => e.Elements().Where(x => x.Name.LocalName == "f")).ToList())
        {
            if (Parser.TryParse(f.Value, FormulaSyntax.InFile, 0, 0, out var tree) && Rewriter.Rewrite(tree!, x => x is AreaNode { Sheet: { Book: null, Last: null } s } a && string.Equals(s.Name, from.Name, StringComparison.OrdinalIgnoreCase) ? a with { Sheet = new SheetSpec(to.Name) } : x) is var now && !ReferenceEquals(now, tree))
            {
                f.Value = Printer.Print(now, FormulaSyntax.InFile, 0, 0);
                changed = true;
            }
        }
        if (changed)
        {
            Book.SetXml(to, xml);
        }
    }
}
