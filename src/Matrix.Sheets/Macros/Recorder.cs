// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Editing;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>
/// Writes down what is done with a workbook, step by step. It listens to the <see cref="Editor"/> and not to buttons, so
/// it is the same whichever way something was done; and it goes along with undo and redo: what the user has taken back is
/// not in the recording.
/// </summary>
public sealed class Recorder : IDisposable
{
    private sealed record Entry(MacroStep Step, long Number)
    {
        public bool IsDone { get; set; } = true;
    }

    private readonly Editor _editor;
    private readonly List<Entry> _entries = [];
    private readonly List<MacroStep> _pending = [];
    private readonly FreshCells _fresh = new();
    private readonly Dictionary<string, int> _sheets;
    private readonly string _home;
    private readonly CellPos _start;

    /// <param name="editor">The workbook.</param>
    /// <param name="sheet">The sheet in front.</param>
    /// <param name="cell">The selected cell.</param>
    public Recorder(Editor editor, Sheet sheet, CellPos cell)
    {
        (_editor, _home, _start) = (editor, sheet.Name, cell);
        _sheets = editor.Book.Sheets.Where(s => s.SheetId > 0).ToDictionary(s => s.Name, s => s.SheetId);
        editor.Recorder = this;
        editor.Book.Fresh = _fresh;
        editor.Book.History.Finished += OnFinished;
        editor.Book.History.Changed += OnChanged;
    }

    /// <summary>The steps are others than before.</summary>
    public event Action? Changed;

    /// <summary>Something was done that cannot be recorded; its name in the texts of the program.</summary>
    public event Action<string>? Missed;

    public IReadOnlyList<MacroStep> Steps => [.. _entries.Where(e => e.IsDone).Select(e => e.Step)];

    public int Count => _entries.Count(e => e.IsDone);

    public bool IsFull => _entries.Count >= Recording.MaxSteps;

    /// <summary>The step of the history that was finished last.</summary>
    internal Step? Last { get; private set; }

    public void Dispose()
    {
        _editor.Recorder = null;
        _editor.Book.Fresh = null;
        _editor.Book.History.Finished -= OnFinished;
        _editor.Book.History.Changed -= OnChanged;
    }

    /// <summary>What has been recorded so far; null when that is nothing.</summary>
    public Recording? ToRecording(string name, PlayWhere where = PlayWhere.OpenSheet)
    {
        var steps = Steps;
        if (steps.Count == 0)
        {
            return null;
        }
        var home = steps.FirstOrDefault(s => s is not SkippedStep)?.On ?? _home;
        // The first cell of the first step there, unless that is about whole rows and columns.
        var start = steps.Where(s => s.On == home).SelectMany(s => s.At).Where(a => !a.IsWholeCols && !a.IsWholeRows).Select(a => (CellPos?)a.TopLeft).FirstOrDefault() ?? _start;
        return new Recording { Name = name, Where = where, Home = home, Start = start, Sheets = _sheets, Steps = steps };
    }

    // ---- What the editor tells ----

    /// <summary>Completes a step with what the lists and tables around are like at this moment, before it is done.</summary>
    internal MacroStep Complete(MacroStep step, Sheet sheet, IReadOnlyList<Area> at)
    {
        step = step with { On = sheet.Name, At = [.. at], Language = _editor.Book.Culture.TwoLetterISOLanguageName == "hu" ? "hu" : "en" };
        var lists = new List<KnownList>();
        var tables = new List<KnownTable>();
        void See(string on, Area cells)
        {
            if (lists.Count < 20 && cells != Area.Whole && _editor.Book.FindSheet(on) is { } where && _fresh.ListAt(_editor, where, cells.Row1, cells.Col1) is { } near
                && _fresh.ListAt(_editor, where, near.Row1, near.Col1) is { } list && FreshCells.Concerns(cells, list) && new KnownList(where.Name, list) is var known && !lists.Contains(known))
            {
                lists.Add(known);
            }
        }
        // Of very many places the first ones are enough: a selection like that has nothing to do with the end of a list.
        foreach (var a in step.At.Take(20))
        {
            See(step.On, a);
        }
        foreach (var (on, a) in step.Sources())
        {
            See(on, a);
        }
        foreach (var (text, cell) in step.Formulas())
        {
            if (text.Length < 2 || text[0] is not ('=' or '+' or '-') || !Parser.TryParse(text[0] == '-' ? text : text[1..], _editor.Syntax, cell.Row, cell.Col, out var tree) || tree is null)
            {
                continue;
            }
            Rewriter.Any(tree, n =>
            {
                if (n is AreaNode { Sheet: null or { Book: null, Last: null } } a && a.At(cell.Row, cell.Col) is { } cells)
                {
                    See(a.Sheet?.Name ?? step.On, cells);
                }
                else if (n is TableNode { Table.Length: > 0 } t && _editor.Book.FindTable(t.Table) is { } table && tables.Count < 20 && !tables.Exists(x => x.Name == table.Name))
                {
                    tables.Add(new KnownTable(table.Name, table.Sheet.Name, table.Area.TopLeft));
                }
                return false;
            });
        }
        return step with { Lists = lists, Tables = tables };
    }

    /// <summary>Something has been done.</summary>
    /// <param name="step">What.</param>
    /// <param name="before">The last finished step of the history before that.</param>
    internal void Add(MacroStep step, Step? before)
    {
        if (_editor.Book.History.IsRunning)
        {
            // A part of something larger, which may still fail.
            _pending.Add(step);
            return;
        }
        Keep(step, ReferenceEquals(Last, before) ? 0 : Last!.Number);
        Changed?.Invoke();
    }

    private void Keep(MacroStep step, long number)
    {
        if (!_editor.Book.History.CanRedo)
        {
            _entries.RemoveAll(e => !e.IsDone);
        }
        if (IsFull)
        {
            Missed?.Invoke("recorder.full");
            return;
        }
        if (!step.IsSound())
        {
            // From an unusual file something may come that this program would not read back.
            step = new SkippedStep("record.unusual") { On = step.On, Language = step.Language };
        }
        _entries.Add(new Entry(step, number));
        if (step is SkippedStep { What: var what })
        {
            Missed?.Invoke(what);
        }
    }

    private void OnFinished(Step step, bool carriedThrough)
    {
        Last = step;
        if (_pending.Count == 0)
        {
            return;
        }
        List<MacroStep> done = carriedThrough ? [.. _pending] : [];
        _pending.Clear();
        var adds = _entries.Exists(e => e.Number == step.Number);
        foreach (var s in done)
        {
            // Added to a step that is there already, as when a title is typed: the last one of the same kind counts.
            var same = adds ? _entries.FindLastIndex(e => e.Number == step.Number && e.Step.GetType() == s.GetType() && e.Step.On == s.On && e.Step.At.SequenceEqual(s.At)) : -1;
            if (same >= 0)
            {
                _entries[same] = new Entry(s, step.Number);
            }
            else
            {
                Keep(s, step.Number);
            }
        }
        if (done.Count > 0)
        {
            Changed?.Invoke();
        }
    }

    private void OnChanged(Step step)
    {
        var any = false;
        foreach (var e in _entries.Where(e => e.Number == step.Number && e.IsDone != step.IsDone))
        {
            e.IsDone = step.IsDone;
            any = true;
        }
        if (any)
        {
            Changed?.Invoke();
        }
    }
}
