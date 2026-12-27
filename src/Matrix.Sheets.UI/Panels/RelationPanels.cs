// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using Matrix.Common.Forms;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A panel about the table the active cell is in; outside of tables it offers those there are.</summary>
public abstract class OfTablePanel : PanelViewModel
{
    private readonly Action _changed;
    private string _seen = "";

    protected OfTablePanel(WorkbookViewModel book, string titleKey)
        : base(book, titleKey)
    {
        GoCommand = new RelayCommand(part => Go((string)part!));
        // At once, like undoing: a button must not lead to something that is not there any more.
        _changed = Look;
        book.ContentChanged += _changed;
    }

    public override void Closed() => Book.ContentChanged -= _changed;

    public ICommand GoCommand { get; }

    public TableInfo? Table { get; private set; }

    public bool HasTable => Table is not null;

    public string TableName => Table is { } t ? Loc.F("Relation_Of", t.Name) : "";

    /// <summary>The tables of the workbook, to go to one of them.</summary>
    public IReadOnlyList<Option<string>> Tables { get; private set; } = [];

    public bool HasNoTables => !HasTable && Tables.Count == 0;

    public override bool StartsAtTop => true;

    public override void PlaceChanged() => Look();

    public override void LanguageChanged()
    {
        _seen = "";
        Look();
        RaiseAll();
    }

    /// <summary>Takes over what is true now.</summary>
    protected void Look()
    {
        var before = Table?.Part;
        Table = Book.CurrentTable;
        var tables = Book.Book.Tables;
        var names = string.Join('\n', tables.Select(t => t.Part + "\t" + t.Name));
        if (names != _seen)
        {
            _seen = names;
            Tables = [.. tables.Select(t => new Option<string>(t.Part, t.Name))];
        }
        Read(Table?.Part != before);
        RaiseAll();
    }

    /// <param name="other">Another table than before.</param>
    protected abstract void Read(bool other);

    private void Go(string part)
    {
        if (Book.FinishTyping() && Book.Book.Tables.FirstOrDefault(t => t.Part == part) is { } table)
        {
            Book.Show(table.Sheet);
            Book.Place.Go(table.DataArea.Row1, table.Area.Col1);
            Book.SheetView.Grid.BringIntoView(table.DataArea.Row1, table.Area.Col1);
        }
    }

    protected static string OneLine(string text) => FieldLayout.OneLine(text);
}

/// <summary>A link of the table, to another one or from it.</summary>
public sealed class LinkItem(LiveLink link, bool isFrom, string text, string state, Action<LinkItem, bool> protect)
{
    public LiveLink Link { get; } = link;

    /// <summary>This table refers; otherwise it is referred to.</summary>
    public bool IsFrom { get; } = isFrom;

    public string Text { get; } = text;

    /// <summary>How many rows refer to nothing.</summary>
    public string State { get; } = state;

    public bool Protects
    {
        get => Link.Link.Protects;
        set => protect(this, value);
    }
}

/// <summary>Which column of a table refers to which other table, and what its columns must be like.</summary>
public sealed class RelationsPanel : OfTablePanel
{
    private List<CellPos> _wrong = [];
    private string _names = "";
    private Option<int>? _column;
    private Option<string>? _other;
    private Option<int>? _otherColumn;
    private Option<int>? _ruleColumn;
    private CellPos _at = new(-1, -1);
    private (long Position, int Version) _state = (-1, -1);
    private bool _reading;

    public RelationsPanel(WorkbookViewModel book)
        : base(book, "Relation_Title")
    {
        AddCommand = new RelayCommand(Add, () => CanAdd);
        DeleteCommand = new RelayCommand(i => Change(() => Editor.RemoveLink(((LinkItem)i!).Link.Link)));
        NextCommand = new RelayCommand(Next, () => _wrong.Count > 0);
        Look();
    }

    public ICommand AddCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand NextCommand { get; }

    protected override void Read(bool other)
    {
        if (_reading)
        {
            return;
        }
        _reading = true;
        if (Table is { } t)
        {
            var names = t.Part + "\n" + string.Join('\n', t.Columns) + "\n\n" + string.Join('\n', Tables);
            if (names != _names)
            {
                (_names, _state) = (names, (-1, -1));
                Columns = [.. t.Columns.Select((c, i) => new Option<int>(i, OneLine(c)))];
                Others = [.. Tables.Where(o => o.Value != t.Part), .. Tables.Where(o => o.Value == t.Part)];
                (_column, _other, _otherColumn, _ruleColumn) = (Same(Columns, other ? null : _column), Same(Others, other ? null : _other), other ? null : _otherColumn, null);
                if (_column is null || _other is null)
                {
                    Advise(null);
                }
                ReadOther();
            }
            if (_ruleColumn is null || Book.Place.Active != _at)
            {
                // The rules are those of the column one is in.
                _at = Book.Place.Active;
                _ruleColumn = Columns[Math.Clamp(_at.Col - t.Area.Col1, 0, Columns.Count - 1)];
            }
            // Moving about in a long table is not to cost anything.
            if ((Book.Book.History.Position, Book.Book.Calculator.Version) is var state && state != _state)
            {
                _state = state;
                ReadLinks(t);
                ReadRules(t);
                Report = ReportOf(t);
                ReadWrong();
            }
        }
        else if (_names.Length > 0)
        {
            (_names, _state, Items, Rules, Report) = ("", (-1, -1), [], [], null);
            ReadWrong();
        }
        _reading = false;
    }

    public override void LanguageChanged()
    {
        _names = "";
        base.LanguageChanged();
    }

    private static Option<TValue>? Same<TValue>(IReadOnlyList<Option<TValue>> options, Option<TValue>? before) =>
        before is null ? null : options.FirstOrDefault(o => EqualityComparer<TValue>.Default.Equals(o.Value, before.Value));

    private void Change(Action edit)
    {
        Book.Do(edit);
        Look();
    }

    // ---- The links there are ----

    public IReadOnlyList<LinkItem> Items { get; private set; } = [];

    public bool HasNoLinks => HasTable && Items.Count == 0;

    private void ReadLinks(TableInfo t)
    {
        var relations = Book.Book.Relations;
        LinkItem Item(LiveLink l, bool isFrom)
        {
            var orphans = relations.Flaws(l.Child).Count(f => f.Column == l.ChildColumn && f.Kind == FlawKind.Orphan);
            return new LinkItem(l, isFrom, Loc.F(isFrom ? "Relation_From" : "Relation_To", OneLine(l.ChildColumnName), OneLine(l.Parent.Name), OneLine(l.ParentColumnName), OneLine(l.Child.Name)),
                orphans == 0 ? "" : Loc.F(isFrom ? "Relation_Orphans" : "Relation_OrphansThere", orphans, OneLine(l.Child.Name)), Protect);
        }
        var links = relations.Links.Where(l => l.Child.Part == t.Part).Select(l => (l, true)).Concat(relations.To(t).Where(l => l.Child.Part != t.Part).Select(l => (l, false))).ToList();
        // Pressing a button must not take the keyboard away: what is the same stays.
        if (links.Count != Items.Count || !links.Zip(Items).All(x => x.First.l.Link == x.Second.Link.Link && Item(x.First.l, x.First.Item2) is var i && i.Text == x.Second.Text && i.State == x.Second.State))
        {
            Items = [.. links.Select(x => Item(x.l, x.Item2))];
        }
    }

    private void Protect(LinkItem item, bool protects) => Change(() => Editor.SetLinkProtection(item.Link.Link, protects));

    // ---- A new one ----

    public IReadOnlyList<Option<int>> Columns { get; private set; } = [];

    public IReadOnlyList<Option<string>> Others { get; private set; } = [];

    public IReadOnlyList<Option<int>> OtherColumns { get; private set; } = [];

    private TableInfo? Other => _other is { } o ? Book.Book.Tables.FirstOrDefault(t => t.Part == o.Value) : null;

    /// <summary>The column that refers.</summary>
    public Option<int>? Column
    {
        get => _column;
        set
        {
            if (value is not null && value != _column)
            {
                _column = value;
                Advise(value.Value);
                Chosen();
            }
        }
    }

    public Option<string>? OtherTable
    {
        get => _other;
        set
        {
            if (value is not null && value != _other)
            {
                (_other, _otherColumn) = (value, null);
                Chosen();
            }
        }
    }

    public Option<int>? OtherColumn
    {
        get => _otherColumn;
        set
        {
            if (value is not null && value != _otherColumn)
            {
                _otherColumn = value;
                Chosen();
            }
        }
    }

    private void Chosen()
    {
        ReadOther();
        Report = Table is { } t ? ReportOf(t) : null;
        RaiseAll();
    }

    /// <summary>Chooses what looks most like a link; what the user has chosen stays when nothing does.</summary>
    private void Advise(int? column)
    {
        var advice = LinkAdvice.Best(Table!, column);
        _column = advice is not null ? Columns[advice.Column] : _column ?? Columns[Math.Clamp(Book.Place.Active.Col - Table!.Area.Col1, 0, Columns.Count - 1)];
        _other = (advice is null ? null : Others.FirstOrDefault(o => o.Value == advice.Parent.Part)) ?? _other ?? Others[0];
        _otherColumn = advice is null ? null : new Option<int>(advice.ParentColumn, "");
    }

    private void ReadOther()
    {
        if (Other is not { } other)
        {
            return;
        }
        var names = other.Columns.Select(OneLine).ToList();
        if (!OtherColumns.Select(c => c.Text).SequenceEqual(names))
        {
            OtherColumns = [.. names.Select((c, i) => new Option<int>(i, c))];
        }
        var column = _otherColumn?.Value ?? LinkAdvice.Best(Table!, _column?.Value, other)?.ParentColumn ?? Enumerable.Range(0, names.Count).FirstOrDefault(c => LinkReport.Of(Editor, other, c, other, c).Repeated is null);
        _otherColumn = OtherColumns[Math.Clamp(column, 0, OtherColumns.Count - 1)];
    }

    public LinkReport? Report { get; private set; }

    private LinkReport? ReportOf(TableInfo t) => Other is { } other && _column is { } c && _otherColumn is { } o && c.Value < t.Columns.Count && o.Value < other.Columns.Count ? LinkReport.Of(Editor, t, c.Value, other, o.Value) : null;

    private bool IsSelf => Table?.Part == _other?.Value && _column?.Value == _otherColumn?.Value;

    /// <summary>Such a link is there already.</summary>
    private bool IsThere => Table is { } t && _column is { } c && Book.Book.Relations.From(t, c.Value) is { } link && link.Parent.Part == _other?.Value && link.ParentColumn == _otherColumn?.Value;

    public bool CanAdd => Report is { Repeated: null } && !IsSelf && !IsThere;

    public string Advice => Report is not { } r || IsSelf ? "" : IsThere ? Loc.Get("Relation_IsThere")
        : r.Repeated is { } twice ? Loc.F("Relation_Repeated", _otherColumn!.Text, twice)
        : r.Filled == 0 ? Loc.Get("Relation_Empty")
        : r.Found == r.Filled ? Loc.F("Relation_AllFound", r.Filled)
        : Loc.F("Relation_SomeLost", r.Filled - r.Found, r.Filled, string.Join(", ", r.Lost) + (r.Filled - r.Found > r.Lost.Count ? "…" : ""));

    private void Add()
    {
        if (Table is { } t && Other is { } other && CanAdd && Book.Do(() => Editor.SetLink(t, _column!.Value, other, _otherColumn!.Value, true, Loc.Get("Relation_ProblemTitle"), Loc.Get("Relation_Problem"))))
        {
            Book.Shell.ShowToast(Loc.F("Relation_Added", _column!.Text, _other!.Text));
        }
        Look();
    }

    // ---- What the columns must be like ----

    public Option<int>? RuleColumn
    {
        get => _ruleColumn;
        set
        {
            if (value is not null && value != _ruleColumn)
            {
                _ruleColumn = value;
                RaiseAll();
            }
        }
    }

    private ColumnRule? Rule => Table is { } t && _ruleColumn is { } c && c.Value < t.Columns.Count ? Book.Book.Relations.RuleOf(t, c.Value) : null;

    public bool IsRequired
    {
        get => Rule?.IsRequired == true;
        set => SetRule(value, Rule?.IsUnique == true);
    }

    public bool IsUnique
    {
        get => IsKey || Rule?.IsUnique == true;
        set => SetRule(Rule?.IsRequired == true, value);
    }

    /// <summary>Another table refers to the column: then nothing may stand in it twice anyway.</summary>
    public bool IsKey => Table is { } t && _ruleColumn is { } c && Book.Book.Relations.To(t).Any(l => l.ParentColumn == c.Value);

    public bool IsUniqueOpen => !IsKey;

    private void SetRule(bool required, bool unique) => Change(() => Editor.SetColumnRule(Table!, _ruleColumn!.Value, required, unique));

    /// <summary>The rules of all columns, in words.</summary>
    public IReadOnlyList<string> Rules { get; private set; } = [];

    public bool HasRules => Rules.Count > 0;

    private void ReadRules(TableInfo t)
    {
        var relations = Book.Book.Relations;
        Rules = [.. Enumerable.Range(0, t.Columns.Count).Select(c => (Column: c, Required: relations.RuleOf(t, c)?.IsRequired == true, Unique: relations.IsUnique(t, c))).Where(r => r.Required || r.Unique)
            .Select(r => $"{OneLine(t.Columns[r.Column])}: {string.Join(", ", new[] { r.Required ? Loc.Get("Relation_IsRequired") : "", r.Unique ? Loc.Get("Relation_IsUnique") : "" }.Where(x => x.Length > 0))}")];
    }

    // ---- What is wrong already ----

    private const int MostMarked = 1000;

    public bool HasWrong => _wrong.Count > 0;

    /// <summary>Something has to be right.</summary>
    public bool HasSaid => HasRules || Items.Any(i => i.IsFrom);

    public string Result
    {
        get
        {
            if (Table is not { } t)
            {
                return "";
            }
            var count = _wrong.Count == 0 ? Loc.Get("Check_NoneWrong") : Loc.F(_wrong.Count >= MostMarked ? "Check_ManyWrong" : "Check_SomeWrong", _wrong.Count);
            var at = Book.Place.Active;
            return Book.Book.Relations.FlawAt(t, at.Row, at.Col - t.Area.Col1) is not FlawKind.None and var flaw ? $"{count}\n{at}: {Loc.Get("Flaw_" + flaw)}" : count;
        }
    }

    private void ReadWrong()
    {
        var wrong = Table is { } t ? Book.Book.Relations.Flaws(t, MostMarked).Select(f => new CellPos(f.Row, t.Area.Col1 + f.Column)).ToList() : [];
        if (!wrong.SequenceEqual(_wrong))
        {
            _wrong = wrong;
            Book.SheetView.Grid.RedrawOverlay();
        }
    }

    public IEnumerable<(int Row, int Col)> MarkedOn(Sheet sheet) => sheet == Table?.Sheet ? _wrong.Select(w => (w.Row, w.Col)) : [];

    private void Next()
    {
        if (!Book.FinishTyping() || _wrong.Count == 0)
        {
            return;
        }
        var at = Book.Place.Active;
        var next = _wrong[Math.Max(0, _wrong.FindIndex(w => w.Row > at.Row || w.Row == at.Row && w.Col > at.Col))];
        Book.Place.Go(next.Row, next.Col);
        Book.SheetView.Grid.BringIntoView(next.Row, next.Col);
    }
}

/// <summary>One condition of a question.</summary>
public sealed class ConditionLine : ObservableObject
{
    private readonly Action _changed;
    private Option<QueryField>? _field;
    private Option<QueryTest>? _test;
    private string _value;

    public ConditionLine(IReadOnlyList<Option<QueryField>> fields, IReadOnlyList<Option<QueryTest>> tests, QueryField field, QueryTest test, string value, Action changed)
    {
        (_changed, _value) = (changed, value);
        Offer(fields, tests, field, test);
    }

    public IReadOnlyList<Option<QueryField>> Fields { get; private set; } = [];

    public IReadOnlyList<Option<QueryTest>> Tests { get; private set; } = [];

    public Option<QueryField>? Field
    {
        get => _field;
        set
        {
            if (value is not null && Set(ref _field, value))
            {
                _changed();
            }
        }
    }

    public Option<QueryTest>? Test
    {
        get => _test;
        set
        {
            if (value is not null && Set(ref _test, value))
            {
                Raise(nameof(NeedsValue));
                _changed();
            }
        }
    }

    public string Value
    {
        get => _value;
        set
        {
            if (Set(ref _value, value))
            {
                _changed();
            }
        }
    }

    public bool NeedsValue => Test?.Value is not (QueryTest.Empty or QueryTest.Filled);

    /// <summary>What it asks; null as long as it is not known what to compare with.</summary>
    public QueryCondition? Condition => Field is { } f && Test is { } t && (!NeedsValue || Value.Trim().Length > 0) ? new QueryCondition(f.Value, t.Value, NeedsValue ? Value.Trim() : "") : null;

    /// <summary>The columns or the language are others now.</summary>
    internal void Offer(IReadOnlyList<Option<QueryField>> fields, IReadOnlyList<Option<QueryTest>> tests, QueryField field, QueryTest test)
    {
        (Fields, Tests) = (fields, tests);
        (_field, _test) = (fields.FirstOrDefault(f => f.Value == field) ?? fields[0], tests.First(t => t.Value == test));
        RaiseAll();
    }
}

/// <summary>"Show those where…": a question to the table, and its answer on a new sheet.</summary>
public sealed class QueryPanel : OfTablePanel
{
    private const int MostConditions = 10;

    /// <summary>The names the filter has for the same.</summary>
    private static readonly (QueryTest Test, string Key)[] Names =
    [
        (QueryTest.Equal, "Rule_equal"), (QueryTest.NotEqual, "Rule_notEqual"), (QueryTest.Greater, "Rule_greaterThan"), (QueryTest.AtLeast, "Rule_greaterThanOrEqual"), (QueryTest.Less, "Rule_lessThan"), (QueryTest.AtMost, "Rule_lessThanOrEqual"),
        (QueryTest.Begins, "Rule_begins"), (QueryTest.Ends, "Rule_ends"), (QueryTest.Contains, "Rule_contains"), (QueryTest.Lacks, "Rule_lacks"), (QueryTest.Empty, "Query_Empty"), (QueryTest.Filled, "Query_Filled"),
    ];

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private IReadOnlyList<Option<QueryField>> _fields = [];
    private IReadOnlyList<Option<QueryTest>> _tests = [];
    private readonly Dictionary<string, (List<ConditionLine> Lines, IReadOnlyList<ColumnTick> Columns, IReadOnlyList<Option<QueryField>> Fields, IReadOnlyList<Option<QueryTest>> Tests)> _kept = [];
    private string _names = "";
    private bool _isAny;
    private long _counted = -1;

    public QueryPanel(WorkbookViewModel book)
        : base(book, "Query_Title")
    {
        AddCommand = new RelayCommand(() => AddLine(null), () => HasTable && Conditions.Count < MostConditions);
        RemoveCommand = new RelayCommand(line => Remove((ConditionLine)line!));
        AllCommand = new RelayCommand(on => Tick((bool)on!));
        MakeCommand = new RelayCommand(Make, () => HasTable);
        _timer.Tick += (_, _) => Count();
        Look();
    }

    public override void Closed()
    {
        base.Closed();
        _timer.Stop();
    }

    public override void LanguageChanged()
    {
        _names = "";
        _kept.Clear();
        base.LanguageChanged();
    }

    public ICommand AddCommand { get; }

    public ICommand RemoveCommand { get; }

    public ICommand AllCommand { get; }

    public ICommand MakeCommand { get; }

    public override ICommand? DefaultCommand => HasTable ? MakeCommand : null;

    public ObservableCollection<ConditionLine> Conditions { get; } = [];

    /// <summary>What is to be seen of the rows.</summary>
    public IReadOnlyList<ColumnTick> Columns { get; private set; } = [];

    public bool IsAny
    {
        get => _isAny;
        set
        {
            if (Set(ref _isAny, value))
            {
                Later();
            }
        }
    }

    public bool HasSeveral => Conditions.Count > 1;

    public string Result { get; private set; } = "";

    protected override void Read(bool other)
    {
        if (Table is not { } t)
        {
            return;
        }
        var fields = FieldsOf(t).ToList();
        var names = t.Part + "\n" + string.Join('\n', fields.Select(f => f.Text));
        if (names == _names)
        {
            if (Book.Book.History.Position != _counted)
            {
                Later();
            }
            return;
        }
        if (_names.Length > 0)
        {
            // Whoever looks something up in another table finds the question as it was.
            _kept[_names] = ([.. Conditions], Columns, _fields, _tests);
        }
        _names = names;
        if (other && _kept.TryGetValue(names, out var kept))
        {
            (Columns, _fields, _tests) = (kept.Columns, kept.Fields, kept.Tests);
            Conditions.Clear();
            foreach (var line in kept.Lines)
            {
                Conditions.Add(line);
            }
            Raise(nameof(HasSeveral));
            Later();
            return;
        }
        var off = other ? null : Columns.Where(c => !c.IsOn).Select(c => _fields[c.Column].Value).ToHashSet();
        var known = _fields.Select(f => f.Value).ToHashSet();
        _fields = fields;
        _tests = [.. Names.Select(n => new Option<QueryTest>(n.Test, Loc.Get(n.Key)))];
        Columns = [.. fields.Select((f, i) => new ColumnTick(i, f.Text, off is not null && known.Contains(f.Value) ? !off.Contains(f.Value) : f.Value.Through.Length == 0 || IsName(t, f.Value), () => Raise(nameof(HasNoColumns))))];
        if (other)
        {
            Conditions.Clear();
            var at = Book.Place.Active;
            var cell = t.DataArea.Contains(at.Row, at.Col) ? Editor.Shown(t.Sheet, at.Row, at.Col).Trim() : "";
            AddLine(new QueryField(t.Columns[at.Col - t.Area.Col1]), cell.Contains('\n') ? "" : cell);
        }
        else
        {
            foreach (var line in Conditions.ToList())
            {
                if (fields.Exists(f => f.Value == line.Field?.Value))
                {
                    line.Offer(_fields, _tests, line.Field!.Value, line.Test!.Value);
                }
                else
                {
                    Conditions.Remove(line);
                }
            }
            Raise(nameof(HasSeveral));
        }
        Later();
    }

    /// <summary>The columns of the table, and those of the tables it refers to.</summary>
    private IEnumerable<Option<QueryField>> FieldsOf(TableInfo t) => t.Columns.Select(c => new Option<QueryField>(new QueryField(c), OneLine(c)))
        .Concat(Book.Book.Relations.Links.Where(l => l.Child.Part == t.Part).OrderBy(l => l.ChildColumn).SelectMany(l => l.Parent.Columns.Where((_, i) => i != l.ParentColumn).Select(c => new Option<QueryField>(new QueryField(c, l.ChildColumnName), $"{OneLine(l.ChildColumnName)} › {OneLine(c)}"))));

    /// <summary>The first column with letters says who is meant by a code: that is worth seeing.</summary>
    private bool IsName(TableInfo t, QueryField field)
    {
        var link = Book.Book.Relations.Links.First(l => l.Child.Part == t.Part && l.ChildColumnName == field.Through);
        var data = link.Parent.DataArea;
        return Enumerable.Range(0, link.Parent.Columns.Count).FirstOrDefault(c => c != link.ParentColumn && Enumerable.Range(data.Row1, Math.Min(data.Rows, 20)).Any(r => link.Parent.Sheet.ValueAt(r, data.Col1 + c) is { IsText: true } v && v.Text.Any(char.IsLetter)), -1) is >= 0 and var name
            && link.Parent.Columns[name] == field.Column;
    }

    private void AddLine(QueryField? field, string value = "")
    {
        field ??= Table is { } t && Book.Place.Active.Col - t.Area.Col1 is var c && c >= 0 && c < t.Columns.Count ? new QueryField(t.Columns[c]) : _fields[0].Value;
        Conditions.Add(new ConditionLine(_fields, _tests, field, QueryTest.Equal, value, Later));
        Raise(nameof(HasSeveral));
        Later();
    }

    private void Remove(ConditionLine line)
    {
        Conditions.Remove(line);
        Raise(nameof(HasSeveral));
        Later();
    }

    private void Tick(bool on)
    {
        foreach (var c in Columns)
        {
            c.IsOn = on;
        }
    }

    public bool HasNoColumns => HasTable && Columns.All(c => !c.IsOn);

    private RecordQuery Query => new([.. Columns.Where(c => c.IsOn).Select(c => _fields[c.Column].Value)], [.. Conditions.Select(c => c.Condition).OfType<QueryCondition>()], IsAny);

    // ---- The answer ----

    private void Later()
    {
        _timer.Stop();
        _timer.Start();
    }

    private void Count()
    {
        if (Book.Shell.IsAway)
        {
            return;
        }
        _timer.Stop();
        if (Table is not { } t)
        {
            return;
        }
        _counted = Book.Book.History.Position;
        try
        {
            var query = Query;
            var (all, found) = Book.FindOut(() => Editor.Ask(t, query with { Conditions = [] }).Count is var every && query.Conditions.Count == 0 ? (every, every) : (every, Editor.Ask(t, query).Count), ShellViewModel.TypingPatience);
            Result = Loc.F("Query_Result", found, all);
        }
        catch (EditRefusedException)
        {
            // A column has gone; the panel is about to notice.
            Result = "";
        }
        Raise(nameof(Result));
    }

    /// <summary>The question in words: it stands above the answer.</summary>
    private string Words(TableInfo t, RecordQuery query)
    {
        string Name(QueryField field) => _fields.First(f => f.Value == field).Text;
        var conditions = query.Conditions.Select(c => $"{Name(c.Field)} {Loc.Get(Names.First(n => n.Test == c.Test).Key)} {c.Value}".TrimEnd());
        return $"{OneLine(t.Name)}: {(query.Conditions.Count == 0 ? Loc.Get("Query_Everything") : string.Join($" {Loc.Get(query.IsAny ? "Filter_Or" : "Filter_And")} ", conditions))}";
    }

    private void Make()
    {
        Sheet? made = null;
        if (Table is { } t && Query is var query && Book.Do(() => made = Editor.AddQuery(t, query, Loc.Get("Query_Sheet"), Words(t, query))))
        {
            Book.ClosePanel();
            Book.Show(made!);
            Book.Shell.ShowToast(Loc.Get("Query_Done"));
        }
    }
}
