// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Common.Forms;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Model;

/// <summary>An edit the program does not carry out, with the key of the text that tells the user why.</summary>
public sealed class EditRefusedException(string key, params object[] args) : Exception(key)
{
    public string Key { get; } = key;

    public object[] Args { get; } = args;

    /// <summary>The sheet that has refused it, when that is not the one in front.</summary>
    public string? On { get; init; }

    /// <summary>A protection was in the way, or a password was not the right one: Excel says the same.</summary>
    internal bool IsOfProtection => Key is "refused.protected" or "refused.protectedPassword" or "refused.structure" or "refused.isProtected" or "refused.passwordNeeded" or "refused.passwordWrong" or "refused.passwordKind" or "refused.passwordLong";
}

/// <summary>The kinds of files a workbook is read from; what is in the file counts, not what it is called.</summary>
public enum BookSource
{
    /// <summary>An ordinary workbook (.xlsx and the like), or none at all.</summary>
    Excel,

    /// <summary>From before 2007 (.xls).</summary>
    Old,

    /// <summary>A binary workbook (.xlsb).</summary>
    Binary,

    /// <summary>LibreOffice's kind (.ods).</summary>
    OpenDocument,

    /// <summary>The XML workbook of Excel 2003, which other programs write as well.</summary>
    Xml,

    /// <summary>A web page with a table.</summary>
    Web,

    /// <summary>Plain text, divided by semicolons, commas or tabs.</summary>
    Text,
}

/// <summary>
/// The open workbook. Everything that changes it goes through the methods below inside a <see cref="History.Run"/>,
/// which is why any edit can be undone without knowing what it was.
/// </summary>
public sealed class Workbook
{
    private Dictionary<string, Sheet>? _sheetsByName;
    private Dictionary<string, List<DefinedName>>? _namesByName;

    public Workbook(CultureInfo culture)
    {
        Culture = culture;
        Calculator = new Calculator(this);
        Relations = new Relations(this);
        History.Changed += _ =>
        {
            Settle();
            Changed?.Invoke();
        };
        History.MayStep = (step, forward) => _hasPassword || LocksInWay(step, forward).Count == 0;
    }

    /// <summary>A new, empty workbook with one sheet.</summary>
    public static Workbook Create(CultureInfo culture, string sheetName)
    {
        var book = new Workbook(culture);
        book.Sheets.Add(new Sheet(book, sheetName) { SheetId = 1, Changed = true });
        return book;
    }

    /// <summary>After every edit, undo and redo, with the results already worked out.</summary>
    public event Action? Changed;

    public List<Sheet> Sheets
    {
        get
        {
            Seen();
            return field;
        }
    } = [];

    // ---- In the hands of another thread ----

    /// <summary>
    /// The thread that is changing the workbook while the window goes on; 0 when none is. As long as it does, everybody else has to keep
    /// away from it: they would see half of a change, or a list that is being written.
    /// </summary>
    private int _holder;

    /// <summary>For tests: called when somebody looks at a workbook that another thread is changing. Only builds for testing keep watch.</summary>
    public static Action? Trespassed { get; set; }

    /// <summary>From now on it belongs to this thread alone, until <see cref="LetGo"/>.</summary>
    public void Hold()
    {
        if (Interlocked.CompareExchange(ref _holder, Environment.CurrentManagedThreadId, 0) != 0)
        {
            throw new InvalidOperationException("The workbook is being changed already.");
        }
    }

    public void LetGo() => Volatile.Write(ref _holder, 0);

    /// <summary>A thread is changing it at the moment.</summary>
    public bool IsHeld => Volatile.Read(ref _holder) != 0;

    /// <summary>Tells when somebody comes too near (<see cref="Trespassed"/>).</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    internal void Seen()
    {
        if (_holder != 0 && _holder != Environment.CurrentManagedThreadId)
        {
            Trespassed?.Invoke();
        }
    }

    /// <summary>From about so many cells on, an edit can take long enough to be noticed.</summary>
    public const int Many = 50_000;

    /// <summary>It has so many cells that an edit may take a while.</summary>
    public bool IsLarge => Sheets.Sum(s => (long)s.Cells.Count) > Many;

    /// <summary>The sheet the file was left on.</summary>
    public Sheet? ActiveSheet => int.TryParse((string?)Xml?.Element(Xml.Name.Namespace + "bookViews")?.Elements().FirstOrDefault()?.Attribute("activeTab") ?? "0", out var i) ? Sheets.ElementAtOrDefault(i) : null;

    public StyleTable Styles { get; internal set; } = new();

    public History History { get; } = new();

    public Calculator Calculator
    {
        get
        {
            Seen();
            return field;
        }
    }

    /// <summary>How long the formulas of colouring and input rules take, and which ones are given up.</summary>
    public RuleTimes RuleTimes { get; } = new();

    /// <summary>Notes which cells are written while steps are recorded or played.</summary>
    internal Macros.FreshCells? Fresh { get; set; }

    /// <summary>The language of numbers, dates and function results.</summary>
    public CultureInfo Culture { get; set; }

    public bool Date1904 { get; internal set; }

    /// <summary>The clock (tests set their own).</summary>
    public Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public IReadOnlyList<DefinedName> Names
    {
        get
        {
            Seen();
            return field;
        }
        internal set;
    } = [];

    public IReadOnlyList<TableInfo> Tables
    {
        get
        {
            Seen();
            return field;
        }
        internal set;
    } = [];

    /// <summary>The file as it was read, with every part this program does not interpret.</summary>
    public OoxmlPackage? Package
    {
        get
        {
            Seen();
            return field;
        }
        internal set;
    }

    /// <summary>The recorded steps kept in the file.</summary>
    public IReadOnlyList<Macros.StoredRecording> Recordings => _recordings.In(Package);

    private readonly Files.OwnData<Macros.StoredRecording> _recordings = new(Macros.RecordingStore.Read);

    /// <summary>What the file says about the forms of its tables; see <see cref="FormOf"/>.</summary>
    internal IReadOnlyList<FormLayout> Forms => _forms.In(Package);

    private readonly Files.OwnData<FormLayout> _forms = new(Matrix.Sheets.Forms.FormStore.Read);

    /// <summary>
    /// How the form of a table looks; null when nobody has changed anything about it. It is found by the name of the table, or
    /// by its number when another program has given it another name; a table that has nothing else in common with it is another one.
    /// </summary>
    public FormLayout? FormOf(TableInfo table)
    {
        var forms = Forms;
        return forms.Count == 0 ? null : forms.FirstOrDefault(f => string.Equals(f.Table, table.Name, StringComparison.OrdinalIgnoreCase))
            ?? forms.FirstOrDefault(f => f.Id > 0 && f.Id == table.Id && FindTable(f.Table) is null && f.Fields.Any(x => table.ColumnIndex(x.Column) >= 0));
    }

    private Slicers.BookSlicers? _slicers;

    /// <summary>The slicers and timelines on the sheets.</summary>
    public Slicers.BookSlicers Slicers => _slicers is { } s && ReferenceEquals(s.Package, Package) && s.SheetParts.SequenceEqual(Sheets.Select(x => x.Part)) ? s : _slicers = new Slicers.BookSlicers(this);

    private OtherBooks? _others;

    private readonly Dictionary<object, OtherBook> _knownOthers = new(ReferenceEqualityComparer.Instance);

    /// <summary>The other workbooks its formulas read, with the values they had when they were read last.</summary>
    public OtherBooks Others => _others is { } o && ReferenceEquals(o.Package, Package) && ReferenceEquals(o.Xml, Xml) ? o : _others = new OtherBooks(Package, Xml, Culture, _knownOthers);

    private (OtherBooks? Others, FormulaSyntax Plain, FormulaSyntax All)? _syntax;

    /// <summary>How people write formulas here: in the language of the workbook, and other workbooks by their names.</summary>
    public FormulaSyntax Syntax
    {
        get
        {
            var plain = FormulaSyntax.For(Culture.TwoLetterISOLanguageName);
            if (Package is null || Others is not { IsEmpty: false } others)
            {
                return plain;
            }
            if (_syntax is not { } known || known.Others != others || known.Plain != plain)
            {
                _syntax = known = (others, plain, plain with { BookShown = others.Shown, BookMeant = others.Meant });
            }
            return known.All;
        }
    }

    private GroupingWay? _groupingWay;

    /// <summary>How GROUPBY and PIVOTBY do what no description says; a file with results of theirs shows how its Excel does it.</summary>
    public GroupingWay GroupingWay
    {
        get => _groupingWay ?? new GroupingWay(Culture.TwoLetterISOLanguageName == "hu", true, false);
        internal set => _groupingWay = value;
    }

    /// <summary>How the tables hang together, and what is asked of their columns.</summary>
    public Relations Relations { get; }

    /// <summary>The workbook part's XML; its sheets and names are written anew from the model.</summary>
    internal XElement? Xml { get; set; }

    /// <summary>The common texts of the file as it was read.</summary>
    internal Files.SharedStrings? Strings { get; set; }

    /// <summary>Things the file holds that are kept, but not shown or not calculated.</summary>
    public IReadOnlyList<string> Notices { get; internal set; } = [];

    /// <summary>What kind of file it was read from.</summary>
    public BookSource Source { get; internal set; }

    /// <summary>It was read from a file of a kind that is never written (from before 2007, a binary one, or one of another program): it can only be saved as a new one.</summary>
    public bool IsOld => Source is not (BookSource.Excel or BookSource.Text);

    /// <summary>That file was a binary workbook (.xlsb).</summary>
    public bool IsBinary => Source == BookSource.Binary;

    /// <summary>What such a file has and this workbook has not, as the ends of the keys of its texts ("Old_…").</summary>
    public IReadOnlyList<string> Lost { get; internal set; } = [];

    /// <summary>How many of its formulas are here only as their last results.</summary>
    public int LostFormulas { get; internal set; }

    // ---- Finding ----

    public Sheet? FindSheet(string name)
    {
        if (_sheetsByName is null)
        {
            _sheetsByName = new(StringComparer.OrdinalIgnoreCase);
            foreach (var s in Sheets)
            {
                _sheetsByName.TryAdd(s.Name, s);
            }
        }
        return _sheetsByName.GetValueOrDefault(name);
    }

    /// <summary>A defined name; the sheet's own names come before the workbook's.</summary>
    public DefinedName? FindName(string name, Sheet? home) => FindNames(name) is { Count: > 0 } found ? found.FirstOrDefault(n => n.Scope == home && home is not null) ?? found.FirstOrDefault(n => n.Scope is null) : null;

    /// <summary>All that are called so, on whatever sheet.</summary>
    internal IReadOnlyList<DefinedName> FindNames(string name)
    {
        if (_namesByName is null)
        {
            _namesByName = new(StringComparer.OrdinalIgnoreCase);
            foreach (var n in Names)
            {
                if (!_namesByName.TryGetValue(n.Name, out var list))
                {
                    _namesByName[n.Name] = list = [];
                }
                list.Add(n);
            }
        }
        return _namesByName.TryGetValue(name, out var found) ? found : [];
    }

    public TableInfo? FindTable(string name) => Tables.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

    public TableInfo? TableAt(Sheet sheet, int row, int col) => Tables.FirstOrDefault(t => t.Sheet == sheet && t.Area.Contains(row, col));

    /// <summary>The cells a table reference means for a formula at a place.</summary>
    public RefVal? Resolve(TableNode node, Sheet home, int row, int col)
    {
        var table = node.Table.Length == 0 ? TableAt(home, row, col) : FindTable(node.Table);
        if (table is null)
        {
            return null;
        }
        var first = node.FirstColumn is null ? 0 : table.ColumnIndex(node.FirstColumn);
        var last = node.LastColumn is not null ? table.ColumnIndex(node.LastColumn) : node.FirstColumn is null ? table.Columns.Count - 1 : first;
        if (first < 0 || last < 0)
        {
            return null;
        }
        if (first > last)
        {
            (first, last) = (last, first);
        }
        var data = table.DataArea;
        int r1, r2;
        if (node.Items == TableItems.ThisRow)
        {
            if (row < data.Row1 || row > data.Row2)
            {
                return null;
            }
            r1 = r2 = row;
        }
        else
        {
            var items = node.Items == TableItems.None ? TableItems.Data : node.Items;
            r1 = int.MaxValue;
            r2 = -1;
            if (items.HasFlag(TableItems.Headers) && table.HeaderRows > 0)
            {
                r1 = table.Area.Row1;
                r2 = r1;
            }
            if (items.HasFlag(TableItems.Data))
            {
                r1 = Math.Min(r1, data.Row1);
                r2 = Math.Max(r2, data.Row2);
            }
            if (items.HasFlag(TableItems.Totals) && table.TotalsRows > 0)
            {
                r1 = Math.Min(r1, table.Area.Row2);
                r2 = table.Area.Row2;
            }
            if (r2 < 0)
            {
                return null;
            }
        }
        return new RefVal(table.Sheet, new Area(r1, table.Area.Col1 + first, r2, table.Area.Col1 + last));
    }

    // ---- Changing; only inside History.Run ----

    /// <summary>How often cells have come to another place: rows or columns were put in or taken out.</summary>
    public int Moves { get; private set; }

    /// <summary>Forgets what is worked out from sheets, names and tables, and has everything calculated again.</summary>
    /// <param name="moved">Cells have gone to other places, too.</param>
    private void Structure(bool moved = false)
    {
        Moves += moved ? 1 : 0;
        _sheetsByName = null;
        _namesByName = null;
        if (moved)
        {
            Relations.CellsMoved();
        }
        Calculator.StructureChanged();
    }

    /// <summary>Has the results worked out in the middle of a step, for those who want to look at them before it is finished.</summary>
    internal void Settle()
    {
        foreach (var s in Sheets)
        {
            s.ForgetExtent();
        }
        Calculator.Recalculate();
    }

    /// <summary>A list that grows to millions without ever being copied, and takes next to nothing for one entry.</summary>
    private sealed class Blocks<T>
    {
        private const int Bits = 11;
        private const int Size = 1 << Bits;

        private readonly List<T[]> _blocks = [new T[1]];

        public int Count { get; private set; }

        public T this[int i] => _blocks[i >> Bits][i & (Size - 1)];

        public void Add(T one)
        {
            var at = Count & (Size - 1);
            if (at == 0 && Count > 0)
            {
                _blocks.Add(new T[Size]);
            }
            else if (at == _blocks[^1].Length)
            {
                var last = _blocks[^1];
                Array.Resize(ref last, Math.Min(Size, at * 4));
                _blocks[^1] = last;
            }
            _blocks[^1][at] = one;
            Count++;
        }
    }

    /// <summary>Rows that get other properties, one after the other: a filter hides them by the hundred thousand.</summary>
    private sealed class RowChanges(Sheet sheet) : IChange
    {
        private readonly Blocks<(int Row, RowProps Old, RowProps Now)> _all = new();

        public bool IsOf(Sheet other) => ReferenceEquals(other, sheet);

        public void Do(int row, RowProps old, RowProps now)
        {
            using var pause = StopSign.Hold();
            Set(row, old, now);
            _all.Add((row, old, now));
        }

        public void Redo()
        {
            for (var i = 0; i < _all.Count; i++)
            {
                var (row, old, now) = _all[i];
                Set(row, old, now);
            }
        }

        public void Undo()
        {
            for (var i = _all.Count - 1; i >= 0; i--)
            {
                var (row, old, now) = _all[i];
                Set(row, now, old);
            }
        }

        private void Set(int row, RowProps from, RowProps to)
        {
            sheet.Cells.SetProps(row, to);
            sheet.Changed = true;
            sheet.ForgetOutline();
            if (from.Hidden != to.Hidden)
            {
                sheet.Book.Calculator.VisibilityChanged();
            }
        }
    }

    /// <summary>
    /// Cells of a sheet that get something else, one after the other. Sorting a long list moves millions: they are kept in blocks,
    /// not each as an object of its own.
    /// </summary>
    private sealed class CellChanges(Sheet sheet) : IChange
    {
        private readonly Blocks<(int Row, int Col, Cell? Old, Cell? Now)> _all = new();

        public Sheet Sheet => sheet;

        public bool IsOf(Sheet other) => ReferenceEquals(other, sheet);

        /// <summary>What was in each of the cells before.</summary>
        public void Before(Dictionary<(int Row, int Col), Cell?> all)
        {
            for (var i = 0; i < _all.Count; i++)
            {
                all.TryAdd((_all[i].Row, _all[i].Col), _all[i].Old);
            }
        }

        /// <summary>Makes a change and keeps it.</summary>
        public void Do(int row, int col, Cell? old, Cell? now)
        {
            using var pause = StopSign.Hold();
            Put(row, col, old, now);
            _all.Add((row, col, old, now));
        }

        public void Redo()
        {
            for (var i = 0; i < _all.Count; i++)
            {
                var (row, col, old, now) = _all[i];
                Put(row, col, old, now);
            }
        }

        public void Undo()
        {
            for (var i = _all.Count - 1; i >= 0; i--)
            {
                var (row, col, old, now) = _all[i];
                Put(row, col, now, old);
            }
        }

        private void Put(int row, int col, Cell? from, Cell? to)
        {
            sheet.Cells.Set(row, col, to);
            sheet.Changed = true;
            sheet.Book.Calculator.CellChanged(sheet, row, col, from, to);
            sheet.Book.Relations.CellChanged(sheet, row, col, from, to);
        }
    }

    /// <summary>The cells that have something else in them than before a step that has just been done; looks do not count.</summary>
    internal static IEnumerable<(Sheet Sheet, IReadOnlyCollection<(int Row, int Col)> Cells)> WrittenBy(Step step)
    {
        foreach (var on in step.Changes.OfType<CellChanges>().GroupBy(c => c.Sheet).ToList())
        {
            var before = new Dictionary<(int Row, int Col), Cell?>();
            foreach (var c in on)
            {
                c.Before(before);
            }
            yield return (on.Key, [.. before.Where(b => !HasSame(b.Value, on.Key.Cells.Get(b.Key.Row, b.Key.Col))).Select(b => b.Key)]);
        }
    }

    private static bool HasSame(Cell? a, Cell? b) => ReferenceEquals(a?.Formula, b?.Formula) && (a?.Constant ?? CellValue.Empty).Equals(b?.Constant ?? CellValue.Empty);

    /// <summary>Puts a cell in its place (null takes it out).</summary>
    public void Put(Sheet sheet, int row, int col, Cell? cell)
    {
        // For macros: what one step of theirs does to the cells has an end as well.
        Formulas.WorkGuard.Tick(4);
        if (cell is { IsBlank: true, Style: 0 } && (sheet.Cells.Props(row).Style ?? sheet.ColumnAt(col)?.Style ?? 0) == 0)
        {
            cell = null;
        }
        var old = sheet.Cells.Get(row, col);
        if (!ReferenceEquals(old, cell))
        {
            Fresh?.Put(old, cell);
            if (History.Last is CellChanges last && last.IsOf(sheet))
            {
                last.Do(row, col, old, cell);
                History.Added();
                return;
            }
            var first = new CellChanges(sheet);
            History.Do(first);
            first.Do(row, col, old, cell);
        }
    }

    public void PutRow(Sheet sheet, int row, RowProps props)
    {
        Formulas.WorkGuard.Tick(4);
        var old = sheet.Cells.Props(row);
        if (old == props)
        {
            return;
        }
        if (old.Hidden != props.Hidden || old.Height != props.Height)
        {
            SizesChanging?.Invoke(sheet);
        }
        if (History.Last is RowChanges last && last.IsOf(sheet))
        {
            last.Do(row, old, props);
            History.Added();
            return;
        }
        var first = new RowChanges(sheet);
        History.Do(first);
        first.Do(row, old, props);
    }

    /// <summary>Gives a run of columns new properties; the ones around them are split off as needed.</summary>
    public void PutColumns(Sheet sheet, int first, int last, Func<ColSpan, ColSpan> change)
    {
        var result = new List<ColSpan>();
        var next = first;
        void Gap(int to)
        {
            if (next <= to)
            {
                result.Add(change(new ColSpan(next, to)));
                next = to + 1;
            }
        }
        foreach (var c in sheet.Columns)
        {
            if (c.Last < first)
            {
                result.Add(c);
                continue;
            }
            if (c.First > last)
            {
                Gap(last);
                result.Add(c);
                continue;
            }
            Gap(c.First - 1);
            if (c.First < first)
            {
                result.Add(c with { Last = first - 1 });
            }
            var (a, b) = (Math.Max(c.First, first), Math.Min(c.Last, last));
            result.Add(change(c with { First = a, Last = b }));
            next = b + 1;
            if (c.Last > last)
            {
                result.Add(c with { First = last + 1 });
            }
        }
        Gap(last);
        // Neighbours that have become the same are joined again.
        var joined = new List<ColSpan>();
        foreach (var c in result.Where(c => c is { Width: not null } or { Hidden: true } or { Style: not null } or { Outline: > 0 } or { Attributes: not null }))
        {
            if (joined.Count > 0 && joined[^1].Last + 1 == c.First && joined[^1] with { First = 0, Last = 0 } == c with { First = 0, Last = 0 })
            {
                joined[^1] = joined[^1] with { Last = c.Last };
            }
            else
            {
                joined.Add(c);
            }
        }
        SetColumns(sheet, joined);
    }

    /// <summary>Told before a row or a column of a sheet gets another size, or is hidden or shown.</summary>
    internal Action<Sheet>? SizesChanging { get; set; }

    internal void SetColumns(Sheet sheet, IReadOnlyList<ColSpan> columns)
    {
        SizesChanging?.Invoke(sheet);
        var old = sheet.Columns;
        void Set(IReadOnlyList<ColSpan> c)
        {
            sheet.Columns = c;
            sheet.Changed = true;
            sheet.ForgetOutline();
        }
        History.Do(() => Set(columns), () => Set(old));
    }

    public void SetMerges(Sheet sheet, IReadOnlyList<Area> merges)
    {
        var old = sheet.Merges;
        void Set(IReadOnlyList<Area> m)
        {
            Calculator.MergesChanged(sheet, sheet.Merges.Except(m).Concat(m.Except(sheet.Merges)));
            sheet.Merges = m;
            sheet.Changed = true;
        }
        History.Do(() => Set(merges), () => Set(old));
    }

    /// <summary>Replaces one element of the sheet's XML (null removes it).</summary>
    public void SetXml(Sheet sheet, string name, XElement? element)
    {
        if (element is null && sheet.Element(name) is null)
        {
            return;
        }
        SetXml(sheet, Sheet.With(sheet.Xml, name, element));
    }

    internal void SetXml(Sheet sheet, XElement xml)
    {
        var old = sheet.Xml;
        void Set(XElement x)
        {
            sheet.Xml = x;
            sheet.Changed = true;
            sheet.ForgetOutline();
        }
        History.Do(() => Set(xml), () => Set(old));
    }

    public void SetNames(IReadOnlyList<DefinedName> names)
    {
        var old = Names;
        // A filter notes its area under a name that no formula can use: in a long list that is no reason to look through all formulas.
        static IEnumerable<DefinedName> Used(IReadOnlyList<DefinedName> n) => n.Where(x => !x.Name.Equals("_xlnm._FilterDatabase", StringComparison.OrdinalIgnoreCase));
        var matters = !Used(old).SequenceEqual(Used(names));
        void Set(IReadOnlyList<DefinedName> n)
        {
            Names = n;
            _namesByName = null;
            if (matters)
            {
                Structure();
            }
        }
        History.Do(() => Set(names), () => Set(old));
    }

    internal void SetTables(IReadOnlyList<TableInfo> tables)
    {
        var old = Tables;
        void Set(IReadOnlyList<TableInfo> t)
        {
            Tables = t;
            Structure();
        }
        History.Do(() => Set(tables), () => Set(old));
    }

    /// <summary>Puts a changed copy of the file's parts in place of the old ones.</summary>
    internal void SetPackage(OoxmlPackage package)
    {
        var old = Package;
        History.Do(() => Package = package, () => Package = old);
    }

    /// <summary>The folder at which addresses of other workbooks begin that do not say one; null as long as there is none. It stays the same when the workbook is saved elsewhere: the addresses in the new file are changed then.</summary>
    public string? HomeFolder { get; set; }

    /// <summary>The same when the values of other workbooks are in it that have just been read: the formulas that ask for them are worked out anew.</summary>
    /// <param name="package">The parts, the new values among them.</param>
    /// <param name="isNew">Which one has been read.</param>
    /// <param name="tell">Tells the new one what the file has no words for.</param>
    /// <param name="part">Its part.</param>
    internal void SetOthers(OoxmlPackage package, Func<OtherBook, bool> isNew, Action<OtherBook> tell, string part)
    {
        var (old, before) = (Package, Calculator.OthersNow());
        var now = new OtherBook(package, part, Culture);
        tell(now);
        _knownOthers[package.Identity(part)!] = now;
        History.Do(() =>
        {
            Package = package;
            Calculator.OthersChanged(isNew);
        }, () =>
        {
            Package = old;
            Calculator.OthersBack(before);
        });
    }

    /// <summary>Replaces the XML of the workbook itself.</summary>
    internal void SetBookXml(XElement xml)
    {
        var old = Xml;
        History.Do(() => Xml = xml, () => Xml = old);
    }

    /// <summary>The names of the styles of cells. What they look like is only ever added to; which of it has a name can be undone.</summary>
    internal void SetCellStyles(XElement list)
    {
        var old = Styles.CellStylesXml ?? new XElement(Sheet.Ns + "cellStyles", new XAttribute("count", 1), new XElement(Sheet.Ns + "cellStyle", new XAttribute("name", "Normal"), new XAttribute("xfId", 0), new XAttribute("builtinId", 0)));
        // Each time a copy: the list of the file is a part of a larger XML.
        History.Do(() => Styles.SetCellStyles(new XElement(list)), () => Styles.SetCellStyles(new XElement(old)));
    }

    // ---- Protection ----

    /// <summary>"workbookProtection"; null when there is none.</summary>
    internal XElement? Lock => Xml?.Element(Sheet.Ns + "workbookProtection");

    /// <summary>Sheets cannot be added, taken out, renamed, moved, hidden or shown.</summary>
    public bool IsStructureLocked => Sheet.Flag(Lock, "lockStructure", false);

    public bool HasStructurePassword => PasswordSum.IsIn(Lock, "workbook");

    /// <summary>The protection that was taken off last, with the right password.</summary>
    internal XElement? LastLock { get; set; }

    private bool _hasPassword;

    /// <summary>Puts the protection of a sheet on, or takes it off.</summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="now">The protection; null for none.</param>
    /// <param name="open">Macros are let through by it.</param>
    internal void SetLock(Sheet sheet, XElement? now, bool open = false)
    {
        var (old, xml) = (sheet.Xml, Sheet.With(sheet.Xml, "sheetProtection", now));
        var was = (sheet.IsOpenToMacros, sheet.Element("sheetProtection"));
        History.Do(new LockChange(sheet, was.Item2, now, "", forward =>
        {
            sheet.Xml = forward ? xml : old;
            sheet.Changed = true;
            sheet.IsOpenToMacros = forward ? open : was.IsOpenToMacros;
            Calculator.LockChanged(sheet);
        }));
    }

    internal void SetLock(XElement book, XElement? now)
    {
        var old = Xml;
        History.Do(new LockChange(this, Lock, now, "workbook", forward => Xml = forward ? book : old));
    }

    /// <summary>
    /// The protections that would be gone, or have another password, after a step was undone or done again. Undoing would otherwise be a way around the password.
    /// </summary>
    internal List<LockChange> LocksInWay(Step step, bool forward)
    {
        var all = step.Changes.OfType<LockChange>().ToList();
        var ways = new List<LockChange>();
        foreach (var one in all.GroupBy(c => c.What, ReferenceEqualityComparer.Instance))
        {
            // Where the step begins and where it ends is what counts: a macro may have opened a sheet and shut it again.
            var (left, right) = (forward ? one.First() : one.Last(), forward ? one.Last() : one.First());
            if (PasswordSum.IsIn(left.From(forward), left.Prefix) && !PasswordSum.IsSame(left.From(forward), right.To(forward), left.Prefix))
            {
                ways.Add(left);
            }
        }
        return ways;
    }

    /// <summary>Whether the next step back (or forth) needs a password first.</summary>
    public bool NeedsPassword(bool forward) => History.Next(forward) is { } step && LocksInWay(step, forward).Count > 0;

    /// <summary>Goes a step back (or forth) that needs a password; null when it is not the right one.</summary>
    public Step? StepWith(bool forward, string password)
    {
        if (History.Next(forward) is not { } step || LocksInWay(step, forward).Any(c => PasswordSum.Check(c.From(forward), c.Prefix, password) != PasswordAnswer.Right))
        {
            return null;
        }
        _hasPassword = true;
        try
        {
            return forward ? History.Redo() : History.Undo();
        }
        finally
        {
            _hasPassword = false;
        }
    }

    /// <summary>Gives a new sheet its place among the file's parts before it is saved, because something of it has to be there already.</summary>
    internal void SetPart(Sheet sheet, string part)
    {
        var old = sheet.Part;
        History.Do(
            () =>
            {
                sheet.Part = part;
                sheet.Changed = true;
            },
            () => sheet.Part = old);
    }

    internal void RenameSheet(Sheet sheet, string name)
    {
        var old = sheet.Name;
        void Set(string n)
        {
            sheet.Name = n;
            Structure();
        }
        History.Do(() => Set(name), () => Set(old));
    }

    internal void SetState(Sheet sheet, SheetState state)
    {
        var old = sheet.State;
        History.Do(() => sheet.State = state, () => sheet.State = old);
    }

    internal void InsertSheet(int at, Sheet sheet) => History.Do(
        () =>
        {
            Sheets.Insert(at, sheet);
            Structure();
        },
        () =>
        {
            Sheets.Remove(sheet);
            Structure();
        });

    internal void RemoveSheet(Sheet sheet)
    {
        var at = Sheets.IndexOf(sheet);
        History.Do(
            () =>
            {
                Sheets.Remove(sheet);
                Structure();
            },
            () =>
            {
                Sheets.Insert(at, sheet);
                Structure();
            });
    }

    internal void MoveSheet(Sheet sheet, int to)
    {
        var from = Sheets.IndexOf(sheet);
        void Set(int place)
        {
            Sheets.Remove(sheet);
            Sheets.Insert(place, sheet);
            Structure();
        }
        History.Do(() => Set(to), () => Set(from));
    }

    /// <summary>
    /// Moves the cells of some columns down from a row on, or those of some rows to the right from a column on; with a
    /// negative count up or to the left, over the ones that go. Everything beside them stays.
    /// </summary>
    internal void ShiftCells(Sheet sheet, bool rows, (int First, int Last) within, int at, int count)
    {
        Area Part(int first, int last) => rows ? new Area(first, within.First, last, within.Last) : new Area(within.First, first, within.Last, last);
        List<(int Row, int Col, Cell Cell)> Take(int from) => [.. sheet.Cells.In(Part(from, (rows ? A1.MaxRows : A1.MaxCols) - 1))];
        void Move(List<(int Row, int Col, Cell Cell)> cells, int by)
        {
            foreach (var (r, c, _) in cells)
            {
                sheet.Cells.Set(r, c, null);
            }
            foreach (var (r, c, cell) in cells)
            {
                sheet.Cells.Set(rows ? r + by : r, rows ? c : c + by, cell);
            }
            sheet.Changed = true;
            Structure(true);
        }
        if (count > 0)
        {
            History.Do(() => Move(Take(at), count), () => Move(Take(at + count), -count));
            return;
        }
        List<(int Row, int Col, Cell Cell)> gone = [];
        History.Do(
            () =>
            {
                gone = [.. sheet.Cells.In(Part(at, at - count - 1))];
                gone.ForEach(g => sheet.Cells.Set(g.Row, g.Col, null));
                Move(Take(at - count), count);
            },
            () =>
            {
                Move(Take(at), -count);
                gone.ForEach(g => sheet.Cells.Set(g.Row, g.Col, g.Cell));
            });
    }

    /// <summary>The same for many single rows at once, whole or only in some columns.</summary>
    internal void ShiftEach(Editing.StructureEdit edit)
    {
        var sheet = edit.Sheet;
        void After()
        {
            sheet.Changed = true;
            sheet.ForgetOutline();
            Structure(true);
        }
        if (edit.Within is null)
        {
            // Only what has gone is remembered. The rows that have moved are taken from where they are now: one that was emptied and
            // filled again in the meantime is another object, and the old one has nothing in it.
            List<(int Row, RowData Data)> gone = [];
            History.Do(
                () =>
                {
                    var rows = sheet.Cells.TakeRows(edit.At);
                    gone = [.. rows.Where(r => edit.Index(r.Row) is not (>= 0 and < A1.MaxRows))];
                    sheet.Cells.PutBack(from r in rows let to = edit.Index(r.Row) where to is >= 0 and < A1.MaxRows select (to.Value, r.Data));
                    After();
                },
                () =>
                {
                    var rows = sheet.Cells.TakeRows(edit.At);
                    var next = 0;
                    var back = new List<(int Row, RowData Data)>(gone);
                    for (var i = edit.At; next < rows.Count && i < A1.MaxRows; i++)
                    {
                        if (edit.Index(i) is not { } to)
                        {
                            continue;
                        }
                        // (Rows that were put in have nothing to go back to.)
                        while (next < rows.Count && rows[next].Row < to)
                        {
                            next++;
                        }
                        if (next < rows.Count && rows[next].Row == to)
                        {
                            back.Add((i, rows[next++].Data));
                        }
                    }
                    sheet.Cells.PutBack(back);
                    After();
                });
            return;
        }
        List<(int Row, int Col, Cell Cell)>? cells = null;
        List<(int Row, int Col, Cell Cell)> Take()
        {
            List<(int Row, int Col, Cell Cell)> all = [.. sheet.Cells.In(edit.Reach)];
            all.ForEach(c => sheet.Cells.Set(c.Row, c.Col, null));
            return all;
        }
        History.Do(
            () =>
            {
                cells = Take();
                foreach (var (r, c, cell) in cells)
                {
                    if (edit.Index(r) is { } to)
                    {
                        sheet.Cells.Set(to, c, cell);
                    }
                }
                After();
            },
            () =>
            {
                Take();
                cells!.ForEach(c => sheet.Cells.Set(c.Row, c.Col, c.Cell));
                After();
            });
    }

    /// <summary>Moves the cells of whole rows or columns; the references are the business of <see cref="Editing.Restructure"/>.</summary>
    internal void Shift(Sheet sheet, bool rows, int at, int count)
    {
        void After()
        {
            sheet.Changed = true;
            sheet.ForgetOutline();
            Structure(true);
        }
        if (count > 0)
        {
            List<(int, RowData)> fallen = [];
            History.Do(
                () =>
                {
                    if (rows)
                    {
                        fallen = sheet.Cells.InsertRows(at, count);
                    }
                    else
                    {
                        sheet.Cells.InsertCols(at, count);
                    }
                    After();
                },
                () =>
                {
                    if (rows)
                    {
                        sheet.Cells.DeleteRows(at, count);
                        sheet.Cells.PutBack(fallen);
                    }
                    else
                    {
                        sheet.Cells.DeleteCols(at, count);
                    }
                    After();
                });
            return;
        }
        count = -count;
        List<(int, RowData)>? goneRows = null;
        List<(int Row, int Col, Cell Cell)>? goneCells = null;
        History.Do(
            () =>
            {
                if (rows)
                {
                    goneRows = sheet.Cells.DeleteRows(at, count);
                }
                else
                {
                    goneCells = sheet.Cells.DeleteCols(at, count);
                }
                After();
            },
            () =>
            {
                if (rows)
                {
                    sheet.Cells.InsertRows(at, count);
                    sheet.Cells.PutBack(goneRows!);
                }
                else
                {
                    sheet.Cells.InsertCols(at, count);
                    foreach (var (r, c, cell) in goneCells!)
                    {
                        sheet.Cells.Set(r, c, cell);
                    }
                }
                After();
            });
    }
}
