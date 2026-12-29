// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// A "what if" table (Excel's data table): it shows what formulas would give if one cell, or two, held one value after the other. The formula of all its results is
/// TABLE(row input, column input); it stands in the first of them, cannot be typed, and lives in the file as attributes. The values stand above the results and to the left of them, and the
/// formulas in the head: with two cells the one formula in the corner, with one of them on the side where no values are.
/// </summary>
public static class DataTables
{
    /// <summary>Only for showing: no formula can call it.</summary>
    private static readonly FunctionInfo Function = new("TABLE", "TÁBLA", 2, 2, "rr", FunctionCategory.Lookup, null);

    /// <summary>The attributes of the file that are read, and written anew.</summary>
    private static readonly string[] Known = ["t", "ref", "dt2D", "dtr", "r1", "r2", "del1", "del2", "ca", "aca"];

    /// <param name="area">The results.</param>
    /// <param name="row">The cell that gets the values above them; null: there are none.</param>
    /// <param name="col">The cell that gets the values to the left of them.</param>
    internal static Formula Make(Area area, CellPos? row, CellPos? col, IReadOnlyList<XAttribute>? attributes = null)
    {
        Node Of(CellPos? p) => p is { } at ? AreaNode.From(null, Area.Of(at.Row, at.Col), AreaShape.Cell, (false, false, false, false), area.Row1, area.Col1) : MissingNode.Instance;
        return Make(area, Of(row), Of(col), attributes);
    }

    private static Formula Make(Area area, Node row, Node col, IReadOnlyList<XAttribute>? attributes, bool isBehind = false) =>
        new(new CallNode(Function.Name, [row, col]) { Function = Function }, null, FormulaKind.DataTable, area, attributes) { IsBehind = isBehind };

    /// <summary>What a file says; null when it is not understood, and then it stays as it is.</summary>
    internal static Formula? Read(int row, int col, Area? area, IReadOnlyList<XAttribute>? all)
    {
        string? Of(string name) => all?.FirstOrDefault(a => a.Name.LocalName == name)?.Value;
        bool Is(string name) => Of(name) is "1" or "true" or "on";
        if (area is not { Row1: > 0, Col1: > 0 } a || a.Row1 != row || a.Col1 != col || a.Count > ArrayVal.MaxCells)
        {
            return null;
        }
        Node? Input(string name, string gone) => Is(gone) ? new ErrorNode(ErrorCode.Ref)
            : A1.TryCell(Of(name) ?? "", out var r, out var c) && !a.Contains(r, c) ? AreaNode.From(null, Area.Of(r, c), AreaShape.Cell, (false, false, false, false), row, col) : null;
        var first = Input("r1", "del1");
        if (Is("dt2D"))
        {
            return first is not null && Input("r2", "del2") is { } second ? Make(a, first, second, Rest(), Is("ca")) : null;
        }
        return first is null ? null : Is("dtr") ? Make(a, first, MissingNode.Instance, Rest(), Is("ca")) : Make(a, MissingNode.Instance, first, Rest(), Is("ca"));

        List<XAttribute>? Rest() => all?.Where(x => !Known.Contains(x.Name.LocalName)).ToList() is { Count: > 0 } rest ? rest : null;
    }

    /// <summary>How the file says it. Excel takes the file for damaged when the element holds a text as well.</summary>
    internal static IEnumerable<(string Name, string Value)> Attributes(Formula f)
    {
        var (row, col) = Nodes(f);
        var two = row is not MissingNode && col is not MissingNode;
        yield return ("t", "dataTable");
        yield return ("ref", A1.Range(f.ArrayArea!.Value));
        yield return ("dt2D", two ? "1" : "0");
        yield return ("dtr", row is not MissingNode ? "1" : "0");
        var inputs = two ? new[] { row, col } : [row is MissingNode ? col : row];
        for (var i = 0; i < inputs.Length; i++)
        {
            var at = Place(f, inputs[i]);
            yield return ("r" + (i + 1), at is { } p ? A1.Cell(p.Row, p.Col) : "A1");
            if (at is null)
            {
                yield return ("del" + (i + 1), "1");
            }
        }
        if (f.IsBehind)
        {
            // Its numbers are from before the last change: whoever opens the file has to work it out.
            yield return ("ca", "1");
        }
    }

    private static (Node Row, Node Col) Nodes(Formula f) => f.Tree is CallNode { Args: [var row, var col] } ? (row, col) : (MissingNode.Instance, MissingNode.Instance);

    /// <summary>The cell on the sheet of the table; null when it is no more, or stands on another sheet by now.</summary>
    private static CellPos? Place(Formula f, Node node) => node is AreaNode n && (n.Sheet is null || n.Sheet is { Last: null, Book: null } on && string.Equals(on.Name, f.Sheet?.Name, StringComparison.OrdinalIgnoreCase))
        && f.ArrayArea is { } a && n.At(a.Row1, a.Col1) is { IsSingle: true } cell ? cell.TopLeft : null;

    /// <summary>What it says: a cell that has been moved to another sheet counts as gone, there and in the file, until it comes back.</summary>
    internal static Node Said(Formula f)
    {
        var (row, col) = Nodes(f);
        var (r, c) = (f.ArrayArea?.Row1 ?? 0, f.ArrayArea?.Col1 ?? 0);
        Node Of(Node n) => n is MissingNode ? n : Place(f, n) is { } at ? AreaNode.From(null, Area.Of(at.Row, at.Col), AreaShape.Cell, (false, false, false, false), r, c) : new ErrorNode(ErrorCode.Ref);
        return new CallNode(Function.Name, [Of(row), Of(col)]) { Function = Function };
    }

    /// <summary>The cell the values above the results go into, and the one for those to their left; null where there are none.</summary>
    public static (CellPos? Row, CellPos? Col) InputsOf(Formula f) => Nodes(f) is var (row, col) ? (Place(f, row), Place(f, col)) : default;

    /// <summary>What a single result is made of: the formula in the head, and the value or the two values it is worked out with.</summary>
    internal static IEnumerable<CellPos> HeadOf(Formula f, Area results, int row, int col)
    {
        var above = Nodes(f).Row is not MissingNode;
        var left = Nodes(f).Col is not MissingNode;
        yield return new CellPos(left ? results.Row1 - 1 : row, above ? results.Col1 - 1 : col);
        if (above)
        {
            yield return new CellPos(results.Row1 - 1, col);
        }
        if (left)
        {
            yield return new CellPos(row, results.Col1 - 1);
        }
    }

    /// <summary>One of its cells has been taken out of the sheet: there is nothing to put the values into.</summary>
    public static bool IsBroken(Formula f) => Nodes(f) is var (row, col) && (row is not MissingNode && Place(f, row) is null || col is not MissingNode && Place(f, col) is null);

    /// <summary>The table with its values and the formulas in its head.</summary>
    public static Area Whole(Area results) => results with { Row1 = results.Row1 - 1, Col1 = results.Col1 - 1 };

    /// <summary>The table a cell belongs to, its values and head included; null when it belongs to none.</summary>
    public static Formula? At(Sheet sheet, int row, int col) => sheet.IsWorksheet ? In(sheet).FirstOrDefault(f => Whole(f.ArrayArea!.Value).Contains(row, col)) : null;

    /// <summary>All tables of a sheet this program understands.</summary>
    public static IReadOnlyList<Formula> In(Sheet sheet) => sheet.Book.Calculator.TablesOf(sheet);
}
