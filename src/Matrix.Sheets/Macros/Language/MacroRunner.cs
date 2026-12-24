// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Common.Editing;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>How much a macro may take of everything.</summary>
public sealed record MacroLimits
{
    /// <summary>Statements done.</summary>
    public long Steps { get; init; } = 20_000_000;

    /// <summary>Time spent on working, that of the user not counted.</summary>
    public TimeSpan Time { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>For one statement: while it lasts, nothing else can happen, not even stopping it.</summary>
    public TimeSpan StepTime { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Memory taken.</summary>
    public long Bytes { get; init; } = 1_000_000_000;

    /// <summary>Changes of cells; each of them is kept for undoing.</summary>
    public int Changes { get; init; } = Player.MostChanges;
}

/// <summary>Why a statement cannot be done, in words for the user.</summary>
internal sealed class MacroRefusedException(string key, params object[] args) : Exception(key)
{
    public string Key { get; } = key;

    public object[] Args { get; } = args;
}

/// <summary>
/// Runs a macro, a little at a time, as a single step of the history. All it has is the <see cref="Editor"/> of the open
/// workbook and the functions of the cells: no file, no network, no other program and nothing of this one can be named in
/// the language, and there is no command that would reach them. Time, steps, memory and changes are limited.
/// </summary>
public sealed partial class MacroRunner
{
    /// <summary>As many messages are shown.</summary>
    private const int MostMessages = 100;

    private readonly MacroProgram _program;
    private readonly MacroLimits _limits;
    private readonly WorkGuard _guard;
    private readonly ILayout? _layout;
    private readonly Scope[] _variables;
    private readonly string?[] _formats;
    private readonly Loop[] _loops;
    private readonly Scope? _scope;
    private readonly List<string> _messages = [];
    private readonly List<(Sheet Sheet, Area Area)> _touched = [];
    private readonly CellPos _start;
    private Player? _playing;
    private Sheet _sheet;
    private MacroStatement _statement;
    private int _at;
    private long _steps;
    private bool _stale;
    private bool _isOver;

    /// <summary>Begins to run; <see cref="Finish"/> or <see cref="Cancel"/> has to follow.</summary>
    /// <param name="editor">The workbook.</param>
    /// <param name="program">A macro without mistakes.</param>
    /// <param name="sheet">The sheet in front.</param>
    /// <param name="selection">The selected cells.</param>
    /// <param name="layout">The screen, if there is one.</param>
    /// <param name="limits">Tests set them lower.</param>
    public MacroRunner(Editor editor, MacroProgram program, Sheet sheet, IReadOnlyList<Area> selection, ILayout? layout = null, MacroLimits? limits = null)
    {
        if (!program.CanRun)
        {
            throw new InvalidOperationException("The macro has mistakes in it.");
        }
        if (editor.Recorder is not null)
        {
            throw new InvalidOperationException("Recording is still going on.");
        }
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        (Editor, _program, _sheet, _layout, _limits, _start, _statement) = (editor, program, sheet, layout, limits ?? new MacroLimits(), selection[0].TopLeft, program.Statements[0]);
        _guard = new WorkGuard { MostTime = _limits.Time, MostStepTime = _limits.StepTime, MostBytes = _limits.Bytes };
        _loops = new Loop[program.Loops];
        _formats = new string?[program.Variables.Count];
        _variables = new Scope[program.Variables.Count];
        for (var i = _variables.Length - 1; i >= 0; i--)
        {
            _variables[i] = _scope = new Scope(program.Variables[i], CellValue.Empty, _scope);
        }
        // The selected cells, by both names.
        _variables[0].Value = _variables[1].Value = new RefVal([.. selection.Select(a => (sheet, a))]);
        Book.History.StartGroup("undo.macro", new Editor.Place(sheet, selection[0]));
    }

    public Editor Editor { get; }

    public Workbook Book => Editor.Book;

    /// <summary>The line it is at, from 0.</summary>
    public int Line => _statement.Line;

    /// <summary>What it has to say to the user.</summary>
    public IReadOnlyList<string> Messages => _messages;

    /// <summary>The sheet something was last done on.</summary>
    public Sheet LastSheet => Book.Sheets.Contains(_sheet) ? _sheet : Book.Sheets.First(s => s.IsWorksheet);

    /// <summary>The cells something was put into; not more than a few hundred places.</summary>
    public IReadOnlyList<(Sheet Sheet, Area Area)> Touched => _touched;

    /// <summary>Statements done.</summary>
    public long Steps => _steps;

    /// <summary>
    /// Goes on for about so long; false when it has come to the end. When it cannot go on, everything it has done is taken
    /// back, and the reason is thrown.
    /// </summary>
    public bool Work(TimeSpan time)
    {
        if (_isOver || _at >= _program.Statements.Count)
        {
            return false;
        }
        try
        {
            Book.History.Run("undo.macro", () => Watched(time));
            // The last sums of the round are worked out by now, too.
            CheckGuard();
        }
        catch (Exception e)
        {
            var problem = Explain(e, out var cause);
            Cancel();
            throw new MacroStoppedException(problem, cause);
        }
        return _at < _program.Statements.Count;
    }

    private void Watched(TimeSpan time)
    {
        var watch = Stopwatch.StartNew();
        _guard.Enter();
        Editor.IsFenced = true;
        try
        {
            do
            {
                _statement = _program.Statements[_at];
                _guard.NextStep();
                if (++_steps > _limits.Steps)
                {
                    throw new MacroRefusedException("macro.stop.steps", _limits.Steps);
                }
                if (_playing is not null)
                {
                    GoOnPlaying();
                }
                else
                {
                    var to = _statement.Do(this);
                    if (_playing is null)
                    {
                        _at = to?.At ?? _at + 1;
                    }
                }
                if (Book.History.GroupSize > _limits.Changes)
                {
                    throw new MacroRefusedException("macro.stop.changes", _limits.Changes);
                }
            }
            while (_at < _program.Statements.Count && watch.Elapsed < time);
            Refresh();
        }
        finally
        {
            Editor.IsFenced = false;
            _guard.Leave();
            if (_guard.Over is not null)
            {
                // Some results were broken off as well: all of them are worked out anew once everything is taken back.
                Book.Calculator.StructureChanged();
            }
        }
    }

    /// <summary>Runs all of it at once.</summary>
    public bool RunAll()
    {
        while (Work(TimeSpan.FromSeconds(1)))
        {
        }
        return Finish();
    }

    /// <summary>Makes one step of all that was done; false when nothing has changed.</summary>
    public bool Finish()
    {
        if (_isOver)
        {
            return false;
        }
        _isOver = true;
        return Book.History.EndGroup();
    }

    /// <summary>Takes everything back.</summary>
    public void Cancel()
    {
        if (!_isOver)
        {
            _isOver = true;
            _playing?.Cancel();
            Book.History.CancelGroup();
        }
    }

    private void CheckGuard()
    {
        if (_guard.Over is { } limit)
        {
            throw new WorkStoppedException(limit);
        }
    }

    /// <summary>Says why it was stopped, and where.</summary>
    private MacroProblem Explain(Exception e, out Exception? cause)
    {
        cause = null;
        MacroProblem At(string key, params object[] args) => new(_statement.Line, _statement.Start, _statement.Length, key, args);
        if (WorkGuard.IsStop(e))
        {
            return (e as WorkStoppedException ?? (WorkStoppedException)e.InnerException!).Limit switch
            {
                WorkLimit.Time => At("macro.stop.time", Math.Round(_limits.Time.TotalMinutes, 1)),
                WorkLimit.StepTime => At("macro.stop.stepTime", Math.Round(_limits.StepTime.TotalSeconds, 1)),
                _ => At("macro.stop.memory"),
            };
        }
        switch (e)
        {
            case MacroRefusedException r:
                return At(r.Key, r.Args);
            case FormulaLimitException or OutOfMemoryException:
                return At("macro.stop.memory");
            case InsufficientExecutionStackException:
                return At("macro.stop.deep");
            case EditRefusedException or CheckFailedException or PlayStoppedException or FormulaException:
                cause = e;
                return At("macro.stop.refused");
            default:
                // Something nobody has thought of. The workbook is as it was; that is what counts.
                cause = e;
                return At("macro.stop.other");
        }
    }

    // ---- Working out ----

    /// <summary>Brings the results in the cells up to date, when something has changed since.</summary>
    private void Refresh()
    {
        if (_stale)
        {
            _stale = false;
            Book.Settle();
            CheckGuard();
        }
    }

    private Val Run(MacroExpression x) => Run(x.Node, x);

    private Val Run(Node node, MacroExpression x)
    {
        if (x.ReadsCells)
        {
            Refresh();
        }
        CheckSheets(x);
        var eval = new Eval(Book, _sheet, 0, 0);
        var v = eval.Run(node, true, _scope);
        CheckGuard();
        if (eval.Unsupported)
        {
            throw new MacroRefusedException("macro.stop.unsupported");
        }
        // B{0} is a mistake in the macro, not a value to go on with; IFERROR has had its chance.
        return eval.Lost is not { } lost || !v.IsSingle || !v.Single.IsError ? v : lost.Length > 0 ? throw new EditRefusedException("refused.macroSheet", lost) : throw new MacroRefusedException("macro.stop.place");
    }

    /// <summary>A sheet that is not there might be something else to another program: "other.xlsx!name" is a way into another file.</summary>
    private void CheckSheets(MacroExpression x)
    {
        foreach (var name in x.Sheets)
        {
            if (Book.FindSheet(name) is null)
            {
                throw new EditRefusedException("refused.macroSheet", name);
            }
        }
    }

    private Eval Here => new(Book, _sheet, 0, 0);

    /// <summary>A value of its own: of cells what is in them now.</summary>
    private Val Value(MacroExpression x)
    {
        var v = Run(x);
        return v.Ref is null ? v : v.Ref.IsSingle ? Here.One(v) : Here.ToArray(v);
    }

    /// <summary>One value; an error in it stops the macro.</summary>
    private CellValue Single(MacroExpression x)
    {
        var v = Value(x);
        if (!v.IsSingle)
        {
            throw new MacroRefusedException("macro.stop.oneValue");
        }
        return v.Single.IsError ? throw new MacroRefusedException("macro.stop.error", ErrorName(v.Single.Error)) : v.Single;
    }

    private string ErrorName(ErrorCode code) => Errors.Name(code, Book.Culture.TwoLetterISOLanguageName == "hu");

    private double Number(MacroExpression x)
    {
        var v = Single(x);
        return Here.ToNumber(v) is { IsNumber: true } n ? n.Number : throw new MacroRefusedException("macro.stop.number", Here.ToText(v).Text);
    }

    private string Text(MacroExpression x) => Here.ToText(Single(x)).Text;

    internal bool IsTrue(MacroExpression x)
    {
        var v = Single(x);
        return Eval.ToBool(v) is { IsBool: true } b ? b.Bool : throw new MacroRefusedException("macro.stop.condition", Here.ToText(v).Text);
    }

    /// <summary>Cells.</summary>
    private RefVal Places(MacroExpression x)
    {
        var v = Run(x);
        if (v.Ref is { } r)
        {
            return r;
        }
        throw v.IsSingle && v.Single is { IsError: true, Error: not ErrorCode.Ref } e ? new MacroRefusedException("macro.stop.error", ErrorName(e.Error)) : new MacroRefusedException("macro.stop.place");
    }

    /// <summary>One area.</summary>
    private (Sheet Sheet, Area Area) Place(MacroExpression x) => Places(x) is { IsSimple: true } r ? (r.Sheet, r.Area) : throw new MacroRefusedException("macro.stop.oneArea");

    private void Touch(Sheet sheet, Area area)
    {
        if (_touched.Count < 300 && (_touched.Count == 0 || _touched[^1] != (sheet, area)))
        {
            _touched.Add((sheet, area));
        }
        _stale = true;
    }

    // ---- Going on somewhere else ----

    internal MacroMark? Stop() => new() { At = _program.Statements.Count };

    private sealed class Loop
    {
        public double Next;
        public double Last;
        public double Step;
        public long Index;
        public RefVal? Cells;
        public ArrayVal? Values;
        public int Area;
    }

    internal void StartCount(int loop, MacroExpression times) => _loops[loop] = new Loop { Last = Math.Floor(Number(times)) };

    internal bool Count(int loop) => ++_loops[loop].Next <= _loops[loop].Last;

    internal void StartRange(int loop, MacroExpression from, MacroExpression to, MacroExpression? step)
    {
        var by = step is null ? 1 : Number(step);
        if (by == 0)
        {
            throw new MacroRefusedException("macro.stop.stepZero");
        }
        _loops[loop] = new Loop { Next = Number(from), Last = Number(to), Step = by };
    }

    internal bool Range(int loop, int variable)
    {
        var l = _loops[loop];
        // Counted from the start: 0.1 added ten times is not quite 1.
        var now = Eval.CompareNumbers(l.Next + l.Index * l.Step, Math.Round(l.Next + l.Index * l.Step, 10)) == 0 ? Math.Round(l.Next + l.Index * l.Step, 10) : l.Next + l.Index * l.Step;
        if (l.Step > 0 ? now > l.Last : now < l.Last)
        {
            return false;
        }
        l.Index++;
        SetVariable(variable, now, null);
        return true;
    }

    internal void StartEach(int loop, MacroExpression list)
    {
        var v = Run(list);
        if (v.Ref is { } cells)
        {
            // Whole columns end where there is nothing more.
            _loops[loop] = new Loop { Cells = new RefVal([.. cells.Areas.Select(a => (a.Sheet, a.Area.IsWholeCols || a.Area.IsWholeRows ? Eval.Trim(a.Sheet, a.Area) : a.Area))]) };
            return;
        }
        _loops[loop] = new Loop { Values = v.Lambda is null ? Here.ToArray(v) : throw new MacroRefusedException("macro.stop.oneValue") };
    }

    internal bool Each(int loop, int variable)
    {
        var l = _loops[loop];
        if (l.Values is { } values)
        {
            if (l.Index >= values.Data.Length)
            {
                return false;
            }
            SetVariable(variable, values.Data[l.Index++], null);
            return true;
        }
        while (l.Area < l.Cells!.Areas.Count)
        {
            var (sheet, area) = l.Cells.Areas[l.Area];
            if (l.Index < area.Count)
            {
                var (row, col) = ((int)(l.Index / area.Cols), (int)(l.Index % area.Cols));
                l.Index++;
                SetVariable(variable, new RefVal(sheet, Area.Of(area.Row1 + row, area.Col1 + col)), null);
                return true;
            }
            (l.Area, l.Index) = (l.Area + 1, 0);
        }
        return false;
    }

    // ---- Variables ----

    private void SetVariable(int variable, Val value, string? format)
    {
        _variables[variable].Value = value;
        _formats[variable] = format;
    }

    internal void Set(int variable, MacroExpression x, bool place)
    {
        if (place)
        {
            SetVariable(variable, Places(x), null);
            return;
        }
        SetVariable(variable, Value(x), x.MayHaveFormat ? FormatOf(x) : null);
    }

    /// <summary>A variable that stands for cells passes on what it is given to them.</summary>
    internal void Assign(int variable, MacroExpression x)
    {
        if (_variables[variable].Value.Ref is { } cells)
        {
            Write(cells, x);
            return;
        }
        Set(variable, x, false);
    }

    /// <summary>The kind of number a value would be shown as in a cell: a day as a day, money as money.</summary>
    private string? FormatOf(MacroExpression x)
    {
        string? Named(string name)
        {
            var i = x.Bound.Contains(name) ? -1 : _program.IndexOf(name);
            return i < 0 ? null : _variables[i].Value.Ref is { } r ? Editor.FormatAt(r.Sheet, r.Area.Row1, r.Area.Col1) : _formats[i];
        }
        return Editor.FormatFor(WithPlaces(x.Node), _sheet, Named);
    }

    /// <summary>The same with ordinary references in the place of those that are worked out.</summary>
    private Node WithPlaces(Node node) => !Rewriter.Any(node, n => n is PlaceNode or OnSheetNode) ? node : Rewriter.Rewrite(node, n =>
    {
        switch (n)
        {
            case PlaceNode p:
                return Here.Run(p, true, _scope).Ref is { IsSimple: true } r ? AreaNode.From(p.Sheet, r.Area, p.Col is null ? AreaShape.Rows : AreaShape.Cell, (p.Abs.Row, p.Abs.Col, p.Abs.Row, p.Abs.Col), 0, 0) : throw new MacroRefusedException("macro.stop.place");
            case OnSheetNode o:
                var name = Here.ToText(Here.One(Here.Run(o.Sheet, true, _scope)));
                return name.IsText && Book.FindSheet(name.Text) is { } sheet ? Rewriter.Rewrite(o.Area, a => a is AreaNode { Sheet: null } area ? area with { Sheet = new SheetSpec(sheet.Name) } : a) : throw new MacroRefusedException("macro.stop.place");
            case BinaryNode { Op: Op.Range, Left: AreaNode { Shape: AreaShape.Cell } first, Right: AreaNode { Shape: AreaShape.Cell } last } when first.At(0, 0) is { } from && last.At(0, 0) is { } to:
                // Two corners that were worked out are an area like any other.
                var (up, left) = (from.Row1 <= to.Row1, from.Col1 <= to.Col1);
                return AreaNode.From(first.Sheet, Area.Between(from.TopLeft, to.TopLeft), AreaShape.Range, ((up ? first : last).Row1.Abs, (left ? first : last).Col1.Abs, (up ? last : first).Row1.Abs, (left ? last : first).Col1.Abs), 0, 0);
            default:
                return n;
        }
    });

    // ---- Cells ----

    internal void Write(MacroExpression target, MacroExpression value) => Write(Places(target), value);

    private void Write(RefVal target, MacroExpression x)
    {
        var v = Run(x);
        if (v.Lambda is not null)
        {
            throw new MacroRefusedException("macro.stop.oneValue");
        }
        foreach (var (sheet, to) in target.Areas)
        {
            var area = to;
            if (v.IsSingle || v.Ref is { IsSingle: true })
            {
                var one = Here.One(v);
                Editor.SetValues(sheet, area, (_, _) => one, one.IsNumber && x.MayHaveFormat ? (_, _) => FormatOf(x) : null);
                Touch(sheet, area);
                continue;
            }
            var values = Here.ToArray(v);
            if (area.IsSingle || sheet.MergeAt(area.Row1, area.Col1) == area)
            {
                // From this cell on, as much room as it takes.
                area = new Area(area.Row1, area.Col1, area.Row1 + values.Rows - 1, area.Col1 + values.Cols - 1);
                if (area.Row2 >= A1.MaxRows || area.Col2 >= A1.MaxCols)
                {
                    throw new EditRefusedException("refused.macroEdge");
                }
            }
            else if (area.Rows != values.Rows && values.Rows > 1 || area.Cols != values.Cols && values.Cols > 1)
            {
                throw new MacroRefusedException("macro.stop.size", values.Rows, values.Cols, area.Rows, area.Cols);
            }
            // Cells taken as they are bring their kinds of numbers along.
            Func<int, int, string?>? format = v.Ref is { IsSimple: true } from ? (r, c) => Editor.FormatAt(from.Sheet, from.Area.Row1 + Math.Min(r, from.Area.Rows - 1), from.Area.Col1 + Math.Min(c, from.Area.Cols - 1)) : x.MayHaveFormat ? (_, _) => FormatOf(x) : null;
            Editor.SetValues(sheet, area, values.Spread, format);
            Touch(sheet, area);
        }
    }
}
