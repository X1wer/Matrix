// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Common.Editing;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>What a macro asks of the user.</summary>
/// <param name="Text">Its words.</param>
/// <param name="Title">What it calls its window; may be empty.</param>
/// <param name="Buttons">The numbers of the answers, as VBA has them (1 OK, 2 Cancel, 3 Abort, 4 Retry, 5 Ignore, 6 Yes, 7 No); empty when a text is asked for.</param>
/// <param name="Chosen">Which of the buttons is the usual one.</param>
/// <param name="Mark">16 an error, 32 a question, 48 a warning, 64 something to know, 0 nothing of that.</param>
/// <param name="Initial">For a text: what stands there at first.</param>
public sealed record VbaQuestion(string Text, string Title, IReadOnlyList<int> Buttons, int Chosen, int Mark, string Initial)
{
    public bool WantsText => Buttons.Count == 0;

    /// <summary>A number has to be typed.</summary>
    public bool WantsNumber { get; init; }

    internal bool GivesFalse { get; init; }

    /// <summary>A yes or no has to be typed.</summary>
    public bool WantsBool { get; init; }
}

/// <summary>
/// Runs a macro of Excel, a little at a time, as a single step of the history. It has the open workbook, through its
/// <see cref="Editor"/>, and the functions of the cells; what a macro can name at all stands in <see cref="VbaClasses"/>. No file, no
/// other program, no part of Windows and nothing of this program can be reached from there. Time, steps, memory and changes are limited.
/// </summary>
public sealed partial class VbaRunner
{
    /// <summary>Procedures that call each other.</summary>
    private const int MostDeep = 5_000;

    /// <summary>Places a procedure can come back to with "Return".</summary>
    private const int MostBack = 100_000;

    /// <summary>Why a procedure was begun, when nobody has called it.</summary>
    private enum Reason : byte { Called, Beginning, End, News }

    private sealed class Frame(VbaRoutineCode routine, VbaBox[] slots, int stack)
    {
        public readonly VbaRoutineCode Routine = routine;
        public readonly VbaBox[] Slots = slots;

        /// <summary>How much was on the stack when it began.</summary>
        public readonly int Stack = stack;

        public int At;

        /// <summary>The statement it is at.</summary>
        public int Place;

        public VbaOnErrorKind OnError = VbaOnErrorKind.Stop;
        public int Handler;

        /// <summary>The statement that failed, while its error is being dealt with; -1 otherwise.</summary>
        public int Failed = -1;

        /// <summary>The thing it works for; null in ordinary modules.</summary>
        public VbaInstance? Me;

        public Reason Why;

        /// <summary>The variable the new thing was made for.</summary>
        public VbaBox? For;

        /// <summary>Of what it gives, these ones are wanted: "Items(2)", when "Items" itself takes nothing.</summary>
        public (object?[] Args, string?[]? Names)? Then;

        /// <summary>What nobody may hold any more, but has not been looked at when this procedure for an end began.</summary>
        public List<object>? Left;

        public Stack<int>? Back;
    }

    private readonly VbaProgram _program;
    private readonly MacroLimits _limits;
    private WorkGuard _guard;
    private readonly ILayout? _layout;
    private readonly VbaBox[] _shared;
    private readonly List<Frame> _frames = [];
    private readonly List<(Sheet Sheet, Area Area)> _touched = [];
    private object?[] _stack = new object?[256];
    private int _top;
    private long _steps;
    private bool _isOver;
    private bool _isDone;
    private bool _hasBegun;

    /// <summary>Begins to run; <see cref="Finish"/> or <see cref="Cancel"/> has to follow.</summary>
    /// <param name="editor">The workbook.</param>
    /// <param name="program">A macro without problems.</param>
    /// <param name="sheet">The sheet in front.</param>
    /// <param name="selection">The selected cells.</param>
    /// <param name="layout">The screen, if there is one.</param>
    /// <param name="limits">Tests set them lower.</param>
    /// <param name="active">The cell typing would go into; the first of the selected ones unless given.</param>
    /// <param name="around">What else there is to know: the name of the workbook, and what may start by itself.</param>
    public VbaRunner(Editor editor, VbaProgram program, Sheet sheet, IReadOnlyList<Area> selection, ILayout? layout = null, MacroLimits? limits = null, CellPos? active = null, VbaAround? around = null)
    {
        if (!program.CanRun)
        {
            throw new InvalidOperationException("The macro cannot run here.");
        }
        if (editor.Recorder is not null)
        {
            throw new InvalidOperationException("Recording is still going on.");
        }
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        (_program, _layout, _limits, _around) = (program, layout, limits ?? new MacroLimits(), around ?? new VbaAround());
        _home = _front = _hand = new VbaBook(editor, _around.Name, sheet, selection[0]);
        _books.Add(_home);
        EventsAreOn = _around.EventsAreOn;
        _guard = MakeGuard();
        Convert = new VbaConvert(Book.Culture, () => Book.Now());
        Formats = new VbaCellFormats(Book.Culture);
        _selections[sheet] = (new VbaRange(this, sheet, selection), new VbaRange(this, sheet, [active is { } at ? Area.Of(at.Row, at.Col) : Area.Of(selection[0].Row1, selection[0].Col1)]));
        Err = new VbaErr();
        _shared = new VbaBox[program.Shared.Count];
        StartGroups();
    }

    private readonly VbaAround _around;

    /// <summary>For the next turn: time and steps begin anew, but what is held was taken by this macro all the same.</summary>
    private WorkGuard NextGuard() => new(_guard) { MostTime = _limits.Time, MostStepTime = _limits.StepTime, MostBytes = _limits.Bytes };

    private WorkGuard MakeGuard() => new() { MostTime = _limits.Time, MostStepTime = _limits.StepTime, MostBytes = _limits.Bytes };

    internal VbaConvert Convert { get; }

    internal VbaCellFormats Formats { get; }

    internal VbaErr Err { get; }

    /// <summary>The module and the line it is at.</summary>
    public (string Module, int Line) Here => _frames.Count > 0 && _frames[^1] is var f && f.Place < f.Routine.Places.Count ? (f.Routine.Module.Name, f.Routine.Places[f.Place].At.Line) : (_program.Module.Name, _program.Procedure.Line);

    /// <summary>What it waits for; null while it works.</summary>
    public VbaQuestion? Question { get; private set; }

    /// <summary>The cells something was put into; not more than a few hundred places.</summary>
    public IReadOnlyList<(Sheet Sheet, Area Area)> Touched => _touched;

    /// <summary>Statements done.</summary>
    public long Steps => _steps;

    // ---- Going on ----

    /// <summary>
    /// Goes on for about so long, or until it has a <see cref="Question"/>; false when it has come to the end. When it cannot go on,
    /// everything it has done is taken back, and the reason is thrown.
    /// </summary>
    /// <summary>It has been finished, or taken back.</summary>
    public bool IsOver => _isOver;

    public bool Work(TimeSpan time)
    {
        if (_isOver || _isDone)
        {
            return false;
        }
        if (Question is not null || Wish is not null)
        {
            throw new InvalidOperationException("It waits for an answer.");
        }
        if (IsListening)
        {
            // Nothing has happened since.
            return true;
        }
        if (_isResting)
        {
            _isResting = false;
            StartGroups();
        }
        IsPausing = false;
        try
        {
            RunIn(0, () => Watched(time));
            // The last sums of the round are worked out by now, too.
            CheckGuard();
        }
        catch (Exception e)
        {
            var problem = Explain(e, out var cause);
            Cancel();
            throw new VbaStoppedException(problem, cause);
        }
        if (_isDone)
        {
            CloseAll();
        }
        else if (IsListening)
        {
            Rest();
        }
        return !_isDone;
    }

    private void Watched(TimeSpan time)
    {
        var watch = Stopwatch.StartNew();
        _guard.Enter();
        Fence(true);
        try
        {
            if (!_hasBegun)
            {
                // Here and not before, because these may be large as well.
                _hasBegun = true;
                for (var i = 0; i < _shared.Length; i++)
                {
                    WorkGuard.Tick(4);
                    _shared[i] = _program.Shared[i].Make();
                    Remember(i);
                }
                Begin(_program.Routines[0], GivenAtStart());
            }
            while (!_isDone && Question is null && Wish is null && !IsListening && !IsPausing)
            {
                try
                {
                    if (_late is { } late)
                    {
                        _late = null;
                        throw late;
                    }
                    if (!Go(watch, time))
                    {
                        break;
                    }
                }
                catch (VbaError e)
                {
                    if (!Catch(e))
                    {
                        throw;
                    }
                }
                catch (EditRefusedException e) when (e.IsOfProtection)
                {
                    // A macro may expect this. When it does not, the words of the refusal say more than a number.
                    if (!Catch(new VbaError(1004)))
                    {
                        throw;
                    }
                }
            }
            RefreshAll();
            if (_isDone)
            {
                CheckPivotsAreDone();
            }
        }
        finally
        {
            Fence(false);
            _guard.Leave();
            (_hand, _isInMember) = (_front, false);
            if (_guard.Over is not null)
            {
                // Some results were broken off as well: all of them are worked out anew once everything is taken back.
                _books.ForEach(b => b.Book.Calculator.StructureChanged());
            }
        }
    }

    /// <summary>The macro may deal with an error itself: the procedure it happened in, or one of those that called it.</summary>
    private bool Catch(VbaError e)
    {
        // What was asked for in the middle of this statement has no place any more.
        (Question, Wish) = (null, null);
        for (var i = _frames.Count - 1; i >= 0; i--)
        {
            var f = _frames[i];
            if (f.OnError == VbaOnErrorKind.Stop || f.Failed >= 0)
            {
                if (f.Why is Reason.End or Reason.News)
                {
                    // Nobody has called it, so there is nobody who could deal with it.
                    return false;
                }
                continue;
            }
            var next = f.Routine.Places[f.Place].Next;
            if (f.OnError == VbaOnErrorKind.Next && next < 0)
            {
                // Nobody could say where to go on: with the inside of a loop that has not begun, or behind it.
                return false;
            }
            for (var n = _frames.Count - 1; n > i; n--)
            {
                if (_frames[n].For is { } unmade)
                {
                    unmade.Value = VbaObject.Nothing;
                }
                Left(_frames[n]);
            }
            _frames.RemoveRange(i + 1, _frames.Count - i - 1);
            while (_acts.TryPeek(out var act) && act.Depth > _frames.Count)
            {
                _acts.Pop();
            }
            Drop(f.Stack);
            Err.Set(e.Number, e.Text ?? VbaErrors.Text(e.Number, IsHungarian), e.From ?? "VBAProject");
            if (f.OnError == VbaOnErrorKind.Next)
            {
                f.At = next;
            }
            else
            {
                f.Failed = f.Place;
                f.At = f.Handler;
            }
            return true;
        }
        return false;
    }

    internal bool IsHungarian => _home.Book.Culture.TwoLetterISOLanguageName == "hu";

    /// <summary>Runs all of it at once; the answers come from the function given.</summary>
    /// <param name="answer">Answers a question.</param>
    /// <param name="use">Does something on the windows, whenever it is up to the user; nothing more when it says no.</param>
    /// <param name="give">Gives it a workbook it wants to have, or says that there is none.</param>
    public bool RunAll(Func<VbaQuestion, object?>? answer = null, Func<VbaRunner, bool>? use = null, Action<VbaRunner, VbaWish>? give = null)
    {
        while (Work(TimeSpan.FromSeconds(1)))
        {
            if (Wish is { } wish)
            {
                if (give is null)
                {
                    HasNone();
                }
                else
                {
                    give(this, wish);
                }
            }
            if (IsListening && use?.Invoke(this) != true)
            {
                Cancel();
                return _hasKept;
            }
            if (Question is { } q)
            {
                var given = answer?.Invoke(q);
                if (q.WantsText)
                {
                    Answer(given as string);
                }
                else
                {
                    Answer(given is int i ? i : q.Buttons[0]);
                }
            }
        }
        return Finish();
    }

    /// <summary>The button the user has pressed.</summary>
    public void Answer(int button)
    {
        if (Question is not { WantsText: false } q || !q.Buttons.Contains(button))
        {
            throw new InvalidOperationException("There is no such question.");
        }
        Question = null;
        _stack[_top - 1] = button;
    }

    /// <summary>What the user has typed; null when they did not want to. False when something else is needed: a number.</summary>
    public bool Answer(string? text)
    {
        if (Question is not { WantsText: true } q)
        {
            throw new InvalidOperationException("There is no such question.");
        }
        object? value = text is null ? q.GivesFalse ? false : "" : text;
        if (text is not null && q.WantsNumber)
        {
            if (!InputParser.TryNumber(text, Book.Culture, false, out var number))
            {
                return false;
            }
            value = number;
        }
        else if (text is not null && q.WantsBool)
        {
            if (InputParser.Parse(text, Book.Culture).Value is not { IsBool: true } b)
            {
                return false;
            }
            value = b.Bool;
        }
        Question = null;
        _stack[_top - 1] = value;
        return true;
    }

    /// <summary>Makes one step of all that was done; false when nothing has changed.</summary>
    public bool Finish()
    {
        if (_isOver)
        {
            return false;
        }
        _isOver = true;
        try
        {
            KeepShared();
        }
        finally
        {
            // Whatever becomes of the variables: a group that stays open would be the end of undoing.
            CloseAll();
            if (!_isResting)
            {
                _hasKept |= EndGroups();
            }
        }
        return _hasKept;
    }

    /// <summary>Takes everything back, as far as it is not there to stay: what was done before the user had a turn on a window.</summary>
    public void Cancel()
    {
        if (!_isOver)
        {
            _isOver = true;
            _around.Memory?.Clear();
            (Question, Wish) = (null, null);
            CloseAll();
            if (!_isResting)
            {
                CancelGroups();
            }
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
    private VbaProblem Explain(Exception e, out Exception? cause)
    {
        cause = null;
        VbaProblem At(string key, params object[] args)
        {
            if (_frames.Count == 0 || _frames[^1] is var f && f.Place >= f.Routine.Places.Count)
            {
                return new VbaProblem(_program.Module.Name, _program.Procedure.Line, 0, 0, key, args);
            }
            var at = f.Routine.Places[f.Place].At;
            return new VbaProblem(f.Routine.Module.Name, at.Line, at.Start, at.Length, key, args);
        }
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
            case VbaError v:
                return At("macro.vba.error", v.Number, v.Text ?? VbaErrors.Text(v.Number, IsHungarian));
            case MacroRefusedException r:
                return At(r.Key, r.Args);
            case FormulaLimitException or OutOfMemoryException:
                return At("macro.stop.memory");
            case InsufficientExecutionStackException:
                return At("macro.stop.deep");
            case EditRefusedException or CheckFailedException or FormulaException:
                cause = e;
                return At("macro.stop.refused");
            default:
                // Something nobody has thought of. The workbook is as it was; that is what counts.
                cause = e;
                return At("macro.stop.other");
        }
    }

    // ---- The stack ----

    private void Push(object? value)
    {
        if (_top == _stack.Length)
        {
            if (_top > 4_000_000)
            {
                throw new VbaError(28);
            }
            Array.Resize(ref _stack, _top * 2);
        }
        _stack[_top++] = value;
    }

    private object? Pop()
    {
        var value = _stack[--_top];
        _stack[_top] = null;
        return value;
    }

    private void Drop(int to)
    {
        if (_top > to)
        {
            Array.Clear(_stack, to, _top - to);
            _top = to;
        }
    }

    /// <summary>The last so many, in their order.</summary>
    private object?[] Take(int count)
    {
        if (count == 0)
        {
            return [];
        }
        var all = _stack.AsSpan(_top - count, count).ToArray();
        Drop(_top - count);
        return all;
    }

    private Frame Begin(VbaRoutineCode routine, object?[] given, VbaInstance? me = null, Reason why = Reason.Called)
    {
        if (_frames.Count >= MostDeep)
        {
            throw new VbaError(28);
        }
        WorkGuard.Tick(routine.Slots.Count);
        var slots = new VbaBox[routine.Slots.Count];
        for (var i = 0; i < slots.Length; i++)
        {
            slots[i] = i < given.Length ? (VbaBox)given[i]! : routine.Slots[i].Make();
        }
        var frame = new Frame(routine, slots, _top) { Me = me, Why = why };
        _frames.Add(frame);
        return frame;
    }

    // ---- Doing it ----

    /// <summary>Goes on until the time is over (false), or something else stops it.</summary>
    private bool Go(Stopwatch watch, TimeSpan time)
    {
        if (IsHeld && !Ready())
        {
            return true;
        }
        var frame = _frames[^1];
        var code = frame.Routine.Code;
        var isFirst = true;
        while (true)
        {
            var now = code[frame.At];
            if (now.Op == VbaOp.Line)
            {
                if (!isFirst && watch.Elapsed >= time)
                {
                    return false;
                }
                isFirst = false;
                frame.Place = now.A;
                frame.At++;
                if (_program.Ends && LooksForEnds(true))
                {
                    // Somebody's end comes first; then this statement.
                    frame.At--;
                    (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
                    continue;
                }
                if (IsBehindCells())
                {
                    // Before the next statement the controls that show cells are told what the last one has changed.
                    frame.At--;
                    Perform(Following());
                    if (!Ready())
                    {
                        return true;
                    }
                    (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
                    continue;
                }
                _guard.NextStep();
                if (++_steps > _limits.Steps)
                {
                    throw new MacroRefusedException("macro.stop.steps", _limits.Steps);
                }
                if (ChangesSoFar > _limits.Changes)
                {
                    throw new MacroRefusedException("macro.stop.changes", _limits.Changes);
                }
                continue;
            }
            frame.At++;
            switch (now.Op)
            {
                case VbaOp.Constant:
                    Push(now.Data);
                    break;
                case VbaOp.Pop:
                    Pop();
                    break;
                case VbaOp.Load or VbaOp.LoadBox:
                    var box = Box(frame, now);
                    if (box.NewOf is { } kind && box.Value is VbaObject { IsNothing: true })
                    {
                        // Once more, when there is something in it.
                        frame.At--;
                        box.Value = Made(kind, box);
                        (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
                        break;
                    }
                    if (now.Op == VbaOp.Load && box.Value is VbaForgotten forgotten)
                    {
                        // Only putting something else into it is all right.
                        throw forgotten.Gone();
                    }
                    Push(now.Op == VbaOp.Load ? box.Value : box);
                    break;
                case VbaOp.MakeBox:
                    MakeBox((VbaSlot)now.Data!, now.B);
                    break;
                case VbaOp.Store:
                    Store(Box(frame, now), Pop(), now.Data is not null);
                    break;
                case VbaOp.StoreThing:
                    StoreThing(Box(frame, now), Pop());
                    break;
                case VbaOp.ElementBox:
                    ElementBox(Take(now.A), (VbaSlot?)now.Data);
                    break;
                case VbaOp.Apply:
                    var args = Take(now.A);
                    Push(Apply(Pop(), args, now.Data as string?[]));
                    break;
                case VbaOp.StoreAt or VbaOp.StoreThingAt:
                    var given = Pop();
                    var at = Take(now.A);
                    StoreAt(Pop(), at, given, now.Op == VbaOp.StoreThingAt);
                    break;
                case VbaOp.Member:
                    var names = now.B == 1 ? (string?[])Pop()! : null;
                    var values = Take(now.A);
                    Push(Member(Pop(), (string)now.Data!, values, names));
                    break;
                case VbaOp.PutMember:
                    var put = Pop();
                    var with = Take(now.A);
                    PutMember(Pop(), (string)now.Data!, with, put);
                    break;
                case VbaOp.Fetch:
                    var early = _stack[frame.Stack];
                    Array.Copy(_stack, frame.Stack + 1, _stack, frame.Stack, _top - frame.Stack - 1);
                    _stack[_top - 1] = early;
                    break;
                case VbaOp.PutDefault:
                    var into = Pop();
                    PutDefault(Pop(), into);
                    break;
                case VbaOp.Function:
                    var called = now.B == 1 ? (string?[])Pop()! : null;
                    var member = (VbaMember)now.Data!;
                    var bound = member.Bind(Take(now.A), called);
                    Push(member.Get!(this, VbaObject.Nothing, bound));
                    break;
                case VbaOp.Call:
                    var next = _program.Routines[now.A];
                    Begin(next, Take(now.B), next.Class is null ? null : frame.Me);
                    (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
                    break;
                case VbaOp.Ask:
                    AskFor((VbaAsked)now.Data!, now.A);
                    (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
                    break;
                case VbaOp.Return:
                    if (!Returned(frame))
                    {
                        (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
                    }
                    break;
                case VbaOp.Me:
                    Push(frame.Me);
                    break;
                case VbaOp.Field:
                    Push(Record(Pop()).Fields[now.A].Value);
                    break;
                case VbaOp.FieldBox:
                    Push(Record(Pop()).Fields[now.A]);
                    break;
                case VbaOp.PutField:
                    var stored = Pop();
                    var field = Record(Pop()).Fields[now.A];
                    if (now.B == 1)
                    {
                        StoreThing(field, stored);
                    }
                    else
                    {
                        Store(field, stored, now.Data is not null);
                    }
                    break;
                case VbaOp.Keep:
                    Dropped(frame.Slots[now.A].Value);
                    frame.Slots[now.A].Value = Pop();
                    break;
                case VbaOp.GoSub:
                    GoesBack(frame, frame.At);
                    frame.At = now.A;
                    break;
                case VbaOp.Back:
                    frame.At = frame.Back is { Count: > 0 } back ? back.Pop() : throw new VbaError(3);
                    break;
                case VbaOp.Choose:
                    var chosen = Int(Pop());
                    if (chosen is < 0 or > 255)
                    {
                        throw new VbaError(5);
                    }
                    var after = frame.At + now.A;
                    if (now.B == 1 && chosen >= 1 && chosen <= now.A)
                    {
                        GoesBack(frame, after);
                    }
                    frame.At = chosen >= 1 && chosen <= now.A ? frame.At + chosen - 1 : after;
                    break;
                case VbaOp.Tell:
                    Push(new VbaNews(frame.Me!, (string)now.Data!, Take(now.A)));
                    break;
                case VbaOp.TellNext:
                    if (((VbaNews)_stack[_top - 1]!) is var news && news.Next(IsThere) is var (ear, hearing))
                    {
                        // And when that one has heard it, the next.
                        frame.At--;
                        Begin(_program.Routines[hearing], news.Given, ear.Owner, Reason.News);
                        (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
                        break;
                    }
                    Pop();
                    break;
                case VbaOp.Throw:
                    throw new VbaError(Int(Pop()) is > 0 and <= 65535 and var number2 ? number2 : 5);
                case VbaOp.Calculate:
                    var b = Plain(Pop());
                    var a = Plain(Pop());
                    Push(Convert.Calculate((VbaOperator)now.Data!, a, b, now.A == 1));
                    break;
                case VbaOp.Compare:
                    var y = Plain(Pop());
                    var x = Plain(Pop());
                    Push(Convert.Compare((VbaOperator)now.Data!, x, y, now.A == 1, now.B == 1, frame.Routine.ComparesText));
                    break;
                case VbaOp.Like:
                    var (pattern, tried) = (Plain(Pop()), Plain(Pop()));
                    Push((pattern is VbaNull || tried is VbaNull) && pattern is not VbaErrorValue && tried is not VbaErrorValue ? VbaNull.Value : Convert.Like(Convert.ToText(tried), Convert.ToText(pattern), frame.Routine.ComparesText));
                    break;
                case VbaOp.Is:
                    var second = Thing(Pop());
                    var first = Thing(Pop());
                    Push(first.IsNothing || second.IsNothing ? first.IsNothing == second.IsNothing : first.IsSame(second));
                    break;
                case VbaOp.Logic:
                    var right = Plain(Pop());
                    Push(Convert.Logic((VbaOperator)now.Data!, Plain(Pop()), right));
                    break;
                case VbaOp.Not:
                    Push(Convert.Not(Plain(Pop())));
                    break;
                case VbaOp.Negate:
                    Push(Convert.Negate(Plain(Pop()), now.A == 1));
                    break;
                case VbaOp.TypeTest:
                    var tested = Thing(Pop());
                    Push(!tested.IsNothing && (now.Data is VbaUserClass its ? new VbaKind(VbaType.Object, its).Takes(tested) : now.Data is string wanted && (wanted.Equals("Object", StringComparison.OrdinalIgnoreCase) || VbaClasses.Find(wanted) is { } sought && new VbaKind(VbaType.Object, sought).Takes(tested))));
                    break;
                case VbaOp.Plain:
                    Push(Plain(Pop()));
                    break;
                case VbaOp.Jump:
                    frame.At = now.A;
                    break;
                case VbaOp.JumpIfNot:
                    if (IsTrue(Pop()) == (now.B == 1))
                    {
                        frame.At = now.A;
                    }
                    break;
                case VbaOp.Case:
                    var how = ((VbaOperator Op, bool Held, bool First, bool Second))now.Data!;
                    if (Convert.Compare(how.Op, frame.Slots[now.B].Value, Plain(Pop()), how.Held && frame.Slots[now.B].Value is not string, how.First, frame.Routine.ComparesText) is true)
                    {
                        frame.At = now.A;
                    }
                    break;
                case VbaOp.CaseRange:
                    var (_, held, low, high) = ((VbaOperator, bool, bool, bool))now.Data!;
                    var to = Plain(Pop());
                    var from = Plain(Pop());
                    var value = frame.Slots[now.B].Value;
                    held &= value is not string;
                    if (Convert.Compare(VbaOperator.Ge, value, from, held, low, frame.Routine.ComparesText) is true && Convert.Compare(VbaOperator.Le, value, to, held, high, frame.Routine.ComparesText) is true)
                    {
                        frame.At = now.A;
                    }
                    break;
                case VbaOp.ForKind:
                    // Without a type of its own the counter gets that of the largest of the three: "For v = 1 To 2.5".
                    Push(Convert.Widest(Pop(), frame.Slots[now.A].Value, frame.Slots[now.B].Value));
                    break;
                case VbaOp.ForTest:
                    if (IsPast(Box(frame, ((int, int))now.Data!).Value, frame.Slots[now.B].Value, frame.Slots[now.B + 1].Value))
                    {
                        frame.At = now.A;
                    }
                    break;
                case VbaOp.ForNext:
                    var (number, where, strict) = ((int, int, bool))now.Data!;
                    var counter = Box(frame, (number, where));
                    if (frame.Slots[now.B].Value is null)
                    {
                        // Somebody has jumped into the loop from outside.
                        throw new VbaError(92);
                    }
                    if (counter.Type == VbaType.Single)
                    {
                        // Whether it is over is seen from the sum before it becomes a Single: "For s = 0.1 To 0.5 Step 0.1" ends before 0.5.
                        var sum = Convert.ToDouble(counter.Value) + Convert.ToDouble(frame.Slots[now.B].Value);
                        counter.Value = Convert.To(sum, VbaType.Single);
                        frame.At = IsPast(sum, Convert.ToDouble(frame.Slots[code[now.A].B].Value), frame.Slots[now.B].Value) ? code[now.A].A : now.A;
                        break;
                    }
                    counter.Value = Convert.To(Convert.Calculate(VbaOperator.Add, counter.Value, frame.Slots[now.B].Value, strict), counter.Type);
                    frame.At = now.A;
                    break;
                case VbaOp.EachStart:
                    var list = Pop();
                    if (list is VbaInstance { Of: var of } one)
                    {
                        // Its "NewEnum" says what is gone through; then once more, with that.
                        var each = of.Asked.GetValueOrDefault(VbaCompiler.Each) ?? throw new VbaError(438);
                        if (each.Field >= 0)
                        {
                            list = one.Field(each.Field).Value;
                        }
                        else
                        {
                            frame.At--;
                            Begin(_program.Routines[each.Get], [], one);
                            (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
                            break;
                        }
                    }
                    frame.Slots[now.A].Value = new VbaRound(list, Each(list));
                    break;
                case VbaOp.EachNext:
                    var item = Box(frame, ((int, int))now.Data!);
                    var all = (frame.Slots[now.B].Value as VbaRound)?.Rest ?? throw new VbaError(92);
                    Dropped(item.Value);
                    if (all.MoveNext())
                    {
                        item.Value = item.Type == VbaType.Object ? Fitting(item.Kind, Thing(all.Current)) : all.Current is VbaArray inner ? inner.Clone() : all.Current;
                    }
                    else
                    {
                        // Nothing of the last one stays.
                        item.Value = item.Type == VbaType.Object ? VbaObject.Nothing : null;
                        frame.At = now.A;
                    }
                    break;
                case VbaOp.New:
                    // What its beginning does comes in between; it gives nothing itself.
                    var made = new VbaBox(VbaType.Object);
                    var at2 = _top;
                    Push(null);
                    _stack[at2] = Made((VbaClass)now.Data!, made);
                    (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
                    break;
                case VbaOp.ReDim:
                    var (count, keep, sort) = ((int, bool, VbaKind?))now.Data!;
                    var sizes = Take(count * 2);
                    ReDim((VbaBox)Pop()!, sizes, keep, sort);
                    break;
                case VbaOp.Erase:
                    Erase((VbaBox)Pop()!);
                    break;
                case VbaOp.OnError:
                    Err.Clear();
                    if ((VbaOnErrorKind)now.B == VbaOnErrorKind.Forget)
                    {
                        frame.Failed = -1;
                    }
                    else
                    {
                        (frame.OnError, frame.Handler) = ((VbaOnErrorKind)now.B, now.A);
                    }
                    break;
                case VbaOp.Resume:
                    if (frame.Failed < 0)
                    {
                        throw new VbaError(20);
                    }
                    var failed = frame.Routine.Places[frame.Failed];
                    if (now.B == 1 && failed.Next < 0)
                    {
                        throw new MacroRefusedException("macro.vba.resume");
                    }
                    Err.Clear();
                    frame.Failed = -1;
                    frame.At = now.B switch { 0 => failed.From, 1 => failed.Next, _ => now.A };
                    break;
                case VbaOp.End:
                    _isEnded = true;
                    _isDone = true;
                    return true;
                case VbaOp.Yield:
                    TakesTurn();
                    if (_open.Count > 0 && _paused.ElapsedMilliseconds >= 30)
                    {
                        IsPausing = HasPaused = true;
                        _paused.Restart();
                    }
                    break;
                case VbaOp.Sheet:
                    Push(SheetOf((string)now.Data!));
                    break;
                case VbaOp.Bracket:
                    Push(RangeOf((string)now.Data!, Active));
                    break;
                default:
                    throw new InvalidOperationException("There is no such code.");
            }
            if (Question is not null || Wish is not null || IsPausing)
            {
                return true;
            }
            if (IsHeld)
            {
                if (!Ready())
                {
                    return true;
                }
                (frame, code) = (_frames[^1], _frames[^1].Routine.Code);
            }
        }
    }

    /// <summary>"Option Compare" and "Option Base" of the module it is in just now.</summary>
    internal bool ComparesText => _frames[^1].Routine.ComparesText;

    internal int Base => _frames[^1].Routine.Base;

    private VbaBox Box(Frame frame, VbaCode code) => Box(frame, (code.A, code.B));

    private VbaBox Box(Frame frame, (int Number, int Where) at) => at.Where switch { 0 => frame.Slots[at.Number], 1 => _shared[at.Number], _ => frame.Me!.Field(at.Number) };

    private static VbaRecord Record(object? value) => value as VbaRecord ?? throw new VbaError(91);

    private static void GoesBack(Frame frame, int at)
    {
        frame.Back ??= new Stack<int>();
        if (frame.Back.Count >= MostBack)
        {
            throw new VbaError(28);
        }
        frame.Back.Push(at);
    }

    private bool IsPast(object? now, object? limit, object? step)
    {
        if (now is int i && limit is int l && step is int s)
        {
            return s >= 0 ? i > l : i < l;
        }
        var goesUp = Convert.ToDouble(step) >= 0;
        return Convert.Compare(goesUp ? VbaOperator.Gt : VbaOperator.Lt, now, limit, true, true, false) is true;
    }

    // ---- Values ----

    /// <summary>What an expression works with: the value of a thing in place of the thing.</summary>
    internal object? Plain(object? value)
    {
        for (var i = 0; value is VbaObject thing; i++)
        {
            if (thing.IsNothing)
            {
                throw new VbaError(91);
            }
            if (thing is VbaInstance { Of.DefaultMember: { } standing })
            {
                // Its own procedure would have to run in the middle of this.
                throw Unsupported(thing.Class.Name + "." + standing);
            }
            if (thing.Class.Default is not { Get: { } get } || i >= 10)
            {
                throw new VbaError(438);
            }
            var was = Enter(thing);
            try
            {
                value = get(this, thing, []);
            }
            finally
            {
                Leave(was);
            }
        }
        return value is VbaMissing ? throw new VbaError(448) : value;
    }

    internal string Text(object? value) => Convert.ToText(Plain(value));

    internal double Number(object? value) => Convert.ToDouble(Plain(value));

    internal int Int(object? value) => Convert.ToInt(Plain(value));

    internal bool Bool(object? value) => Convert.ToBool(Plain(value));

    /// <summary>For conditions: what is not known is not true.</summary>
    private bool IsTrue(object? value) => value is bool b ? b : Plain(value) is not VbaNull and var plain && Convert.ToBool(plain);

    internal static VbaObject Thing(object? value) => value as VbaObject ?? throw new VbaError(424);

    /// <summary>A thing for a variable: the right kind of it.</summary>
    private static VbaObject Fitting(VbaKind kind, VbaObject thing) => kind.Takes(thing) ? thing : throw new VbaError(13);

    private void MakeBox(VbaSlot slot, int rest)
    {
        if (rest > 0)
        {
            var given = Take(rest - 1);
            var list = new VbaArray(VbaType.Variant, [(0, given.Length - 1)]);
            for (var i = 0; i < given.Length; i++)
            {
                list.Put(i, given[i]);
            }
            Push(new VbaBox(VbaType.Variant) { IsArray = true, Value = list });
            return;
        }
        var value = Pop();
        var box = new VbaBox(slot.Kind) { IsArray = slot.Bounds is not null };
        if (value is VbaMissing or VbaArray && slot.Type == VbaType.Variant && slot.Bounds is null)
        {
            box.Value = value is VbaArray list ? list.Clone() : value;
        }
        else if (slot.Bounds is not null)
        {
            box.Value = value is VbaArray array ? array.Clone() : throw new VbaError(13);
        }
        else if (slot.Type == VbaType.Object)
        {
            box.Value = Fitting(slot.Kind, Thing(value));
        }
        else if (slot.Type == VbaType.Record)
        {
            box.Value = Record(value).Clone();
        }
        else
        {
            box.Value = slot.Type == VbaType.Variant ? value : slot.Kind.Fit(Convert, Plain(value));
        }
        Push(box);
    }

    private void ElementBox(object?[] at, VbaSlot? slot)
    {
        var from = Pop();
        if (slot is null && from is not VbaArray)
        {
            throw new VbaError(13);
        }
        if (from is VbaArray array && (slot is null || slot.Bounds is null && array.Kind.Length == 0 && (slot.Type == VbaType.Variant || slot.Type == array.Type)))
        {
            Push(new VbaElementBox(array, IndexIn(array, at)));
            return;
        }
        Push(Apply(from, at, null));
        MakeBox(slot!, 0);
    }

    /// <summary>x = value.</summary>
    private void Store(VbaBox box, object? value, bool copies)
    {
        if (box.IsArray)
        {
            if (Plain(value) is not VbaArray from || box.Value is VbaArray { IsFixed: true } || from.Type != box.Type || from.Kind.Shape != box.Kind.Shape)
            {
                throw new VbaError(13);
            }
            Dropped(box.Value);
            box.Value = copies ? from.Clone() : from;
            return;
        }
        if (box.Type == VbaType.Object)
        {
            PutDefault(box.Value, value);
            return;
        }
        if (box.Type == VbaType.Record)
        {
            _sweeps = true;
            box.Value = box.Value is VbaForgotten ? box.Kind.Empty() : box.Value;
            Record(box.Value).Fill(Record(value));
            return;
        }
        value = value is VbaMissing ? value : Plain(value);
        Dropped(box.Value);
        box.Value = box.Type != VbaType.Variant ? box.Kind.Fit(Convert, value) : value is VbaArray array && copies ? array.Clone() : value;
    }

    /// <summary>Set x = thing.</summary>
    private void StoreThing(VbaBox box, object? value)
    {
        var thing = Thing(value);
        Dropped(box.Value);
        box.Value = box.Type switch
        {
            VbaType.Variant when !box.IsArray => thing,
            VbaType.Object when !box.IsArray => Fitting(box.Kind, thing),
            _ => throw new VbaError(424),
        };
    }

    private int IndexIn(VbaArray array, object?[] at)
    {
        Span<int> index = stackalloc int[Math.Min(at.Length, 60)];
        for (var i = 0; i < index.Length; i++)
        {
            index[i] = Int(at[i]);
        }
        return array.IndexOf(index);
    }

    /// <summary>x(1, 2), whatever x is.</summary>
    private object? Apply(object? from, object?[] args, string?[]? names)
    {
        switch (from)
        {
            case VbaArray array:
                return args.Length == 0 ? array : array.At(IndexIn(array, args));
            case VbaObject { IsNothing: true }:
                throw new VbaError(91);
            case VbaInstance { Of.DefaultMember: { } standing } of:
                throw Unsupported(of.Class.Name + "." + standing);
            case VbaObject thing:
                var item = thing.Class.Item?.Get is not null ? thing.Class.Item : throw new VbaError(438);
                var was = Enter(thing);
                try
                {
                    return item.Get!(this, thing, item.Bind(args, names));
                }
                finally
                {
                    Leave(was);
                }
            default:
                return args.Length == 0 ? from : throw new VbaError(13);
        }
    }

    private void StoreAt(object? into, object?[] at, object? value, bool isThing)
    {
        if (into is VbaArray array)
        {
            var index = IndexIn(array, at);
            if (isThing)
            {
                var thing = Thing(value);
                Dropped(array.Data[index]);
                array.Put(index, array.Type is VbaType.Variant or VbaType.Object ? Fitting(array.Kind, thing) : throw new VbaError(424));
            }
            else if (array.Type == VbaType.Object)
            {
                PutDefault(array.At(index), value);
            }
            else if (array.Type == VbaType.Record)
            {
                _sweeps = true;
                Record(array.At(index)).Fill(Record(value));
            }
            else
            {
                value = Plain(value);
                Dropped(array.Data[index]);
                array.Put(index, value is VbaArray inner ? array.Type == VbaType.Variant ? inner.Clone() : throw new VbaError(13) : array.Kind.Fit(Convert, value));
            }
            return;
        }
        if (isThing)
        {
            throw new VbaError(into is VbaObject ? 438 : 13);
        }
        PutDefault(Apply(into, at, null), value);
    }

    /// <summary>
    /// Nobody can tell whether Excel has it there: an error the macro may pass over would lead it another way than in Excel. Only of the
    /// things of the language itself everything is known.
    /// </summary>
    private static Exception Absent(VbaObject thing, string name) => thing is VbaCollection or VbaErr or VbaInstance ? new VbaError(438) : Unsupported(thing.Class.Name + "." + name);

    private object? Member(object? of, string name, object?[] args, string?[]? names)
    {
        var thing = Thing(of);
        if (thing.IsNothing)
        {
            throw new VbaError(91);
        }
        var member = thing.Class.Find(name) ?? throw Absent(thing, name);
        if (member.Get is null)
        {
            throw new MacroRefusedException("macro.vba.unsupported", name);
        }
        var isList = member.Parameters.Length == 0 && args.Length > 0;
        object? got;
        var was = Enter(thing);
        try
        {
            got = member.Get(this, thing, isList ? [] : member.Bind(args, names));
        }
        finally
        {
            Leave(was);
        }
        return isList ? Apply(got, args, names) : got;
    }

    private void PutMember(object? of, string name, object?[] args, object? value)
    {
        var thing = Thing(of);
        if (thing.IsNothing)
        {
            throw new VbaError(91);
        }
        var member = thing.Class.Find(name) ?? throw Absent(thing, name);
        if (member.Put is null)
        {
            if (member.Gives is null)
            {
                throw new MacroRefusedException("macro.vba.unsupported", name + " =");
            }
            PutDefault(Member(of, name, args, null), value);
            return;
        }
        var plain = value is VbaObject && !member.TakesThing ? Plain(value) : value;
        var was = Enter(thing);
        try
        {
            member.Put(this, thing, member.Bind(args, null), plain);
        }
        finally
        {
            Leave(was);
        }
    }

    private void PutDefault(object? of, object? value)
    {
        var thing = Thing(of);
        if (thing.IsNothing)
        {
            throw new VbaError(91);
        }
        if (thing is VbaInstance { Of.DefaultMember: { } standing })
        {
            throw Unsupported(thing.Class.Name + "." + standing + " =");
        }
        var put = thing.Class.Default?.Put ?? throw new VbaError(438);
        var plain = Plain(value);
        var was = Enter(thing);
        try
        {
            put(this, thing, [], plain);
        }
        finally
        {
            Leave(was);
        }
    }

    private IEnumerator<object?> Each(object? list) => list switch
    {
        VbaArray array => Items(array).GetEnumerator(),
        VbaObject { IsNothing: true } => throw new VbaError(91),
        VbaObject thing => thing.Each(this) ?? throw new VbaError(438),
        _ => throw new VbaError(13),
    };

    private static IEnumerable<object?> Items(VbaArray array)
    {
        for (var i = 0; i < array.Data.Length; i++)
        {
            yield return array.At(i);
        }
    }

    private void ReDim(VbaBox box, object?[] sizes, bool keep, VbaKind? kind)
    {
        var bounds = new (int Low, int High)[sizes.Length / 2];
        for (var i = 0; i < bounds.Length; i++)
        {
            bounds[i] = (Int(sizes[i * 2]), Int(sizes[i * 2 + 1]));
            if (bounds[i].High < bounds[i].Low)
            {
                if (!keep && box is { IsArray: false, Type: VbaType.Variant })
                {
                    Dropped(box.Value);
                    box.Value = null;
                }
                throw new VbaError(bounds[i].High == bounds[i].Low - 1 ? 9 : 7);
            }
        }
        var old = box.Value as VbaArray;
        if (box.Value is VbaForgotten forgotten)
        {
            if (keep)
            {
                throw forgotten.Gone();
            }
        }
        else if (old is null && box.IsArray || !box.IsArray && box.Type != VbaType.Variant)
        {
            throw new VbaError(13);
        }
        if (old is { IsFixed: true })
        {
            throw new VbaError(10);
        }
        if (keep && old is { Bounds.Length: > 0 })
        {
            _sweeps = true;
            old.Resize(bounds, true);
            return;
        }
        Dropped(old);
        // "ReDim x(5) As Long" for a variable that is an array of something else is not allowed, but for one that was never declared it is.
        box.Value = new VbaArray(kind ?? old?.Kind ?? VbaType.Variant, bounds);
    }

    private void Erase(VbaBox box)
    {
        if (box.Value is not VbaArray array)
        {
            throw box.Value is VbaForgotten forgotten ? forgotten.Gone() : new VbaError(13);
        }
        Dropped(array.IsFixed ? array.Clone() : array);
        if (array.IsFixed)
        {
            array.Clear();
        }
        else
        {
            box.Value = new VbaArray(array.Kind, []);
        }
    }

    // ---- What the things of the workbook need ----

    /// <summary>Asks the user; what they say takes the place of the value given here.</summary>
    internal object? Ask(VbaQuestion question)
    {
        Question = question;
        return null;
    }

    /// <summary>Brings the results in the cells up to date, when something has changed since.</summary>
    internal void Refresh()
    {
        _hand.IsUnsettled = false;
        if (_hand.IsStale)
        {
            _hand.IsStale = false;
            Book.Settle();
            CheckGuard();
        }
    }

    internal void Touch(Sheet sheet, Area area)
    {
        if (_touched.Count < 300 && (_touched.Count == 0 || _touched[^1] != (sheet, area)))
        {
            _touched.Add((sheet, area));
        }
        Of(sheet.Book).IsStale = true;
        _touches++;
    }

    internal static MacroRefusedException Unsupported(string what) => new("macro.vba.unsupported", what);
}
