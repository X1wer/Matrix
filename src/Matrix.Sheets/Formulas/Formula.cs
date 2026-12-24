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

    /// <summary>A "what if" data table: this program keeps it and its results, but does not calculate it.</summary>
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

    // ---- State in the calculation (see Calculator) ----

    internal Sheet? Sheet;
    internal int Row;
    internal int Col;
    internal bool Dirty;
    internal bool Volatile;
    internal byte Mark;
    internal RangeNode[] Inputs = [];

    /// <summary>The formula as files hold it, without the "=" sign.</summary>
    public string FileText(int row, int col) => _source ?? (Tree is null ? "" : Printer.Print(Tree, FormulaSyntax.InFile, row, col));

    /// <summary>The formula as the user sees it, with the "=" sign.</summary>
    public string Display(int row, int col, FormulaSyntax syntax) => "=" + (Tree is null ? _source : Printer.Print(Tree, syntax, row, col));

    /// <summary>The same formula for another cell. The text is kept only when the tree is the same and so is the place.</summary>
    public Formula With(Node? tree, Area? area, bool samePlace)
    {
        var f = new Formula(tree, samePlace && ReferenceEquals(tree, Tree) ? _source : tree is null ? _source : null, Kind, area, Attributes)
        {
            Result = Result,
            Results = Results,
            CanCalculate = CanCalculate,
            HasStoredResult = HasStoredResult,
        };
        return f;
    }
}
