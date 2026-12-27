// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba.Forms;

namespace Matrix.Sheets.Vba.Run;

/// <summary>A key on its way to a control: the macros may change it, or keep it for themselves.</summary>
public sealed class VbaKey
{
    /// <summary>Which key it is, or which letter; 0 when nothing is to come of it.</summary>
    public int Code { get; internal set; }

    /// <summary>All who wanted to know of it have had their say.</summary>
    public bool IsDone { get; internal set; }
}

/// <summary>
/// The windows of the macros: opening and closing them, what happens in which order when something on them is used, and what the macros put into them. The order of what is told, and what
/// becomes of values, was measured with the controls of Excel themselves; see "Windows at work" in ARCHITECTURE.md. Nothing here knows how a window is shown.
/// </summary>
public sealed partial class VbaRunner
{
    private const int MostForms = 100;

    /// <summary>One procedure that hears something.</summary>
    private sealed record Told(int Routine, VbaInstance? Owner, object?[] Given);

    /// <summary>Something that goes on in steps, with procedures of the macros in between. It has its turn when nothing that was begun after it is at work any more.</summary>
    private sealed class Act(int depth, bool isUser)
    {
        public readonly Queue<IEnumerator<Told>> Steps = new();
        public readonly int Depth = depth;

        /// <summary>The user has done it, and no statement: there is nobody who could deal with an error.</summary>
        public readonly bool IsUser = isUser;
    }

    /// <summary>A statement that goes on when the window is closed.</summary>
    private sealed record Wait(LiveForm Form, int Depth);

    private sealed class Outcome
    {
        /// <summary>It stays where it was.</summary>
        public bool IsRefused;

        /// <summary>By "BeforeUpdate".</summary>
        public bool IsKept;
    }

    private readonly Stack<Act> _acts = new();
    private readonly Stack<Wait> _waits = new();
    private readonly List<LiveForm> _loaded = [];
    private readonly List<LiveForm> _open = [];
    private readonly System.Diagnostics.Stopwatch _paused = System.Diagnostics.Stopwatch.StartNew();
    private bool _isResting, _hasKept;
    private long _touches;

    /// <summary>Windows that have come to the front, and which one was there before: they are told when the windows have a turn, not at once.</summary>
    private readonly List<(LiveForm Form, LiveForm? Behind)> _fronts = [];

    /// <summary>Controls a macro has put something into: their cells get it when the windows have a turn.</summary>
    private readonly List<LiveControl> _unstored = [];

    private long _followed, _bindings;

    internal List<LiveForm> Loaded => _loaded;

    /// <summary>The windows that are open, the last one in front.</summary>
    public IReadOnlyList<LiveForm> Windows => _open;

    /// <summary>It waits for the user to do something on one of its windows; what has been done so far stays, whatever comes.</summary>
    public bool IsListening { get; private set; }

    /// <summary>"DoEvents": there is a moment for the windows, and then it goes on.</summary>
    public bool IsPausing { get; private set; }

    /// <summary>It has made such a pause since the user did something last: there will be more of them.</summary>
    public bool HasPaused { get; private set; }

    /// <summary>Some of what it has done is there to stay, also when it is stopped now.</summary>
    public bool HasKept => _hasKept;

    /// <summary>Something has come of what the user did last.</summary>
    public bool HasJustKept { get; private set; }

    /// <summary>The cells something was put into since this was asked last.</summary>
    public IReadOnlyList<(Sheet Sheet, Area Area)> TakeTouched()
    {
        var touched = _touched.ToList();
        _touched.Clear();
        return touched;
    }

    /// <summary>A window that would still be loaded in Excel, with everything in it, when the macro is over; null when there is none.</summary>
    public string? StillLoaded => _loaded.Find(f => !f.IsGone && _shared.Zip(_program.Shared).Any(x => x.Second.IsStanding && x.First?.Value == f.Window.Thing))?.Name;

    /// <summary>A box that only takes what is in its list, and holds something else: the user is to be told. Asked for once.</summary>
    public LiveControl? TakeComplaint()
    {
        var c = _complaint;
        _complaint = null;
        return c;
    }

    private LiveControl? _complaint;

    /// <summary>The user can do something on this window: nothing that has to be answered first lies over it.</summary>
    public bool Takes(LiveForm form) => form.IsOpen && (_waits.Count == 0 || _waits.Peek().Form == form);

    // ---- What goes on in between ----

    private void Perform(IEnumerable<Told> steps, bool isUser = false)
    {
        if (!_acts.TryPeek(out var act) || act.Depth != _frames.Count)
        {
            _acts.Push(act = new Act(_frames.Count, isUser));
        }
        act.Steps.Enqueue(steps.GetEnumerator());
    }

    /// <summary>Before the next instruction something else has its turn.</summary>
    private bool IsHeld => _frames.Count == 0 || _acts.Count > 0 && _acts.Peek().Depth >= _frames.Count || _waits.Count > 0 && _waits.Peek().Depth >= _frames.Count;

    /// <summary>Goes on with what goes on in steps; false when there is no instruction to go on with: all is over, or it is up to the user.</summary>
    private bool Ready()
    {
        while (true)
        {
            if (_acts.TryPeek(out var act) && act.Depth >= _frames.Count)
            {
                if (act.Depth > _frames.Count || act.Steps.Count == 0)
                {
                    _acts.Pop();
                    continue;
                }
                var steps = act.Steps.Peek();
                bool goesOn;
                try
                {
                    WorkGuard.Tick(16);
                    goesOn = steps.MoveNext();
                }
                catch (VbaError e)
                {
                    _acts.Pop();
                    throw act.IsUser ? new MacroRefusedException("macro.vba.error", e.Number, e.Text ?? VbaErrors.Text(e.Number, IsHungarian)) : e;
                }
                if (goesOn)
                {
                    var told = steps.Current;
                    Begin(_program.Routines[told.Routine], told.Given, told.Owner, Reason.News);
                    return true;
                }
                act.Steps.Dequeue();
                continue;
            }
            if (_waits.TryPeek(out var wait) && wait.Depth >= _frames.Count)
            {
                if (wait.Form.IsOpen && wait.Depth == _frames.Count)
                {
                    if (TakesTurn())
                    {
                        continue;
                    }
                    return Listens();
                }
                _waits.Pop();
                continue;
            }
            if (_frames.Count > 0)
            {
                return true;
            }
            if (_open.Count > 0)
            {
                if (TakesTurn())
                {
                    continue;
                }
                return Listens();
            }
            _isDone = true;
            return false;
        }
    }

    /// <summary>What has waited for the windows to have a turn: with "DoEvents", and before it is up to the user. False when there is nothing.</summary>
    private bool TakesTurn()
    {
        if (_fronts.Count == 0 && _unstored.Count == 0 && !IsBehindCells())
        {
            return false;
        }
        Perform(Turn());
        return true;
    }

    private IEnumerable<Told> Turn()
    {
        foreach (var c in _unstored.ToList())
        {
            _unstored.Remove(c);
            if (!c.Form.IsGone)
            {
                Store(c);
            }
        }
        foreach (var t in Following())
        {
            yield return t;
        }
        // What comes to the front meanwhile, because one of these has closed itself, is told with the next turn: first the macro goes on that has waited for it.
        foreach (var one in _fronts.ToList())
        {
            if (!_fronts.Remove(one))
            {
                // Told meanwhile: a procedure of one of the windows has given them a turn itself ("DoEvents").
                continue;
            }
            var (f, behind) = one;
            foreach (var t in behind is { IsGone: false } && f.IsOpen ? Tell(behind.Window, "Deactivate") : [])
            {
                yield return t;
            }
            foreach (var t in f.IsOpen && _open[^1] == f ? Tell(f.Window, "Activate") : [])
            {
                yield return t;
            }
        }
    }

    private bool Listens()
    {
        Refresh();
        foreach (var c in _open.SelectMany(f => f.All))
        {
            try
            {
                Followed(c);
                if (c.Look.RowSource.Length > 0)
                {
                    Listed(c);
                }
            }
            catch (VbaError)
            {
                // The cells it belongs to are gone. That is no mistake of a statement, so nobody could deal with it: it goes on showing what it has.
            }
        }
        IsListening = true;
        return false;
    }

    /// <summary>All of it is over: nothing is open any more, and nobody is told.</summary>
    private void CloseAll()
    {
        _open.ForEach(f => f.IsOpen = false);
        _open.Clear();
        _acts.Clear();
        _waits.Clear();
        _fronts.Clear();
        _unstored.Clear();
        IsListening = IsPausing = false;
    }

    /// <summary>
    /// While the user decides what to do next, nothing is half done: what there is becomes a step of the history. A window may be open for hours, and what was typed in with it must not be
    /// lost by a mistake in the last button.
    /// </summary>
    private void Rest()
    {
        HasJustKept = Book.History.EndGroup();
        _hasKept |= HasJustKept;
        _isResting = true;
        HasPaused = false;
        _steps = 0;
        _guard = NextGuard();
    }

    // ---- Telling ----

    /// <summary>Whether any procedure wants to know of this: what nobody hears need not be told.</summary>
    public bool Hears(LiveControl c, string name) => !c.IsAdded && Of(c.Form).Of.Told.ContainsKey((Called(c), name)) || (c.Thing as IVbaTeller)?.Heard.Exists(e => e.Hears.ContainsKey(name)) == true;

    private static VbaInstance Of(LiveForm f) => (VbaInstance)f.Window.Thing!;

    private static string Called(LiveControl c) => c.On is null ? "UserForm" : c.Name;

    private IEnumerable<Told> Tell(LiveControl c, string name, params object?[] given)
    {
        // A control the macro has put there is only heard by variables "WithEvents", whatever it is called.
        if (!c.IsAdded && Of(c.Form).Of.Told.TryGetValue((Called(c), name), out var routine))
        {
            yield return new Told(routine, Of(c.Form), Boxed(given));
        }
        if (c.Thing is VbaWidget w && w.Heard.Count > 0)
        {
            foreach (var ear in w.Heard.ToList())
            {
                if (w.Heard.Contains(ear) && ear.Hears.TryGetValue(name, out routine) && IsThere(ear))
                {
                    yield return new Told(routine, ear.Owner, Boxed(given));
                }
            }
        }
    }

    private static object?[] Boxed(object?[] given) => [.. given.Select(v => v as VbaBox ?? new VbaBox(v switch { VbaObject => VbaType.Object, short => VbaType.Integer, int => VbaType.Long, _ => VbaType.Single }) { Value = v })];

    private static VbaReturn No() => new(VbaClasses.ReturnBoolean, false);

    // ---- Opening and closing ----

    /// <summary>A window nobody holds and nobody sees is gone in Excel at once; here it is looked for when there are many. One that wants to know of its end would hear of it too late.</summary>
    private void LetGo()
    {
        var there = Reached(null);
        foreach (var f in _loaded.Where(f => !f.IsOpen && Of(f).Of.Terminate < 0 && !there.Contains(Of(f))).ToList())
        {
            f.IsGone = true;
            _loaded.Remove(f);
        }
        if (_loaded.Count >= MostForms)
        {
            throw new VbaError(7);
        }
    }

    /// <summary>A window that has just been made, before anything of its own has run.</summary>
    private void Load(VbaInstance made, VbaForm design)
    {
        if (_loaded.Count >= MostForms)
        {
            LetGo();
        }
        WorkGuard.Need(1_000_000 + design.Window.All.Count() * 2_000L);
        var form = made.Window = new LiveForm(made.Of.Name, design, made);
        _loaded.Add(form);
        foreach (var c in form.All)
        {
            if (c.Look.RowSource.Length > 0)
            {
                Listed(c);
            }
            if (c.Look.ControlSource.Length > 0)
            {
                c.BoundAs = ++_bindings;
                Follow(c);
            }
            if (c.Kind == VbaControlKind.ComboBox && c.Text.Length > 0)
            {
                c.Row = Matching(c, c.ShownColumn, c.Text);
            }
        }
    }

    internal void Show(LiveForm f, bool? modal)
    {
        var isModal = modal ?? f.Design.IsModal;
        if (f.IsOpen)
        {
            if (isModal)
            {
                throw new VbaError(400);
            }
            _open.Remove(f);
            _open.Add(f);
            return;
        }
        if (!isModal && _waits.Count > 0)
        {
            throw new VbaError(401);
        }
        var behind = _open.LastOrDefault();
        (f.IsOpen, f.IsModal) = (true, isModal);
        _open.Add(f);
        if (isModal)
        {
            _waits.Push(new Wait(f, _frames.Count));
        }
        _fronts.Add((f, behind));
        Perform(Opening(f));
    }

    /// <summary>The keyboard comes to the first one, unless the macro has put it somewhere before. Only then the window hears "Activate".</summary>
    private IEnumerable<Told> Opening(LiveForm f)
    {
        if (f.Focus is { TakesKeys: true })
        {
            yield break;
        }
        foreach (var c in f.All.Append(f.Window))
        {
            c.Active = null;
        }
        foreach (var t in f.Next(null) is { } first ? Moving(f.Window, first, new Outcome()) : [])
        {
            yield return t;
        }
    }

    internal void Hide(LiveForm f)
    {
        if (!f.IsOpen)
        {
            return;
        }
        var wasFront = _open[^1] == f;
        f.IsOpen = false;
        _open.Remove(f);
        if (wasFront && _open.Count > 0)
        {
            _fronts.Add((_open[^1], null));
        }
    }

    /// <summary>"Unload".</summary>
    internal void Unload(object? what)
    {
        var thing = Thing(what);
        if (thing is not VbaInstance { Window: { } f })
        {
            throw new VbaError(thing.IsNothing ? 91 : 361);
        }
        Perform(Unloading(f, 1));
    }

    private IEnumerable<Told> Unloading(LiveForm f, short how)
    {
        if (f.IsGone || f.IsLeaving)
        {
            yield break;
        }
        f.IsLeaving = true;
        var cancel = new VbaBox(VbaType.Integer) { Value = (short)0 };
        foreach (var t in Tell(f.Window, "QueryClose", cancel, new VbaBox(VbaType.Integer) { Value = how }))
        {
            yield return t;
        }
        f.IsLeaving = false;
        if (cancel.Value is not (short)0)
        {
            yield break;
        }
        if (f.Focus is { IsTouched: true } last)
        {
            // It cannot be kept back any more.
            foreach (var t in Updating(last, new Outcome()))
            {
                yield return t;
            }
        }
        foreach (var t in f.Window.Active is { } left ? Tell(left, "Exit", No()) : [])
        {
            yield return t;
        }
        var thing = Of(f);
        Hide(f);
        f.IsGone = true;
        _loaded.Remove(f);
        // What a macro has put into it last does not get into the cells any more.
        _unstored.RemoveAll(c => c.Form == f);
        for (var i = 0; i < _shared.Length; i++)
        {
            if (_program.Shared[i].IsStanding && _shared[i].Value == thing)
            {
                // Whoever names it again gets a new one.
                _shared[i].Value = VbaObject.Nothing;
            }
        }
        if (thing.Of.Terminate >= 0 && !thing.HasEnded)
        {
            // Now, whoever still holds it, and before the next statement: also behind "Unload Me" in its own procedure.
            thing.HasEnded = true;
            yield return new Told(thing.Of.Terminate, thing, []);
        }
        Dropped(thing);
    }

    // ---- The keyboard goes from one to the other ----

    /// <summary>What directly stands on something, on the way to one that may stand deeper.</summary>
    private static LiveControl Towards(LiveControl on, LiveControl to)
    {
        while (to.On != on)
        {
            to = to.On!;
        }
        return to;
    }

    private IEnumerable<Told> Moving(LiveControl on, LiveControl to, Outcome o)
    {
        if (!to.TakesKeys)
        {
            // Told that the keyboard is coming to the frame around it, the macro has taken it away or hidden it.
            o.IsRefused = true;
            yield break;
        }
        var next = Towards(on, to);
        if (on.Kind == VbaControlKind.MultiPage)
        {
            // A page hears nothing itself.
            on.Active = next;
            foreach (var t in next == to ? [] : Moving(next, to, o))
            {
                yield return t;
            }
            yield break;
        }
        var now = on.Active;
        if (now == next)
        {
            if (next != to)
            {
                foreach (var t in Moving(next, to, o))
                {
                    yield return t;
                }
            }
            else if (next is { Kind: VbaControlKind.MultiPage, Active.Active: { } inside } pages)
            {
                // From something on the page back to the tabs.
                foreach (var t in Leaving(inside, o))
                {
                    yield return t;
                }
                if (!o.IsRefused)
                {
                    pages.Active = null;
                    pages.Touch();
                }
            }
            yield break;
        }
        // Somebody in a frame does not hear that the keyboard leaves the frame, and is only told late that its change counts.
        var late = now is { IsHolder: true } ? Deepest(now) : null;
        if (now is not null)
        {
            foreach (var t in Leaving(now, o))
            {
                yield return t;
            }
            if (o.IsRefused || on.Active != now || !next.TakesKeys)
            {
                o.IsRefused = true;
                yield break;
            }
            now.Touch();
        }
        on.Active = next;
        next.Before = next.Text;
        next.Touch();
        foreach (var t in Tell(next, "Enter"))
        {
            yield return t;
        }
        if (on.Active == next)
        {
            var inside = next != to ? to : next is { Kind: VbaControlKind.Frame, Active: null } ? LiveForm.Of(next).FirstOrDefault(c => c.TakesKeys && c.On == next) : null;
            foreach (var t in inside is null ? [] : Moving(next, inside, o))
            {
                yield return t;
            }
        }
        if (late is { IsTouched: true })
        {
            foreach (var t in Updating(late, new Outcome()))
            {
                yield return t;
            }
        }
    }

    private static LiveControl? Deepest(LiveControl on)
    {
        LiveControl? found = null;
        for (var c = on.Active; c is not null; c = c.Active)
        {
            found = c;
        }
        return found;
    }

    private IEnumerable<Told> Leaving(LiveControl c, Outcome o)
    {
        if (c.Kind == VbaControlKind.ComboBox && c.Look.NeedsMatch && c.Text.Length > 0 && c.Row < 0)
        {
            (o.IsRefused, _complaint) = (true, c);
            yield break;
        }
        if (!c.IsHolder && c.IsTouched)
        {
            foreach (var t in Updating(c, o))
            {
                yield return t;
            }
            if (o.IsRefused)
            {
                yield break;
            }
        }
        var cancel = No();
        foreach (var t in Tell(c, "Exit", cancel))
        {
            yield return t;
        }
        o.IsRefused |= cancel.Value is true;
    }

    /// <summary>What was changed counts from now on, unless the macro does not want it to.</summary>
    private IEnumerable<Told> Updating(LiveControl c, Outcome o)
    {
        // The cell has it before anybody is asked.
        Store(c);
        var cancel = No();
        foreach (var t in Tell(c, "BeforeUpdate", cancel))
        {
            yield return t;
        }
        if (cancel.Value is true)
        {
            (o.IsRefused, o.IsKept, c.IsTouched) = (true, true, true);
            yield break;
        }
        c.IsTouched = false;
        c.Before = c.Text;
        foreach (var t in Tell(c, "AfterUpdate"))
        {
            yield return t;
        }
    }

    /// <summary>"SetFocus".</summary>
    internal void GoTo(LiveControl c)
    {
        if (!c.TakesKeys)
        {
            throw new VbaError(2110);
        }
        Perform(Going(c));
    }

    private IEnumerable<Told> Going(LiveControl c)
    {
        var o = new Outcome();
        foreach (var t in Moving(c.Form.Window, c, o))
        {
            yield return t;
        }
        if (o.IsKept)
        {
            throw new VbaError(-2147467259, "Unspecified error");
        }
    }

    /// <summary>Something cannot be seen or used any more: if the keyboard was there, it goes on to the next one.</summary>
    internal void Unseat(LiveForm f)
    {
        if (f.Focus is not { TakesKeys: false } lost)
        {
            return;
        }
        if (f.IsOpen)
        {
            Perform(Unseating(f, lost));
        }
        else
        {
            Clear(f.Window);
        }
    }

    private static void Clear(LiveControl on)
    {
        for (LiveControl? c = on; c is not null;)
        {
            var next = c.Active;
            if (next is { Kind: not VbaControlKind.Page, TakesKeys: false })
            {
                c.Active = null;
                c.Touch();
                return;
            }
            c = next;
        }
    }

    private IEnumerable<Told> Unseating(LiveForm f, LiveControl lost)
    {
        foreach (var t in Tell(lost, "Exit", No()))
        {
            yield return t;
        }
        if (f.IsGone || f.Focus != lost || lost.TakesKeys)
        {
            yield break;
        }
        var next = f.Next(lost);
        Clear(f.Window);
        foreach (var t in next is null || next == lost ? [] : Moving(f.Window, next, new Outcome()))
        {
            yield return t;
        }
    }

    // ---- Cells and controls that go together ----

    /// <summary>The cells a text of a control names; they may be written with a sign of equality before them.</summary>
    private VbaRange Named(string text)
    {
        try
        {
            return RangeOf(text.Trim().TrimStart('='), _active);
        }
        catch (VbaError)
        {
            throw new VbaError(380);
        }
    }

    internal void Bind(LiveControl c, string source)
    {
        (c.Look.ControlSource, c.Bound) = (source.Trim(), null);
        _unstored.Remove(c);
        if (c.Look.ControlSource.Length == 0)
        {
            return;
        }
        Named(source);
        c.BoundAs = ++_bindings;
        if (Follow(c))
        {
            Perform(Changed(c));
        }
    }

    /// <summary>Something was put into cells since the controls that show some have looked at them last.</summary>
    private bool IsBehindCells()
    {
        if (_followed == _touches || _loaded.Count == 0)
        {
            return false;
        }
        _followed = _touches;
        return _loaded.Exists(f => f.All.Any(c => c.Look.ControlSource.Length > 0));
    }

    /// <summary>The controls show what is in their cells now, and say so: the one that was given its cell last comes first.</summary>
    private IEnumerable<Told> Following()
    {
        foreach (var c in _loaded.SelectMany(f => f.All).Where(c => c.Look.ControlSource.Length > 0).OrderByDescending(c => c.BoundAs).ToList())
        {
            var isOther = false;
            try
            {
                isOther = !c.Form.IsGone && Follow(c);
            }
            catch (VbaError)
            {
                // Its cells are gone; it goes on showing what it has.
            }
            foreach (var t in isOther ? Changed(c) : [])
            {
                yield return t;
            }
        }
    }

    private IEnumerable<Told> Changed(LiveControl c)
    {
        foreach (var t in Tell(c, "Change"))
        {
            yield return t;
        }
        var isChoice = c.Kind switch
        {
            VbaControlKind.ComboBox or VbaControlKind.ListBox => c.Row >= 0, VbaControlKind.CheckBox or VbaControlKind.ToggleButton => c.IsOn is not null, VbaControlKind.OptionButton => c.IsOn == true, _ => false,
        };
        foreach (var t in isChoice ? Tell(c, "Click") : [])
        {
            yield return t;
        }
    }

    /// <summary>A control that shows a cell shows what is in it now; asked for by somebody who wants to know what it shows.</summary>
    internal LiveControl Followed(LiveControl c)
    {
        if (!Hears(c, "Change") && !Hears(c, "Click"))
        {
            Follow(c);
        }
        return c;
    }

    /// <summary>True when it shows something else now.</summary>
    private bool Follow(LiveControl c)
    {
        if (c.Look.ControlSource.Length == 0 || c.IsTouched)
        {
            return false;
        }
        var cell = Named(c.Look.ControlSource);
        var value = Value(cell.With(Area.Of(cell.Area.Row1, cell.Area.Col1)));
        var now = LiveControl.Words(value);
        if (c.Bound == now)
        {
            return false;
        }
        c.Bound = now;
        _unstored.Remove(c);
        var before = (c.Text, c.Row, c.Number, c.IsOn);
        switch (c.Kind)
        {
            case VbaControlKind.TextBox:
                c.Text = c.Before = now;
                break;
            case VbaControlKind.ComboBox:
                (c.Text, c.Before, c.Row) = (now, now, Matching(c, c.ShownColumn, now));
                break;
            case VbaControlKind.ListBox:
                c.Row = now.Length == 0 ? -1 : Matching(c, c.Look.BoundColumn - 1, now);
                break;
            case VbaControlKind.ScrollBar or VbaControlKind.SpinButton:
                c.Number = VbaConvert.IsNumber(value) ? (int)Math.Clamp(Math.Round(Convert.ToDouble(value)), Math.Min(c.Look.Min, c.Look.Max), Math.Max(c.Look.Min, c.Look.Max)) : 0;
                break;
            default:
                c.IsOn = value is bool b ? b : value is double d ? d != 0 : null;
                break;
        }
        c.Touch();
        return before != (c.Text, c.Row, c.Number, c.IsOn);
    }

    /// <summary>What a macro puts into a control gets into its cell with the next turn of the windows.</summary>
    private void StoreLater(LiveControl c)
    {
        if (c.Look.ControlSource.Length > 0 && !_unstored.Contains(c))
        {
            _unstored.Add(c);
        }
    }

    /// <summary>What is in a control goes into its cell.</summary>
    private void Store(LiveControl c)
    {
        if (c.Look.ControlSource.Length == 0)
        {
            return;
        }
        var cell = Named(c.Look.ControlSource);
        cell = cell.With(Area.Of(cell.Area.Row1, cell.Area.Col1));
        Write(cell, c.Kind switch
        {
            VbaControlKind.TextBox => c.Text.Length > 0 ? c.Text : null, VbaControlKind.ScrollBar or VbaControlKind.SpinButton => c.Number, VbaControlKind.ComboBox or VbaControlKind.ListBox => ValueOf(c) is var v && v is VbaNull or "" ? null : v,
            _ => c.IsOn is { } on ? on : null,
        });
        c.Bound = LiveControl.Words(Value(cell));
    }

    /// <summary>A list out of cells has what is in them now.</summary>
    internal LiveControl Listed(LiveControl c)
    {
        if (c.Look.RowSource.Length == 0 || c.RowsRead == _touches)
        {
            return c;
        }
        c.RowsRead = _touches;
        var cells = Named(c.Look.RowSource);
        var a = cells.Area;
        var filled = FilledArea(cells.Sheet);
        if (a.IsWholeCols || a.IsWholeRows)
        {
            a = a.Intersect(filled) ?? Area.Of(a.Row1, a.Col1);
        }
        if (a.Rows > LiveControl.MostRows || a.Count > 2_000_000)
        {
            throw Unsupported("RowSource");
        }
        WorkGuard.Need(a.Count * 40);
        var rows = new List<object?[]>(a.Rows);
        for (var row = a.Row1; row <= a.Row2; row++)
        {
            var one = new object?[a.Cols];
            for (var col = 0; col < one.Length; col++)
            {
                one[col] = FromCell(cells.Sheet, row, a.Col1 + col, false);
            }
            rows.Add(one);
        }
        string[]? heads = null;
        if (c.Look.HasColumnHeads && a.Row1 > 0)
        {
            heads = [.. Enumerable.Range(a.Col1, Math.Min(a.Cols, 100)).Select(col => Shown(cells.Sheet, a.Row1 - 1, col) as string ?? "")];
        }
        if (rows.Count == c.Rows.Count && rows.Zip(c.Rows).All(x => x.First.AsSpan().SequenceEqual(x.Second)) && (heads ?? []).SequenceEqual(c.Heads ?? []))
        {
            return c;
        }
        (c.Rows, c.Heads) = (rows, heads);
        c.Row = c.Kind == VbaControlKind.ComboBox && c.Text.Length > 0 ? Matching(c, c.ShownColumn, c.Text) : c.Row >= rows.Count ? -1 : c.Row;
        Fill(c);
        c.TouchRows();
        return c;
    }

    /// <summary>"RowSource": from now on the list is made of these cells.</summary>
    internal void TakeRows(LiveControl c, string source)
    {
        source = source.Trim();
        if (source.Length > 0)
        {
            Named(source);
        }
        (c.Look.RowSource, c.RowsRead, c.Rows, c.Heads, c.HasTexts) = (source, -1, [], null, true);
        c.Row = -1;
        c.Chosen.Clear();
        c.TouchRows();
        Listed(c);
    }

    // ---- What the macros put into them ----

    /// <summary>As many marks as lines.</summary>
    private static void Fill(LiveControl c)
    {
        if (c.TakesSeveral)
        {
            c.Chosen.RemoveRange(Math.Min(c.Rows.Count, c.Chosen.Count), Math.Max(0, c.Chosen.Count - c.Rows.Count));
            c.Chosen.AddRange(Enumerable.Repeat(false, c.Rows.Count - c.Chosen.Count));
            // One of them always has the keyboard, although none may be chosen.
            c.Row = c.Rows.Count == 0 ? -1 : Math.Max(0, c.Row);
        }
    }

    internal void Click(LiveControl c) => Perform(Tell(c, "Click"));

    internal void PutText(LiveControl c, string text, string what, int? at = null)
    {
        if (c.Kind == VbaControlKind.ComboBox)
        {
            var found = text.Length == 0 ? -1 : Matching(Listed(c), c.ShownColumn, text);
            if (found >= 0)
            {
                Take(c, found);
                return;
            }
            if (c.Look.OnlyChooses && text.Length > 0)
            {
                throw new VbaError(380);
            }
        }
        else if (c.Look.HasLines && text.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            text = text.ReplaceLineEndings("\r\n");
        }
        if (c.Text == text && c.Row < 0)
        {
            return;
        }
        Perform(Written(c, text, at ?? text.Length, 0, -1, false, c.Form.Focus == c));
    }

    /// <summary>A line of the list whose words are the same as those that stand there already is only noted.</summary>
    private void Take(LiveControl c, int row)
    {
        if (c.Kind == VbaControlKind.ComboBox && !c.Look.OnlyChooses && c.Text == c.Shown(row, c.ShownColumn))
        {
            c.Row = row;
            c.Touch();
            return;
        }
        ChooseRow(c, row);
    }

    /// <summary>Another text stands in a box.</summary>
    private IEnumerable<Told> Written(LiveControl c, string text, int start, int length, int row, bool isChoice, bool isTouched)
    {
        (c.Text, c.SelStart, c.SelLength, c.Row, c.Marks) = (text, start, length, row, c.Marks + 1);
        c.IsTouched |= isTouched;
        c.Touch();
        if (!isTouched)
        {
            StoreLater(c);
        }
        foreach (var t in Tell(c, "Change"))
        {
            yield return t;
        }
        foreach (var t in isChoice ? Tell(c, "Click") : [])
        {
            yield return t;
        }
    }

    internal void ChooseRow(LiveControl c, int row)
    {
        if (c.TakesSeveral || c.Row == row)
        {
            if (c.Row != row)
            {
                c.Row = Math.Max(0, row);
                c.Touch();
            }
            return;
        }
        Perform(Choosing(c, row, false));
    }

    private IEnumerable<Told> Choosing(LiveControl c, int row, bool isUser)
    {
        if (c.Kind == VbaControlKind.ComboBox)
        {
            var text = row < 0 ? "" : c.Shown(row, c.ShownColumn);
            foreach (var t in Written(c, text, 0, isUser ? text.Length : 0, row, row >= 0, isUser || c.Form.Focus == c))
            {
                yield return t;
            }
            yield break;
        }
        c.Row = row;
        c.Touch();
        if (!isUser)
        {
            StoreLater(c);
        }
        foreach (var t in Tell(c, "Change"))
        {
            yield return t;
        }
        foreach (var t in row >= 0 ? Tell(c, "Click") : [])
        {
            yield return t;
        }
        foreach (var t in isUser ? Updating(c, new Outcome()) : [])
        {
            yield return t;
        }
    }

    /// <summary>The line with these words in a column; -1 when there is none. Numbers in a list that was given as an array are never found by their words, as in Excel; those out of cells are, as they are written here.</summary>
    private int Matching(LiveControl c, int column, string words)
    {
        for (var i = 0; i < c.Rows.Count; i++)
        {
            WorkGuard.Tick(2);
            if (column >= 0 && column < c.Rows[i].Length && (c.Rows[i][column] switch { string s => s, double d when c.Look.RowSource.Length > 0 => Convert.Number(d), _ => null }) is { } here && here.Equals(words, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return -1;
    }

    internal object? ValueOf(LiveControl c)
    {
        Followed(Listed(c));
        var column = c.Look.BoundColumn - 1;
        if (c.TakesSeveral)
        {
            return VbaNull.Value;
        }
        if (c.Row < 0)
        {
            return c.Kind == VbaControlKind.ComboBox && column == c.ShownColumn ? c.Text : VbaNull.Value;
        }
        return column < 0 ? c.Row : column < c.Rows[c.Row].Length ? c.Rows[c.Row][column] ?? VbaNull.Value : VbaNull.Value;
    }

    internal void PutValue(LiveControl c, object? value)
    {
        Listed(c);
        var words = LiveControl.Words(value);
        if (words.Length == 0)
        {
            if (c.Kind == VbaControlKind.ComboBox)
            {
                PutText(c, "", "Value");
            }
            else if (!c.TakesSeveral)
            {
                ChooseRow(c, -1);
            }
            return;
        }
        var column = c.Look.BoundColumn - 1;
        var found = c.TakesSeveral ? -1 : column >= 0 ? Matching(c, column, words) : VbaConvert.IsNumber(value) && Convert.ToInt(value) is var n && n >= 0 && n < c.Rows.Count ? n : -1;
        if (found >= 0)
        {
            Take(c, found);
        }
        else if (c.Kind == VbaControlKind.ComboBox && column == c.ShownColumn)
        {
            PutText(c, words, "Value");
        }
        else
        {
            throw new VbaError(380);
        }
    }

    internal string TextOf(LiveControl c) => Listed(c) is { TakesSeveral: false, Row: >= 0 } ? c.Shown(c.Row, c.ShownColumn) : "";

    internal void PutRowText(LiveControl c, string text)
    {
        Listed(c);
        ChooseRow(c, text.Length == 0 ? -1 : Matching(c, c.ShownColumn, text) is >= 0 and var row ? row : throw new VbaError(380));
    }

    internal void AddRow(LiveControl c, object? item, int? at)
    {
        if (c.Look.RowSource.Length > 0)
        {
            throw new VbaError(70);
        }
        var row = at ?? c.Rows.Count;
        if (row < 0 || row > c.Rows.Count)
        {
            throw new VbaError(-2147024809, "Invalid argument.");
        }
        if (c.Rows.Count >= LiveControl.MostRows)
        {
            throw new VbaError(7);
        }
        c.HasTexts |= c.Rows.Count == 0;
        // So many columns there are, although only the first one is given.
        var cells = new object?[c.Rows.Count > 0 ? c.Rows[0].Length : 10];
        cells[0] = item is null ? null : item is bool b ? b ? "-1" : "0" : LiveControl.Words(item);
        WorkGuard.Tick(8 + (c.Rows.Count - row) / 64 + (cells[0] as string ?? "").Length / 32);
        WorkGuard.Need(cells.Length * 16);
        c.Rows.Insert(row, cells);
        if (c.TakesSeveral)
        {
            c.Chosen.Insert(Math.Min(row, c.Chosen.Count), false);
        }
        if (row <= c.Row && c.Rows.Count > 1)
        {
            c.Row++;
        }
        Fill(c);
        c.TouchRows();
    }

    internal void RemoveRow(LiveControl c, int row)
    {
        if (c.Look.RowSource.Length > 0)
        {
            throw new VbaError(70);
        }
        if (row < 0 || row >= c.Rows.Count)
        {
            throw new VbaError(-2147024809, "Invalid argument.");
        }
        WorkGuard.Tick(8 + (c.Rows.Count - row) / 64);
        c.Rows.RemoveAt(row);
        if (row < c.Chosen.Count)
        {
            c.Chosen.RemoveAt(row);
        }
        c.TouchRows();
        if (row < c.Row)
        {
            c.Row--;
        }
        else if (row == c.Row && !c.TakesSeveral)
        {
            c.Row = -1;
            var next = Math.Min(row, c.Rows.Count - 1);
            // In a box the words stay, but they do not stand for a line any more; elsewhere the next line takes the place of the one that is gone.
            Perform(c.Kind == VbaControlKind.ComboBox && !c.Look.OnlyChooses ? Tell(c, "Change") : Choosing(c, next, false));
        }
        Fill(c);
    }

    internal void ClearRows(LiveControl c)
    {
        if (c.Look.RowSource.Length > 0)
        {
            throw new VbaError(-2147467259, "Unspecified error");
        }
        var hadChosen = c.Row >= 0 && !c.TakesSeveral;
        (c.Rows, c.HasTexts) = ([], true);
        c.Chosen.Clear();
        c.TopRow = -1;
        c.TouchRows();
        if (hadChosen)
        {
            Perform(Choosing(c, -1, false));
        }
        c.Row = -1;
    }

    /// <summary>List and Column: all of it, or one place.</summary>
    internal object? CellsOf(LiveControl c, object? row, object? column, bool isTurned)
    {
        Listed(c);
        if (row is VbaMissing && column is VbaMissing)
        {
            if (c.Rows.Count == 0)
            {
                return VbaNull.Value;
            }
            var (rows, cols) = (c.Rows.Count, c.Rows[0].Length);
            var all = new VbaArray(VbaType.Variant, isTurned ? [(0, cols - 1), (0, rows - 1)] : [(0, rows - 1), (0, cols - 1)]);
            for (var i = 0; i < rows; i++)
            {
                WorkGuard.Tick(cols);
                for (var j = 0; j < cols; j++)
                {
                    all.Put(isTurned ? j + i * cols : i + j * rows, c.Rows[i][j] ?? VbaNull.Value);
                }
            }
            return all;
        }
        // "Column(1)" is the one of the line that is chosen.
        var at = row is VbaMissing ? isTurned ? c.Row : throw new VbaError(381) : Int(row);
        var n = column is VbaMissing ? 0 : Int(column);
        if (at < 0 && row is VbaMissing)
        {
            return VbaNull.Value;
        }
        return at >= 0 && at < c.Rows.Count && n >= 0 && n < c.Rows[at].Length ? c.Rows[at][n] ?? VbaNull.Value : throw new VbaError(381);
    }

    internal void PutCells(LiveControl c, object? row, object? column, object? value, bool isTurned)
    {
        if (c.Look.RowSource.Length > 0)
        {
            throw new VbaError(70);
        }
        if (row is VbaMissing && column is VbaMissing)
        {
            PutAll(c, value as VbaArray ?? throw new VbaError(381), isTurned);
            return;
        }
        var at = row is VbaMissing ? isTurned ? c.Row : throw new VbaError(381) : Int(row);
        var n = column is VbaMissing ? 0 : Int(column);
        if (at < 0 || at >= c.Rows.Count)
        {
            throw new VbaError(381);
        }
        if (n < 0 || n >= c.Rows[at].Length)
        {
            throw new VbaError(380);
        }
        c.Rows[at][n] = c.HasTexts ? LiveControl.Words(value) : value;
        WorkGuard.Need((c.Rows[at][n] as string ?? "").Length * 2);
        c.TouchRows();
        if (at == c.Row && !c.TakesSeveral && (n == c.ShownColumn || n == c.Look.BoundColumn - 1))
        {
            Perform(Choosing(c, at, false));
        }
    }

    private void PutAll(LiveControl c, VbaArray all, bool isTurned)
    {
        if (all.Bounds.Length is 0 or > 2)
        {
            throw new VbaError(381);
        }
        var (first, second) = (all.Bounds[0].High - all.Bounds[0].Low + 1, all.Bounds.Length == 1 ? 1 : all.Bounds[1].High - all.Bounds[1].Low + 1);
        var (rows, cols) = isTurned && all.Bounds.Length == 2 ? (second, first) : (first, second);
        if (rows > LiveControl.MostRows)
        {
            throw new VbaError(7);
        }
        WorkGuard.Need((long)rows * cols * 16);
        var made = new List<object?[]>(rows);
        for (var i = 0; i < rows && cols > 0; i++)
        {
            WorkGuard.Tick(1 + cols);
            var cells = new object?[cols];
            for (var j = 0; j < cols; j++)
            {
                var one = all.At(isTurned && all.Bounds.Length == 2 ? j + i * first : i + j * first);
                cells[j] = Plain(one) is var v && v is VbaArray ? throw new VbaError(380) : v is VbaNull ? null : v ?? "";
            }
            made.Add(cells);
        }
        (c.Rows, c.HasTexts, c.TopRow) = (made, false, -1);
        c.Chosen.Clear();
        c.Row = c.Kind == VbaControlKind.ComboBox && c.Text.Length > 0 ? Matching(c, c.ShownColumn, c.Text) : -1;
        Fill(c);
        c.TouchRows();
    }

    /// <summary>"Selected(i) = True".</summary>
    internal void Mark(LiveControl c, int row, bool value)
    {
        Listed(c);
        if (row < 0 || row >= c.Rows.Count)
        {
            throw new VbaError(381);
        }
        if (!c.TakesSeveral)
        {
            ChooseRow(c, value ? row : row == c.Row ? -1 : c.Row);
            return;
        }
        c.Chosen[row] = value;
        c.Touch();
        Perform(Tell(c, "Change"));
    }

    internal void TakeSeveral(LiveControl c, int how)
    {
        if ((c.Look.MultiSelect == 0) != (how == 0))
        {
            c.Chosen.Clear();
            c.Row = -1;
        }
        c.Look.MultiSelect = how;
        Fill(c);
        c.Touch();
    }

    internal void Switch(LiveControl c, bool? value)
    {
        if (c.IsOn != value)
        {
            Perform(Switching(c, value, false));
        }
    }

    private IEnumerable<Told> Switching(LiveControl c, bool? value, bool isUser)
    {
        // Of those that belong together only one is chosen.
        var others = c.Kind == VbaControlKind.OptionButton && value == true ? c.On!.Inside.Where(x => x != c && x is { Kind: VbaControlKind.OptionButton, IsOn: true } && x.Look.GroupName.Equals(c.Look.GroupName, StringComparison.OrdinalIgnoreCase)).ToList() : [];
        c.IsOn = value;
        c.Touch();
        foreach (var x in others)
        {
            x.IsOn = false;
            x.Touch();
            if (isUser)
            {
                Store(x);
            }
            else
            {
                StoreLater(x);
            }
        }
        if (!isUser)
        {
            StoreLater(c);
        }
        foreach (var t in others.SelectMany(x => Tell(x, "Change")).Concat(Tell(c, "Change")))
        {
            yield return t;
        }
        foreach (var t in value is not null && (value == true || c.Kind != VbaControlKind.OptionButton) ? Tell(c, "Click") : [])
        {
            yield return t;
        }
        foreach (var t in isUser ? Updating(c, new Outcome()) : [])
        {
            yield return t;
        }
    }

    internal void Slide(LiveControl c, int value)
    {
        if (c.Number != value)
        {
            Perform(Sliding(c, value, false));
        }
    }

    private IEnumerable<Told> Sliding(LiveControl c, int value, bool isUser)
    {
        if (c.Number == value)
        {
            yield break;
        }
        c.Number = value;
        c.Touch();
        if (isUser)
        {
            c.IsTouched = true;
        }
        else
        {
            StoreLater(c);
        }
        foreach (var t in Tell(c, "Change"))
        {
            yield return t;
        }
    }

    /// <summary>Another page or tab to the front.</summary>
    internal void Turn(LiveControl c, int number)
    {
        if (c.Number != number)
        {
            Perform(Turning(c, number, false));
        }
    }

    private IEnumerable<Told> Turning(LiveControl c, int number, bool isPressed)
    {
        if (c.Number != number)
        {
            var wasInside = c is { Kind: VbaControlKind.MultiPage, Active: { } page } && c.Form.Focus is { } focus && page.Active is not null && focus != c && IsWithin(focus, c);
            c.Number = number;
            c.Touch();
            if (c.Kind == VbaControlKind.MultiPage)
            {
                c.Active = null;
                var first = wasInside && number >= 0 ? c.Inside[number].Active ?? LiveForm.Ordered(c.Inside[number]).FirstOrDefault(x => x.TakesKeys && x.Look.IsTabStop) : null;
                if (first is { TakesKeys: true })
                {
                    c.Active = c.Inside[number];
                    c.Active.Active = null;
                    foreach (var t in Moving(c.Active, first, new Outcome()))
                    {
                        yield return t;
                    }
                }
            }
            foreach (var t in Tell(c, "Change"))
            {
                yield return t;
            }
        }
        foreach (var t in isPressed ? Tell(c, "Click", number) : [])
        {
            yield return t;
        }
    }

    private static bool IsWithin(LiveControl c, LiveControl on)
    {
        for (var x = c; x is not null; x = x.On)
        {
            if (x == on)
            {
                return true;
            }
        }
        return false;
    }

    internal void RemovePage(LiveControl c, int n)
    {
        if (c.Kind == VbaControlKind.MultiPage)
        {
            c.Form.Remove(c.Inside[n]);
        }
        c.Look.Tabs = [.. c.Look.Tabs.Where((_, i) => i != n)];
        var wasFront = n == c.Number;
        c.Number = n < c.Number ? c.Number - 1 : Math.Min(c.Number, c.Look.Tabs.Count - 1);
        c.Touch();
        if (wasFront && c.Kind == VbaControlKind.MultiPage)
        {
            Perform(Tell(c, "Change"));
        }
        Unseat(c.Form);
    }

    /// <summary>The page in front cannot be seen any more: the next one that can takes its place.</summary>
    internal void LeavePage(LiveControl c)
    {
        if (c.Number >= 0 && !c.Look.Tabs[c.Number].IsVisible)
        {
            var seen = Enumerable.Range(0, c.Look.Tabs.Count).Where(i => c.Look.Tabs[i].IsVisible).ToList();
            Turn(c, seen.Count == 0 ? -1 : seen.Find(i => i > c.Number) is > 0 and var next ? next : seen[^1]);
        }
    }

    /// <summary>"DropDown": the list is to be opened.</summary>
    internal void DropDown(LiveControl c)
    {
        c.Drops++;
        c.Touch();
        Perform(Tell(c, "DropButtonClick"));
    }

    // ---- What the user does ----

    /// <summary>Something the user has done, when it is their turn; false when it is not: then nothing comes of it.</summary>
    private bool Say(LiveForm f, IEnumerable<Told> steps)
    {
        if (_isOver || _isDone || !IsListening && !IsPausing || !Takes(f))
        {
            return false;
        }
        Perform(steps, true);
        IsListening = false;
        return true;
    }

    /// <summary>The keyboard, or the mouse, has come to a control.</summary>
    public bool Go(LiveControl c) => c.TakesKeys && Say(c.Form, Moving(c.Form.Window, c, new Outcome()));

    /// <summary>A control was pressed: with the mouse, with a key, by a program that reads the screen.</summary>
    public bool Press(LiveControl c) => Say(c.Form, Pressing(c, false));

    private IEnumerable<Told> Pressing(LiveControl c, bool isByKey)
    {
        if (!c.IsUsable || c.Look.IsLocked && c.Kind is VbaControlKind.CheckBox or VbaControlKind.OptionButton or VbaControlKind.ToggleButton)
        {
            yield break;
        }
        if (c.TakesKeys && c.Form.Focus != c && (c.Look.TakesFocus || isByKey || c.Kind != VbaControlKind.CommandButton))
        {
            var o = new Outcome();
            foreach (var t in Moving(c.Form.Window, c, o))
            {
                yield return t;
            }
            if (o.IsRefused || c.Form.Focus != c)
            {
                yield break;
            }
        }
        switch (c.Kind)
        {
            case VbaControlKind.CheckBox or VbaControlKind.ToggleButton:
                foreach (var t in Switching(c, c.IsOn == true ? false : c.IsOn == false && c.Look.HasThreeStates ? null : true, true))
                {
                    yield return t;
                }
                break;
            case VbaControlKind.OptionButton:
                foreach (var t in c.IsOn == true ? [] : Switching(c, true, true))
                {
                    yield return t;
                }
                break;
            case VbaControlKind.CommandButton or VbaControlKind.Label or VbaControlKind.Image or VbaControlKind.Frame or VbaControlKind.Form:
                foreach (var t in Tell(c, "Click"))
                {
                    yield return t;
                }
                break;
        }
    }

    /// <summary>It was pressed twice, quickly. For tabs: which of them.</summary>
    public bool PressTwice(LiveControl c, int tab = 0) => c.IsUsable && Say(c.Form, c.Kind is VbaControlKind.TabStrip or VbaControlKind.MultiPage ? Tell(c, "DblClick", tab, No()) : Tell(c, "DblClick", No()));

    /// <summary>Something else stands in a box, because the user has written there.</summary>
    /// <param name="c">The box.</param>
    /// <param name="text">All that stands in it now.</param>
    /// <param name="start">Where the mark for writing is.</param>
    /// <param name="length">How many letters are marked.</param>
    public bool Write(LiveControl c, string text, int start, int length) => !c.Look.IsLocked && c.IsUsable && Say(c.Form, Writing(c, text, start, length));

    private IEnumerable<Told> Writing(LiveControl c, string text, int start, int length)
    {
        if (text == c.Text)
        {
            yield break;
        }
        var row = -1;
        var isChoice = false;
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        if (c.Kind == VbaControlKind.ComboBox && text.Length > 0)
        {
            Listed(c);
            row = Matching(c, c.ShownColumn, text);
            var typed = text[..start];
            // What was typed is made whole, as far as that is wanted and something was added to it. (Excel does that after deleting as well, and the user can hardly get rid of a word.)
            if (row < 0 && c.Look.MatchEntry == 1 && length == 0 && start == text.Length && text.Length > (c.SelLength > 0 ? c.SelStart : c.Text.Length))
            {
                row = Beginning(c, typed, 0);
                if (row >= 0)
                {
                    text = c.Shown(row, c.ShownColumn);
                    length = text.Length - typed.Length;
                }
            }
            isChoice = row >= 0 && row != c.Row && typed.Length > 1;
            if (row >= 0 && row == c.Row && text == c.Text)
            {
                // Only more of the same words has been typed.
                (c.SelStart, c.SelLength, c.Marks) = (start, length, c.Marks + 1);
                c.Touch();
                yield break;
            }
        }
        foreach (var t in Written(c, text, start, length, row, isChoice, true))
        {
            yield return t;
        }
        if (c.Look is { MovesOnWhenFull: true, MaxLength: > 0 } && c.Text.Length >= c.Look.MaxLength && c.Form.Focus == c && c.Form.Next(c) is { } next && next != c)
        {
            foreach (var t in Moving(c.Form.Window, next, new Outcome()))
            {
                yield return t;
            }
        }
    }

    /// <summary>The first line, from one on, that begins with some letters.</summary>
    private int Beginning(LiveControl c, string letters, int from)
    {
        for (var i = 0; i < c.Rows.Count; i++)
        {
            WorkGuard.Tick(2);
            if (c.Shown((from + i) % c.Rows.Count, c.ShownColumn).StartsWith(letters, StringComparison.OrdinalIgnoreCase))
            {
                return (from + i) % c.Rows.Count;
            }
        }
        return -1;
    }

    /// <summary>Other letters are marked; nobody is told that.</summary>
    public void Marked(LiveControl c, int start, int length) => (c.SelStart, c.SelLength) = (Math.Clamp(start, 0, c.Text.Length), Math.Clamp(length, 0, c.Text.Length - Math.Clamp(start, 0, c.Text.Length)));

    /// <summary>A line of a list was chosen.</summary>
    public bool Choose(LiveControl c, int row)
    {
        if (c.Look.IsLocked || !c.IsUsable || row < 0 || row >= c.RowCount)
        {
            return false;
        }
        return Say(c.Form, c.TakesSeveral ? Marking(c, [.. c.Chosen.Select((on, i) => i == row ? !on : on)], row) : row == c.Row ? [] : Choosing(c, row, true));
    }

    /// <summary>For a list where several can be chosen: which of them are now, and at which the keyboard is.</summary>
    public bool Choose(LiveControl c, IReadOnlyList<bool> chosen, int row) => c is { TakesSeveral: true, IsUsable: true, Look.IsLocked: false } && chosen.Count == c.RowCount && Say(c.Form, Marking(c, chosen, row));

    private IEnumerable<Told> Marking(LiveControl c, IReadOnlyList<bool> chosen, int row)
    {
        c.Row = Math.Clamp(row, c.Rows.Count > 0 ? 0 : -1, c.Rows.Count - 1);
        c.Touch();
        if (chosen.SequenceEqual(c.Chosen))
        {
            yield break;
        }
        c.Chosen.Clear();
        c.Chosen.AddRange(chosen);
        foreach (var t in Tell(c, "Change").Concat(Updating(c, new Outcome())))
        {
            yield return t;
        }
    }

    /// <summary>A letter was typed in a list, or in a box that takes only what is in its list: to the next line that begins with it.</summary>
    public bool Seek(LiveControl c, string letters)
    {
        if (c.Look.IsLocked || !c.IsUsable || c.RowCount == 0 || letters.Length == 0)
        {
            return false;
        }
        return Say(c.Form, Seeking(c, letters));
    }

    private IEnumerable<Told> Seeking(LiveControl c, string letters)
    {
        // The same letter again goes on to the next one; more letters look for all of them.
        var row = Beginning(c, letters, letters.Length > 1 ? Math.Max(0, c.Row) : c.Row + 1);
        foreach (var t in row < 0 || row == c.Row ? [] : c.TakesSeveral ? Marking(c, [.. c.Chosen], row) : Choosing(c, row, true))
        {
            yield return t;
        }
    }

    /// <summary>A bar was moved.</summary>
    /// <param name="c">The bar.</param>
    /// <param name="value">Where it stands now.</param>
    /// <param name="isMoving">The mouse still holds it.</param>
    public bool Slide(LiveControl c, int value, bool isMoving)
    {
        value = Math.Clamp(value, Math.Min(c.Look.Min, c.Look.Max), Math.Max(c.Look.Min, c.Look.Max));
        return c.IsUsable && Say(c.Form, isMoving ? Scrolling(c, value) : Sliding(c, value, true));
    }

    private IEnumerable<Told> Scrolling(LiveControl c, int value)
    {
        c.Number = value;
        c.IsTouched = true;
        c.Touch();
        foreach (var t in Tell(c, "Scroll"))
        {
            yield return t;
        }
    }

    /// <summary>The mouse has let go of a bar it was moving.</summary>
    public bool Stopped(LiveControl c) => Say(c.Form, Tell(c, "Change"));

    /// <summary>One of the two arrows of a small bar.</summary>
    public bool Spin(LiveControl c, bool up) => c.IsUsable && Say(c.Form, Spinning(c, up));

    private IEnumerable<Told> Spinning(LiveControl c, bool up)
    {
        // Up is towards the end that is called "Max", also when that is the smaller one.
        var step = (long)c.Look.SmallChange * (up == c.Look.Max >= c.Look.Min ? 1 : -1);
        var to = (int)Math.Clamp(c.Number + step, Math.Min(c.Look.Min, c.Look.Max), Math.Max(c.Look.Min, c.Look.Max));
        foreach (var t in Sliding(c, to, true).Concat(Tell(c, up ? "SpinUp" : "SpinDown")))
        {
            yield return t;
        }
    }

    /// <summary>Another page or tab.</summary>
    /// <param name="c">What has the tabs.</param>
    /// <param name="number">Which one.</param>
    /// <param name="isPressed">With the mouse; the keys only change to it.</param>
    public bool Turn(LiveControl c, int number, bool isPressed) => c.IsUsable && number >= 0 && number < c.Look.Tabs.Count && c.Look.Tabs[number] is { IsVisible: true, IsEnabled: true } && Say(c.Form, Turning(c, number, isPressed));

    /// <summary>The list of a box was opened, or closed again.</summary>
    public bool Drop(LiveControl c) => c.IsUsable && Say(c.Form, Tell(c, "DropButtonClick"));

    /// <summary>Tab, or an arrow between buttons.</summary>
    public bool Step(LiveForm f, bool back) => f.Next(f.Focus, back) is { } next && Say(f, Moving(f.Window, next, new Outcome()));

    /// <summary>Enter: the button it stands for, or on to the next one.</summary>
    public bool Enter(LiveForm f)
    {
        var to = f.Focus is { Kind: VbaControlKind.CommandButton } here ? here : f.Button(false);
        return to is not null ? Say(f, Pressing(to, true)) : Step(f, false);
    }

    /// <summary>Esc: what was typed goes, and the button for it is pressed, when there is one.</summary>
    public bool Escape(LiveForm f) => Say(f, Escaping(f));

    private IEnumerable<Told> Escaping(LiveForm f)
    {
        if (f.Focus is { Kind: VbaControlKind.TextBox or VbaControlKind.ComboBox, Look.IsLocked: false } c && c.Text != c.Before)
        {
            foreach (var t in Written(c, c.Before, c.Before.Length, 0, c.Kind == VbaControlKind.ComboBox && c.Before.Length > 0 ? Matching(c, c.ShownColumn, c.Before) : -1, false, true))
            {
                yield return t;
            }
            c.IsTouched = false;
        }
        foreach (var t in f.Button(true) is { } button ? Pressing(button, true) : [])
        {
            yield return t;
        }
    }

    /// <summary>Another of the windows that are open comes to the front.</summary>
    public bool Front(LiveForm f) => f != _open.LastOrDefault() && Say(f, Fronting(f));

    private IEnumerable<Told> Fronting(LiveForm f)
    {
        var behind = _open[^1];
        _open.Remove(f);
        _open.Add(f);
        foreach (var t in Tell(behind.Window, "Deactivate").Concat(Tell(f.Window, "Activate")))
        {
            yield return t;
        }
    }

    /// <summary>The window is to be closed, with the button at its corner.</summary>
    public bool Close(LiveForm f) => Say(f, Unloading(f, 0));

    /// <summary>A key on a control some procedure wants to know of.</summary>
    /// <param name="c">Where the keyboard is; the window itself when nothing on it has it.</param>
    /// <param name="name">KeyDown, KeyPress or KeyUp.</param>
    /// <param name="code">Its number; for KeyPress that of the letter.</param>
    /// <param name="shift">1 for Shift, 2 for Ctrl, 4 for Alt, together.</param>
    /// <returns>What becomes of it; null when it is not the turn of the user.</returns>
    public VbaKey? Key(LiveControl c, string name, int code, int shift = 0)
    {
        var key = new VbaKey { Code = code };
        return Say(c.Form, Pushing(c, name, key, (short)shift)) ? key : null;
    }

    private IEnumerable<Told> Pushing(LiveControl c, string name, VbaKey key, short shift)
    {
        var given = new VbaReturn(VbaClasses.ReturnInteger, (short)key.Code);
        foreach (var t in name == "KeyPress" ? Tell(c, name, given) : Tell(c, name, given, shift))
        {
            yield return t;
        }
        (key.Code, key.IsDone) = ((short)given.Value, true);
    }

    /// <summary>The number of a letter for KeyPress, and the letter of a number.</summary>
    public int NumberOf(char letter) => Convert.NumberOf(letter);

    public char LetterOf(int number) => Convert.Letter(number & 0xFF);

    /// <summary>The mouse over a control some procedure wants to know of: MouseDown, MouseMove, MouseUp.</summary>
    public bool Mouse(LiveControl c, string name, int button, int shift, double x, double y, int tab = 0) =>
        Say(c.Form, c.Kind is VbaControlKind.TabStrip or VbaControlKind.MultiPage ? Tell(c, name, tab, (short)button, (short)shift, (float)x, (float)y) : Tell(c, name, (short)button, (short)shift, (float)x, (float)y));
}
