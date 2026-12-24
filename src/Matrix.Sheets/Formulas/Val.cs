// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>A table of values in memory.</summary>
public sealed class ArrayVal(int rows, int cols, CellValue[] data)
{
    public ArrayVal(int rows, int cols)
        : this(rows, cols, new CellValue[Allowed(rows, cols)])
    {
    }

    private static int Allowed(int rows, int cols)
    {
        var count = (long)rows * cols;
        if (rows < 0 || cols < 0 || count > MaxCells)
        {
            throw new FormulaLimitException();
        }
        WorkGuard.Need(count * System.Runtime.CompilerServices.Unsafe.SizeOf<CellValue>());
        return (int)count;
    }

    /// <summary>More cells than this are refused (#NUM!) rather than filling the memory.</summary>
    public const long MaxCells = 20_000_000;

    public int Rows { get; } = rows;

    public int Cols { get; } = cols;

    public CellValue[] Data { get; } = data;

    public CellValue this[int r, int c]
    {
        get => Data[r * Cols + c];
        set => Data[r * Cols + c] = value;
    }

    /// <summary>Like the plain indexer, but one row or one column repeats, and what lies outside is #N/A.</summary>
    public CellValue Spread(int r, int c)
    {
        r = Rows == 1 ? 0 : r;
        c = Cols == 1 ? 0 : c;
        return r < Rows && c < Cols ? this[r, c] : ErrorCode.NA;
    }

    public static ArrayVal Column(IReadOnlyList<CellValue> values) => new(values.Count, 1, [.. values]);

    public static ArrayVal Row(IReadOnlyList<CellValue> values) => new(1, values.Count, [.. values]);

    public ArrayVal Transpose()
    {
        var t = new ArrayVal(Cols, Rows);
        for (var r = 0; r < Rows; r++)
        {
            for (var c = 0; c < Cols; c++)
            {
                t[c, r] = this[r, c];
            }
        }
        return t;
    }
}

/// <summary>The formula asks for more than the program is willing to hold in memory.</summary>
public sealed class FormulaLimitException : Exception;

/// <summary>Cells the formula points at.</summary>
public sealed class RefVal(IReadOnlyList<(Sheet Sheet, Area Area)> areas)
{
    public RefVal(Sheet sheet, Area area)
        : this([(sheet, area)])
    {
    }

    public IReadOnlyList<(Sheet Sheet, Area Area)> Areas { get; } = areas;

    public bool IsSimple => Areas.Count == 1;

    public Sheet Sheet => Areas[0].Sheet;

    public Area Area => Areas[0].Area;

    public bool IsSingle => IsSimple && Area.IsSingle;
}

/// <summary>A function the user wrote with LAMBDA, with the names it could see where it was written.</summary>
public sealed class LambdaVal(IReadOnlyList<string> parameters, Node body, Scope? scope)
{
    public IReadOnlyList<string> Parameters { get; } = parameters;

    public Node Body { get; } = body;

    public Scope? Scope { get; } = scope;
}

/// <summary>The names LET and LAMBDA have given values to, innermost first.</summary>
public sealed class Scope(string name, Val value, Scope? outer)
{
    public static bool TryGet(Scope? scope, string name, out Val value)
    {
        for (; scope is not null; scope = scope.Outer)
        {
            if (string.Equals(scope.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = scope.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    public string Name { get; } = name;

    /// <summary>Only the variables of a macro get another value.</summary>
    public Val Value { get; internal set; } = value;

    public Scope? Outer { get; } = outer;
}

/// <summary>What a part of a formula gives: one value, an array, a reference or a function.</summary>
public readonly struct Val
{
    private readonly object? _object;

    public Val(CellValue single)
    {
        Single = single;
        _object = null;
    }

    public Val(ArrayVal array)
    {
        Single = default;
        _object = array.Rows == 1 && array.Cols == 1 ? null : array;
        if (_object is null)
        {
            Single = array[0, 0];
        }
    }

    public Val(RefVal reference)
    {
        Single = default;
        _object = reference;
    }

    public Val(LambdaVal lambda)
    {
        Single = default;
        _object = lambda;
    }

    /// <summary>The value when it is a single one.</summary>
    public CellValue Single { get; }

    public ArrayVal? Array => _object as ArrayVal;

    public RefVal? Ref => _object as RefVal;

    public LambdaVal? Lambda => _object as LambdaVal;

    public bool IsSingle => _object is null;

    public static implicit operator Val(CellValue v) => new(v);

    public static implicit operator Val(double v) => new(CellValue.Of(v));

    public static implicit operator Val(string v) => new(CellValue.Of(v));

    public static implicit operator Val(bool v) => new(CellValue.Of(v));

    public static implicit operator Val(ErrorCode v) => new(CellValue.Of(v));

    public static implicit operator Val(ArrayVal v) => new(v);

    public static implicit operator Val(RefVal v) => new(v);
}
