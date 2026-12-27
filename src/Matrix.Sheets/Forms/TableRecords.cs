// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Editing;
using Matrix.Common.Forms;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Forms;

/// <summary>
/// The rows of a table as records for a form. Empty rows at the end of the table are not counted: they are where new records
/// go. Everything is written through the <see cref="Editor"/>, so the checks of the cells hold here as well.
/// </summary>
/// <param name="editor">The workbook.</param>
/// <param name="table">The table; it stays the same one whatever happens to it.</param>
/// <param name="explain">Says in the user's language why something was refused.</param>
public sealed class TableRecords(Editor editor, TableInfo table, Func<Exception, (string Title, string Text)> explain) : IRecordSource
{
    /// <summary>So many rows, the last ones, are looked at to find out what a column is for.</summary>
    private const int Looked = 300;

    /// <summary>So many rows, the last ones, are searched for what stands in a column.</summary>
    private const int Listed = 20_000;

    private const int MostValues = 500;

    private readonly string _part = table.Part;
    private readonly Dictionary<int, IReadOnlyList<string>> _values = [];
    private Dictionary<string, TableRecords>? _family;
    private State? _state;
    private long _version;
    private (long Position, int Row) _written = (-1, -1);

    /// <summary>Everything read from the table once and kept until something changes.</summary>
    private sealed record State(long Position, int Calculated, string Language, TableInfo Table, int Count)
    {
        public IReadOnlyList<FormField> Fields { get; set; } = [];

        /// <summary>The columns of the fields.</summary>
        public int[] Columns { get; set; } = [];

        /// <summary>Columns of texts some of which would be numbers if they were typed: "0012".</summary>
        public HashSet<int> Texts { get; } = [];

        /// <summary>Columns where few values come back again and again.</summary>
        public HashSet<int> Repeated { get; } = [];

        /// <summary>Columns of yes and no.</summary>
        public HashSet<int> Switches { get; } = [];

        /// <summary>Columns whose new rows get a formula.</summary>
        public Dictionary<int, bool> Formulas { get; } = [];
    }

    /// <summary>Called with the cells of a record that has just been written and could need more room.</summary>
    public Action<TableInfo, int>? Written { get; init; }

    private Workbook Book => editor.Book;

    /// <summary>How an edit is carried out: a window does those of large tables on another thread, and is through with them when this returns. Null: at once.</summary>
    public Action<Action>? Around { get; init; }

    private void Do(Action edit)
    {
        if (Around is { } around)
        {
            around(edit);
        }
        else
        {
            edit();
        }
    }

    public TableInfo Table => Now.Table;

    public string Name => Now.Table.Name;

    public long Version => Now is null ? 0 : _version;

    public int Count => Now.Count;

    public IReadOnlyList<FormField> Fields => Now.Fields;

    /// <summary>The row of the sheet a record stands in; for a new one the row it is going to get.</summary>
    public int RowOf(int record) => Now.Table.DataArea.Row1 + Math.Clamp(record, 0, Now.Count);

    /// <summary>The record in a row of the sheet; the first one when there is none.</summary>
    public int RecordAt(int row) => row - Now.Table.DataArea.Row1 is var r && r >= 0 && r < Now.Count ? r : 0;

    // ---- What the table is like ----

    private State Now
    {
        get
        {
            var position = Book.History.Position;
            if (_state is { } s && s.Position == position && s.Calculated == Book.Calculator.Version && s.Language == Book.Culture.Name)
            {
                return s;
            }
            // What is being read in the background must not change under it.
            Book.History.BeforeChanging();
            Book.Settle();
            var t = Book.Tables.First(t => t.Part == _part);
            _state = s = new State(position, Book.Calculator.Version, Book.Culture.Name, t, CountOf(t));
            _values.Clear();
            _version++;
            ReadFields(s);
            return s;
        }
    }

    private static int CountOf(TableInfo t)
    {
        var data = t.DataArea;
        var last = data.Row2;
        while (last >= data.Row1 && t.IsBlankRow(last))
        {
            last--;
        }
        return last - data.Row1 + 1;
    }

    private void ReadFields(State s)
    {
        var columns = FormLayout.For(Book.FormOf(s.Table), s.Table.NumberedColumns);
        s.Columns = [.. columns.Select(c => c.Column)];
        s.Fields = [.. columns.Select(c => FieldOf(s, c.Column, c.Field))];
    }

    private FormField FieldOf(State s, int column, FieldLayout layout)
    {
        var (sheet, data) = (s.Table.Sheet, s.Table.DataArea);
        var col = data.Col1 + column;
        int numbers = 0, texts = 0, dates = 0, times = 0, switches = 0, others = 0;
        var likeNumbers = false;
        var seen = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        var last = data.Row1 + s.Count - 1;
        for (var r = last; r >= data.Row1 && r > last - Looked; r--)
        {
            var v = sheet.ValueAt(r, col);
            switch (v.Kind)
            {
                case ValueKind.Number:
                    var format = NumberFormat.For(Book.Styles[sheet.StyleAt(r, col)].Format);
                    _ = !format.IsDate ? numbers++ : v.Number < 1 ? times++ : dates++;
                    break;
                case ValueKind.Text:
                    texts++;
                    seen[v.Text] = seen.GetValueOrDefault(v.Text) + 1;
                    likeNumbers = likeNumbers || !InputParser.Parse(v.Text, Book.Culture, Book.Date1904, Book.Now()).Value.IsText;
                    break;
                case ValueKind.Bool:
                    switches++;
                    break;
                case ValueKind.Error:
                    others++;
                    break;
            }
        }
        var filled = numbers + texts + dates + times + switches + others;
        if (texts == filled && likeNumbers)
        {
            s.Texts.Add(column);
        }
        if (texts == filled && seen.Count is >= 2 and <= 20 && texts >= 3 * seen.Count && seen.Keys.All(k => k.Length <= 60 && !k.Contains('\n')))
        {
            s.Repeated.Add(column);
        }
        if (switches > 0 && switches == filled)
        {
            s.Switches.Add(column);
        }
        // Where new rows go counts; an empty table has its formats, too.
        var row = Math.Min(data.Row2, Math.Max(data.Row1, last));
        var check = sheet.Checks.At(row, col);
        var own = NumberFormat.For(Book.Styles[sheet.StyleAt(row, col)].Format);
        var kind = check?.Kind switch
        {
            CheckKind.Date => FieldKind.Date,
            CheckKind.Time => FieldKind.Time,
            CheckKind.Whole or CheckKind.Number => FieldKind.Number,
            CheckKind.List => FieldKind.Text,
            _ when own.IsText => FieldKind.Text,
            _ when filled == 0 => !own.IsDate ? own.IsGeneral ? FieldKind.Text : FieldKind.Number : IsTime(own) ? FieldKind.Time : FieldKind.Date,
            _ when texts + switches > 0 => FieldKind.Text,
            _ when dates > 0 => FieldKind.Date,
            _ when times > 0 => FieldKind.Time,
            _ => FieldKind.Number,
        };
        var now = Book.Now();
        return new FormField(layout, kind)
        {
            IsRequired = Book.Relations.RuleOf(s.Table, column)?.IsRequired == true,
            IsKey = Book.Relations.To(s.Table).Any(l => l.ParentColumn == column),
            IsLink = Book.Relations.From(s.Table, column) is not null,
            HasRuleList = check is { Kind: CheckKind.List },
            Hint = check is null ? "" : string.Join("\n", ((string[])[check.PromptTitle, check.Prompt]).Where(p => p.Length > 0 && p != layout.Column && p != layout.Label)),
            Sample = kind switch
            {
                FieldKind.Date => NumberFormat.For(BuiltInFormats.ShortDate).Format(Serial.From(now.Date) - (Book.Date1904 ? Serial.Offset1904 : 0), Book.Culture, Book.Date1904).Text,
                FieldKind.Time => NumberFormat.For("h:mm").Format(new TimeSpan(now.Hour, now.Minute, 0).TotalDays, Book.Culture).Text,
                _ => "",
            },
        };
    }

    private static bool IsTime(NumberFormat format) => !format.Code.Contains('y', StringComparison.OrdinalIgnoreCase) && !format.Code.Contains('d', StringComparison.OrdinalIgnoreCase);

    // ---- Reading ----

    public FieldValue Read(int record, int field)
    {
        var s = Now;
        var t = s.Table;
        int column = s.Columns[field], row = t.DataArea.Row1 + record, col = t.Area.Col1 + column;
        if (record >= s.Count)
        {
            // A row that is there already may be empty and still be locked.
            (record, row) = (s.Count, t.DataArea.Row1 + s.Count);
            if (!s.Formulas.TryGetValue(column, out var formula))
            {
                s.Formulas[column] = formula = editor.GetsFormula(t, column);
            }
            return new FieldValue("", "", formula ? FieldLock.Calculated : (row > t.DataArea.Row2 ? t.Sheet.IsProtected || t.IsQuery : editor.Refusal(t.Sheet, Area.Of(row, col)) is not null) ? FieldLock.Protected : FieldLock.None);
        }
        var cell = t.Sheet.Cells.Get(row, col);
        if (cell is null || cell.IsBlank)
        {
            return t.Sheet.IsProtected && editor.Refusal(t.Sheet, Area.Of(row, col)) is not null ? new FieldValue("", "", FieldLock.Protected) : FieldValue.Empty;
        }
        var shown = editor.Shown(t.Sheet, row, col);
        return cell.Formula is not null ? new FieldValue(shown, shown, FieldLock.Calculated)
            : new FieldValue(shown, cell.Constant.IsText ? cell.Constant.Text : editor.EditText(t.Sheet, row, col), t.Sheet.IsProtected && editor.Refusal(t.Sheet, Area.Of(row, col)) is not null ? FieldLock.Protected : FieldLock.None);
    }

    public bool IsOutOfSight(int record) => record < Now.Count && Now.Table.Sheet.Cells.Props(RowOf(record)).Hidden;

    public IReadOnlyList<string> Choices(int record, int field)
    {
        var s = Now;
        var (f, column) = (s.Fields[field], s.Columns[field]);
        if (f.HasRuleList)
        {
            // A new record is going to have the rules of the last one.
            return RuleChoices(s, record, column)?.Shown.Select(c => c.Text).ToList() ?? [];
        }
        switch (f.Layout.List)
        {
            case FieldList.None:
                return [];
            case FieldList.Own:
                return f.Layout.Choices;
            case FieldList.Auto when s.Switches.Contains(column):
                return [NumberFormat.For("General").Format(true, Book.Culture).Text, NumberFormat.For("General").Format(false, Book.Culture).Text];
            case FieldList.Auto when !s.Repeated.Contains(column):
                return [];
        }
        return Values(field);
    }

    // ---- Other tables ----

    /// <summary>The records of another table; the same ones whenever they are asked for.</summary>
    private TableRecords Of(TableInfo table)
    {
        _family ??= new() { [_part] = this };
        if (!_family.TryGetValue(table.Part, out var records))
        {
            _family[table.Part] = records = new TableRecords(editor, table, explain) { Written = Written, Around = Around, _family = _family };
        }
        return records;
    }

    private int FieldAt(int column) => Array.IndexOf(Now.Columns, column);

    public FlawKind Flaw(int record, int field) => Now is var s && record < s.Count ? Book.Relations.FlawAt(s.Table, RowOf(record), s.Columns[field]) : FlawKind.None;

    public LinkedRecord? Linked(int record, int field)
    {
        var s = Now;
        if (Book.Relations.From(s.Table, s.Columns[field]) is not { } link)
        {
            return null;
        }
        var parent = Of(link.Parent);
        var row = record < s.Count ? Book.Relations.RowWith(link.Parent, link.ParentColumn, s.Table.Sheet.ValueAt(RowOf(record), s.Table.Area.Col1 + s.Columns[field])) : -1;
        return new LinkedRecord(parent, row < 0 ? -1 : row - link.Parent.DataArea.Row1, parent.FieldAt(link.ParentColumn));
    }

    public int Meets(int field, string text)
    {
        var s = Now;
        if (text.Trim().Length == 0 || Book.Relations.From(s.Table, s.Columns[field]) is not { } link)
        {
            return -1;
        }
        var row = Book.Relations.RowWith(link.Parent, link.ParentColumn, text);
        if (row < 0 && InputParser.Parse(text, Book.Culture, Book.Date1904, Book.Now()).Value is { IsText: false } typed)
        {
            row = Book.Relations.RowWith(link.Parent, link.ParentColumn, typed);
        }
        return row < 0 ? -1 : row - link.Parent.DataArea.Row1;
    }

    public IReadOnlyList<RelatedRecords> Related(int record)
    {
        var s = Now;
        var found = new List<RelatedRecords>();
        foreach (var link in Book.Relations.To(s.Table).ToList())
        {
            var child = Of(link.Child);
            var key = record < s.Count ? s.Table.Sheet.ValueAt(RowOf(record), s.Table.Area.Col1 + link.ParentColumn) : CellValue.Empty;
            found.Add(new RelatedRecords(child, [.. Book.Relations.RowsWith(link.Child, link.ChildColumn, key).Select(r => r - link.Child.DataArea.Row1)], child.FieldAt(link.ChildColumn), record < s.Count ? Read(record, FieldAt(link.ParentColumn)).Typed.Trim() : ""));
        }
        return found;
    }

    public IReadOnlyList<string> Values(int field)
    {
        var s = Now;
        var column = s.Columns[field];
        if (!_values.TryGetValue(column, out var values))
        {
            _values[column] = values = ValuesOf(s, column);
        }
        return values;
    }

    private static Choices? RuleChoices(State s, int record, int column) => s.Table.Sheet.Checks.ChoicesAt(Math.Min(s.Table.DataArea.Row2, s.Table.DataArea.Row1 + Math.Min(record, s.Count)), s.Table.Area.Col1 + column);

    /// <summary>What stands in a column, each thing once and in order; nothing when that would be too long to look through.</summary>
    private List<string> ValuesOf(State s, int column)
    {
        var (sheet, data) = (s.Table.Sheet, s.Table.DataArea);
        var col = data.Col1 + column;
        var found = new Dictionary<string, CellValue>(StringComparer.CurrentCultureIgnoreCase);
        var last = data.Row1 + s.Count - 1;
        for (var r = last; r >= data.Row1 && r > last - Listed; r--)
        {
            var v = sheet.ValueAt(r, col);
            if (v.IsEmpty || v.IsError || v.IsText && (v.Text.Trim().Length == 0 || v.Text.Contains('\n')))
            {
                continue;
            }
            if (found.TryAdd(v.IsText ? v.Text : editor.EditText(sheet, r, col), v) && found.Count > MostValues)
            {
                return [];
            }
        }
        var comparer = StringComparer.Create(Book.Culture, ignoreCase: true);
        return [.. found.OrderBy(f => f.Value.IsNumber ? 0 : 1).ThenBy(f => f.Value.IsNumber ? f.Value.Number : 0).ThenBy(f => f.Key, comparer).Select(f => f.Key)];
    }

    // ---- Writing ----

    public FieldProblem? Write(int record, int field, string text, bool accept)
    {
        var s = Now;
        var t = s.Table;
        var (column, isNew) = (s.Columns[field], record >= s.Count);
        int row = RowOf(record), col = t.Area.Col1 + column;
        var before = Read(record, field);
        if (before.Lock != FieldLock.None)
        {
            return Problem(new EditRefusedException(before.Lock == FieldLock.Calculated ? "refused.formCalculated" : "refused.protected"));
        }
        if (text == before.Typed)
        {
            return null;
        }
        if (Editor.IsFormula(text))
        {
            // On the form things are typed, not worked out: a field with a formula could never be filled in again.
            return Problem(new EditRefusedException("refused.formFormula"));
        }
        var choice = s.Fields[field].HasRuleList ? RuleChoices(s, record, column)?.Shown.FirstOrDefault(c => c.Text == text) : null;
        var typed = AsTyped(s, column, row, text);
        try
        {
            Put(accept);
            return null;
        }
        catch (CheckFailedException e) when (e.Check.Level == CheckLevel.Tell && !accept)
        {
            Put(true);
            return Problem(e, ProblemLevel.Tell);
        }
        catch (CheckFailedException e)
        {
            return Problem(e, e.Check.Level == CheckLevel.Ask ? ProblemLevel.Ask : ProblemLevel.Stop);
        }
        catch (Exception e) when (e is EditRefusedException or FormulaException or FormulaLimitException)
        {
            return Problem(e);
        }

        void Put(bool all)
        {
            var history = Book.History;
            void Edit()
            {
                if (row > t.DataArea.Row2)
                {
                    editor.InsertTableRows(t, t.DataArea.Row2 + 1, 1);
                }
                if (choice is not null)
                {
                    editor.Choose(t.Sheet, row, col, choice);
                }
                else
                {
                    editor.SetInput(t.Sheet, row, col, typed, all);
                }
            }
            Do(() =>
            {
                if (history.CanUndo && history.Position == _written.Position && row == _written.Row)
                {
                    history.Extend(Edit);
                }
                else
                {
                    history.Run(isNew ? "undo.newRecord" : "undo.record", Edit, new Editor.Place(t.Sheet, Area.Of(row, col)));
                }
            });
            Written?.Invoke(Now.Table, row);
            _written = (history.Position, row);
        }
    }

    private FieldProblem Problem(Exception e, ProblemLevel level = ProblemLevel.Stop) => explain(e) is var (title, text) ? new FieldProblem(level, title, text) : null!;

    /// <summary>What has to be typed into the cell for exactly this to get there.</summary>
    private string AsTyped(State s, int column, int row, string text)
    {
        if (text.Trim().Length == 0)
        {
            return text.Contains('\n') ? "" : text.Trim();
        }
        if (text[0] == '\'')
        {
            return "'" + text;
        }
        var isText = InputParser.Parse(text, Book.Culture, Book.Date1904, Book.Now()).Value.IsText;
        if (isText)
        {
            // "-B2" is a text here and never a formula.
            return text[0] is '+' or '-' ? "'" + text : text;
        }
        // Among codes such as "0012", or in its place, a new one is a code as well and not the number 13.
        var old = s.Table.Sheet.ValueAt(row, s.Table.Area.Col1 + column);
        return s.Texts.Contains(column) || old.IsText && !InputParser.Parse(old.Text, Book.Culture, Book.Date1904, Book.Now()).Value.IsText ? "'" + text : text;
    }

    public void Rest() => _written = (-1, -1);

    public FieldProblem? Delete(int record)
    {
        var s = Now;
        if (record < 0 || record >= s.Count)
        {
            return null;
        }
        var row = RowOf(record);
        try
        {
            Do(() => Book.History.Run("undo.deleteRecord", () => editor.DeleteTableRows(s.Table, row, row), new Editor.Place(s.Table.Sheet, Area.Of(row, s.Table.Area.Col1))));
            Rest();
            return null;
        }
        catch (EditRefusedException e)
        {
            return Problem(e);
        }
    }

    public bool IsArranged => Book.FormOf(Now.Table) is not null;

    public FieldProblem? Arrange(IReadOnlyList<FieldLayout>? fields)
    {
        var history = Book.History;
        void Edit() => editor.SetForm(Now.Table, fields);
        try
        {
            // Moving a field up five times is one step.
            if (history.CanUndo && history.Position == _written.Position && _written.Row == -1)
            {
                history.Extend(Edit);
            }
            else
            {
                Edit();
            }
            _written = (history.Position, -1);
            return null;
        }
        catch (EditRefusedException e)
        {
            return Problem(e);
        }
    }

    // ---- Taking back ----

    public long LastStep => Book.History.LastNumber;

    public bool CanStep(bool forward, long after) => forward ? Book.History.CanRedo && Book.History.RedoNumber > after : Book.History.CanUndo && Book.History.UndoNumber > after;

    public int? Step(bool forward, long after)
    {
        Step? step = null;
        if (CanStep(forward, after))
        {
            Do(() => step = forward ? Book.History.Redo() : Book.History.Undo());
        }
        Rest();
        var t = Now.Table;
        return step?.Before is Editor.Place { Area: var a } place && place.Sheet == t.Sheet && a.Row1 >= t.DataArea.Row1 && a.Row1 <= t.DataArea.Row2 + 1 ? a.Row1 - t.DataArea.Row1 : null;
    }
}
