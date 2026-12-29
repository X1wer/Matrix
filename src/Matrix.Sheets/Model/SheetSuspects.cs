// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

/// <summary>What may be wrong with a cell.</summary>
public enum SuspectKind
{
    /// <summary>Its formula gives an error, and none of what it reads has one: it begins here.</summary>
    Error,

    /// <summary>A number that is a text, and is left out of sums.</summary>
    TextNumber,

    /// <summary>A day that is a text among real ones.</summary>
    TextDate,

    /// <summary>Its formula is another one than those around it, which are all the same.</summary>
    Differs,

    /// <summary>A number somebody has typed where all others around it are worked out.</summary>
    TypedOver,

    /// <summary>It adds up a list, but not all of it.</summary>
    Omits,

    /// <summary>A "what if" table with numbers from before the last change: working it out takes long, and waits to be asked for.</summary>
    Behind,

    /// <summary>The same for a formula that groups a long list.</summary>
    Slow,

    /// <summary>A formula this program would work out in another way than the Excel that made the file: its results stay, though something it reads has changed.</summary>
    Kept,
}

public static class SuspectKinds
{
    /// <summary>What is shown is from before the last change. That is never all right, so nobody can silence it.</summary>
    public static bool IsOld(this SuspectKind kind) => kind is SuspectKind.Behind or SuspectKind.Slow or SuspectKind.Kept;
}

/// <summary>A cell somebody should have a look at.</summary>
/// <param name="Kind">Why.</param>
/// <param name="At">Where.</param>
public sealed record Suspect(SuspectKind Kind, CellPos At)
{
    /// <summary>A cell beside it that has the formula of all the others.</summary>
    public CellPos? Like { get; init; }

    /// <summary>What it adds up.</summary>
    public Area? Range { get; init; }

    /// <summary>What it leaves out.</summary>
    public Area? Left { get; init; }
}

/// <summary>
/// Finds the cells of a sheet that look like a slip. It rather says nothing than something that is not true: a list of codes, a row of years, a sum of a quarter are no slips, though Excel takes
/// them for some. Only cells that are asked for are looked at, and what was found is kept until the workbook changes.
/// </summary>
public sealed class SheetSuspects
{
    /// <summary>So far up and down one looks to see what a column is like.</summary>
    private const int Around = 30;

    private readonly Sheet _sheet;
    private readonly List<(Places Areas, HashSet<SuspectKind> Kinds)> _quiet = [];
    private readonly Dictionary<long, Suspect?> _known = [];
    private int _version = -1;

    internal SheetSuspects(Sheet sheet)
    {
        _sheet = sheet;
        Xml = sheet.Xml;
        foreach (var e in (Xml.Element(Xml.Name.Namespace + "ignoredErrors")?.Elements() ?? []).Where(e => e.Name.LocalName == "ignoredError").Take(20_000))
        {
            var kinds = Attributes.Where(a => Sheet.Flag(e, a.Name, false)).SelectMany(a => a.Kinds).ToHashSet();
            if (kinds.Count > 0 && A1.Ranges((string?)e.Attribute("sqref")) is { Count: > 0 } areas)
            {
                _quiet.Add((new Places(areas), kinds));
            }
        }
    }

    internal XElement Xml { get; }

    /// <summary>What each kind is called in the file, where Excel has the same thing: it is quiet about these cells as well then.</summary>
    internal static readonly (string Name, SuspectKind[] Kinds)[] Attributes =
    [
        ("evalError", [SuspectKind.Error]), ("numberStoredAsText", [SuspectKind.TextNumber, SuspectKind.TextDate]), ("twoDigitTextYear", [SuspectKind.TextDate]), ("formula", [SuspectKind.Differs, SuspectKind.TypedOver]), ("calculatedColumn", [SuspectKind.Differs, SuspectKind.TypedOver]),
        ("formulaRange", [SuspectKind.Omits]),
    ];

    private Workbook Book => _sheet.Book;

    /// <summary>What may be wrong with a cell; null when nothing is, or when the user has said that it is all right.</summary>
    public Suspect? At(int row, int col) => Found(row, col) is { } s && !IsQuiet(row, col, s.Kind) ? s : null;

    /// <summary>The same for one the user has said is all right.</summary>
    public Suspect? QuietAt(int row, int col) => Found(row, col) is { } s && IsQuiet(row, col, s.Kind) ? s : null;

    /// <summary>All of them, row by row; the first ones of very many.</summary>
    public List<Suspect> All(int most = 1000)
    {
        var all = new List<Suspect>();
        foreach (var (row, col, _) in _sheet.Cells.In(Area.Whole))
        {
            WorkGuard.Tick();
            // A table that is behind has a mark on all of its cells, but is one thing.
            if (At(row, col) is { } s && (!s.Kind.IsOld() || s.At == new CellPos(row, col)))
            {
                all.Add(s);
                if (all.Count >= most)
                {
                    break;
                }
            }
        }
        return all;
    }

    /// <summary>Areas of which there may be tens of thousands, each of a few rows: those near a row are found without looking at all of them.</summary>
    private sealed class Places
    {
        private const int Block = 64;

        private readonly List<Area> _tall = [];
        private readonly Dictionary<int, List<Area>> _near = [];

        public Places(List<Area> areas)
        {
            foreach (var a in areas)
            {
                if (a.Rows > Block * 4)
                {
                    _tall.Add(a);
                    continue;
                }
                for (var b = a.Row1 / Block; b <= a.Row2 / Block; b++)
                {
                    (_near.TryGetValue(b, out var list) ? list : _near[b] = []).Add(a);
                }
            }
        }

        public bool Contains(int row, int col) => _tall.Exists(a => a.Contains(row, col)) || _near.TryGetValue(row / Block, out var list) && list.Exists(a => a.Contains(row, col));
    }

    private bool IsQuiet(int row, int col, SuspectKind kind) => _quiet.Exists(q => q.Kinds.Contains(kind) && q.Areas.Contains(row, col));

    private Suspect? Found(int row, int col)
    {
        if (_version != Book.Calculator.Version)
        {
            _version = Book.Calculator.Version;
            _known.Clear();
            _worked.Clear();
            _stands.Clear();
        }
        var key = Sheet.Key(row, col);
        if (_known.TryGetValue(key, out var known))
        {
            return known;
        }
        if (_known.Count > 100_000)
        {
            _known.Clear();
            _stands.Clear();
        }
        return _known[key] = Look(row, col);
    }

    private Suspect? Look(int row, int col)
    {
        if (_sheet.HasSpills && _sheet.Spills.GetValueOrDefault(Sheet.Key(row, col)) is { Kind: FormulaKind.DataTable, IsBehind: true } table && !IsHidden(table))
        {
            return new Suspect(SuspectKind.Behind, new CellPos(table.Row, table.Col));
        }
        if (_sheet.HasSpills && _sheet.Spills.GetValueOrDefault(Sheet.Key(row, col)) is { } spilled && !IsHidden(spilled) && Old(spilled) is { } old)
        {
            return old;
        }
        if (_sheet.Cells.Get(row, col) is not { IsBlank: false } cell || _sheet.Merges.Count > 0 && _sheet.MergeAt(row, col) is { } m && m.TopLeft != new CellPos(row, col) || _sheet.Pivots.All.Any(p => p.Full.Contains(row, col)))
        {
            return null;
        }
        if (cell.Formula is not { } f)
        {
            return cell.Constant.IsNumber ? TypedOver(row, col) : cell.Constant.IsText ? AsText(row, col, cell.Constant.Text) : null;
        }
        if (IsHidden(f))
        {
            // Of a hidden formula nothing is told, not even that it is like no other, or where its error comes from.
            return null;
        }
        if (f.Kind == FormulaKind.DataTable)
        {
            // It shows what somebody has asked for, errors included.
            return f.IsBehind ? new Suspect(SuspectKind.Behind, new CellPos(row, col)) : null;
        }
        if (Old(f) is { } isOld)
        {
            return isOld;
        }
        if (_sheet.ValueAt(row, col).IsError)
        {
            return BeginsHere(row, col, f) ? new Suspect(SuspectKind.Error, new CellPos(row, col)) : null;
        }
        return TreeAt(row, col) is { } tree ? Differs(row, col, tree) ?? Omits(row, col, tree) : null;
    }

    /// <summary>For formulas with results from before the last change; not for those that wait for another workbook, which have a page of their own.</summary>
    private static Suspect? Old(Formula f) => f.IsGivenUp ? new Suspect(SuspectKind.Slow, new CellPos(f.Row, f.Col))
        : Calculator.IsKeptGrouping(f) ? new Suspect(SuspectKind.Kept, new CellPos(f.Row, f.Col)) : null;

    /// <summary>The formula of a cell, when it is one for this cell alone and may be seen.</summary>
    private Node? TreeAt(int row, int col) =>
        row >= 0 && col >= 0 && row < A1.MaxRows && col < A1.MaxCols && _sheet.Cells.Get(row, col) is { Formula: { Tree: { } tree, Kind: FormulaKind.Normal or FormulaKind.Dynamic } } cell && !(_sheet.IsProtected && Book.Styles[cell.Style].HidesFormula) ? tree : null;

    private bool IsHidden(Formula f) => f.Sheet is { IsProtected: true } sheet && Book.Styles[sheet.StyleAt(f.Row, f.Col)].HidesFormula;

    private static bool Same(Node? a, Node? b) => a is not null && b is not null && Node.Same(a, b);

    // ---- Errors ----

    private bool BeginsHere(int row, int col, Formula f)
    {
        const int MostLooked = 20_000;
        var error = _sheet.ValueAt(row, col).Error;
        if (error == ErrorCode.Circular)
        {
            // Everyone in the circle has it from the others; who only reads it has it from there.
            return Book.Calculator.IsInCircle(f);
        }
        if (error == ErrorCode.NA && f.Tree is { } tree && Rewriter.Any(tree, n => n is CallNode { Name: "NA" }))
        {
            // It says "not there" because somebody wants it to.
            return false;
        }
        foreach (var source in FormulaTrace.Sources(Book, _sheet, row, col, out _))
        {
            foreach (var (r, c, v) in Book.Calculator.ValuesIn(source.Sheet, Eval.Trim(source.Sheet, source.Area)).Take(MostLooked))
            {
                if (v.IsError && !(source.Sheet == _sheet && r == row && c == col) && FormulaTrace.OwnerOf(source.Sheet, r, c) is not null)
                {
                    return false;
                }
            }
        }
        return true;
    }

    // ---- Formulas that are not like the others ----

    /// <summary>How many cells one after the other have the formula of the first one, going from a cell in one direction.</summary>
    private int Alike(int row, int col, int down, int right, Node like)
    {
        const int Enough = 4;
        var n = 0;
        while (n < Enough && Same(TreeAt(row + (down * (n + 1)), col + (right * (n + 1))), like))
        {
            n++;
        }
        return n;
    }

    /// <summary>In a table a whole column is worked out the same way: there the first and the last row count as well.</summary>
    private bool IsWorkedColumn(int row, int col)
    {
        if (Book.TableAt(_sheet, row, col) is not { } t || !t.DataArea.Contains(row, col))
        {
            return false;
        }
        if (!_worked.TryGetValue((t, col), out var isWorked))
        {
            _worked[(t, col)] = isWorked = t.ColumnXml.ElementAtOrDefault(col - t.Area.Col1)?.Elements().Any(e => e.Name.LocalName == "calculatedColumnFormula") == true;
        }
        return isWorked;
    }

    private readonly Dictionary<(TableInfo, int), bool> _worked = [];

    /// <summary>The formula all around a cell in one direction, and a cell that has it; null when they are not alike, or too few to say so.</summary>
    private (Node Tree, CellPos At)? Neighbours(int row, int col, int down, int right, int least)
    {
        var (before, after) = (TreeAt(row - down, col - right), TreeAt(row + down, col + right));
        if (before is null && after is null)
        {
            return null;
        }
        if (before is not null && Same(before, after) && Alike(row, col, -down, -right, before) + Alike(row, col, down, right, before) >= least)
        {
            return (before, new CellPos(row - down, col - right));
        }
        if (down == 0 || !IsWorkedColumn(row, col))
        {
            return null;
        }
        return before is not null && after is null && Alike(row, col, -1, 0, before) >= least ? (before, new CellPos(row - 1, col)) : after is not null && before is null && Alike(row, col, 1, 0, after) >= least ? (after, new CellPos(row + 1, col)) : null;
    }

    private Suspect? Differs(int row, int col, Node own)
    {
        const int Least = 3;
        foreach (var (down, right) in ((int, int)[])[(1, 0), (0, 1)])
        {
            if (Neighbours(row, col, down, right, Least) is not var (tree, at) || Same(tree, own)
                // A row of sums below its columns, or a column of its own: it is like those in the other direction.
                || Same(own, TreeAt(row - right, col - down)) || Same(own, TreeAt(row + right, col + down)) || AddsUpItsLine(own, row, col, down == 1))
            {
                continue;
            }
            return new Suspect(SuspectKind.Differs, new CellPos(row, col)) { Like = at };
        }
        return null;
    }

    /// <summary>A sum in the middle of a column, of what stands above it or below it.</summary>
    private static bool AddsUpItsLine(Node tree, int row, int col, bool isColumn)
    {
        var (any, all) = (false, true);
        Rewriter.Any(tree, n =>
        {
            if (n is AreaNode a)
            {
                any = true;
                all &= a.Sheet is null && a.At(row, col) is { } area && (isColumn ? area.Col1 == col && area.Col2 == col : area.Row1 == row && area.Row2 == row);
            }
            return false;
        });
        return any && all;
    }

    private Suspect? TypedOver(int row, int col)
    {
        foreach (var (down, right) in ((int, int)[])[(1, 0), (0, 1)])
        {
            if (Neighbours(row, col, down, right, down == 1 && IsWorkedColumn(row, col) ? 3 : 4) is not var (_, at))
            {
                continue;
            }
            if (GoesOnFrom(row + down, col + right, new CellPos(row, col)))
            {
                // A numbering or a running total that begins anew here: those after it go on from this number.
                continue;
            }
            // A whole row that somebody has typed is what it is meant to be.
            bool IsTypedToo(int r, int c) => r >= 0 && c >= 0 && _sheet.Cells.Get(r, c) is { Formula: null, Constant.IsNumber: true } && TreeAt(r - down, c - right) is { } b && Same(b, TreeAt(r + down, c + right));
            if (!IsTypedToo(row - right, col - down) && !IsTypedToo(row + right, col + down))
            {
                return new Suspect(SuspectKind.TypedOver, new CellPos(row, col)) { Like = at };
            }
        }
        return null;
    }

    /// <summary>The formula of a cell reads one other cell by itself.</summary>
    private bool GoesOnFrom(int row, int col, CellPos one) => TreeAt(row, col) is { } tree && Rewriter.Any(tree, n => n is AreaNode { Sheet: null } a && a.At(row, col) == Area.Of(one.Row, one.Col));

    // ---- Sums that stop short ----

    private static bool IsSum(string function) => function is "SUM" or "AVERAGE" or "MIN" or "MAX" or "COUNT" or "PRODUCT" or "MEDIAN" or "SUBTOTAL" or "AGGREGATE";

    private Suspect? Omits(int row, int col, Node tree)
    {
        AreaNode? one = null;
        var count = 0;
        Rewriter.Any(tree, n =>
        {
            if (n is CallNode c && IsSum(c.Name) && c.Args.OfType<AreaNode>().ToList() is { Count: > 0 } areas)
            {
                count += areas.Count;
                one = areas[0];
            }
            return false;
        });
        if (count != 1 || one is not { Sheet: null, Shape: AreaShape.Range } a || a.At(row, col) is not { } area || (area.Rows == 1) == (area.Cols == 1))
        {
            return null;
        }
        var isColumn = area.Cols == 1;
        if (isColumn ? a.Row1.Abs != a.Row2.Abs : a.Col1.Abs != a.Col2.Abs)
        {
            // B$2:B5, B$2:B6…: a sum that goes along.
            return null;
        }
        var (down, right) = isColumn ? (1, 0) : (0, 1);
        if (Same(tree, TreeAt(row - down, col - right)) || Same(tree, TreeAt(row + down, col + right)))
        {
            // Of the last three months, of the last seven days: the next one adds up the next ones.
            return null;
        }
        // From the end of what is added up to the formula itself, when it stands in the same line.
        var (last, line) = (isColumn ? area.Row2 : area.Col2, isColumn ? area.Col1 : area.Row1);
        var isBelow = isColumn ? col == line && row > last : row == line && col > last;
        CellPos Place(int i) => isColumn ? new(i, line) : new(line, i);
        var like = Place(last);
        var n = 0;
        while (n < 1000 && !(isBelow && last + n + 1 == (isColumn ? row : col)) && IsMore(Place(last + n + 1), like))
        {
            n++;
        }
        if (n == 0 || !isBelow && (area.Count < 4 || n > area.Count || IsMore(Place((isColumn ? area.Row1 : area.Col1) - 1), like)))
        {
            // From elsewhere a part of a list may be meant: only a list whose end is missing is told of.
            return null;
        }
        var first = Place(last + 1);
        if (Users(first).Any(f => !(f.Row == row && f.Col == col && f.Sheet == _sheet) && f.Tree is { } other && AddsUp(other, f, first)))
        {
            // Another sum has them: the list has parts.
            return null;
        }
        var end = Place(last + n);
        var left = new Area(first.Row, first.Col, end.Row, end.Col);
        if (Rewriter.Any(tree, x => x is NameNode or TableNode || x is AreaNode b && !ReferenceEquals(b, one) && b.Sheet?.Book is null && (b.Sheet is null || Book.FindSheet(b.Sheet.Name) == _sheet) && b.At(row, col)?.Overlaps(left) == true))
        {
            // =SUM(D2:D5)-D6: it has not forgotten the last one, it does something else with it.
            return null;
        }
        return new Suspect(SuspectKind.Omits, new CellPos(row, col)) { Range = area, Left = left };
    }

    /// <summary>The cell goes on with the list: another number of the same kind.</summary>
    private bool IsMore(CellPos at, CellPos like)
    {
        if (at.Row < 0 || at.Col < 0 || at.Row >= A1.MaxRows || at.Col >= A1.MaxCols || _sheet.Cells.Get(at.Row, at.Col) is not { IsBlank: false } cell || _sheet.Cells.Get(like.Row, like.Col) is not { IsBlank: false } other)
        {
            return false;
        }
        NumberFormat own = NumberFormat.For(Book.Styles[cell.Style].Format), its = NumberFormat.For(Book.Styles[other.Style].Format);
        return own.IsDate == its.IsDate && own.IsPercent == its.IsPercent && (cell.Formula is null ? cell.Constant.IsNumber : other.Formula is not null && Same(TreeAt(at.Row, at.Col), TreeAt(like.Row, like.Col)));
    }

    /// <summary>Some formulas that read a cell: enough to know what it is for. What a hidden one does with it is nobody's business.</summary>
    private IEnumerable<Formula> Users(CellPos at) => Book.Calculator.SomeUsersOf(_sheet, at.Row, at.Col).Where(f => f.Sheet is not null && !IsHidden(f)).Take(50);

    /// <summary>A formula adds up the cell, or does the like with its number; a condition or a list one looks something up in is something else.</summary>
    private bool AddsUp(Node tree, Formula f, CellPos at)
    {
        bool Has(Node arg)
        {
            var (home, area) = arg switch
            {
                ParenNode p when Has(p.Arg) => (_sheet, Area.Of(at.Row, at.Col)),
                AreaNode a => (a.Sheet is null ? f.Sheet : a.Sheet is { Book: null, Last: null } ? Book.FindSheet(a.Sheet.Name) : null, a.At(f.Row, f.Col)),
                TableNode t when Book.Resolve(t, f.Sheet!, f.Row, f.Col) is { IsSimple: true } r => (r.Sheet, r.Area),
                NameNode { Sheet: null or { Book: null } } n when Book.FindName(n.Name, n.Sheet is null ? f.Sheet : Book.FindSheet(n.Sheet.Name)) is { Tree: AreaNode { Sheet: { Book: null, Last: null } on } b } => (Book.FindSheet(on.Name), b.At(f.Row, f.Col)),
                _ => ((Sheet?)null, (Area?)null),
            };
            return home == _sheet && area is { } its && its.Contains(at.Row, at.Col);
        }
        return Rewriter.Any(tree, n => n is CallNode c && c.Name switch
        {
            "SUMIF" or "AVERAGEIF" => c.Args.Count > 2 ? Has(c.Args[2]) : c.Args.Count > 0 && Has(c.Args[0]),
            "SUMIFS" or "AVERAGEIFS" or "MAXIFS" or "MINIFS" or "LARGE" or "SMALL" => c.Args.Count > 0 && Has(c.Args[0]),
            "SUMPRODUCT" or "STDEV" or "STDEV.S" or "STDEV.P" or "STDEVP" or "VAR" or "VAR.S" or "VAR.P" or "VARP" => c.Args.Any(Has),
            var name => IsSum(name) && c.Args.Any(Has),
        });
    }

    // ---- Numbers and days that are texts ----

    /// <summary>What a text would be if it were typed; null when it stays a text, or when it is a code and not a number: 0012, +36 30…, the number of an account.</summary>
    internal static (CellValue Value, string? Format, bool IsDay)? Meant(string text, Workbook book)
    {
        var s = text.Trim().Trim((char)160);
        if (IsAmbiguous(s, book.Culture))
        {
            return null;
        }
        if (s.Length is 0 or > 40 || s[0] is '+' or '\'' || s[0] == '0' && s.Length > 1 && char.IsAsciiDigit(s[1]) || s.Count(char.IsAsciiDigit) is 0 or > 15)
        {
            return null;
        }
        var p = InputParser.Parse(s, book.Culture, book.Date1904, book.Now());
        return p.Value.IsNumber ? (p.Value, p.Format, p.Format is { } code && NumberFormat.For(code).IsDate) : null;
    }

    /// <summary>
    /// A number that others may mean in another way. 1.500 is one and a half where somebody types it, but one thousand five hundred where a bank writes it: a mistake of a thousand times the amount is worse than a
    /// text that stays one. (12) may be a number below zero or a remark, and 12E3 a part number.
    /// </summary>
    private static bool IsAmbiguous(string s, System.Globalization.CultureInfo culture)
    {
        if (s.Contains('(') || Enumerable.Range(1, Math.Max(0, s.Length - 2)).Any(i => s[i] is 'e' or 'E' && char.IsAsciiDigit(s[i - 1]) && (char.IsAsciiDigit(s[i + 1]) || s[i + 1] is '+' or '-')))
        {
            return true;
        }
        var other = culture.NumberFormat.NumberDecimalSeparator == "," ? '.' : ',';
        var at = s.IndexOf(other);
        // One such sign alone, three digits after it, and one to three before it. Where it parts thousands anyway, there is no doubt.
        return other == '.' && at > 0 && s.LastIndexOf(other) == at && s.Skip(at + 1).TakeWhile(char.IsAsciiDigit).Count() == 3 && s.Take(at).Reverse().TakeWhile(char.IsAsciiDigit).Count() is >= 1 and <= 3 && !s.Contains(':');
    }

    private Suspect? AsText(int row, int col, string text)
    {
        if (Meant(text, Book) is not { } meant || Book.TableAt(_sheet, row, col) is { HeaderRows: > 0 } t && row == t.Area.Row1)
        {
            return null;
        }
        var (numbers, others, isFirst) = (0, 0, true);
        bool? isNextNumber = null;
        // Up to the head of the list, which may be any text, and down.
        for (var step = -1; step <= 1; step += 2)
        {
            for (var i = 1; i <= Around; i++)
            {
                var r = row + (step * i);
                var stands = r < 0 || r >= A1.MaxRows ? Stands.Nothing : StandsAt(r, col);
                if (stands == Stands.Nothing)
                {
                    break;
                }
                isFirst &= step > 0;
                var isNumber = stands is Stands.Number or Stands.Day;
                if (step > 0 && i == 1)
                {
                    isNextNumber = isNumber;
                }
                if (isNumber && (stands == Stands.Day) == meant.IsDay)
                {
                    numbers++;
                }
                else if (isNumber || stands == Stands.Words && !(step < 0 && (r == 0 || _sheet.ValueAt(r - 1, col).IsEmpty || IsHead(r, col))))
                {
                    others++;
                }
            }
        }
        if (isFirst && isNextNumber == true)
        {
            // The year above its numbers.
            return null;
        }
        var kind = meant.IsDay ? SuspectKind.TextDate : SuspectKind.TextNumber;
        return numbers >= 2 && others == 0 || !meant.IsDay && Users(new CellPos(row, col)) is var users && users.Any(f => f.Tree is { } tree && AddsUp(tree, f, new CellPos(row, col))) ? new Suspect(kind, new CellPos(row, col)) : null;
    }

    /// <summary>What stands in a cell, as far as its neighbours want to know. Each of them asks, so it is only looked up once.</summary>
    private enum Stands : byte
    {
        Nothing,
        Number,
        Day,

        /// <summary>A text that would be a number or a day.</summary>
        Text,
        Words,
        Other,
    }

    private Stands StandsAt(int row, int col)
    {
        var key = Sheet.Key(row, col);
        if (!_stands.TryGetValue(key, out var stands))
        {
            var v = _sheet.ValueAt(row, col);
            _stands[key] = stands = v.IsEmpty ? Stands.Nothing : v.IsNumber ? NumberFormat.For(Book.Styles[_sheet.StyleAt(row, col)].Format).IsDate ? Stands.Day : Stands.Number
                : !v.IsText ? Stands.Other : Meant(v.Text, Book) is null ? Stands.Words : Stands.Text;
        }
        return stands;
    }

    private readonly Dictionary<long, Stands> _stands = [];

    private bool IsHead(int row, int col) => Book.TableAt(_sheet, row, col) is { HeaderRows: > 0 } t && row == t.Area.Row1 || _sheet.Filters.Any(f => f.Area.Row1 == row && f.Area.Contains(row, col));

    /// <summary>The cells above and below one that are suspected of the same, up to the next one that is empty; those a filter hides are not among them.</summary>
    public IReadOnlyList<CellPos> Together(Suspect one, int most = 100_000)
    {
        var all = new List<CellPos> { one.At };
        for (var step = -1; step <= 1; step += 2)
        {
            for (var r = one.At.Row + step; r >= 0 && r < A1.MaxRows && all.Count < most && !_sheet.ValueAt(r, one.At.Col).IsEmpty; r += step)
            {
                WorkGuard.Tick();
                if (!(_sheet.Cells.Props(r).Hidden && _sheet.IsFilteredRow(r)) && At(r, one.At.Col)?.Kind == one.Kind)
                {
                    all.Add(new CellPos(r, one.At.Col));
                }
            }
        }
        all.Sort((a, b) => a.Row.CompareTo(b.Row));
        return all;
    }
}
