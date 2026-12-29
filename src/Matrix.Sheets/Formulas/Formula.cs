// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

public enum FormulaKind : byte
{
    /// <summary>One cell; ranges where one value is needed mean the cell in the same row or column.</summary>
    Normal,

    /// <summary>An array formula with a fixed area (Ctrl+Shift+Enter in older Excel).</summary>
    Array,

    /// <summary>A formula whose result spreads over as many cells as it needs.</summary>
    Dynamic,

    /// <summary>A "what if" table (see <see cref="DataTables"/>): one formula for all its results. Without a tree it is one this program does not understand, and keeps.</summary>
    DataTable,
}

/// <summary>
/// The formula of one cell. The text and the tree never change; the result does. Each cell has a formula object of its own
/// (the trees are shared), because the object also knows its place and its state in the calculation.
/// </summary>
public sealed class Formula
{
    /// <summary>What few formulas have: there can be a million of them.</summary>
    private sealed class More
    {
        public Area? ArrayArea;
        public IReadOnlyList<XAttribute>? Attributes;
        public ArrayVal? Results;
        public Area? Filled;
        public ArrayVal? Aside;
    }

    private readonly string? _source;
    private More? _more;

    public Formula(Node? tree, string? source, FormulaKind kind = FormulaKind.Normal, Area? area = null, IReadOnlyList<XAttribute>? attributes = null)
    {
        Tree = tree;
        _source = source;
        Kind = kind;
        if (area is not null || attributes is not null)
        {
            _more = new More { ArrayArea = area, Attributes = attributes };
        }
    }

    /// <summary>Null when the program cannot read the formula; then its text and last result are kept as they are.</summary>
    public Node? Tree { get; }

    public FormulaKind Kind { get; }

    /// <summary>The area of an array formula, or the area a dynamic one filled when the file was saved.</summary>
    public Area? ArrayArea => _more?.ArrayArea;

    /// <summary>Attributes of the "f" element this program does not interpret.</summary>
    public IReadOnlyList<XAttribute>? Attributes => _more?.Attributes;

    /// <summary>The last result; for an array formula that of its first cell.</summary>
    public CellValue Result { get; internal set; }

    /// <summary>All results of an array formula.</summary>
    public ArrayVal? Results
    {
        get => _more?.Results;
        internal set
        {
            if (value is not null || _more is not null)
            {
                (_more ??= new More()).Results = value;
            }
        }
    }

    /// <summary>Results that cannot be worked out again here, while there is no room for them: they come back as soon as there is.</summary>
    internal ArrayVal? Aside
    {
        get => _more?.Aside;
        set
        {
            if (value is not null || _more is not null)
            {
                (_more ??= new More()).Aside = value;
            }
        }
    }

    /// <summary>The cells the results fill at the moment (array and dynamic formulas).</summary>
    public Area? Filled
    {
        get => _more?.Filled;
        internal set
        {
            if (value is not null || _more is not null)
            {
                (_more ??= new More()).Filled = value;
            }
        }
    }

    /// <summary>False when the formula uses something this program cannot calculate; the result is then the one Excel stored.</summary>
    public bool CanCalculate { get; internal set; } = true;

    /// <summary>The result was read from the file (so it is Excel's own).</summary>
    public bool HasStoredResult { get; internal set; }

    /// <summary>What the file has kept of another workbook does not give the result that stands in it: that one stays until the other workbook is read again.</summary>
    internal bool KeepsLast { get; set; }

    /// <summary>Something it reads in this workbook has changed since its result was worked out. Where it cannot be worked out here, Excel has to do it.</summary>
    internal bool IsBehind { get; set; }

    /// <summary>Working it out took too long and was broken off: its results are those from before, until somebody asks for it (<see cref="Calculator.CatchUp"/>).</summary>
    internal bool IsGivenUp { get; set; }

    /// <summary>Excel does not work everything out by itself where there are other workbooks, or functions not every Excel has: it has to be told of results that have fallen behind here.</summary>
    internal bool IsLeftToExcel => IsGivenUp || IsBehind && !CanCalculate && (KeepsLast || Sheet is { Book.Others.IsEmpty: false }) || (Volatile || IsBehind && !CanCalculate) && Sheet is { Book.Calculator.HasNewestFunctions: true };

    // ---- State in the calculation (see Calculator) ----

    internal Sheet? Sheet;
    internal int Row;
    internal int Col;
    internal bool Dirty;
    internal bool Volatile;
    internal byte Mark;
    internal RangeNode[] Inputs = [];

    /// <summary>The formula as files hold it, without the "=" sign.</summary>
    public string FileText(int row, int col) => _source ?? (Tree is null ? "" : Printer.Print(Kind == FormulaKind.DataTable ? DataTables.Said(this) : Tree, FormulaSyntax.InFile, row, col));

    /// <summary>The formula as the user sees it, with the "=" sign.</summary>
    public string Display(int row, int col, FormulaSyntax syntax) => Kind == FormulaKind.DataTable && Tree is not null ? "{=" + Printer.Print(DataTables.Said(this), syntax, row, col) + "}" : "=" + (Tree is null ? _source : Printer.Print(Tree, syntax, row, col));

    /// <summary>The same formula for another cell. The text is kept only when the tree is the same and so is the place.</summary>
    public Formula With(Node? tree, Area? area, bool samePlace)
    {
        var f = new Formula(tree, samePlace && ReferenceEquals(tree, Tree) ? _source : tree is null ? _source : null, Kind, area, Attributes)
        {
            Result = Result,
            Results = Results,
            CanCalculate = CanCalculate,
            HasStoredResult = HasStoredResult,
            KeepsLast = KeepsLast,
            IsBehind = IsBehind,
            IsGivenUp = IsGivenUp,
            Aside = Aside,
        };
        return f;
    }

    /// <summary>
    /// A formula like this one for another cell. It has no result yet: where it cannot be worked out, the last one of this cell would be a wrong number there.
    /// </summary>
    public Formula Copy(Node tree, Area? area) => new(tree, null, Kind, area, Attributes);
}
