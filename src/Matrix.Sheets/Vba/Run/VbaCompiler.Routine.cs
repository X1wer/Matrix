// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

internal sealed partial class VbaCompiler
{
    /// <summary>What is known of a value before anything runs.</summary>
    /// <param name="Type">Its type.</param>
    /// <param name="Class">For things: which, when that is certain.</param>
    /// <param name="Shape">For several values under one name: which.</param>
    /// <param name="Items">For an array: what is in its places.</param>
    private readonly record struct Known(VbaType Type, VbaClass? Class = null, VbaShape? Shape = null, VbaKind? Items = null)
    {
        public static readonly Known Nothing = new(VbaType.Variant);

        /// <summary>It has a type of its own: sums and comparisons depend on that.</summary>
        public bool IsTyped => Type is not (VbaType.Variant or VbaType.Object or VbaType.Record);
    }

    /// <summary>Makes the code of one procedure.</summary>
    private sealed class Routine(VbaCompiler of, Source source, VbaRoutineCode code)
    {
        private readonly List<VbaCode> _code = [];
        private readonly Dictionary<string, Meaning> _names = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _labels = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(int At, string Label, VbaSpot Spot)> _jumps = [];
        private readonly Stack<List<int>> _leaveFor = new();
        private readonly Stack<List<int>> _leaveDo = new();
        private readonly Stack<(int Number, Known Of)> _with = new();
        private readonly List<int> _returns = [];
        private string? _ownName;
        private VbaRoutine _read = null!;

        private void Problem(VbaSpot at, string key, params object[] args) => of.Problem(source.Module, at, key, args);

        private int Emit(VbaOp op, int a = 0, int b = 0, object? data = null)
        {
            _code.Add(new VbaCode(op, a, b, data));
            return _code.Count - 1;
        }

        private void Aim(int at) => _code[at] = _code[at] with { A = _code.Count };

        private int Hidden(VbaType type = VbaType.Variant)
        {
            code.Slots.Add(new VbaSlot(type));
            return code.Slots.Count - 1;
        }

        public void Make(VbaRoutine read)
        {
            _read = read;
            foreach (var p in read.Parameters)
            {
                Declare(p.Variable, p.Rest ? new VbaSlot(VbaType.Variant, []) : of.SlotOf(source, p.Variable, Find));
            }
            if (read.Result is { } result)
            {
                _ownName = read.Name;
                code.Result = code.Slots.Count;
                Declare(result, of.SlotOf(source, result, Find));
            }
            Collect(read.Body);
            Block(read.Body);
            Emit(VbaOp.Return);
            foreach (var (at, label, spot) in _jumps)
            {
                if (_labels.TryGetValue(label, out var to))
                {
                    _code[at] = _code[at] with { A = to };
                }
                else
                {
                    Problem(spot, "macro.vba.noLabel", label);
                }
            }
            code.Code = [.. _code];
        }

        // ---- Names ----

        private void Declare(VbaVariable v, VbaSlot slot)
        {
            if (!_names.TryAdd(v.Name, new Local(code.Slots.Count, slot)))
            {
                Problem(v.At, "macro.vba.twice", v.Name);
            }
            code.Slots.Add(slot);
        }

        /// <summary>A variable of the procedure. One that is "Static" keeps its value, so it lies with those of the module, or with those of the thing.</summary>
        private void DeclareInside(VbaVariable v, VbaSlot slot)
        {
            if (!v.IsStatic && !_read.IsStatic)
            {
                Declare(v, slot);
                return;
            }
            Meaning made;
            if (source.IsClass)
            {
                var slots = of.LayoutOf(source).Slots;
                slot = slot with { Rank = source.Head.Variables.Count + slots.Count };
                slots.Add(slot);
                made = new Field(slots.Count - 1, slot);
            }
            else
            {
                if (code == of._program.Routines[0] && !of._remembers)
                {
                    // It is there to remember something from one run to the next, and here every run begins with nothing.
                    Problem(v.At, "macro.vba.static", v.Name);
                }
                of._program.AddShared(slot, source.Module.Name + "." + code.Name + "." + v.Name);
                made = new Shared(of._program.Shared.Count - 1, slot, v.Name, v.At, source.Module.Name) { IsWritten = true };
            }
            if (!_names.TryAdd(v.Name, made))
            {
                Problem(v.At, "macro.vba.twice", v.Name);
            }
        }

        private static IEnumerable<VbaStatement> Walk(IEnumerable<VbaStatement> all)
        {
            var open = new Stack<IEnumerator<VbaStatement>>([all.GetEnumerator()]);
            while (open.Count > 0)
            {
                if (!open.Peek().MoveNext())
                {
                    open.Pop();
                    continue;
                }
                var now = open.Peek().Current;
                yield return now;
                IEnumerable<VbaStatement>? inside = now switch
                {
                    VbaIf i => i.Branches.SelectMany(b => b.Then).Concat(i.Else ?? []),
                    VbaSelect s => s.Branches.SelectMany(b => b.Then),
                    VbaFor f => f.Body,
                    VbaForEach f => f.Body,
                    VbaLoop l => l.Body,
                    VbaWith w => w.Body,
                    _ => null,
                };
                if (inside is not null)
                {
                    open.Push(inside.GetEnumerator());
                }
            }
        }

        /// <summary>Finds the variables: those that are declared, wherever that is, and those that only get a value somewhere.</summary>
        private void Collect(IReadOnlyList<VbaStatement> body)
        {
            foreach (var s in Walk(body))
            {
                switch (s)
                {
                    case VbaDim d:
                        foreach (var v in d.Variables)
                        {
                            DeclareInside(v, of.SlotOf(source, v, Find));
                        }
                        break;
                    case VbaConstant c:
                        foreach (var (v, value) in c.Items)
                        {
                            Meaning made;
                            try
                            {
                                made = new Constant(of.Convert(of.Worked(value, Find), v));
                            }
                            catch (Exception e) when (e is VbaError or VbaSyntaxException)
                            {
                                Problem(v.At, "macro.vba.unsupported", "Const " + v.Name);
                                made = new Constant(null);
                            }
                            if (!_names.TryAdd(v.Name, made))
                            {
                                Problem(v.At, "macro.vba.twice", v.Name);
                            }
                        }
                        break;
                }
            }
            if (source.Head.IsExplicit)
            {
                // "ReDim x(5)" is a declaration as well.
                foreach (var (target, v) in Walk(body).OfType<VbaReDim>().SelectMany(r => r.Items))
                {
                    Implied(target, []);
                }
                return;
            }
            foreach (var s in Walk(body))
            {
                switch (s)
                {
                    case VbaLet l:
                        Implied(l.Target, null);
                        break;
                    case VbaFor f:
                        Implied(f.Counter, null);
                        break;
                    case VbaForEach f:
                        Implied(f.Item, null);
                        break;
                    case VbaReDim r:
                        foreach (var (target, _) in r.Items)
                        {
                            Implied(target, []);
                        }
                        break;
                    case VbaDo { Call: VbaApply { Of: VbaName { Name: var name }, Args: var args } } when Find(name) is Own:
                        // It may get its value from the procedure.
                        foreach (var a in args)
                        {
                            Implied(a.Value, null);
                        }
                        break;
                }
            }

            void Implied(VbaExpr? target, (int, int)[]? bounds)
            {
                if (target is VbaName { Name: var name, At: var at } && Find(name) is null)
                {
                    DeclareInside(new VbaVariable(at, name, VbaType.Variant, null, null), new VbaSlot(VbaType.Variant, bounds));
                }
            }
        }

        /// <summary>What a name means here; null when nobody knows it.</summary>
        private Meaning? Find(string name)
        {
            if (_names.TryGetValue(name, out var local))
            {
                return local;
            }
            if (of.InModules(source, name) is { } shared)
            {
                return shared;
            }
            if (VbaConstants.TryGet(name, out var constant))
            {
                return new Constant(constant);
            }
            if (VbaClasses.Global.Find(name) is { } known || VbaClasses.Library.Find(name) is { } function && (known = function) is not null)
            {
                return new BuiltIn(known);
            }
            // In the module of a sheet, or of the workbook, what nobody else has is something of its own: "Unprotect", "Shapes".
            return source.Module is not { Kind: VbaModuleKind.Document } document || (document.IsOfBook ? VbaClasses.Workbook : VbaClasses.Worksheet).Find(name) is not { } own ? null : new BuiltIn(own);
        }

        /// <summary>What belongs to the window the module is of, with "Me" before it.</summary>
        private static VbaDot OfMe(VbaName n) => new(n.At, new VbaName(n.At, "Me"), n.Name);

        private Meaning FindOrRefuse(VbaSpot at, string name)
        {
            var found = Find(name) ?? Missing(name, false);
            if (found is Refused r)
            {
                Problem(at, r.Key, r.What);
            }
            return found;
        }

        // ---- Values ----

        private static readonly Known Text = new(VbaType.String), YesNo = new(VbaType.Boolean);

        /// <summary>Code that leaves the value of an expression on the stack.</summary>
        private Known Value(VbaExpr x)
        {
            var known = Raw(x);
            if ((known.Shape ?? known.Items?.Shape) is { } shape)
            {
                // Several values under one name go only where the same several are expected.
                Problem(x.At, "macro.vba.unsupported", shape.Name);
            }
            return known;
        }

        /// <summary>The same, where several values under one name can come as well.</summary>
        private Known Raw(VbaExpr x)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            switch (x)
            {
                case VbaLiteral l:
                    Emit(VbaOp.Constant, data: l.Value);
                    return OfConstant(l.Value);
                case VbaParen p:
                    var inner = Value(p.Of);
                    if (inner.Type is VbaType.Variant or VbaType.Object)
                    {
                        Emit(VbaOp.Plain);
                    }
                    return inner.IsTyped ? inner : Known.Nothing;
                case VbaName n:
                    return Name(n);
                case VbaDot d:
                    return Dot(d, null, x.At);
                case VbaApply a:
                    return Apply(a);
                case VbaUnary u:
                    var operand = Value(u.Of);
                    Emit(u.IsNot ? VbaOp.Not : VbaOp.Negate, operand.IsTyped ? 1 : 0);
                    return operand;
                case VbaBinary b:
                    return Binary(b);
                case VbaNew n when of.Named(source, n.Name, n.At) is { Class: VbaUserClass made }:
                    of.Creates(made);
                    Emit(VbaOp.New, data: made);
                    return new Known(VbaType.Object, made);
                case VbaNew n when VbaClasses.Find(n.Name) == VbaClasses.Collection:
                    Emit(VbaOp.New, data: VbaClasses.Collection);
                    return new Known(VbaType.Object, VbaClasses.Collection);
                case VbaNew n:
                    var missing = Missing(n.Name[(n.Name.LastIndexOf('.') + 1)..], false);
                    Problem(n.At, missing.Key == "macro.vba.outside" || VbaWords.Classes.ContainsKey(n.Name[(n.Name.LastIndexOf('.') + 1)..]) ? "macro.vba.outside" : "macro.vba.unsupported", "New " + n.Name);
                    return Known.Nothing;
                case VbaTypeTest t:
                    Value(t.Of);
                    var tested = of.Named(source, t.Name, t.At)?.Class;
                    if (tested is null && of._anyWindow && VbaClasses.IsOfExcelToo(t.Name))
                    {
                        // Without "MSForms." it is another thing with the same name in Excel, and the answer there is always no: nobody means that.
                        Problem(t.At, "macro.vba.unsupported", "TypeOf … Is " + t.Name);
                    }
                    Emit(VbaOp.TypeTest, data: (object?)tested ?? t.Name);
                    return YesNo;
                case VbaBracket b:
                    if (!A1.TryRange(b.Text.Replace("$", "", StringComparison.Ordinal), out _) && of.Book.FindName(b.Text, null) is null)
                    {
                        Problem(b.At, "macro.vba.unsupported", "[" + (b.Text.Length > 60 ? b.Text[..60] + "…" : b.Text) + "]");
                    }
                    Emit(VbaOp.Bracket, data: b.Text);
                    return new Known(VbaType.Object, VbaClasses.Range);
                default:
                    Problem(x.At, "macro.vba.syntax", "");
                    return Known.Nothing;
            }
        }

        private static Known OfConstant(object? value) => value switch
        {
            string => Text,
            bool => YesNo,
            short => new(VbaType.Integer),
            int => new(VbaType.Long),
            long => new(VbaType.LongLong),
            float => new(VbaType.Single),
            double => new(VbaType.Double),
            VbaCurrency => new(VbaType.Currency),
            VbaDate => new(VbaType.Date),
            VbaObject => new(VbaType.Object),
            _ => Known.Nothing,
        };

        // "As Control" says nothing about which kind it is.
        private static Known OfKind(VbaKind kind) => new(kind.Type, kind.Class == VbaClasses.Control ? null : kind.Class, kind.Shape);

        private static Known OfSlot(VbaSlot slot) => slot.Bounds is not null ? new Known(VbaType.Variant, Items: slot.Kind) : OfKind(slot.Kind);

        private static Known OfMember(VbaMember m) => new(m.Type, m.Gives is { } name ? VbaClasses.Find(name) : null);

        private Known Binary(VbaBinary b)
        {
            // Long chains lean to the left: they are gone down in a loop, not one inside of the other.
            var chain = new Stack<VbaBinary>();
            VbaExpr first = b;
            while (first is VbaBinary next)
            {
                chain.Push(next);
                first = next.Left;
            }
            var left = Value(first);
            while (chain.TryPop(out var now))
            {
                var right = Value(now.Right);
                var both = left.IsTyped && right.IsTyped;
                switch (now.Op)
                {
                    case VbaOperator.Is:
                        Emit(VbaOp.Is);
                        left = YesNo;
                        break;
                    case VbaOperator.Like:
                        Emit(VbaOp.Like);
                        left = both ? YesNo : Known.Nothing;
                        break;
                    case VbaOperator.And or VbaOperator.Or or VbaOperator.Xor or VbaOperator.Eqv or VbaOperator.Imp:
                        Emit(VbaOp.Logic, data: now.Op);
                        left = left.Type == VbaType.Boolean && right.Type == VbaType.Boolean ? YesNo : both ? new Known(VbaType.Long) : Known.Nothing;
                        break;
                    case VbaOperator.Eq or VbaOperator.Ne or VbaOperator.Lt or VbaOperator.Le or VbaOperator.Gt or VbaOperator.Ge:
                        Emit(VbaOp.Compare, left.IsTyped ? 1 : 0, right.IsTyped ? 1 : 0, now.Op);
                        left = both ? YesNo : Known.Nothing;
                        break;
                    default:
                        Emit(VbaOp.Calculate, both ? 1 : 0, 0, now.Op);
                        left = now.Op == VbaOperator.Concat ? both ? Text : Known.Nothing : !both ? Known.Nothing : now.Op is VbaOperator.Div or VbaOperator.Pow ? new Known(VbaType.Double) : new Known(left.Type > right.Type ? left.Type : right.Type);
                        break;
                }
            }
            return left;
        }

        private bool Reads(Meaning m, VbaSpot at)
        {
            if (m is Shared s)
            {
                s.ReadAt ??= (source.Module.Name, at);
            }
            return m is Local or Shared or Field;
        }

        /// <summary>Where a variable is: in the procedure (0), in a module (1), or in the thing the procedure works for (2).</summary>
        private static (int Number, int Where, VbaSlot Slot)? Variable(Meaning? m) => m switch
        {
            Local l => (l.Number, 0, l.Slot),
            Shared s => (s.Number, 1, s.Slot),
            Field f => (f.Number, 2, f.Slot),
            _ => null,
        };

        // ---- Places ----

        /// <summary>What a place holds, when an expression is one: a variable, a place in an array, one of several values under a name. Null for everything that is worked out.</summary>
        private VbaSlot? PlaceOf(VbaExpr? x)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            switch (x)
            {
                case VbaName n:
                    return Same(n.Name, "Me") ? null : Variable(Find(n.Name))?.Slot;
                case VbaDot d when Qualified(d) is { } known:
                    return Variable(known)?.Slot;
                case VbaDot d:
                    var shape = d.Of is null ? _with.Count > 0 ? _with.Peek().Of.Shape : null : PlaceOf(d.Of) is { Bounds: null } from ? from.Kind.Shape : null;
                    return shape?.IndexOf(d.Name) is >= 0 and var field ? shape.Slots[field] : null;
                case VbaApply { Args.Count: > 0 } a when !(a.Of is VbaName own && CallsItself(own)) && a.Args.All(v => v is { Name: null, Value: not null }) && PlaceOf(a.Of) is { Bounds: not null } list:
                    return new VbaSlot(list.Kind);
                default:
                    return null;
            }
        }

        /// <summary>Inside of a function its name with parentheses calls it again.</summary>
        private bool CallsItself(VbaName n) => Same(n.Name, _ownName ?? "") && of.OfModule(source, n.Name, own: true) is Own && code.Slots[code.Result].Bounds is null;

        /// <summary>Code that leaves the place itself on the stack; only for what <see cref="PlaceOf"/> knows.</summary>
        private void Box(VbaExpr x)
        {
            switch (x)
            {
                case VbaName or VbaDot when (x is VbaName n ? Find(n.Name) : Qualified((VbaDot)x)) is { } m && Variable(m) is { } v:
                    Reads(m, x.At);
                    Emit(VbaOp.LoadBox, v.Number, v.Where);
                    break;
                case VbaDot d:
                    if (Owner(d) is { Shape: { } shape })
                    {
                        Emit(VbaOp.FieldBox, shape.IndexOf(d.Name));
                    }
                    break;
                case VbaApply a:
                    Raw(a.Of);
                    Given(a.Args);
                    Emit(VbaOp.ElementBox, a.Args.Count);
                    break;
            }
        }

        /// <summary>Something is put into a place: the variable it is in gets a value by that.</summary>
        private void Writes(VbaExpr? x)
        {
            while (true)
            {
                switch (x)
                {
                    case VbaApply a:
                        x = a.Of;
                        continue;
                    case VbaDot { Of: not null } d when Qualified(d) is not { } known:
                        x = d.Of;
                        continue;
                    case VbaDot or VbaName when (x is VbaName n ? Find(n.Name) : Qualified((VbaDot)x)) is Shared s:
                        s.IsWritten = true;
                        return;
                    default:
                        return;
                }
            }
        }

        /// <summary>Whether a procedure puts something into what it was given; for places it does not really get, but only what is in them.</summary>
        private bool ChangesIt(VbaRoutine read, string name) => of._reading.ChangedIn(read, WhatChanges).Contains(name);

        /// <summary>Everything a procedure puts something into, or gives to somebody who may: gone through once, however often the procedure is called.</summary>
        private static HashSet<string> WhatChanges(VbaRoutine read)
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            static string? Root(VbaExpr? x)
            {
                while (x is VbaApply or VbaDot)
                {
                    x = x is VbaApply a ? a.Of : ((VbaDot)x).Of;
                }
                return (x as VbaName)?.Name;
            }
            void Is(VbaExpr? x)
            {
                if (Root(x) is { } root)
                {
                    found.Add(root);
                }
            }
            void Given(VbaExpr? x)
            {
                // A long sum in a long sum in a long sum: too deep is a reason to refuse the macro, not to end the program.
                System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
                switch (x)
                {
                    case VbaApply a:
                        foreach (var v in a.Args)
                        {
                            Is(v.Value);
                            Given(v.Value);
                        }
                        Given(a.Of);
                        break;
                    case VbaDot d:
                        Given(d.Of);
                        break;
                    case VbaBinary b:
                        Given(b.Left);
                        Given(b.Right);
                        break;
                    case VbaUnary u:
                        Given(u.Of);
                        break;
                    case VbaParen p:
                        Given(p.Of);
                        break;
                }
            }
            foreach (var s in Walk(read.Body))
            {
                switch (s)
                {
                    case VbaLet l:
                        Is(l.Target);
                        Given(l.Value);
                        Given(l.Target);
                        break;
                    case VbaAlign l:
                        Is(l.Target);
                        break;
                    case VbaFor f:
                        Is(f.Counter);
                        break;
                    case VbaForEach f:
                        Is(f.Item);
                        break;
                    case VbaReDim r:
                        r.Items.ToList().ForEach(i => Is(i.Target));
                        break;
                    case VbaErase e:
                        e.Items.ToList().ForEach(Is);
                        break;
                    case VbaDo d:
                        Given(d.Call);
                        break;
                    case VbaTell t:
                        t.Args.ToList().ForEach(a => Is(a.Value));
                        break;
                    case VbaIf i:
                        i.Branches.ToList().ForEach(b => Given(b.Condition));
                        break;
                }
            }
            return found;
        }

        private Known Name(VbaName n)
        {
            if (Same(n.Name, "Me"))
            {
                return Me(n.At);
            }
            var found = FindOrRefuse(n.At, n.Name);
            switch (found)
            {
                case Local or Shared or Field:
                    Reads(found, n.At);
                    var (number, where, slot) = Variable(found)!.Value;
                    Emit(VbaOp.Load, number, where);
                    return OfSlot(slot);
                case Constant c:
                    Emit(VbaOp.Constant, data: c.Value);
                    return OfConstant(c.Value);
                case Own own:
                    return CallOwn(own, [], n.At, true);
                case SheetModule s:
                    return Sheet(s.Name, n.At);
                case BuiltIn b:
                    return CallBuiltIn(b.Member, [], n.At);
                case OnWindow:
                    return Dot(OfMe(n), null, n.At);
                case ModuleName:
                    Problem(n.At, "macro.vba.syntax", n.Name);
                    break;
            }
            return Known.Nothing;
        }

        private Known Sheet(string module, VbaSpot at)
        {
            if (module.Length == 0)
            {
                return CallBuiltIn(VbaClasses.Global.Find("ThisWorkbook")!, [], default);
            }
            if (VbaRunner.SheetNamed(of.Book, module) is null)
            {
                // A copy of a sheet does not have the name of the module any more.
                Problem(at, "macro.vba.noSheet", module);
            }
            Emit(VbaOp.Sheet, data: module);
            return new Known(VbaType.Object, VbaClasses.Worksheet);
        }

        private Known Me(VbaSpot at)
        {
            if (source.IsClass)
            {
                Emit(VbaOp.Me);
                return new Known(VbaType.Object, of.LayoutOf(source));
            }
            if (source.Module.Kind != VbaModuleKind.Document)
            {
                Problem(at, "macro.vba.syntax", "Me");
                return Known.Nothing;
            }
            return Sheet(source.Module.IsOfBook ? "" : source.Module.Name, at);
        }

        private static string?[]? NamesOf(IReadOnlyList<VbaArg> args) => args.Any(a => a.Name is not null) ? [.. args.Select(a => a.Name)] : null;

        private void Given(IReadOnlyList<VbaArg> args)
        {
            foreach (var a in args)
            {
                if (a.Value is { } value)
                {
                    Value(value);
                }
                else
                {
                    Emit(VbaOp.Constant, data: VbaMissing.Value);
                }
            }
        }

        /// <summary>Whether something can be given these values at all.</summary>
        private void Fits(VbaMember m, IReadOnlyList<VbaArg> args, VbaSpot at)
        {
            if (m.IsOpen)
            {
                if (args.Count < m.Least || args.Any(a => a.Name is not null))
                {
                    Problem(at, "macro.vba.arguments", m.Name);
                }
                return;
            }
            var given = new HashSet<int>();
            for (var i = 0; i < args.Count; i++)
            {
                var number = args[i].Name is { } name ? m.IndexOf(name) : i;
                if (number < 0)
                {
                    Problem(at, "macro.vba.unsupported", m.Name + " " + args[i].Name + ":=");
                    return;
                }
                if (number >= m.Parameters.Length || args[i].Value is not null && !given.Add(number))
                {
                    Problem(at, "macro.vba.arguments", m.Name);
                    return;
                }
            }
            if (Enumerable.Range(0, m.Least).Any(i => !given.Contains(i)))
            {
                Problem(at, "macro.vba.arguments", m.Name);
            }
        }

        private static readonly HashSet<string> AskSize = new(["LBound", "UBound", "IsArray"], StringComparer.OrdinalIgnoreCase);

        // Without a sheet before them they mean the one the module belongs to.
        private static readonly HashSet<string> OfSheet = new(["Range", "Cells", "Rows", "Columns", "UsedRange"], StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> OfBook = new(["Worksheets", "Sheets", "ActiveSheet", "Names"], StringComparer.OrdinalIgnoreCase);

        private static int SizeOf(VbaType type) => type switch
        {
            VbaType.Byte => 1,
            VbaType.Integer or VbaType.Boolean => 2,
            VbaType.Long or VbaType.Single => 4,
            VbaType.LongLong or VbaType.Double or VbaType.Currency or VbaType.Date => 8,
            _ => 0,
        };

        private Known CallBuiltIn(VbaMember m, IReadOnlyList<VbaArg> args, VbaSpot at)
        {
            if (code.SheetModule is { } own && (OfSheet.Contains(m.Name) || VbaClasses.Worksheet.Find(m.Name) == m))
            {
                Sheet(own, at);
                return MemberOf(new Known(VbaType.Object, VbaClasses.Worksheet), m.Name, args, at);
            }
            if (source.Module is { Kind: VbaModuleKind.Document, IsOfBook: true } && (OfBook.Contains(m.Name) || VbaClasses.Workbook.Find(m.Name) == m))
            {
                // The sheets of this workbook, whichever one is in front.
                Sheet("", at);
                return MemberOf(new Known(VbaType.Object, VbaClasses.Workbook), m.Name, args, at);
            }
            if (m.Get is null)
            {
                Problem(at, "macro.vba.unsupported", m.Name);
                return Known.Nothing;
            }
            if (m.Parameters.Length == 0 && args.Count > 0)
            {
                // Cells(1, 2): of all cells that one.
                Emit(VbaOp.Function, data: m);
                return Item(OfMember(m), args, at);
            }
            Fits(m, args, at);
            if (m == VbaClasses.LoadPicture && args is not ([] or [{ Value: VbaLiteral { Value: "" } }]))
            {
                // Only "no picture" can be loaded; everything else would be a file.
                Problem(at, "macro.vba.outside", m.Name);
            }
            if (Same(m.Name, "Len") && args is [{ Name: null, Value: { } number }] && PlaceOf(number) is { Bounds: null } held && SizeOf(held.Type) is > 0 and var size)
            {
                // Of a number it is not how many letters it has, but how much room it takes.
                Raw(number);
                Emit(VbaOp.Pop);
                Emit(VbaOp.Constant, data: size);
                return new Known(VbaType.Long);
            }
            if (AskSize.Contains(m.Name) && args is [{ Value: { } list }, ..])
            {
                // How large an array is can be asked of every one.
                Raw(list);
                Given([.. args.Skip(1)]);
            }
            else
            {
                Given(args);
            }
            Emit(VbaOp.Function, args.Count, 0, m);
            if (NamesOf(args) is { } names)
            {
                Emit(VbaOp.Constant, data: names);
                (_code[^1], _code[^2]) = (_code[^2] with { B = 1 }, _code[^1]);
            }
            return OfMember(m);
        }

        /// <summary>Something in parentheses after a value that is already there.</summary>
        private Known Item(Known k, IReadOnlyList<VbaArg> args, VbaSpot at)
        {
            if (k.Items is { } items)
            {
                Given(args);
                Emit(VbaOp.Apply, args.Count, 0, NamesOf(args));
                return args.Count == 0 ? k : OfKind(items);
            }
            if (k.Class is VbaUserClass own)
            {
                if (own.DefaultMember is { } standing)
                {
                    return MemberOf(k, standing, args, at);
                }
                if (own.Window is null)
                {
                    Problem(at, "macro.vba.unsupported", own.Name + "(…)");
                    return Known.Nothing;
                }
            }
            if (k.Class is null && k.Type is VbaType.Variant or VbaType.Object && of._anyDefault)
            {
                return Loose("", args, VbaAccess.Get);
            }
            if (k.Class is { } c)
            {
                if (c.Item is not { } item)
                {
                    Problem(at, "macro.vba.unsupported", c.Name + "(…)");
                    return Known.Nothing;
                }
                Fits(item, args, at);
                Given(args);
                Emit(VbaOp.Apply, args.Count, 0, NamesOf(args));
                return OfMember(item);
            }
            Given(args);
            Emit(VbaOp.Apply, args.Count, 0, NamesOf(args));
            return Known.Nothing;
        }

        private Known Apply(VbaApply a)
        {
            switch (a.Of)
            {
                case VbaName n:
                    if (Same(n.Name, "Me"))
                    {
                        return Item(Me(n.At), a.Args, a.At);
                    }
                    if (CallsItself(n) && of.OfModule(source, n.Name, own: true) is Own again)
                    {
                        return CallOwn(again, a.Args, a.At, true);
                    }
                    var found = FindOrRefuse(n.At, n.Name);
                    switch (found)
                    {
                        case Local or Shared or Field:
                            Reads(found, n.At);
                            var (number, where, slot) = Variable(found)!.Value;
                            Emit(VbaOp.Load, number, where);
                            return Item(OfSlot(slot), a.Args, a.At);
                        case Own own:
                            return CallOwn(own, a.Args, a.At, true);
                        case BuiltIn b:
                            return CallBuiltIn(b.Member, a.Args, a.At);
                        case OnWindow when a.Args.Count > 0 && VbaClasses.Library.Find(n.Name) is { } function:
                            // Left(x, 1) in the module of a window is not where the window stands.
                            return CallBuiltIn(function, a.Args, a.At);
                        case OnWindow:
                            return Dot(OfMe(n), a.Args, a.At);
                        case not Refused:
                            Problem(a.At, "macro.vba.syntax", n.Name);
                            break;
                    }
                    return Known.Nothing;
                case VbaDot d:
                    return Dot(d, a.Args, a.At);
                default:
                    return Item(Raw(a.Of), a.Args, a.At);
            }
        }

        /// <summary>Something a module is asked for by its name: Module1.Macro1.</summary>
        private Meaning? Qualified(VbaDot d)
        {
            if (d.Of is VbaDot { Of: VbaName { Name: "VBA" or "Excel" or "vba" or "excel" }, Name: var inner } && Find(inner) is null)
            {
                return VbaConstants.TryGet(d.Name, out var there) ? new Constant(there) : null;
            }
            if (d.Of is not VbaName n)
            {
                return null;
            }
            var found = Find(n.Name);
            if (found is ModuleName or SheetModule && of._sources.TryGetValue(n.Name, out var module))
            {
                return of.OfModule(module, d.Name, own: module == source) is { } inside && (inside is Own || found is ModuleName) ? inside : found is ModuleName ? new Refused("macro.vba.unknown", n.Name + "." + d.Name) : null;
            }
            if (found is null && Same(n.Name, "VBA") && Same(d.Name, "Array"))
            {
                return new BuiltIn(VbaClasses.PlainArray);
            }
            if (found is null && (Same(n.Name, "VBA") || Same(n.Name, "Excel")))
            {
                return VbaConstants.TryGet(d.Name, out var value) ? new Constant(value) : (Same(n.Name, "VBA") ? VbaClasses.Library : VbaClasses.Global).Find(d.Name) is { } m ? new BuiltIn(m) : Missing(d.Name, false);
            }
            if (found is null)
            {
                // XlDirection.xlUp: the name of a list before one of its constants.
                return of._enums.Contains(n.Name) && of.InModules(source, d.Name) is Constant own ? own : (n.Name.StartsWith("Xl", StringComparison.OrdinalIgnoreCase) || n.Name.StartsWith("Vb", StringComparison.OrdinalIgnoreCase)) && VbaConstants.TryGet(d.Name, out var known) ? new Constant(known) : null;
            }
            return null;
        }

        private Known Dot(VbaDot d, IReadOnlyList<VbaArg>? args, VbaSpot at)
        {
            switch (Qualified(d))
            {
                case Refused r:
                    Problem(d.At, r.Key, r.What);
                    return Known.Nothing;
                case Own own:
                    return CallOwn(own, args ?? [], at, true);
                case Constant c:
                    Emit(VbaOp.Constant, data: c.Value);
                    return OfConstant(c.Value);
                case BuiltIn b:
                    return CallBuiltIn(b.Member, args ?? [], at);
                case Shared s:
                    Reads(s, d.At);
                    Emit(VbaOp.Load, s.Number, 1);
                    return args is null ? OfSlot(s.Slot) : Item(OfSlot(s.Slot), args, at);
            }
            return Owner(d) is { } k ? MemberOf(k, d.Name, args ?? [], d.At) : Known.Nothing;
        }

        /// <summary>The thing before the dot.</summary>
        private Known? Owner(VbaDot d)
        {
            if (d.Of is not null)
            {
                return Raw(d.Of);
            }
            if (_with.Count == 0)
            {
                Problem(d.At, "macro.vba.syntax", "." + d.Name);
                return null;
            }
            Emit(VbaOp.Load, _with.Peek().Number);
            return _with.Peek().Of;
        }

        /// <summary>The member, when it is known what it belongs to; a problem when it cannot be there.</summary>
        private VbaMember? Member(Known k, string name, VbaSpot at)
        {
            if (k.IsTyped)
            {
                // Numbers and texts have none.
                Problem(at, "macro.vba.syntax", "." + name);
                return null;
            }
            if (k.Class is { } c)
            {
                if (c.Find(name) is { } member)
                {
                    return member;
                }
                var missing = Missing(name, true);
                Problem(at, missing.Key, c.Name + "." + name);
            }
            else if (!VbaClasses.AnyHas(name, of._anyWindow))
            {
                var missing = Missing(name, true);
                Problem(at, missing.Key, name);
            }
            return null;
        }

        private Known MemberOf(Known k, string name, IReadOnlyList<VbaArg> args, VbaSpot at, bool wantsResult = true)
        {
            if (k.Shape is { } shape)
            {
                if (shape.IndexOf(name) is not (>= 0 and var field))
                {
                    Problem(at, "macro.vba.unknown", shape.Name + "." + name);
                    return Known.Nothing;
                }
                Emit(VbaOp.Field, field);
                return args.Count == 0 ? OfSlot(shape.Slots[field]) : Item(OfSlot(shape.Slots[field]), args, at);
            }
            if (k.Class is VbaUserClass own && of.IsWritten(own, name))
            {
                return AskFor(own, name, args, at, wantsResult);
            }
            if (k.Class is null && !k.IsTyped && k.Items is null && of._members.Contains(name))
            {
                return Loose(name, args, VbaAccess.Get);
            }
            var member = Member(k, name, at);
            if (member is { Get: null })
            {
                Problem(at, "macro.vba.unsupported", name);
                return Known.Nothing;
            }
            if (member is { Parameters.Length: 0 } && args.Count > 0)
            {
                Emit(VbaOp.Member, 0, 0, name);
                return Item(OfMember(member), args, at);
            }
            if (member is not null)
            {
                Fits(member, args, at);
            }
            Given(args);
            WithNames(VbaOp.Member, args, name);
            return member is null ? Known.Nothing : OfMember(member);
        }

        /// <summary>A call by name; when its values have names, those come first.</summary>
        private void WithNames(VbaOp op, IReadOnlyList<VbaArg> args, string name)
        {
            if (NamesOf(args) is { } names)
            {
                Emit(VbaOp.Constant, data: names);
                Emit(op, args.Count, 1, name);
            }
            else
            {
                Emit(op, args.Count, 0, name);
            }
        }

        // ---- Calls of own procedures ----

        private Known CallOwn(Own own, IReadOnlyList<VbaArg> args, VbaSpot at, bool wantsResult)
        {
            if (Part(own.Source, own.Procedure, VbaAccess.Get) is not { } procedure || wantsResult && procedure.Kind == VbaProcedureKind.Sub)
            {
                Problem(at, "macro.vba.noResult", own.Procedure.Name);
                return Known.Nothing;
            }
            if (of.NumberOf(own.Source, procedure, at, source.Module) is not { } number || of._read[number] is not { } read)
            {
                return Known.Nothing;
            }
            // Items(2), when "Items" itself takes nothing: of what it gives, that one.
            var isOfResult = procedure.Access == VbaAccess.Get && read.Parameters.Count == 0 && args.Count > 0;
            if (!Hand(number, isOfResult ? [] : args, at, own.Procedure.Name))
            {
                return Known.Nothing;
            }
            Emit(VbaOp.Call, number, read.Parameters.Count);
            var result = ResultOf(own.Source, read);
            return isOfResult ? Item(result, args, at) : result;
        }

        private Known ResultOf(Source from, VbaRoutine read) => read.Result is { } result ? OfSlot(new VbaSlot(of.KindOf(from, result), result.Bounds is null ? null : [])) : Known.Nothing;

        /// <summary>Of the procedures of a property the one that does this; everything else is there only once.</summary>
        private VbaProcedure? Part(Source from, VbaProcedure procedure, VbaAccess access) => procedure.Kind != VbaProcedureKind.Property ? access == VbaAccess.Get ? procedure : null : from.Procedures[procedure.Name].FirstOrDefault(p => p.Access == access && (from == source || !p.IsPrivate));

        /// <summary>Puts a value into a property of a module, or of the class it is asked for in.</summary>
        private void PutOwn(Own own, IReadOnlyList<VbaArg> args, Func<Known> value, bool isSet, VbaExpr target)
        {
            if (Part(own.Source, own.Procedure, isSet ? VbaAccess.Set : VbaAccess.Let) is not { } procedure)
            {
                if (isSet || Part(own.Source, own.Procedure, VbaAccess.Get) is null)
                {
                    Problem(target.At, "macro.vba.unsupported", own.Procedure.Name + " =");
                    return;
                }
                // It gives a thing whose own value is meant.
                Standing(CallOwn(own, args, target.At, true), value, target.At);
                return;
            }
            if (of.NumberOf(own.Source, procedure, target.At, source.Module) is { } number && Hand(number, args, target.At, own.Procedure.Name, value, isSet))
            {
                Emit(VbaOp.Call, number, of._program.Routines[number].Given.Length);
                Emit(VbaOp.Pop);
            }
        }

        /// <summary>Everything a procedure is given, one after the other. For a property that takes something, the value comes last.</summary>
        private bool Hand(int number, IReadOnlyList<VbaArg> args, VbaSpot at, string name, Func<Known>? value = null, bool isSet = false) => Hand(of._program.Routines[number].Given, of._read[number], args, at, name, value, isSet);

        private bool Hand(VbaGiven[] wanted, VbaRoutine? read, IReadOnlyList<VbaArg> args, VbaSpot at, string name, Func<Known>? value, bool isSet)
        {
            var count = wanted.Length - (value is null ? 0 : 1);
            var given = new VbaExpr?[count];
            var rest = new List<VbaExpr>();
            var hasRest = value is null && wanted is [.., { Rest: true }];
            for (var i = 0; i < args.Count; i++)
            {
                var place = args[i].Name is { } called ? Array.FindIndex(wanted, 0, count, p => Same(p.Name, called)) : i;
                if (hasRest && place >= count - 1 && args[i].Value is { } more)
                {
                    rest.Add(more);
                }
                else if (place < 0 || place >= given.Length || given[place] is not null)
                {
                    Problem(at, "macro.vba.arguments", name);
                    return false;
                }
                else
                {
                    given[place] = args[i].Value;
                }
            }
            for (var i = 0; i < count; i++)
            {
                var p = wanted[i];
                if (p.Rest)
                {
                    if (rest.Exists(x => PlaceOf(x) is not null) && read is not null && ChangesIt(read, p.Name))
                    {
                        // In Excel these are the variables themselves; here they are copies.
                        Problem(at, "macro.vba.byRef", p.Name);
                    }
                    foreach (var x in rest)
                    {
                        Value(x);
                    }
                    Emit(VbaOp.MakeBox, 0, rest.Count + 1, p.Slot);
                }
                else if (given[i] is { } x)
                {
                    Pass(x, p, read);
                }
                else if (!p.Optional)
                {
                    Problem(at, "macro.vba.arguments", name);
                    return false;
                }
                else
                {
                    if (p.Default == NoDefault)
                    {
                        Problem(at, "macro.vba.unsupported", "Optional " + p.Name);
                    }
                    Emit(VbaOp.Constant, data: p.Default);
                    Emit(VbaOp.MakeBox, 0, 0, p.Slot);
                }
            }
            if (value is not null)
            {
                var last = wanted[^1];
                var known = value();
                Shaped(known, last.Slot, at);
                if (!isSet && known.Shape is null && last.Slot.Bounds is null)
                {
                    Emit(VbaOp.Plain);
                }
                Emit(VbaOp.MakeBox, 0, 0, last.Slot);
            }
            return true;
        }

        private void Pass(VbaExpr x, VbaGiven p, VbaRoutine? read)
        {
            var (slot, kind) = (p.Slot, p.Slot.Kind);
            if (!p.ByVal && PlaceOf(x) is { } from)
            {
                var isSame = kind.Type == from.Type && kind.Shape == from.Kind.Shape && kind.Length == from.Kind.Length;
                if (from.Bounds is not null && (slot.Bounds is not null || from.Kind.Shape is null) && from.Kind.Shape == kind.Shape || from.Bounds is null && slot.Bounds is null && (isSame || kind.Type == VbaType.Variant && from.Type != VbaType.Record && from.Kind.Length == 0))
                {
                    Writes(x);
                    Box(x);
                    return;
                }
                if (from.Type == VbaType.Record || kind.Type == VbaType.Record || x is not VbaApply && !(from.Kind.Length > 0 && kind.Type is VbaType.String or VbaType.Variant) || read is null || ChangesIt(read, p.Name))
                {
                    // Excel does not take it, either: what the procedure puts into it would have nowhere to go.
                    Problem(x.At, "macro.vba.byRef", (x as VbaName)?.Name ?? (x as VbaDot)?.Name ?? "(…)");
                }
            }
            else if (!p.ByVal && x is VbaApply { Args.Count: > 0 } apply && PlaceOf(apply.Of) is { Type: VbaType.Variant } && apply.Args.All(a => a is { Name: null, Value: not null }) && slot.Bounds is null)
            {
                // Whether there is an array in it only turns out when it runs.
                Raw(apply.Of);
                Given(apply.Args);
                Emit(VbaOp.ElementBox, apply.Args.Count, 0, slot);
                return;
            }
            else if (!p.ByVal && x is VbaDot { Of: not null } dot && read is not null && Qualified(dot) is null && StaticOf(dot.Of) is VbaUserClass own && of._classes[own].VariablesByName[dot.Name].Any(v => v.IsPublic) && ChangesIt(read, p.Name))
            {
                // A variable of a thing is asked for like any other member: the procedure would change a copy.
                Problem(x.At, "macro.vba.byRef", dot.Name);
            }
            Shaped(Raw(x), slot, x.At);
            Emit(VbaOp.MakeBox, 0, 0, slot);
        }

        /// <summary>Of which class of the macros something is, without making any code.</summary>
        private VbaClass? StaticOf(VbaExpr x) => x is VbaName n && Same(n.Name, "Me") ? source.IsClass ? of.LayoutOf(source) : null : PlaceOf(x) is { Bounds: null } slot ? slot.Kind.Class : null;

        // ---- Things of the macros' own classes ----

        /// <summary>A member of a thing whose class is known; the thing is on the stack already.</summary>
        private Known AskFor(VbaUserClass c, string name, IReadOnlyList<VbaArg> args, VbaSpot at, bool wantsResult)
        {
            var from = of._classes[c];
            switch (of.OfModule(from, name, own: false))
            {
                case Field f:
                    of.Asks(c, name, VbaAccess.Get);
                    Emit(VbaOp.Ask, data: new VbaAsked(c, name, VbaAccess.Get));
                    return args.Count == 0 ? OfSlot(f.Slot) : Item(OfSlot(f.Slot), args, at);
                case Own own when Part(from, own.Procedure, VbaAccess.Get) is { } procedure:
                    if (wantsResult && procedure.Kind == VbaProcedureKind.Sub)
                    {
                        Problem(at, "macro.vba.noResult", name);
                        return Known.Nothing;
                    }
                    if (of.NumberOf(from, procedure, at, source.Module) is not { } number || of._read[number] is not { } read)
                    {
                        return Known.Nothing;
                    }
                    of.Asks(c, name, VbaAccess.Get);
                    var isOfResult = procedure.Access == VbaAccess.Get && read.Parameters.Count == 0 && args.Count > 0;
                    if (!Hand(number, isOfResult ? [] : args, at, name))
                    {
                        return Known.Nothing;
                    }
                    Emit(VbaOp.Ask, read.Parameters.Count, 0, new VbaAsked(c, name, VbaAccess.Get));
                    var result = ResultOf(from, read);
                    return isOfResult ? Item(result, args, at) : result;
                case Own:
                    Problem(at, "macro.vba.noResult", name);
                    return Known.Nothing;
                case Refused r:
                    Problem(at, r.Key, r.What);
                    return Known.Nothing;
                default:
                    Problem(at, "macro.vba.unknown", c.Name + "." + name);
                    return Known.Nothing;
            }
        }

        /// <summary>Puts something into a member of a thing whose class is known.</summary>
        private void PutInto(VbaUserClass c, string name, IReadOnlyList<VbaArg> args, Func<Known> value, bool isSet, VbaSpot at)
        {
            var from = of._classes[c];
            var access = isSet ? VbaAccess.Set : VbaAccess.Let;
            switch (of.OfModule(from, name, own: false))
            {
                case Field f when args.Count == 0:
                    of.Asks(c, name, access);
                    Shaped(value(), f.Slot, at);
                    Emit(VbaOp.Ask, 1, 0, new VbaAsked(c, name, access));
                    Emit(VbaOp.Pop);
                    break;
                case Own own when Part(from, own.Procedure, access) is { } procedure:
                    if (of.NumberOf(from, procedure, at, source.Module) is { } number && Hand(number, args, at, name, value, isSet))
                    {
                        of.Asks(c, name, access);
                        Emit(VbaOp.Ask, of._program.Routines[number].Given.Length, 0, new VbaAsked(c, name, access));
                        Emit(VbaOp.Pop);
                    }
                    break;
                case Own own when !isSet && Part(from, own.Procedure, VbaAccess.Get) is not null:
                    Standing(AskFor(c, name, args, at, true), value, at);
                    break;
                case Refused r:
                    Problem(at, r.Key, r.What);
                    break;
                case null:
                    Problem(at, "macro.vba.unknown", c.Name + "." + name);
                    break;
                default:
                    Problem(at, "macro.vba.unsupported", name + " =");
                    break;
            }
        }

        /// <summary>A member of something that may be a thing of the macros or one of Excel: what it is, only turns out when it runs.</summary>
        private Known Loose(string name, IReadOnlyList<VbaArg> args, VbaAccess access, Func<Known>? value = null)
        {
            of.Asks(null, name, access);
            foreach (var a in args)
            {
                if (a.Value is null)
                {
                    Emit(VbaOp.Constant, data: VbaMissing.Value);
                }
                else if (PlaceOf(a.Value) is { Type: not VbaType.Record, Kind.Length: 0 })
                {
                    // A procedure may put something into it.
                    Writes(a.Value);
                    Box(a.Value);
                }
                else
                {
                    Value(a.Value);
                }
            }
            if (value is not null)
            {
                Shaped(value(), null, _at);
            }
            Emit(VbaOp.Ask, args.Count + (value is null ? 0 : 1), 0, new VbaAsked(null, name, access, NamesOf(args)));
            if (value is not null)
            {
                Emit(VbaOp.Pop);
            }
            return Known.Nothing;
        }

        // ---- Statements ----

        /// <summary>The statement it is at.</summary>
        private VbaSpot _at;

        private int Place(VbaSpot at)
        {
            _at = at;
            code.Places.Add(new VbaPlace(at, _code.Count, -1));
            Emit(VbaOp.Line, code.Places.Count - 1);
            return code.Places.Count - 1;
        }

        /// <summary>When the statement fails and is passed over, it goes on here.</summary>
        private void GoesOn(int place) => code.Places[place] = code.Places[place] with { Next = _code.Count };

        private void Block(IReadOnlyList<VbaStatement> all)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            foreach (var s in all)
            {
                of._reading.Check();
                Statement(s);
            }
        }

        private void Statement(VbaStatement s)
        {
            switch (s)
            {
                case VbaDim or VbaConstant:
                    break;
                case VbaRefused r:
                    Problem(r.At, r.Key, r.Args);
                    break;
                case VbaNothingDone n:
                    var pause = Place(s.At);
                    if (n.Yields)
                    {
                        Emit(VbaOp.Yield);
                    }
                    GoesOn(pause);
                    break;
                case VbaLabel l:
                    if (!_labels.TryAdd(l.Name, _code.Count))
                    {
                        Problem(l.At, "macro.vba.twice", l.Name);
                    }
                    break;
                case VbaLet l:
                    var let = Place(s.At);
                    if (l.Target is VbaName || l.Value is VbaLiteral || l.Value is VbaName plain && PlaceOf(plain) is not null)
                    {
                        Assign(l.Target, () => Raw(l.Value), l.IsSet, l.Value);
                    }
                    else
                    {
                        // The value comes first, and only then is it worked out where it goes: a(n) = Next(), where Next changes n.
                        var first = Raw(l.Value);
                        Assign(l.Target, () =>
                        {
                            Emit(VbaOp.Fetch);
                            return first;
                        }, l.IsSet, l.Value);
                    }
                    GoesOn(let);
                    break;
                case VbaAlign l:
                    var align = Place(s.At);
                    if (PlaceOf(l.Target) is not { Bounds: null, Type: VbaType.String or VbaType.Variant })
                    {
                        Problem(l.At, "macro.vba.unsupported", l.ToRight ? "RSet" : "LSet");
                        break;
                    }
                    Assign(l.Target, () =>
                    {
                        Value(l.Target);
                        Value(l.Value);
                        Emit(VbaOp.Function, 2, 0, l.ToRight ? VbaClasses.PutRight : VbaClasses.PutLeft);
                        return Text;
                    }, false, null);
                    GoesOn(align);
                    break;
                case VbaGoSub g:
                    var sub = Place(s.At);
                    _jumps.Add((Emit(VbaOp.GoSub), g.Label, g.At));
                    GoesOn(sub);
                    break;
                case VbaBack:
                    var back = Place(s.At);
                    Emit(VbaOp.Back);
                    GoesOn(back);
                    break;
                case VbaOnGo g:
                    var choose = Place(s.At);
                    Value(g.Number);
                    Emit(VbaOp.Choose, g.Labels.Count, g.ComesBack ? 1 : 0);
                    foreach (var one in g.Labels)
                    {
                        _jumps.Add((Emit(VbaOp.Jump), one, g.At));
                    }
                    GoesOn(choose);
                    break;
                case VbaThrow t:
                    var thrown = Place(s.At);
                    Value(t.Number);
                    Emit(VbaOp.Throw);
                    GoesOn(thrown);
                    break;
                case VbaTell t:
                    var tell = Place(s.At);
                    if (!source.IsClass || source.Head.Events.Find(e => Same(e.Name, t.Name)) is not { } told)
                    {
                        Problem(t.At, "macro.vba.unsupported", "RaiseEvent " + t.Name);
                        break;
                    }
                    of._program.Tells = true;
                    if (Hand([.. told.Parameters.Select(p => of.GivenAs(source, p))], null, t.Args, t.At, told.Name, null, false))
                    {
                        Emit(VbaOp.Tell, told.Parameters.Count, 0, told.Name);
                        Emit(VbaOp.TellNext);
                    }
                    GoesOn(tell);
                    break;
                case VbaDo d:
                    var call = Place(s.At);
                    Do(d.Call);
                    GoesOn(call);
                    break;
                case VbaIf i:
                    If(i);
                    break;
                case VbaSelect c:
                    Select(c);
                    break;
                case VbaFor f:
                    For(f);
                    break;
                case VbaForEach f:
                    ForEach(f);
                    break;
                case VbaLoop l:
                    Loop(l);
                    break;
                case VbaWith w:
                    var with = Place(s.At);
                    var held = Hidden(VbaType.Object);
                    Emit(VbaOp.Constant, data: VbaObject.Nothing);
                    Emit(VbaOp.StoreThing, held);
                    var thing = Raw(w.Of);
                    if (thing.IsTyped)
                    {
                        Problem(w.Of.At, "macro.vba.syntax", "With");
                    }
                    if (thing.Shape is not null)
                    {
                        // What is put into it goes to where it came from.
                        Writes(PlaceOf(w.Of) is null ? null : w.Of);
                    }
                    Emit(thing.Shape is null ? VbaOp.StoreThing : VbaOp.Keep, held);
                    GoesOn(with);
                    _with.Push((held, thing));
                    Block(w.Body);
                    _with.Pop();
                    // From here on it holds nothing any more.
                    Emit(VbaOp.Constant, data: VbaObject.Nothing);
                    Emit(VbaOp.Keep, held);
                    break;
                case VbaExit e:
                    Place(s.At);
                    var leave = e.Kind switch { VbaExitKind.For => _leaveFor, VbaExitKind.Do => _leaveDo, _ => null };
                    if (e.Kind == VbaExitKind.Procedure)
                    {
                        Emit(VbaOp.Return);
                    }
                    else if (leave!.TryPeek(out var list))
                    {
                        list.Add(Emit(VbaOp.Jump));
                    }
                    else
                    {
                        Problem(s.At, "macro.vba.syntax", "Exit");
                    }
                    break;
                case VbaGoTo g:
                    Place(s.At);
                    _jumps.Add((Emit(VbaOp.Jump), g.Label, g.At));
                    break;
                case VbaOnError o:
                    Place(s.At);
                    var on = Emit(VbaOp.OnError, 0, (int)o.Kind);
                    if (o.Label is { } label)
                    {
                        _jumps.Add((on, label, o.At));
                    }
                    break;
                case VbaResume r:
                    Place(s.At);
                    var resume = Emit(VbaOp.Resume, 0, r.Label is null ? 0 : r.Label.Length == 0 ? 1 : 2);
                    if (r.Label is { Length: > 0 } to)
                    {
                        _jumps.Add((resume, to, r.At));
                    }
                    break;
                case VbaEnd:
                    Place(s.At);
                    Emit(VbaOp.End);
                    break;
                case VbaReDim r:
                    var redim = Place(s.At);
                    ReDim(r);
                    GoesOn(redim);
                    break;
                case VbaErase e:
                    var erase = Place(s.At);
                    foreach (var x in e.Items)
                    {
                        if (PlaceOf(x) is not null)
                        {
                            Box(x);
                            Emit(VbaOp.Erase);
                        }
                        else
                        {
                            Problem(x.At, "macro.vba.unsupported", "Erase");
                        }
                    }
                    GoesOn(erase);
                    break;
                default:
                    Problem(s.At, "macro.vba.unsupported", "");
                    break;
            }
        }

        /// <summary>A call as a statement: nobody waits for what it gives.</summary>
        private void Do(VbaExpr x)
        {
            var (target, args) = x is VbaApply a ? (a.Of, a.Args) : (x, []);
            if ((target is VbaName n && !Same(n.Name, "Me") ? Find(n.Name) : target is VbaDot d ? Qualified(d) : null) is Own own)
            {
                CallOwn(own, args, x.At, false);
            }
            else if (target is VbaDot member && Qualified(member) is null)
            {
                if (Owner(member) is { } k)
                {
                    MemberOf(k, member.Name, args, member.At, wantsResult: false);
                }
            }
            else if (x is VbaName or VbaDot or VbaApply)
            {
                Raw(x);
            }
            else
            {
                Problem(x.At, "macro.vba.syntax", "");
            }
            Emit(VbaOp.Pop);
        }

        // These members take formulas.
        private static readonly HashSet<string> ForFormulas = new(["Value", "Value2", "Formula", "Formula2", "FormulaR1C1", "Formula2R1C1", "FormulaLocal", "FormulaArray"], StringComparer.OrdinalIgnoreCase);

        /// <summary>A formula that is written out in the macro is looked at before anything starts.</summary>
        private void CheckFormula(string member, VbaExpr? value)
        {
            if (value is VbaLiteral { Value: string text } && text.StartsWith('=') && ForFormulas.Contains(member) && VbaFormulas.Barrier(text, VbaFormulas.WayOf(member), of.Book) is { } barrier)
            {
                Problem(value.At, barrier.Key, barrier.What, barrier.Inner ?? "");
            }
        }

        /// <summary>Whether nobody else can hold what an expression gives: an array out of a variable, a collection or another array is copied.</summary>
        private bool IsNew(VbaExpr? x) => x switch
        {
            null or VbaLiteral or VbaBinary => true,
            VbaName n => Find(n.Name) is Own or BuiltIn,
            // These give back what they were given.
            VbaApply { Of: VbaName n } => Find(n.Name) is Own || Find(n.Name) is BuiltIn b && b.Member.Name is not ("IIf" or "Choose" or "Switch" or "CVar"),
            // Out of cells it is always a new one; a variable or a field may be called "Value" as well.
            VbaDot d => ForFormulas.Contains(d.Name) && !of._members.Contains(d.Name) && PlaceOf(d) is null,
            _ => false,
        };

        private void Assign(VbaExpr target, Func<Known> value, bool isSet, VbaExpr? written)
        {
            switch (target)
            {
                case VbaName n when !Same(n.Name, "Me"):
                    var found = FindOrRefuse(n.At, n.Name);
                    if (found is Own property)
                    {
                        PutOwn(property, [], value, isSet, n);
                        return;
                    }
                    if (found is OnWindow)
                    {
                        Assign(OfMe(n), value, isSet, written);
                        return;
                    }
                    if (Variable(found) is { } v)
                    {
                        if (found is Shared shared)
                        {
                            shared.IsWritten |= isSet || v.Slot.Type != VbaType.Object;
                            _ = v.Slot.Type == VbaType.Object && !isSet && Reads(found, n.At);
                        }
                        Shaped(value(), v.Slot, n.At);
                        // What nobody else holds need not be copied.
                        Emit(isSet ? VbaOp.StoreThing : VbaOp.Store, v.Number, v.Where, isSet || IsNew(written) ? null : true);
                        return;
                    }
                    if (found is Refused)
                    {
                        return;
                    }
                    if (isSet || found is not BuiltIn b || b.Member.Gives is null)
                    {
                        Problem(n.At, "macro.vba.unsupported", n.Name + " =");
                        return;
                    }
                    Standing(CallBuiltIn(b.Member, [], n.At), value, target.At);
                    return;
                case VbaDot d:
                    if (Qualified(d) is { } known)
                    {
                        if (known is Shared other)
                        {
                            other.IsWritten = true;
                            Shaped(value(), other.Slot, d.At);
                            Emit(isSet ? VbaOp.StoreThing : VbaOp.Store, other.Number, 1, true);
                            return;
                        }
                        if (known is Own there)
                        {
                            PutOwn(there, [], value, isSet, d);
                            return;
                        }
                        var refused = known as Refused ?? new Refused("macro.vba.unsupported", d.Name + " =");
                        Problem(d.At, refused.Key, refused.What);
                        return;
                    }
                    if (Owner(d) is not { } k)
                    {
                        return;
                    }
                    if (k.Shape is { } shape)
                    {
                        if (shape.IndexOf(d.Name) is not (>= 0 and var field))
                        {
                            Problem(d.At, "macro.vba.unknown", shape.Name + "." + d.Name);
                            return;
                        }
                        Writes(d);
                        Shaped(value(), shape.Slots[field], d.At);
                        Emit(VbaOp.PutField, field, isSet ? 1 : 0, isSet || IsNew(written) ? null : true);
                        return;
                    }
                    if (k.Class is VbaUserClass c && of.IsWritten(c, d.Name))
                    {
                        PutInto(c, d.Name, [], value, isSet, d.At);
                        return;
                    }
                    if (k.Class is null && !k.IsTyped && k.Items is null && of._members.Contains(d.Name))
                    {
                        CheckFormula(d.Name, written);
                        Loose(d.Name, [], isSet ? VbaAccess.Set : VbaAccess.Let, value);
                        return;
                    }
                    if (isSet && !(k.Class is { } its2 ? its2.Find(d.Name) is { TakesThing: true, Put: not null } : of._anyWindow && !k.IsTyped && Same(d.Name, "Picture")))
                    {
                        Problem(d.At, "macro.vba.unsupported", "Set ." + d.Name);
                        return;
                    }
                    CheckFormula(d.Name, written);
                    var member = Member(k, d.Name, d.At);
                    if (member is { Put: null, Gives: not null })
                    {
                        // Selection.Cells = 5
                        Emit(VbaOp.Member, 0, 0, d.Name);
                        Standing(OfMember(member), value, target.At);
                        return;
                    }
                    if (member is { Put: null })
                    {
                        Problem(d.At, "macro.vba.unsupported", d.Name + " =");
                    }
                    Shaped(value(), null, d.At);
                    Emit(VbaOp.PutMember, 0, 0, d.Name);
                    return;
                case VbaApply { Of: VbaName mid, Args: [{ Name: null, Value: VbaName text }, { Name: null, Value: { } from }, ..] and { Count: 2 or 3 } args } when Same(mid.Name, "Mid") && !isSet && Find(mid.Name) is BuiltIn:
                    // Mid(x, 2, 1) = "y" puts letters in the place of others.
                    Assign(text, () =>
                    {
                        Value(text);
                        Value(from);
                        if (args.Count == 3 && args[2].Value is { } length)
                        {
                            Value(length);
                        }
                        else
                        {
                            Emit(VbaOp.Constant, data: int.MaxValue);
                        }
                        Shaped(value(), null, mid.At);
                        Emit(VbaOp.Function, 4, 0, VbaClasses.PutMid);
                        return Text;
                    }, false, null);
                    return;
                case VbaApply { Of: VbaName or VbaDot } a when !(a.Of is VbaName own && CallsItself(own)) && (a.Of is VbaName name ? Find(name.Name) : Qualified((VbaDot)a.Of)) is Own called:
                    PutOwn(called, a.Args, value, isSet, a);
                    return;
                case VbaApply { Of: VbaName or VbaDot or VbaApply } a when !(a.Of is VbaName own && CallsItself(own)) && PlaceOf(a.Of) is { } holder:
                    if (holder is { Bounds: null, Kind.Class: VbaUserClass { DefaultMember: { } standing } kind })
                    {
                        Raw(a.Of);
                        PutInto(kind, standing, a.Args, value, isSet, a.At);
                        return;
                    }
                    if ((a.Of is VbaName ofName ? Find(ofName.Name) : a.Of is VbaDot ofDot ? Qualified(ofDot) : null) is Shared of2)
                    {
                        of2.IsWritten |= holder.Bounds is not null || holder.Type == VbaType.Variant;
                        _ = holder.Bounds is null && Reads(of2, a.Of.At);
                    }
                    else if (holder.Bounds is not null)
                    {
                        Writes(a.Of);
                    }
                    CheckFormula("Value", holder.Bounds is null ? written : null);
                    if (holder.Bounds is null && of._anyDefault)
                    {
                        Raw(a.Of);
                        Loose("", a.Args, isSet ? VbaAccess.Set : VbaAccess.Let, value);
                        return;
                    }
                    if (a.Of is VbaName or VbaDot && Variable(a.Of is VbaName plain ? Find(plain.Name) : Qualified((VbaDot)a.Of)) is { } direct)
                    {
                        // Not as something that is read: it only gets a value.
                        Emit(VbaOp.Load, direct.Number, direct.Where);
                    }
                    else
                    {
                        Raw(a.Of);
                    }
                    Given(a.Args);
                    Shaped(value(), holder.Bounds is null ? null : new VbaSlot(holder.Kind), a.At);
                    Emit(isSet ? VbaOp.StoreThingAt : VbaOp.StoreAt, a.Args.Count, 0, NamesOf(a.Args) is null ? null : Named(a));
                    return;
                case VbaApply { Of: VbaApply inner } a when !isSet || inner is not null:
                    // An array in an array.
                    Value(inner);
                    Given(a.Args);
                    Shaped(value(), null, a.At);
                    Emit(isSet ? VbaOp.StoreThingAt : VbaOp.StoreAt, a.Args.Count, 0, NamesOf(a.Args) is null ? null : Named(a));
                    return;
                case VbaApply or VbaBracket when !isSet || target is VbaApply { Of: VbaDot }:
                    CheckFormula(target is VbaApply { Of: VbaDot { Name: var formula } } && ForFormulas.Contains(formula) ? formula : "Value", written);
                    if (target is VbaApply { Of: VbaDot asked } applied && Qualified(asked) is null && Owner(asked) is { } owner)
                    {
                        if (owner.Class is VbaUserClass its && of.IsWritten(its, asked.Name))
                        {
                            PutInto(its, asked.Name, applied.Args, value, isSet, applied.At);
                            return;
                        }
                        if (owner.Class is null && !owner.IsTyped && owner.Items is null && owner.Shape is null && of._members.Contains(asked.Name))
                        {
                            Loose(asked.Name, applied.Args, isSet ? VbaAccess.Set : VbaAccess.Let, value);
                            return;
                        }
                        if (isSet)
                        {
                            Problem(target.At, "macro.vba.unsupported", "Set");
                            return;
                        }
                        if (Member(owner, asked.Name, asked.At) is { Put: not null, Parameters.Length: > 0 } or null)
                        {
                            Given(applied.Args);
                            Shaped(value(), null, applied.At);
                            if (NamesOf(applied.Args) is not null)
                            {
                                Named(applied);
                            }
                            Emit(VbaOp.PutMember, applied.Args.Count, 0, asked.Name);
                            return;
                        }
                        Standing(MemberOf(owner, asked.Name, applied.Args, applied.At), value, target.At);
                        return;
                    }
                    if (isSet)
                    {
                        Problem(target.At, "macro.vba.unsupported", "Set");
                        return;
                    }
                    Standing(Value(target), value, target.At);
                    return;
                default:
                    Problem(target.At, "macro.vba.unsupported", isSet ? "Set" : "=");
                    return;
            }

            object? Named(VbaApply a)
            {
                Problem(a.At, "macro.vba.unsupported", ":=");
                return null;
            }
        }

        /// <summary>Several values under one name go only into a place for the same several, and an array of such into one for these.</summary>
        private void Shaped(Known known, VbaSlot? into, VbaSpot at)
        {
            var (one, list) = into is null ? (null, null) : into.Bounds is null ? (into.Kind.Shape, (VbaShape?)null) : (null, into.Kind.Shape);
            if (known.Shape != one || known.Items?.Shape != list)
            {
                Problem(at, "macro.vba.unsupported", (known.Shape ?? known.Items?.Shape ?? one ?? list)!.Name);
            }
        }

        /// <summary>x = value, when x is a thing: its own value is meant.</summary>
        private void Standing(Known k, Func<Known> value, VbaSpot at)
        {
            if (k.IsTyped || k.Items is not null || k.Shape is not null || k.Class is { } c && c.Default?.Put is null)
            {
                Problem(at, "macro.vba.unsupported", (k.Class?.Name ?? "…") + " =");
            }
            Shaped(value(), null, at);
            Emit(VbaOp.PutDefault);
        }

        private void ReDim(VbaReDim r)
        {
            foreach (var (target, v) in r.Items)
            {
                if (target is VbaName n)
                {
                    FindOrRefuse(n.At, n.Name);
                }
                if (PlaceOf(target) is null)
                {
                    Problem(target.At, "macro.vba.unsupported", "ReDim");
                    continue;
                }
                Writes(target);
                var slot = v.HasType ? of.SlotOf(source, v with { Bounds = null }, Find) : null;
                Box(target);
                foreach (var (low, high) in v.Bounds!)
                {
                    if (low is null)
                    {
                        Emit(VbaOp.Constant, data: source.Head.Base);
                    }
                    else
                    {
                        Value(low);
                    }
                    Value(high);
                }
                // Which type its places have: as it says here, or as it was.
                Emit(VbaOp.ReDim, data: (v.Bounds.Count, r.Preserve, slot?.Kind));
            }
        }

        private void If(VbaIf i)
        {
            var ends = new List<int>();
            for (var n = 0; n < i.Branches.Count; n++)
            {
                var (at, condition, then) = i.Branches[n];
                var place = Place(at);
                Value(condition);
                var not = Emit(VbaOp.JumpIfNot);
                GoesOn(place);
                Block(then);
                if (n < i.Branches.Count - 1 || i.Else is not null)
                {
                    ends.Add(Emit(VbaOp.Jump));
                }
                Aim(not);
            }
            if (i.Else is { } rest)
            {
                Block(rest);
            }
            ends.ForEach(Aim);
        }

        private void Select(VbaSelect s)
        {
            Place(s.At);
            var held = Hidden();
            var k = Value(s.Value);
            Emit(VbaOp.Plain);
            Emit(VbaOp.Store, held);
            var ends = new List<int>();
            foreach (var (at, cases, then) in s.Branches)
            {
                var next = -1;
                if (cases is not null)
                {
                    var tried = Place(at);
                    var hits = new List<int>();
                    foreach (var c in cases)
                    {
                        var first = Value(c.Value!);
                        var second = c.High is { } high ? Value(high) : first;
                        hits.Add(Emit(c.High is null ? VbaOp.Case : VbaOp.CaseRange, 0, held, (c.Op, k.IsTyped, first.IsTyped, second.IsTyped)));
                    }
                    next = Emit(VbaOp.Jump);
                    hits.ForEach(Aim);
                    // Passed over when it cannot be compared, with "On Error Resume Next", it goes on with what belongs to it, as in Excel.
                    GoesOn(tried);
                }
                Block(then);
                ends.Add(Emit(VbaOp.Jump));
                if (next >= 0)
                {
                    Aim(next);
                }
                else
                {
                    // Nothing gets past "Case Else".
                    break;
                }
            }
            ends.ForEach(Aim);
        }

        private void For(VbaFor f)
        {
            if (f.Counter is not VbaName n || Variable(FindOrRefuse(n.At, n.Name)) is not { } counter || counter.Slot.Bounds is not null || counter.Slot.Type is VbaType.Object or VbaType.String or VbaType.Boolean)
            {
                Problem(f.Counter.At, "macro.vba.unsupported", "For");
                return;
            }
            if (Find(n.Name) is Shared s)
            {
                s.IsWritten = true;
            }
            Place(f.At);
            var type = counter.Slot.Type;
            int limit = Hidden(type), step = Hidden(type);
            Value(f.From);
            Emit(VbaOp.Plain);
            Value(f.To);
            Emit(VbaOp.Plain);
            Emit(VbaOp.Store, limit);
            if (f.Step is { } by)
            {
                Value(by);
                Emit(VbaOp.Plain);
            }
            else
            {
                Emit(VbaOp.Constant, data: (short)1);
            }
            Emit(VbaOp.Store, step);
            if (type == VbaType.Variant)
            {
                Emit(VbaOp.ForKind, limit, step);
            }
            Emit(VbaOp.Store, counter.Number, counter.Where);
            var test = Emit(VbaOp.ForTest, 0, limit, (counter.Number, counter.Where));
            _leaveFor.Push([]);
            Block(f.Body);
            var end = Place(f.End);
            // A counter without a type goes over into the next larger one, as in every sum of such variables: "For i = 1 To 40000" is no overflow.
            Emit(VbaOp.ForNext, test, step, (counter.Number, counter.Where, type != VbaType.Variant));
            Aim(test);
            _leaveFor.Pop().ForEach(Aim);
            // "For i = 254 To 255" with a Byte runs over at its end; with "On Error Resume Next" that is the end of the loop.
            GoesOn(end);
        }

        private void ForEach(VbaForEach f)
        {
            if (f.Item is not VbaName n || Variable(FindOrRefuse(n.At, n.Name)) is not { } item || item.Slot.Bounds is not null || item.Slot.Type is not (VbaType.Variant or VbaType.Object))
            {
                Problem(f.Item.At, "macro.vba.unsupported", "For Each");
                return;
            }
            if (Find(n.Name) is Shared s)
            {
                s.IsWritten = true;
            }
            Place(f.At);
            var held = Hidden();
            var list = Value(f.List);
            if (list.IsTyped || list.Items is { Type: VbaType.Record })
            {
                Problem(f.List.At, "macro.vba.syntax", "For Each");
            }
            if (list.Class is VbaUserClass own)
            {
                of.Asks(own, Each, VbaAccess.Get);
            }
            else if (list.Class is null && of._anyEach)
            {
                of.Asks(null, Each, VbaAccess.Get);
            }
            Emit(VbaOp.EachStart, held);
            var next = Emit(VbaOp.EachNext, 0, held, (item.Number, item.Where));
            _leaveFor.Push([]);
            Block(f.Body);
            Place(f.End);
            Emit(VbaOp.Jump, next);
            Aim(next);
            _leaveFor.Pop().ForEach(Aim);
            Emit(VbaOp.Constant);
            Emit(VbaOp.Keep, held);
        }

        private void Loop(VbaLoop l)
        {
            var start = _code.Count;
            var not = -1;
            if (l.Condition is { } first && !l.AtEnd)
            {
                var place = Place(l.At);
                not = Condition(first, l.IsUntil);
                GoesOn(place);
            }
            if (l.IsWend)
            {
                // "Exit Do" does not leave this kind of loop.
                Block(l.Body);
            }
            else
            {
                _leaveDo.Push([]);
                Block(l.Body);
            }
            var end = Place(l.End);
            if (l.Condition is { } last && l.AtEnd)
            {
                var over = Condition(last, l.IsUntil);
                Emit(VbaOp.Jump, start);
                Aim(over);
                GoesOn(end);
            }
            else
            {
                Emit(VbaOp.Jump, start);
            }
            if (not >= 0)
            {
                Aim(not);
            }
            if (!l.IsWend)
            {
                _leaveDo.Pop().ForEach(Aim);
            }
        }

        /// <summary>A jump out of the loop, to be aimed.</summary>
        private int Condition(VbaExpr x, bool isUntil)
        {
            Value(x);
            return Emit(VbaOp.JumpIfNot, 0, isUntil ? 1 : 0);
        }
    }

    private Workbook Book => book;
}
