// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Things of the classes the author of the macros has written: how they begin, what they are asked for, and when they end.</summary>
public sealed partial class VbaRunner
{
    /// <summary>Things that were made and may still be there; only kept when it matters what becomes of them.</summary>
    private readonly List<VbaInstance> _instances = [];

    /// <summary>So many of them, and those nobody holds any more are taken out of the list.</summary>
    private int _mostInstances = 4_096;

    /// <summary>What somebody has let go of, in this order: perhaps nobody holds it any more.</summary>
    private List<object> _dropped = [];

    /// <summary>What was only on the stack when it came to be; looked at when the statement is over.</summary>
    private readonly List<(object What, int Depth)> _loose = [];

    /// <summary>Several things may have been let go of, nobody has noted which.</summary>
    private bool _sweeps;

    // ---- The beginning ----

    /// <summary>A new thing. When its class has a procedure for that, it begins now, and the thing is ready when that is over.</summary>
    /// <param name="of">Its class.</param>
    /// <param name="into">The variable it is made for: it stays empty when the beginning fails.</param>
    private VbaObject Made(VbaClass of, VbaBox into)
    {
        WorkGuard.Tick(16);
        if (of is not VbaUserClass c)
        {
            return new VbaCollection();
        }
        var made = new VbaInstance(c);
        if (c.Window is { } design)
        {
            Load(made, design);
        }
        if (_program.Ends || _program.Tells)
        {
            if (_instances.Count >= _mostInstances)
            {
                Forget(Gone([], out _));
                _mostInstances = Math.Max(4_096, _instances.Count * 2);
            }
            _instances.Add(made);
            _loose.Add((made, _frames.Count));
        }
        if (c.Initialize >= 0)
        {
            Begin(_program.Routines[c.Initialize], [], made, Reason.Beginning).For = into;
        }
        return made;
    }

    /// <summary>A procedure is over; true when it was the last one.</summary>
    private bool Returned(Frame frame)
    {
        var result = frame.Routine.Result is >= 0 and var r ? frame.Slots[r].Value : null;
        Drop(frame.Stack);
        _frames.RemoveAt(_frames.Count - 1);
        if (frame.Failed >= 0 && _frames.Count > 0)
        {
            Err.Clear();
        }
        if (frame.Why == Reason.Called && _frames.Count > 0)
        {
            Push(result);
            if (_program.Ends && result is VbaObject or VbaArray or VbaRecord)
            {
                _loose.Add((result!, _frames.Count));
            }
            if (frame.Then is var (args, names))
            {
                foreach (var a in args)
                {
                    Push(a);
                }
                AskFor(new VbaAsked(null, "", VbaAccess.Get, names), args.Length);
            }
        }
        if (_program.Ends)
        {
            if (frame.Why == Reason.End)
            {
                // Now what it held itself is let go of, and then the rest of what was to be looked at.
                frame.Me!.HasEnded = true;
                var left = frame.Left!;
                _dropped.AddRange(frame.Me.Held.OfType<object>());
                _dropped.AddRange(left);
            }
            else
            {
                Left(frame);
                // What its last statement made belongs to it as well, and has its place in the order of its variables.
                foreach (var (what, _) in _loose.Where(l => l.Depth > _frames.Count))
                {
                    _dropped.Add(what);
                }
                _loose.RemoveAll(l => l.Depth > _frames.Count);
            }
            LooksForEnds(false);
        }
        return _frames.Count == 0;
    }

    // ---- What they are asked for ----

    private static object? InBox(object? given) => given is VbaBox box ? box.Value : given;

    /// <summary>A member of a thing of the macros' own classes; or, when only now it is known what the thing is, of any other.</summary>
    private void AskFor(VbaAsked asked, int count)
    {
        var given = Take(count);
        var of = Pop();
        if (of is not VbaInstance thing)
        {
            for (var i = 0; i < given.Length; i++)
            {
                given[i] = InBox(given[i]);
            }
            Push(asked.As is not null ? throw new VbaError(91) : OfOthers(of, asked, given));
            return;
        }
        var c = thing.Of;
        var isOther = asked.As is not null && asked.As != c;
        if (asked.As is null && asked.Name.Length > 0 && c.Interfaces.Any(i => c.Asked.ContainsKey(i.Name + "_" + asked.Name)))
        {
            // Which of the two would be meant depends on how the thing has come here.
            throw Unsupported(c.Name + "." + asked.Name);
        }
        if (c.Asked.GetValueOrDefault(isOther ? asked.As!.Name + "_" + asked.Name : asked.Name) is not { } member)
        {
            if (c.Window is null || asked.Name.Length > 0 && c.Find(asked.Name) is null)
            {
                throw new VbaError(438);
            }
            // Not written by the author, but something every window has, or a control on it.
            for (var i = 0; i < given.Length; i++)
            {
                given[i] = InBox(given[i]);
            }
            Push(OfOthers(of, asked, given));
            return;
        }
        if (member.Field >= 0)
        {
            var field = thing.Field(member.Field);
            switch (asked.Access)
            {
                case VbaAccess.Get when field.NewOf is { } kind && field.Value is VbaObject { IsNothing: true }:
                    // It lies on the stack already while it begins.
                    var (place, before) = (_top, _frames.Count);
                    Push(null);
                    _stack[place] = field.Value = Made(kind, field);
                    if (given.Length > 0)
                    {
                        if (_frames.Count > before)
                        {
                            throw Unsupported(c.Name + "." + asked.Name + "(…)");
                        }
                        foreach (var g in given)
                        {
                            Push(g);
                        }
                        AskFor(new VbaAsked(null, "", VbaAccess.Get, asked.Names), given.Length);
                    }
                    return;
                case VbaAccess.Get:
                    if (given.Length == 0)
                    {
                        Push(field.Value);
                        return;
                    }
                    Push(field.Value);
                    foreach (var g in given)
                    {
                        Push(g);
                    }
                    AskFor(new VbaAsked(null, "", VbaAccess.Get, asked.Names), given.Length);
                    return;
                case var how:
                    if (given.Length != 1)
                    {
                        throw Unsupported(c.Name + "." + asked.Name + "(…) =");
                    }
                    if (how == VbaAccess.Set)
                    {
                        StoreThing(field, InBox(given[0]));
                    }
                    else
                    {
                        Store(field, InBox(given[0]), true);
                    }
                    Push(null);
                    return;
            }
        }
        var number = asked.Access switch { VbaAccess.Let => member.Let, VbaAccess.Set => member.Set, _ => member.Get };
        if (number < 0)
        {
            throw new VbaError(438);
        }
        var routine = _program.Routines[number];
        if (asked.As is not null)
        {
            Begin(routine, given, thing);
        }
        else if (routine.Given.Length == 0 && given.Length > 0 && routine.Result >= 0)
        {
            Begin(routine, [], thing).Then = (given, asked.Names);
        }
        else
        {
            Begin(routine, Bound(routine, given, asked), thing);
        }
    }

    private object? OfOthers(object? of, VbaAsked asked, object?[] given)
    {
        switch (asked)
        {
            case { Access: VbaAccess.Get, Name: "" }:
                return Apply(of, given, asked.Names);
            case { Access: VbaAccess.Get }:
                return Member(of, asked.Name, given, asked.Names);
            case { Name: "" }:
                StoreAt(of, given[..^1], given[^1], asked.Access == VbaAccess.Set);
                return null;
            case { Access: VbaAccess.Let }:
                PutMember(of, asked.Name, given[..^1], given[^1]);
                return null;
            default:
                throw Thing(of).IsNothing ? new VbaError(91) : Unsupported("Set ." + asked.Name);
        }
    }

    /// <summary>What a procedure is given, put into its order, when it was not known before which one it would be.</summary>
    private object?[] Bound(VbaRoutineCode routine, object?[] given, VbaAsked asked)
    {
        var wanted = routine.Given;
        // The value for a property has no name; it is the last one.
        var isPut = asked.Access != VbaAccess.Get;
        var count = given.Length - (isPut ? 1 : 0);
        var last = wanted.Length - (isPut ? 1 : 0);
        var hasRest = !isPut && wanted is [.., { Rest: true }];
        var made = new object?[wanted.Length];
        var has = new bool[wanted.Length];
        var rest = new List<object?>();
        for (var i = 0; i < count; i++)
        {
            var at = asked.Names?[i] is { } name ? Array.FindIndex(wanted, 0, Math.Max(0, last), w => w.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) : i;
            if (at < 0)
            {
                throw new VbaError(448);
            }
            if (hasRest && at >= last - 1)
            {
                rest.Add(InBox(given[i]));
                continue;
            }
            if (at >= last || has[at])
            {
                throw new VbaError(450);
            }
            (made[at], has[at]) = (given[i], given[i] is not VbaMissing);
        }
        if (isPut)
        {
            (made[last], has[last]) = (given[^1], true);
        }
        for (var i = 0; i < wanted.Length; i++)
        {
            var w = wanted[i];
            if (w.Rest)
            {
                foreach (var one in rest)
                {
                    Push(one);
                }
                MakeBox(w.Slot, rest.Count + 1);
                made[i] = Pop();
                continue;
            }
            var value = made[i];
            if (!has[i])
            {
                if (!w.Optional)
                {
                    throw new VbaError(449);
                }
                value = w.Default == VbaCompiler.NoDefault ? throw Unsupported("Optional " + w.Name) : w.Default;
            }
            if (value is VbaBox box && !w.ByVal)
            {
                var isSame = box.Type == w.Slot.Type && box.IsArray == w.Slot.Bounds is not null;
                if (isSame || w.Slot is { Type: VbaType.Variant, Bounds: null })
                {
                    made[i] = box;
                    continue;
                }
                // It would have to be changed there and back again: nobody could be sure that it comes to the same.
                throw new MacroRefusedException("macro.vba.byRef", w.Name);
            }
            value = InBox(value);
            Push(isPut && i == last && asked.Access == VbaAccess.Let && value is VbaObject ? Plain(value) : value);
            MakeBox(w.Slot, 0);
            made[i] = Pop();
        }
        return made;
    }

    // ---- The end ----

    /// <summary>Somebody does not hold this any more.</summary>
    internal void Dropped(object? value)
    {
        if (value is VbaForgotten { HasEnd: true } forgotten)
        {
            // In Excel its end would come now.
            throw forgotten.Gone();
        }
        if (_program.Ends && CanHold(value) && Matters(value!))
        {
            _dropped.Add(value!);
        }
    }

    /// <summary>Whether there is anything in it, or in what it holds, whose end has to be told: most things are gone without anybody noticing.</summary>
    internal static bool Matters(object value)
    {
        const int Many = 5_000;
        if (value is VbaInstance { HasEnded: false, Of.Terminate: >= 0 })
        {
            return true;
        }
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance) { value };
        var open = new Stack<object>([value]);
        while (open.TryPop(out var next))
        {
            foreach (var inside in HeldBy(next))
            {
                WorkGuard.Tick();
                if (inside is VbaInstance { HasEnded: false, Of.Terminate: >= 0 } || seen.Count > Many)
                {
                    return true;
                }
                if (CanHold(inside) && seen.Add(inside!))
                {
                    open.Push(inside!);
                }
            }
        }
        return false;
    }

    /// <summary>A procedure is over: its variables go, one after the other.</summary>
    private void Left(Frame frame)
    {
        if (!_program.Ends)
        {
            return;
        }
        foreach (var box in frame.Slots)
        {
            Dropped(box is VbaElementBox e ? e.Array : box.Value);
        }
        Dropped(frame.Me);
        _dropped.AddRange(frame.Left ?? []);
    }

    /// <summary>What a thing, a list or an array holds, in its order.</summary>
    private static IEnumerable<object?> HeldBy(object holder) => holder switch
    {
        VbaInstance i => i.Held,
        VbaCollection c => c.Values,
        VbaRecord r => r.Fields.Select(f => f.Value),
        VbaArray a => a.Data,
        VbaRound r => [r.Of],
        VbaSequence s => [s.Of],
        VbaElementBox e => [e.Array],
        VbaBox b => [b.Value],
        VbaNews n => n.Given,
        _ => [],
    };

    private static bool CanHold(object? value) => value is VbaInstance or VbaCollection or VbaRecord or VbaRound or VbaSequence or VbaBox or VbaNews or VbaArray { MayHold: true };

    /// <summary>Everything that can still be reached, from the variables of the modules and of the procedures at work, and from what is just being worked out.</summary>
    /// <param name="sought">When all of these have been found, the rest does not matter; null to find everything.</param>
    private HashSet<object> Reached(HashSet<object>? sought)
    {
        var found = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var open = new Queue<object>();
        void Add(object? value)
        {
            WorkGuard.Tick();
            if (CanHold(value) && found.Add(value!))
            {
                sought?.Remove(value!);
                open.Enqueue(value!);
            }
        }
        for (var i = _top - 1; i >= 0; i--)
        {
            Add(_stack[i]);
        }
        for (var i = _frames.Count - 1; i >= 0 && sought is not { Count: 0 }; i--)
        {
            Add(_frames[i].Me);
            foreach (var box in _frames[i].Slots)
            {
                Add(box);
            }
        }
        foreach (var box in _shared)
        {
            Add(box);
        }
        foreach (var form in _open)
        {
            // Nobody has to hold a window that is open.
            Add(form.Window.Thing);
        }
        while (sought is not { Count: 0 } && open.TryDequeue(out var next))
        {
            foreach (var inside in HeldBy(next))
            {
                Add(inside);
            }
        }
        return found;
    }

    /// <summary>
    /// Things nobody holds any more, in the order in which their ends come: as in Excel, one is gone when the last one who holds it lets go. Those
    /// that hold each other are never gone, although nobody can reach them.
    /// </summary>
    /// <param name="first">What was let go of, in its order.</param>
    /// <param name="next">The first one whose end has to be told to it; the list only goes up to there.</param>
    private HashSet<object> Gone(IReadOnlyList<object> first, out VbaInstance? next)
    {
        next = null;
        var there = Reached(null);
        // How many hold each of the others.
        var held = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var open = new Stack<object>();
        foreach (var x in first.Concat(_instances))
        {
            if (!there.Contains(x) && held.TryAdd(x, 0))
            {
                open.Push(x);
            }
        }
        while (open.TryPop(out var x))
        {
            foreach (var inside in HeldBy(x))
            {
                WorkGuard.Tick();
                if (CanHold(inside) && !there.Contains(inside!))
                {
                    if (!held.TryGetValue(inside!, out var n))
                    {
                        open.Push(inside!);
                    }
                    held[inside!] = n + 1;
                }
            }
        }
        var gone = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var x in first.Concat(_instances))
        {
            // One after the other, and what each of them held right behind it.
            open.Push(x);
            while (open.TryPop(out var now))
            {
                if (!held.TryGetValue(now, out var n) || n > 0 || !gone.Add(now))
                {
                    continue;
                }
                if (now is VbaInstance { HasEnded: false, Of.Terminate: >= 0 } ending)
                {
                    gone.Remove(now);
                    next = ending;
                    return gone;
                }
                foreach (var inside in HeldBy(now).Reverse())
                {
                    if (CanHold(inside) && held.TryGetValue(inside!, out var m))
                    {
                        held[inside!] = m - 1;
                        open.Push(inside!);
                    }
                }
            }
        }
        return gone;
    }

    private void Forget(HashSet<object> gone)
    {
        if (gone.Count > 0)
        {
            _instances.RemoveAll(gone.Contains);
        }
    }

    /// <summary>When something was let go of: begins the procedure for the end of the first thing nobody holds any more; false when there is none.</summary>
    /// <param name="isOver">A statement is over: nothing that belongs to it waits on the stack any more.</param>
    private bool LooksForEnds(bool isOver)
    {
        for (var i = _loose.Count - 1; isOver && i >= 0; i--)
        {
            if (_loose[i].Depth >= _frames.Count)
            {
                _dropped.Add(_loose[i].What);
                _loose.RemoveAt(i);
            }
        }
        if (_dropped.Count == 0 && !_sweeps || _instances.Count == 0)
        {
            _dropped.Clear();
            _sweeps = false;
            return false;
        }
        if (!_sweeps)
        {
            // Most of the time somebody else still holds it, and that is found out soon.
            var sought = new HashSet<object>(_dropped, ReferenceEqualityComparer.Instance);
            Reached(sought);
            if (sought.Count == 0)
            {
                _dropped.Clear();
                return false;
            }
        }
        var gone = Gone(_dropped, out var next);
        Forget(gone);
        if (next is null)
        {
            _dropped.Clear();
            _sweeps = false;
            return false;
        }
        Begin(_program.Routines[next.Of.Terminate], [], next, Reason.End).Left = _dropped;
        _dropped = [];
        return true;
    }

    /// <summary>Whether somebody who wants to hear something is still there: one that nobody holds any more hears nothing.</summary>
    private bool IsThere(VbaEar ear)
    {
        if (ear.Owner is not { } owner || _frames.Any(f => f.Me == owner))
        {
            return true;
        }
        var sought = new HashSet<object>(ReferenceEqualityComparer.Instance) { owner };
        Reached(sought);
        if (sought.Count == 0)
        {
            return true;
        }
        var gone = Gone([owner], out _);
        Forget(gone);
        return !gone.Contains(owner);
    }
}
