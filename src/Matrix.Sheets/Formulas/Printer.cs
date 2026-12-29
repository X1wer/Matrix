// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>Writes a formula's tree as text, for files or for the screen.</summary>
public sealed class Printer
{
    private readonly StringBuilder _sb = new();
    private readonly FormulaSyntax _syntax;
    private readonly int _row;
    private readonly int _col;
    private readonly HashSet<string> _bound = new(StringComparer.OrdinalIgnoreCase);

    private Printer(FormulaSyntax syntax, int row, int col)
    {
        _syntax = syntax;
        _row = row;
        _col = col;
    }

    /// <summary>The text without the "=" sign.</summary>
    public static string Print(Node node, FormulaSyntax syntax, int hostRow, int hostCol)
    {
        var p = new Printer(syntax, hostRow, hostCol);
        p.Write(node);
        return p._sb.ToString();
    }

    /// <summary>The same with the place of one of its parts: which is that very object.</summary>
    public static (string Text, int Start, int Length) Print(Node node, FormulaSyntax syntax, int hostRow, int hostCol, Node part)
    {
        var p = new Printer(syntax, hostRow, hostCol) { _part = part };
        p.Write(node);
        return (p._sb.ToString(), p._found.Start, p._found.Length);
    }

    private Node? _part;
    private (int Start, int Length) _found;

    private void Write(Node node)
    {
        if (_part is null || !ReferenceEquals(node, _part))
        {
            WriteNode(node);
            return;
        }
        var start = _sb.Length;
        _part = null;
        WriteNode(node);
        _found = (start, _sb.Length - start);
    }

    private void WriteNode(Node node)
    {
        switch (node)
        {
            case NumberNode n:
                _sb.Append((n.Source ?? Number(n.Value)).Replace('.', _syntax.Decimal));
                break;
            case TextNode t:
                _sb.Append('"').Append(t.Value.Replace("\"", "\"\"")).Append('"');
                break;
            case BoolNode b:
                _sb.Append(Bool(b.Value));
                break;
            case ErrorNode e:
                _sb.Append(Errors.Name(e.Code, _syntax.Hungarian));
                break;
            case MissingNode:
                break;
            case ArrayNode a:
                WriteArray(a);
                break;
            case AreaNode a:
                WriteArea(a);
                break;
            case NameNode n:
                WriteSheet(n.Sheet);
                if (_syntax.File && n.Sheet is null && _bound.Contains(n.Name))
                {
                    _sb.Append("_xlpm.");
                }
                _sb.Append(n.Name);
                break;
            case TableNode t:
                WriteTable(t);
                break;
            case UnaryNode u:
                _sb.Append(u.Op);
                if (_syntax.File && u.Op == '+' && u.Arg is AreaNode { Shape: AreaShape.Rows, Sheet: null })
                {
                    // Excel would read +2:3 as the number +2 and then not know what to do with the rest.
                    _sb.Append('(');
                    Write(u.Arg);
                    _sb.Append(')');
                    break;
                }
                Write(u.Arg);
                break;
            case PercentNode p:
                Write(p.Arg);
                _sb.Append('%');
                break;
            case BinaryNode b:
                Write(b.Left);
                _sb.Append(b.Op switch
                {
                    Op.Add => "+",
                    Op.Sub => "-",
                    Op.Mul => "*",
                    Op.Div => "/",
                    Op.Pow => "^",
                    Op.Concat => "&",
                    Op.Eq => "=",
                    Op.Ne => "<>",
                    Op.Lt => "<",
                    Op.Le => "<=",
                    Op.Gt => ">",
                    Op.Ge => ">=",
                    Op.Range => ":",
                    Op.Intersect => " ",
                    _ => _syntax.Argument.ToString(),
                });
                Write(b.Right);
                break;
            case CallNode c:
                WriteCall(c);
                break;
            case FunctionNode f:
                _sb.Append(_syntax.File ? FunctionTable.GivenOn + f.Function.Name : _syntax.Hungarian ? f.Function.Hungarian : f.Function.Name);
                break;
            case InvokeNode i:
                Write(i.Target);
                WriteArgs(i.Args);
                break;
            case SpillNode s:
                if (_syntax.File)
                {
                    _sb.Append("_xlfn.ANCHORARRAY(");
                    Write(s.Arg);
                    _sb.Append(')');
                }
                else
                {
                    Write(s.Arg);
                    _sb.Append('#');
                }
                break;
            case SingleNode s:
                if (_syntax.File)
                {
                    _sb.Append("_xlfn.SINGLE(");
                    Write(s.Arg);
                    _sb.Append(')');
                }
                else
                {
                    _sb.Append('@');
                    Write(s.Arg);
                }
                break;
            case ParenNode p:
                _sb.Append('(');
                Write(p.Arg);
                _sb.Append(')');
                break;
            case KnownNode k:
                WriteKnown(k.Value);
                break;
            default:
                throw new InvalidOperationException(node.GetType().Name);
        }
    }

    /// <summary>What a part has given; of many values the first ones.</summary>
    private void WriteKnown(Val v)
    {
        const int Most = 12, Letters = 60;
        if (v.Ref is { } cells)
        {
            _sb.Append(string.Join(_syntax.Argument, cells.Areas.Take(Most).Select(a => SheetPrefix(new SheetSpec(a.Sheet.Name)) + A1.Range(a.Area))));
        }
        else if (v.Array is { } all)
        {
            _sb.Append('{');
            for (var i = 0; i < Math.Min(all.Data.Length, Most); i++)
            {
                _sb.Append(i == 0 ? "" : i % all.Cols == 0 ? _syntax.ArrayRow : _syntax.ArrayColumn);
                One(all.Data[i]);
            }
            _sb.Append(all.Data.Length > Most ? "…}" : "}");
        }
        else if (v.Lambda is not null)
        {
            _sb.Append("LAMBDA");
        }
        else
        {
            One(v.Single);
        }

        void One(CellValue x) => _sb.Append(x.Kind switch
        {
            ValueKind.Empty => _syntax.Hungarian ? "(üres)" : "(empty)",
            ValueKind.Text => "\"" + (x.Text.Length > Letters ? x.Text[..Letters] + "…" : x.Text).Replace("\"", "\"\"") + "\"",
            ValueKind.Bool => Bool(x.Bool),
            ValueKind.Error => Errors.Name(x.Error, _syntax.Hungarian),
            // The digits a cell has; those behind them are noise.
            _ => Number(double.Parse(x.Number.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)).Replace('.', _syntax.Decimal),
        });
    }

    public static string Number(double v)
    {
        var s = v.ToString("R", CultureInfo.InvariantCulture);
        return s;
    }

    private string Bool(bool b) => _syntax.Hungarian ? b ? "IGAZ" : "HAMIS" : b ? "TRUE" : "FALSE";

    private void WriteArray(ArrayNode a)
    {
        _sb.Append('{');
        for (var r = 0; r < a.Values.GetLength(0); r++)
        {
            if (r > 0)
            {
                _sb.Append(_syntax.ArrayRow);
            }
            for (var c = 0; c < a.Values.GetLength(1); c++)
            {
                if (c > 0)
                {
                    _sb.Append(_syntax.ArrayColumn);
                }
                var v = a.Values[r, c];
                _sb.Append(v.Kind switch
                {
                    ValueKind.Text => "\"" + v.Text.Replace("\"", "\"\"") + "\"",
                    ValueKind.Bool => Bool(v.Bool),
                    ValueKind.Error => Errors.Name(v.Error, _syntax.Hungarian),
                    _ => Number(v.Number).Replace('.', _syntax.Decimal),
                });
            }
        }
        _sb.Append('}');
    }

    private void WriteCall(CallNode c)
    {
        var name = c.Function is { } f ? _syntax.File ? f.FileName : _syntax.Hungarian ? f.Hungarian : f.Name
            : c.Mark.Length > 0 ? c.Mark + c.Name : _syntax.File && c.Sheet is null ? FunctionTable.FileNameOfUnknown(c.Name) : c.Name;
        if (c.Sheet is { } home)
        {
            _sb.Append(SheetPrefix(home));
        }
        _sb.Append(name);
        // The names LET and LAMBDA introduce have a mark of their own in files.
        List<string>? added = null;
        if (c.Name is "LET" or "LAMBDA")
        {
            added = [];
            for (var i = 0; i < c.Args.Count - 1; i += c.Name == "LET" ? 2 : 1)
            {
                if (c.Args[i] is NameNode { Sheet: null } n && _bound.Add(n.Name))
                {
                    added.Add(n.Name);
                }
            }
        }
        WriteArgs(c.Args);
        if (added is not null)
        {
            _bound.ExceptWith(added);
        }
    }

    private void WriteArgs(IReadOnlyList<Node> args)
    {
        _sb.Append('(');
        for (var i = 0; i < args.Count; i++)
        {
            if (i > 0)
            {
                _sb.Append(_syntax.Argument);
            }
            Write(args[i]);
        }
        _sb.Append(')');
    }

    private void WriteArea(AreaNode a)
    {
        if (a.Sheet?.IsDeleted == true)
        {
            _sb.Append(Errors.Name(ErrorCode.Ref, _syntax.Hungarian));
            return;
        }
        WriteSheet(a.Sheet);
        int r1 = a.Row1.At(_row), c1 = a.Col1.At(_col), r2 = a.Row2.At(_row), c2 = a.Col2.At(_col);
        if (a.At(_row, _col) is null)
        {
            _sb.Append(Errors.Name(ErrorCode.Ref, _syntax.Hungarian));
            return;
        }
        // A filled-down $A$5:A1 turns around: the smaller coordinate comes first, with its own $ sign.
        var (ra, rb) = (a.Row1.Abs, a.Row2.Abs);
        var (ca, cb) = (a.Col1.Abs, a.Col2.Abs);
        if (r1 > r2)
        {
            (r1, r2, ra, rb) = (r2, r1, rb, ra);
        }
        if (c1 > c2)
        {
            (c1, c2, ca, cb) = (c2, c1, cb, ca);
        }
        switch (a.Shape)
        {
            case AreaShape.Cell:
                Col(c1, ca);
                Row(r1, ra);
                break;
            case AreaShape.Range:
                Col(c1, ca);
                Row(r1, ra);
                _sb.Append(':');
                Col(c2, cb);
                Row(r2, rb);
                break;
            case AreaShape.Cols:
                Col(c1, ca);
                _sb.Append(':');
                Col(c2, cb);
                break;
            default:
                Row(r1, ra);
                _sb.Append(':');
                Row(r2, rb);
                break;
        }
    }

    private void Col(int c, bool abs)
    {
        if (abs)
        {
            _sb.Append('$');
        }
        _sb.Append(A1.Col(c));
    }

    private void Row(int r, bool abs)
    {
        if (abs)
        {
            _sb.Append('$');
        }
        _sb.Append((r + 1).ToString(CultureInfo.InvariantCulture));
    }

    private void WriteSheet(SheetSpec? s)
    {
        if (s is not null)
        {
            _sb.Append(SheetPrefix(s.Book is { } mark && _syntax.BookShown is { } shown ? s with { Book = shown(mark) } : s));
        }
    }

    public static string SheetPrefix(SheetSpec s)
    {
        var text = (s.Book ?? "") + s.Name + (s.Last is null ? "" : ":" + s.Last);
        // [1]!Rate: a name of the other workbook itself.
        return (NeedsQuotes(s.Name) && !(s.Name.Length == 0 && s.Book is not null) || s.Last is not null && NeedsQuotes(s.Last) || s.Book is not null && s.Book.Any(c => c != '[' && c != ']' && !char.IsLetterOrDigit(c) && c != '.' && c != '_')
            ? "'" + text.Replace("'", "''") + "'" : text) + "!";
    }

    /// <summary>Sheet names that could be mistaken for something else stand in apostrophes.</summary>
    public static bool NeedsQuotes(string name)
    {
        if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_') || name.Any(c => !(char.IsLetterOrDigit(c) || c is '_' or '.')))
        {
            return true;
        }
        if (A1.TryCell(name, out _, out _))
        {
            return true;
        }
        // What begins like a reference of the other style (C3PO), and the logical values.
        return name.ToUpperInvariant() is "TRUE" or "FALSE" or "IGAZ" or "HAMIS" || ExcelRules.LooksLikeOtherStyle(name);
    }

    /// <summary>The name of a table's column as it stands between brackets.</summary>
    internal static string ColumnName(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name)
        {
            if (ch is '[' or ']' or '#' or '\'' or '@')
            {
                sb.Append('\'');
            }
            sb.Append(ch);
        }
        return sb.ToString();
    }

    private void WriteTable(TableNode t)
    {
        _sb.Append(t.Table);
        var hu = _syntax.Hungarian;
        if (t.Items == TableItems.ThisRow && !_syntax.File)
        {
            _sb.Append("[@");
            if (t.FirstColumn is not null)
            {
                var simple = t.FirstColumn == t.LastColumn && t.FirstColumn.All(char.IsLetterOrDigit);
                _sb.Append(simple ? ColumnName(t.FirstColumn) : t.FirstColumn == t.LastColumn ? $"[{ColumnName(t.FirstColumn)}]" : $"[{ColumnName(t.FirstColumn)}]:[{ColumnName(t.LastColumn!)}]");
            }
            _sb.Append(']');
            return;
        }
        var items = new List<string>();
        if (t.Items == TableItems.All)
        {
            items.Add(hu ? "#Mind" : "#All");
        }
        else
        {
            if (t.Items.HasFlag(TableItems.Headers))
            {
                items.Add(hu ? "#Fejlécek" : "#Headers");
            }
            if (t.Items.HasFlag(TableItems.Data) && t.Items != TableItems.Data)
            {
                items.Add(hu ? "#Adatok" : "#Data");
            }
            if (t.Items.HasFlag(TableItems.Totals))
            {
                items.Add(hu ? "#Összegek" : "#Totals");
            }
            if (t.Items.HasFlag(TableItems.ThisRow))
            {
                items.Add("#This Row");
            }
        }
        if (items.Count == 0 && t.FirstColumn is null)
        {
            _sb.Append("[]");
        }
        else if (items.Count == 0 && t.FirstColumn == t.LastColumn)
        {
            // A name with a space at its edge gets brackets of its own, as Excel writes it: without them it may be taken for another.
            var (open, close) = t.FirstColumn!.StartsWith(' ') || t.FirstColumn.EndsWith(' ') ? ("[[", "]]") : ("[", "]");
            _sb.Append(open).Append(ColumnName(t.FirstColumn)).Append(close);
        }
        else if (items.Count == 1 && t.FirstColumn is null)
        {
            _sb.Append('[').Append(items[0]).Append(']');
        }
        else
        {
            var pieces = items.Select(i => $"[{i}]").ToList();
            if (t.FirstColumn is not null)
            {
                pieces.Add(t.FirstColumn == t.LastColumn ? $"[{ColumnName(t.FirstColumn)}]" : $"[{ColumnName(t.FirstColumn)}]:[{ColumnName(t.LastColumn!)}]");
            }
            _sb.Append('[').Append(string.Join(_syntax.File ? ',' : _syntax.Argument, pieces)).Append(']');
        }
    }
}
