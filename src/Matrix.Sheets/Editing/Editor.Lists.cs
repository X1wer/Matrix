// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>A list on a sheet: rows of the same kind, with or without the names of the columns above them.</summary>
public sealed record ListPlace(Sheet Sheet, Area Area, bool Header)
{
    /// <summary>The rows without the header.</summary>
    public Area Data => Header ? Area with { Row1 = Area.Row1 + 1 } : Area;

    public bool HasRows => Data.Rows > 0;

    /// <summary>The cells of one column, counted from the first one of the list.</summary>
    public Area Column(int column) => Data with { Col1 = Area.Col1 + column, Col2 = Area.Col1 + column };
}

/// <summary>What counts as the same group: the same value, or days of the same month or year.</summary>
public enum GroupUnit { Value, Month, Year }

/// <summary>What the commands about lists have in common.</summary>
public sealed partial class Editor
{
    /// <summary>
    /// The list around a cell, or the one selected. A title above it and a row of totals below it are not taken for a part
    /// of the list.
    /// </summary>
    public ListPlace ListAt(Sheet sheet, Area selection)
    {
        if (Book.TableAt(sheet, selection.Row1, selection.Col1) is { } table && (table.Area.Contains(selection) || selection.IsWholeRows || selection.IsWholeCols))
        {
            return new ListPlace(sheet, table.Area with { Row2 = table.DataArea.Row2 }, table.HeaderRows > 0);
        }
        var given = !selection.IsSingle && sheet.MergeAt(selection.Row1, selection.Col1) != selection && selection.Rows > 1;
        var area = given ? selection.IsWholeCols || selection.IsWholeRows ? selection.Intersect(sheet.UsedArea) ?? Area.Of(selection.Row1, selection.Col1) : selection : Region(sheet, Area.Of(selection.Row1, selection.Col1));
        if (!given && area is { Rows: > 2, Cols: > 1 } && Filled(area with { Row2 = area.Row1 }) == 1 && LooksLikeHeader(sheet, area with { Row1 = area.Row1 + 1 }))
        {
            area = area with { Row1 = area.Row1 + 1 };
        }
        var header = LooksLikeHeader(sheet, area);
        return new ListPlace(sheet, WithoutTotals(sheet, area, header), header);

        int Filled(Area a) => Book.Calculator.ValuesIn(sheet, a).Count();
    }

    /// <summary>
    /// The block of filled cells around a cell without the sums below it: what sorting, a filter, a table and a chart work with. A sum
    /// that got among the rows it adds up would be wrong, and could go round in a circle.
    /// </summary>
    public Area ListRegion(Sheet sheet, Area start)
    {
        var area = Region(sheet, start);
        return Book.TableAt(sheet, area.Row1, area.Col1) is null ? WithoutTotals(sheet, area, LooksLikeHeader(sheet, area)) : area;
    }

    private Area WithoutTotals(Sheet sheet, Area area, bool header)
    {
        while (area.Rows > (header ? 2 : 1) && SumsUp(sheet, area, header))
        {
            area = area with { Row2 = area.Row2 - 1 };
        }
        return area;
    }

    /// <summary>The last row adds up the ones above it. Rows of subtotals do so too, but they are known for what they are.</summary>
    private bool SumsUp(Sheet sheet, Area area, bool header)
    {
        var top = area.Row1 + (header ? 1 : 0);
        foreach (var (row, col, cell) in sheet.Cells.In(area with { Row1 = area.Row2 }))
        {
            if (cell.Formula?.Tree is CallNode { Name: "SUM" or "AVERAGE" or "COUNT" or "COUNTA" or "MIN" or "MAX", Args: [AreaNode { Sheet: null } a] } && a.At(row, col) is { } sum && sum.Col1 == col && sum.Col2 == col && sum.Row1 <= top && sum.Row2 >= row - 2 && sum.Row2 < row)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>What a column is called: its header, or its letter.</summary>
    public string ColumnName(ListPlace list, int column)
    {
        var text = list.Header ? Shown(list.Sheet, list.Area.Row1, list.Area.Col1 + column).Trim() : "";
        return text.Length > 0 ? text : Hungarian ? A1.Col(list.Area.Col1 + column) + " oszlop" : "Column " + A1.Col(list.Area.Col1 + column);
    }

    /// <summary>Most of what a column holds are numbers that can be added up (days and times are none).</summary>
    public bool HoldsNumbers(ListPlace list, int column) => Holds(list, column, (v, date) => v.IsNumber && !date);

    public bool HoldsDates(ListPlace list, int column) => Holds(list, column, (v, date) => v.IsNumber && date);

    private bool Holds(ListPlace list, int column, Func<CellValue, bool, bool> test)
    {
        int yes = 0, all = 0;
        foreach (var (row, col, v) in Book.Calculator.ValuesIn(list.Sheet, list.Column(column)).Take(1000))
        {
            all++;
            yes += test(v, v.IsNumber && NumberFormat.For(Book.Styles[list.Sheet.StyleAt(row, col)].Format) is { IsDate: true } f && f.Code.IndexOfAny(['y', 'Y', 'd', 'D']) >= 0) ? 1 : 0;
        }
        return all > 0 && yes * 2 > all;
    }

    /// <summary>
    /// The column a list is most likely to be grouped by: of those with words that come back the one called a category or
    /// the like, or the first one; or else the first one with days.
    /// </summary>
    public int GroupColumnOf(ListPlace list)
    {
        var first = -1;
        for (var c = 0; c < list.Area.Cols; c++)
        {
            var texts = Book.Calculator.ValuesIn(list.Sheet, list.Column(c)).Take(1000).Where(v => v.Value.IsText).Select(v => v.Value.Text.Trim()).ToList();
            if (texts.Count > 1 && texts.Distinct(StringComparer.CurrentCultureIgnoreCase).Count() is var different && different < texts.Count)
            {
                var name = ColumnName(list, c);
                if (list.Header && GroupWords.Any(w => name.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                {
                    return c;
                }
                first = first < 0 ? c : first;
            }
        }
        return first >= 0 ? first : Enumerable.Range(0, list.Area.Cols).FirstOrDefault(c => HoldsDates(list, c));
    }

    private static readonly string[] GroupWords = ["kategór", "categor", "csoport", "group", "típus", "type", "fajta", "kind"];

    /// <summary>The columns worth adding up: those with numbers, but not the ones that only count or name the rows.</summary>
    public IReadOnlyList<int> NumberColumnsOf(ListPlace list)
    {
        var all = Enumerable.Range(0, list.Area.Cols).Where(c => HoldsNumbers(list, c)).ToList();
        var amounts = all.Where(c => !IsRunningNumber(list, c)).ToList();
        return amounts.Count > 0 ? amounts : all;
    }

    /// <summary>1, 2, 3 …</summary>
    private bool IsRunningNumber(ListPlace list, int column)
    {
        double? before = null;
        var n = 0;
        foreach (var (_, _, v) in Book.Calculator.ValuesIn(list.Sheet, list.Column(column)).Take(100))
        {
            if (!v.IsNumber || before is { } b && v.Number != b + 1)
            {
                return false;
            }
            before = v.Number;
            n++;
        }
        return n > 2;
    }

    /// <summary>What group a row belongs to, and how that is called. Texts are the same whatever the case of their letters.</summary>
    private (string Key, string Name, CellValue Value) GroupOf(Sheet sheet, int row, int col, GroupUnit unit)
    {
        var v = sheet.ValueAt(row, col);
        if (unit != GroupUnit.Value && v.IsNumber && FirstDay(v.Number, unit) is { } day)
        {
            return ("d" + day.ToString("R", CultureInfo.InvariantCulture), NumberFormat.For(FormatOf(unit)).Format(day, Book.Culture, Book.Date1904).Text, day);
        }
        var text = Shown(sheet, row, col).Trim();
        return (text.ToUpper(Book.Culture), text.Length > 0 ? text : Hungarian ? "(üres)" : "(blank)", v);
    }

    /// <summary>How the name of a month or a year is written.</summary>
    private string FormatOf(GroupUnit unit) => unit == GroupUnit.Year ? "yyyy" : Hungarian ? "yyyy\\.\\ mmmm" : "mmmm\\ yyyy";

    private double? FirstDay(double serial, GroupUnit unit)
    {
        var by = Book.Date1904 ? Serial.Offset1904 : 0;
        if (serial + by is not (>= 1 and < Serial.Max))
        {
            return null;
        }
        var (y, m, _) = Serial.Date(serial + by);
        return Serial.From(y, unit == GroupUnit.Year ? 1 : m, 1) - by;
    }

    /// <summary>Refuses to do something with the rows of a list while a filter hides some of them.</summary>
    private static void CheckAllShown(ListPlace list)
    {
        if (list.Sheet.Filters.Any(f => f.Area.Overlaps(list.Area) && f.Filter.Elements().Any(e => e.Name.LocalName == "filterColumn")))
        {
            throw new EditRefusedException("refused.listFiltered");
        }
    }
}
