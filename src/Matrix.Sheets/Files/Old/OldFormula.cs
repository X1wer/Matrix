// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Old;

/// <summary>What the numbers in a formula stand for.</summary>
internal interface IOldNames
{
    /// <summary>A name of the workbook, by its number from 1; null when there is none.</summary>
    string? Name(int number);

    /// <summary>What stands in front of a reference to other sheets, with the exclamation mark; null when that sheet is not there any more.</summary>
    string? Sheets(int number);

    /// <summary>A name of another sheet, of another workbook or of an add-in; null when it cannot be told.</summary>
    string? NameElsewhere(int sheets, int number);

    /// <summary>A table by the number it has in the file, and the names of its columns; null when there is none. Only binary workbooks refer to it so.</summary>
    (string Name, IReadOnlyList<string> Columns)? Table(uint number) => null;

    /// <summary>A field of a pivot table a formula of the table itself refers to.</summary>
    string? Field(uint number) => null;
}

/// <summary>For which cell a formula is worked out.</summary>
internal enum OldPlace
{
    /// <summary>It stands in that cell, and its references say where they lead.</summary>
    Cell,

    /// <summary>Several cells share it: relative references say how far away it is.</summary>
    Shared,

    /// <summary>The formula of a name: relative references are counted from A1, and what lies before A1 comes round from the other end.</summary>
    Name,
}

/// <summary>
/// Makes the text of a formula out of an old file, the way it stands in a new one. There it is a list of tokens in the order of
/// working it out: values first, then what is done with them. References to the end of the old, smaller sheet (65536 rows, 256
/// columns) become whole columns and rows. Binary workbooks (xlsb) have the same list, with more room for rows, columns and numbers.
/// </summary>
internal sealed class OldFormula
{
    public const int Rows = 65_536, Cols = 256;

    /// <summary>Longer ones do not exist in either kind of file.</summary>
    private const int MostTokens = 16_384, MostLetters = 8_192;

    /// <summary>A piece of the text, put together of others only at the end: copying it again and again could take for ever.</summary>
    private sealed class Piece(params object[] parts)
    {
        public readonly object[] Parts = parts;
    }

    private readonly byte[] _tokens;
    private readonly byte[] _more;
    private readonly IOldNames _names;
    private readonly OldPlace _place;

    /// <summary>The way it stands in a binary workbook.</summary>
    private readonly bool _isBinary;
    private readonly int _rows, _cols;

    /// <param name="tokens">The tokens.</param>
    /// <param name="more">What follows them: the values of arrays.</param>
    /// <param name="names">The names and sheets of the workbook.</param>
    /// <param name="place">What its references are counted from.</param>
    /// <param name="isBinary">It comes from a binary workbook, not from an old one.</param>
    public OldFormula(byte[] tokens, byte[] more, IOldNames names, OldPlace place, bool isBinary = false)
    {
        (_tokens, _more, _names, _place, _isBinary) = (tokens, more, names, place, isBinary);
        (_rows, _cols) = isBinary ? (A1.MaxRows, A1.MaxCols) : (Rows, Cols);
    }

    /// <summary>There is nothing in it: a name that has been used, but means nothing.</summary>
    public bool IsEmpty => _tokens.Length == 0;

    /// <summary>The cell with the formula this one only points to: the first of those that share it, or of an array; null for any other.</summary>
    public (int Row, int Col)? PointsTo => _tokens.Length < 5 || _tokens[0] is not (1 or 2) ? null : !_isBinary ? (Short(1), Short(3)) : _more.Length >= 4 ? (Int(1), BinaryPrimitives.ReadInt32LittleEndian(_more)) : (Int(1), -1);

    private int Short(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_tokens.AsSpan(at));

    private int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(_tokens.AsSpan(at));

    /// <summary>The reference to a cell that stands here: its row, and its column with the marks.</summary>
    private (int Row, int Col) Spot(ref int at)
    {
        at += _isBinary ? 6 : 4;
        return _isBinary ? (Int(at - 6), Short(at - 2)) : (Short(at - 4), Short(at - 2));
    }

    /// <summary>That to an area.</summary>
    private (int Row1, int Row2, int Col1, int Col2) Spots(ref int at)
    {
        at += _isBinary ? 12 : 8;
        return _isBinary ? (Int(at - 12), Int(at - 8), Short(at - 4), Short(at - 2)) : (Short(at - 8), Short(at - 6), Short(at - 4), Short(at - 2));
    }

    /// <summary>How far relative references are away, as the file says it: (is it a row, how far). For <see cref="Fits"/>.</summary>
    private readonly List<(bool IsRow, int By)> _relative = [];

    /// <summary>
    /// A formula shared by several cells means the same for this one when it is written for the first of them and moved. That is not so where
    /// a reference goes over the edge of the old sheet and comes round.
    /// </summary>
    public bool Fits(int fromRow, int fromCol, int row, int col)
    {
        foreach (var (isRow, by) in _relative)
        {
            var (size, a, b) = isRow ? (_rows, fromRow, row) : (_cols, fromCol, col);
            if (((a + by) & (size - 1)) - a != ((b + by) & (size - 1)) - b)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The text for a cell, without the "=" sign; null when something in it is not known, or means nothing in a new file.</summary>
    public string? Text(int row, int col)
    {
        if (_tokens.Length is 0 or > MostTokens)
        {
            return null;
        }
        _relative.Clear();
        try
        {
            return Read(row, col);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidOperationException or OverflowException)
        {
            // The tokens end too early, or something is worked out without a value for it.
            return null;
        }
    }

    private string? Read(int row, int col)
    {
        var done = new Stack<Piece>();
        var more = 0;
        string before = "", beforeOpen = "", beforeClose = "";
        string Before()
        {
            var s = before;
            before = "";
            return s;
        }
        void Value(string text) => done.Push(new Piece(Before() + text));
        void Two(string sign)
        {
            var right = done.Pop();
            done.Push(new Piece(done.Pop(), Before() + sign, right));
        }

        for (var at = 0; at < _tokens.Length;)
        {
            int token = _tokens[at++];
            // References and calls come in three classes (for a reference, a value, an array), which make no difference here.
            var kind = token < 0x20 ? token : (token & 0x1F) | 0x20;
            switch (kind)
            {
                case 0x03: Two("+"); break;
                case 0x04: Two("-"); break;
                case 0x05: Two("*"); break;
                case 0x06: Two("/"); break;
                case 0x07: Two("^"); break;
                case 0x08: Two("&"); break;
                case 0x09: Two("<"); break;
                case 0x0A: Two("<="); break;
                case 0x0B: Two("="); break;
                case 0x0C: Two(">="); break;
                case 0x0D: Two(">"); break;
                case 0x0E: Two("<>"); break;
                case 0x0F: Two(" "); break;
                case 0x10: Two(","); break;
                case 0x11: Two(":"); break;
                case 0x12: done.Push(new Piece(Before() + "+", done.Pop())); break;
                case 0x13: done.Push(new Piece(Before() + "-", done.Pop())); break;
                case 0x14: done.Push(new Piece(done.Pop(), Before() + "%")); break;
                case 0x15:
                    done.Push(new Piece(Before() + beforeOpen + "(", done.Pop(), beforeClose + ")"));
                    beforeOpen = beforeClose = "";
                    break;
                case 0x16: Value(""); break;
                case 0x17 when _isBinary:
                    var length = Short(at) * 2;
                    Value(Quoted(Encoding.Unicode.GetString(_tokens, at + 2, length)));
                    at += 2 + length;
                    break;
                case 0x18 when _isBinary && _tokens[at] == 0x19:
                    if (OfTable(at + 1) is not { } table)
                    {
                        return null;
                    }
                    Value(table);
                    at += 13;
                    break;
                case 0x18 when _isBinary && _tokens[at] == 0x1D:
                    if (_names.Field((uint)Int(at + 1)) is not { } field)
                    {
                        return null;
                    }
                    Value(field);
                    at += 5;
                    break;
                case 0x17:
                    int letters = _tokens[at], wide = _tokens[at + 1] & 1;
                    Value(Quoted((wide == 1 ? Encoding.Unicode : Encoding.Latin1).GetString(_tokens, at + 2, letters << wide)));
                    at += 2 + (letters << wide);
                    break;
                case 0x19:
                    var what = _tokens[at];
                    var data = Short(at + 1);
                    at += 3;
                    if ((what & 0x04) != 0)
                    {
                        // The places of the choices.
                        at += (data + 1) * 2;
                    }
                    else if ((what & 0x10) != 0)
                    {
                        done.Push(new Piece(Before() + "SUM(", done.Pop(), ")"));
                    }
                    else if ((what & 0x40) != 0)
                    {
                        var space = new string((data & 1) == 0 ? ' ' : '\n', data >> 8);
                        switch (data & 0xFF)
                        {
                            case 0 or 1: before += space; break;
                            case 2 or 3: beforeOpen += space; break;
                            case 4 or 5: beforeClose += space; break;
                        }
                        if (before.Length + beforeOpen.Length + beforeClose.Length > MostLetters)
                        {
                            return null;
                        }
                    }
                    break;
                case 0x1C:
                    if (ErrorText(_tokens[at++]) is not { } error)
                    {
                        return null;
                    }
                    Value(error);
                    break;
                case 0x1D: Value(_tokens[at++] != 0 ? "TRUE" : "FALSE"); break;
                case 0x1E:
                    Value(Short(at).ToString(CultureInfo.InvariantCulture));
                    at += 2;
                    break;
                case 0x1F:
                    var number = BinaryPrimitives.ReadDoubleLittleEndian(_tokens.AsSpan(at, 8));
                    if (!double.IsFinite(number))
                    {
                        return null;
                    }
                    Value(NumberText(number));
                    at += 8;
                    break;
                case 0x20:
                    at += _isBinary ? 14 : 7;
                    if (ArrayText(ref more) is not { } array)
                    {
                        return null;
                    }
                    Value(array);
                    break;
                case 0x21 or 0x22:
                    int count;
                    int which;
                    if (kind == 0x21)
                    {
                        (count, which) = (-1, Short(at));
                        at += 2;
                    }
                    else
                    {
                        // In the old kind the first bit says something else.
                        (count, which) = (_tokens[at] & (_isBinary ? 0xFF : 0x7F), Short(at + 1));
                        at += 3;
                    }
                    string? name = null;
                    if (which != OldFunctions.ByName)
                    {
                        if (OldFunctions.Find(which) is not { } known || kind == 0x21 && known.Count < 0)
                        {
                            return null;
                        }
                        name = known.Name;
                        count = kind == 0x21 ? known.Count : count;
                    }
                    else if (count-- < 1)
                    {
                        return null;
                    }
                    var parts = new object[count == 0 ? 3 : (count * 2) + 2];
                    parts[^1] = ")";
                    for (var i = count - 1; i >= 0; i--)
                    {
                        parts[(i * 2) + 2] = done.Pop();
                        parts[(i * 2) + 1] = i == 0 ? "(" : ",";
                    }
                    if (count == 0)
                    {
                        parts[1] = "(";
                    }
                    if (name is null)
                    {
                        var called = done.Pop();
                        // Newer versions can also call what a formula gives: LAMBDA(x,x+1)(4).
                        parts[0] = called is { Parts: [string own] } && own.Length > 0 && !char.IsAsciiDigit(own[0]) ? Before() + OldFunctions.NewName(own) : _isBinary && called.Parts.Length > 1 ? called : throw new InvalidOperationException();
                    }
                    else
                    {
                        parts[0] = Before() + name;
                    }
                    done.Push(new Piece(parts));
                    break;
                case 0x23:
                    if (_names.Name(_isBinary ? Int(at) : Short(at)) is not { } meant)
                    {
                        return null;
                    }
                    Value(meant);
                    at += 4;
                    break;
                case 0x24:
                    Value(Cell(Spot(ref at), row, col, isAway: false));
                    break;
                case 0x25:
                    Value(Range(Spots(ref at), row, col, isAway: false));
                    break;
                case 0x26:
                    // Where the cells were, worked out beforehand; the expression itself follows.
                    at += 6;
                    more = checked(more + (_isBinary ? 4 + (BinaryPrimitives.ReadInt32LittleEndian(_more.AsSpan(more)) * 16) : 2 + (BinaryPrimitives.ReadUInt16LittleEndian(_more.AsSpan(more)) * 8)));
                    break;
                case 0x27 or 0x28: at += 6; break;
                case 0x29: at += 2; break;
                case 0x2A:
                    Value("#REF!");
                    Spot(ref at);
                    break;
                case 0x2B:
                    Value("#REF!");
                    Spots(ref at);
                    break;
                case 0x2C:
                    Value(Cell(Spot(ref at), row, col, isAway: true));
                    break;
                case 0x2D:
                    Value(Range(Spots(ref at), row, col, isAway: true));
                    break;
                case 0x39:
                    if (_names.NameElsewhere(Short(at), _isBinary ? Int(at + 2) : Short(at + 2)) is not { } other)
                    {
                        return null;
                    }
                    Value(other);
                    at += 6;
                    break;
                case 0x3A or 0x3B or 0x3C or 0x3D:
                    var sheets = _names.Sheets(Short(at));
                    at += 2;
                    var one = kind is 0x3A or 0x3C ? Cell(Spot(ref at), row, col, _place == OldPlace.Shared) : Range(Spots(ref at), row, col, _place == OldPlace.Shared);
                    Value((sheets ?? "") + (kind is 0x3A or 0x3B && sheets is not null ? one : "#REF!"));
                    break;
                default:
                    // Among others the names of rows and columns by their headings, which newer versions do not have any more.
                    return null;
            }
        }
        return done.Count == 1 ? Joined(done.Pop()) : null;
    }

    private static string? Joined(Piece all)
    {
        var sb = new StringBuilder();
        var next = new Stack<object>([all]);
        while (next.TryPop(out var one))
        {
            if (one is string s)
            {
                sb.Append(s);
                if (sb.Length > MostLetters)
                {
                    return null;
                }
                continue;
            }
            var parts = ((Piece)one).Parts;
            for (var i = parts.Length - 1; i >= 0; i--)
            {
                if (parts[i] is not null)
                {
                    next.Push(parts[i]);
                }
            }
        }
        return sb.ToString();
    }

    // ---- References ----

    private const int IsRelativeCol = 0x4000, IsRelativeRow = 0x8000;

    private (int Row, int Col) Meant(int r, int c, int row, int col, bool isAway)
    {
        bool relRow = (c & IsRelativeRow) != 0, relCol = (c & IsRelativeCol) != 0;
        c &= _cols - 1;
        if (_isBinary && !(isAway && relRow) && (r < 0 || r >= _rows))
        {
            throw new ArgumentOutOfRangeException(nameof(r));
        }
        if (isAway && _place != OldPlace.Name)
        {
            if (relRow)
            {
                _relative.Add((true, r));
                r = (row + r) & (_rows - 1);
            }
            if (relCol)
            {
                _relative.Add((false, c));
                c = (col + c) & (_cols - 1);
            }
            return (r, c);
        }
        if (_place == OldPlace.Name)
        {
            // In the upper half it is a distance to the left, or upwards.
            r = relRow && r >= _rows / 2 ? r - _rows + A1.MaxRows : r;
            c = relCol && c >= _cols / 2 ? c - _cols + A1.MaxCols : c;
        }
        return (r, c);
    }

    private static string Col(int c, int flags) => ((flags & IsRelativeCol) == 0 ? "$" : "") + A1.Col(c);

    private static string Row(int r, int flags) => ((flags & IsRelativeRow) == 0 ? "$" : "") + (r + 1).ToString(CultureInfo.InvariantCulture);

    private string Cell((int Row, int Col) spot, int row, int col, bool isAway)
    {
        var at = Meant(spot.Row, spot.Col, row, col, isAway);
        return Col(at.Col, spot.Col) + Row(at.Row, spot.Col);
    }

    private string Range((int, int, int, int) spots, int row, int col, bool isAway)
    {
        var (r1, r2, c1, c2) = spots;
        var (a, b) = (Meant(r1, c1, row, col, isAway), Meant(r2, c2, row, col, isAway));
        if (a.Row == 0 && b.Row == _rows - 1 && !(_isBinary && a.Col == 0 && b.Col == _cols - 1))
        {
            return Col(a.Col, c1) + ":" + Col(b.Col == _cols - 1 && a.Col == 0 ? A1.MaxCols - 1 : b.Col, c2);
        }
        if (a.Col == 0 && b.Col == _cols - 1)
        {
            return Row(a.Row, c1) + ":" + Row(b.Row, c2);
        }
        return Col(a.Col, c1) + Row(a.Row, c1) + ":" + Col(b.Col, c2) + Row(b.Row, c2);
    }

    // ---- Tables ----

    /// <summary>A reference to a table: which rows of it, and which columns (none, one, or from one to another).</summary>
    private string? OfTable(int at)
    {
        int flags = Short(at + 2), columns = flags & 3, rows = (flags >> 2) & 0x1F;
        if ((flags & IsGone) != 0 || (flags & IsElsewhere) != 0 || _names.Table((uint)Int(at + 4)) is not { } table)
        {
            return (flags & IsGone) != 0 ? "#REF!" : null;
        }
        string[] parts = rows switch { 0 => [], 1 => ["#All"], 2 => ["#Headers"], 4 => ["#Data"], 6 => ["#Headers", "#Data"], 8 => ["#Totals"], 12 => ["#Data", "#Totals"], 16 => ["#This Row"], _ => [""] };
        if (parts is [""])
        {
            return null;
        }
        string Column(int number) => number < table.Columns.Count ? Printer.ColumnName(table.Columns[number]) : throw new ArgumentOutOfRangeException(nameof(number));
        var which = columns switch { 0 => "", 1 => Column(Short(at + 8)), _ => "[" + Column(Short(at + 8)) + "]:[" + Column(Short(at + 10)) + "]" };
        return table.Name + (parts, columns) switch
        {
            ([], 0) => "[]",
            ([], 1) => "[" + which + "]",
            ([], _) => "[" + which + "]",
            ([var only], 0) => "[" + only + "]",
            (_, 0) => "[" + string.Join(",", parts.Select(p => "[" + p + "]")) + "]",
            (_, 1) => "[" + string.Join(",", parts.Select(p => "[" + p + "]")) + ",[" + which + "]]",
            _ => "[" + string.Join(",", parts.Select(p => "[" + p + "]")) + "," + which + "]",
        };
    }

    private const int IsGone = 0x1000, IsElsewhere = 0x2000;

    // ---- Values ----

    private static string Quoted(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";

    internal static string NumberText(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    public static string? ErrorText(int code) => code switch
    {
        0x00 => "#NULL!", 0x07 => "#DIV/0!", 0x0F => "#VALUE!", 0x17 => "#REF!", 0x1D => "#NAME?", 0x24 => "#NUM!", 0x2A => "#N/A", 0x2B => "#GETTING_DATA", 0x2C => "#SPILL!", 0x2E => "#FIELD!", 0x2D => "#CONNECT!", 0x2F => "#BLOCKED!", 0x30 => "#UNKNOWN!", 0x31 => "#EXTERNAL!", 0x32 => "#CALC!", _ => null,
    };

    /// <summary>The next of the arrays that stand behind the tokens.</summary>
    private string? ArrayText(ref int at)
    {
        int cols, rows;
        if (_isBinary)
        {
            (rows, cols) = (BinaryPrimitives.ReadInt32LittleEndian(_more.AsSpan(at)), BinaryPrimitives.ReadInt32LittleEndian(_more.AsSpan(at + 4)));
            at += 8;
            if (rows < 1 || cols < 1)
            {
                return null;
            }
        }
        else
        {
            (cols, rows) = (_more[at] + 1, BinaryPrimitives.ReadUInt16LittleEndian(_more.AsSpan(at + 1)) + 1);
            at += 3;
        }
        var sb = new StringBuilder("{");
        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < cols; c++)
            {
                sb.Append(c > 0 ? "," : r > 0 ? ";" : "");
                var kind = _more[at++];
                if (_isBinary)
                {
                    if (BinaryValue(kind, ref at) is not { } known)
                    {
                        return null;
                    }
                    sb.Append(known);
                }
                else if (kind == 2)
                {
                    int letters = BinaryPrimitives.ReadUInt16LittleEndian(_more.AsSpan(at)), wide = _more[at + 2] & 1;
                    sb.Append(Quoted((wide == 1 ? Encoding.Unicode : Encoding.Latin1).GetString(_more, at + 3, letters << wide)));
                    at += 3 + (letters << wide);
                }
                else
                {
                    var data = _more.AsSpan(at, 8);
                    var text = kind switch
                    {
                        0 => "\"\"",
                        1 when BinaryPrimitives.ReadDoubleLittleEndian(data) is var v && double.IsFinite(v) => NumberText(v),
                        4 => data[0] != 0 ? "TRUE" : "FALSE",
                        0x10 => ErrorText(data[0]),
                        _ => null,
                    };
                    if (text is null)
                    {
                        return null;
                    }
                    sb.Append(text);
                    at += 8;
                }
                if (sb.Length > MostLetters)
                {
                    return null;
                }
            }
        }
        return sb.Append('}').ToString();
    }

    /// <summary>A value of an array in a binary workbook: each kind takes as much room as it needs.</summary>
    private string? BinaryValue(int kind, ref int at)
    {
        var from = at;
        switch (kind)
        {
            case 0:
                at += 8;
                return BinaryPrimitives.ReadDoubleLittleEndian(_more.AsSpan(from, 8)) is var v && double.IsFinite(v) ? NumberText(v) : null;
            case 1:
                var length = BinaryPrimitives.ReadUInt16LittleEndian(_more.AsSpan(from)) * 2;
                at += 2 + length;
                return Quoted(Encoding.Unicode.GetString(_more, from + 2, length));
            case 2:
                at++;
                return _more[from] != 0 ? "TRUE" : "FALSE";
            case 4:
                at += 4;
                return ErrorText(_more[from]);
            default:
                return null;
        }
    }
}
