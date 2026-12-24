// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;

namespace Matrix.Sheets.Model;

/// <summary>A cell's place; rows and columns count from zero.</summary>
public readonly record struct CellPos(int Row, int Col)
{
    public override string ToString() => A1.Cell(Row, Col);
}

/// <summary>A rectangle of cells, both corners included; rows and columns count from zero.</summary>
public readonly record struct Area(int Row1, int Col1, int Row2, int Col2)
{
    public static readonly Area Whole = new(0, 0, A1.MaxRows - 1, A1.MaxCols - 1);

    public static Area Of(int row, int col) => new(row, col, row, col);

    /// <summary>The rectangle with these two corners, in any order.</summary>
    public static Area Between(CellPos a, CellPos b) => new(Math.Min(a.Row, b.Row), Math.Min(a.Col, b.Col), Math.Max(a.Row, b.Row), Math.Max(a.Col, b.Col));

    public int Rows => Row2 - Row1 + 1;

    public int Cols => Col2 - Col1 + 1;

    public long Count => (long)Rows * Cols;

    public CellPos TopLeft => new(Row1, Col1);

    public bool IsSingle => Row1 == Row2 && Col1 == Col2;

    public bool IsWholeRows => Col1 == 0 && Col2 == A1.MaxCols - 1;

    public bool IsWholeCols => Row1 == 0 && Row2 == A1.MaxRows - 1;

    public bool Contains(int row, int col) => row >= Row1 && row <= Row2 && col >= Col1 && col <= Col2;

    public bool Contains(CellPos p) => Contains(p.Row, p.Col);

    public bool Contains(Area a) => a.Row1 >= Row1 && a.Row2 <= Row2 && a.Col1 >= Col1 && a.Col2 <= Col2;

    public bool Overlaps(Area a) => a.Row1 <= Row2 && a.Row2 >= Row1 && a.Col1 <= Col2 && a.Col2 >= Col1;

    public Area? Intersect(Area a)
    {
        var r = new Area(Math.Max(Row1, a.Row1), Math.Max(Col1, a.Col1), Math.Min(Row2, a.Row2), Math.Min(Col2, a.Col2));
        return r.Row1 <= r.Row2 && r.Col1 <= r.Col2 ? r : null;
    }

    public Area Union(Area a) => new(Math.Min(Row1, a.Row1), Math.Min(Col1, a.Col1), Math.Max(Row2, a.Row2), Math.Max(Col2, a.Col2));

    public Area Move(int rows, int cols) => new(Row1 + rows, Col1 + cols, Row2 + rows, Col2 + cols);

    public override string ToString() => A1.Range(this);
}

/// <summary>Cell names: "B7", "$B$7", "A1:C5", "B:B", "3:4".</summary>
public static class A1
{
    public const int MaxRows = 1_048_576;
    public const int MaxCols = 16_384;

    public static string Col(int col)
    {
        Span<char> buffer = stackalloc char[3];
        var i = 3;
        for (var n = col + 1; n > 0; n = (n - 1) / 26)
        {
            buffer[--i] = (char)('A' + (n - 1) % 26);
        }
        return new string(buffer[i..]);
    }

    public static string Cell(int row, int col) => Col(col) + (row + 1).ToString(CultureInfo.InvariantCulture);

    public static string Range(Area a)
    {
        if (a.IsSingle)
        {
            return Cell(a.Row1, a.Col1);
        }
        if (a.IsWholeCols)
        {
            return Col(a.Col1) + ":" + Col(a.Col2);
        }
        if (a.IsWholeRows)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{a.Row1 + 1}:{a.Row2 + 1}");
        }
        return Cell(a.Row1, a.Col1) + ":" + Cell(a.Row2, a.Col2);
    }

    /// <summary>"$A$1:$C$5", as names and print areas are written.</summary>
    public static string AbsRange(Area a)
    {
        static string C(int c) => "$" + Col(c);
        static string R(int r) => "$" + (r + 1).ToString(CultureInfo.InvariantCulture);
        return a.IsWholeCols ? $"{C(a.Col1)}:{C(a.Col2)}" : a.IsWholeRows ? $"{R(a.Row1)}:{R(a.Row2)}"
            : a.IsSingle ? C(a.Col1) + R(a.Row1) : $"{C(a.Col1)}{R(a.Row1)}:{C(a.Col2)}{R(a.Row2)}";
    }

    /// <summary>Reads column letters from the start; returns how many characters they took, 0 when there are none.</summary>
    public static int ReadCol(ReadOnlySpan<char> s, out int col, out bool abs)
    {
        col = 0;
        abs = s.Length > 0 && s[0] == '$';
        var i = abs ? 1 : 0;
        var start = i;
        while (i < s.Length && char.IsAsciiLetter(s[i]) && i - start < 4)
        {
            col = col * 26 + (char.ToUpperInvariant(s[i]) - 'A' + 1);
            i++;
        }
        var ok = i > start && i - start <= 3 && col <= MaxCols;
        col--;
        return ok ? i : 0;
    }

    public static int ReadRow(ReadOnlySpan<char> s, out int row, out bool abs)
    {
        row = 0;
        abs = s.Length > 0 && s[0] == '$';
        var i = abs ? 1 : 0;
        var start = i;
        while (i < s.Length && char.IsAsciiDigit(s[i]) && i - start < 8)
        {
            row = row * 10 + (s[i] - '0');
            i++;
        }
        var ok = i > start && s[start] != '0' && row is > 0 and <= MaxRows;
        row--;
        return ok ? i : 0;
    }

    public static bool TryCell(ReadOnlySpan<char> s, out int row, out int col)
    {
        row = 0;
        var n = ReadCol(s, out col, out _);
        if (n == 0)
        {
            return false;
        }
        var m = ReadRow(s[n..], out row, out _);
        return m > 0 && n + m == s.Length;
    }

    public static bool TryRange(ReadOnlySpan<char> s, out Area area)
    {
        area = default;
        s = s.Trim();
        var colon = s.IndexOf(':');
        if (colon < 0)
        {
            if (!TryCell(s, out var r, out var c))
            {
                return false;
            }
            area = Area.Of(r, c);
            return true;
        }
        var a = s[..colon];
        var b = s[(colon + 1)..];
        if (TryCell(a, out var r1, out var c1) && TryCell(b, out var r2, out var c2))
        {
            area = Area.Between(new(r1, c1), new(r2, c2));
            return true;
        }
        if (ReadCol(a, out c1, out _) == a.Length && ReadCol(b, out c2, out _) == b.Length && a.Length > 0 && b.Length > 0)
        {
            area = new(0, Math.Min(c1, c2), MaxRows - 1, Math.Max(c1, c2));
            return true;
        }
        if (ReadRow(a, out r1, out _) == a.Length && ReadRow(b, out r2, out _) == b.Length && a.Length > 0 && b.Length > 0)
        {
            area = new(Math.Min(r1, r2), 0, Math.Max(r1, r2), MaxCols - 1);
            return true;
        }
        return false;
    }

    /// <summary>A list of ranges divided by spaces, as "sqref" attributes hold it.</summary>
    public static List<Area> Ranges(string? sqref)
    {
        var list = new List<Area>();
        foreach (var piece in (sqref ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryRange(piece, out var a))
            {
                list.Add(a);
            }
        }
        return list;
    }
}
