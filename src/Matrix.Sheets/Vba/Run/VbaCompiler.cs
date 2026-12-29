// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// Turns a macro, and all the procedures it can come to, into <see cref="VbaCode"/>. Every name in them has to be known: a variable, a
/// constant, one of their own procedures, or something in the lists of <see cref="VbaClasses"/>. Everything else is a problem.
/// </summary>
internal sealed partial class VbaCompiler(VbaProject project, Workbook book, VbaReading? reading = null)
{
    /// <summary>Procedures one macro can use.</summary>
    private const int MostRoutines = 2_000;

    /// <summary>A module, with what stands above its procedures.</summary>
    private sealed class Source(VbaModule module, VbaHead head, VbaListed listed)
    {
        public VbaModule Module { get; } = module;

        public VbaHead Head { get; } = head;

        /// <summary>It is a class of its author's; a window is one, too.</summary>
        public bool IsClass => Module.Kind is VbaModuleKind.Class or VbaModuleKind.Form;

        /// <summary>What becomes of it when the macro runs; null as long as nothing needs it.</summary>
        public VbaUserClass? Class { get; set; }

        public ILookup<string, VbaTypeText> TypesByName => listed.Types;

        /// <summary>The types that are used; null for one that is just being made.</summary>
        public Dictionary<string, VbaShape?> Shapes { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The variables each thing of the class has, as far as they are used.</summary>
        public Dictionary<string, Field> Fields { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ILookup<string, VbaProcedure> Procedures => listed.Procedures;

        /// <summary>A file may have more than a hundred thousand of them, and as many places where they are used.</summary>
        public ILookup<string, (VbaVariable Variable, bool IsPublic)> VariablesByName => listed.Variables;

        public ILookup<string, (VbaVariable As, VbaExpr Value, bool IsPublic)> ConstantsByName => listed.Constants;

        /// <summary>The numbers of its variables among those of the program, as far as they are used.</summary>
        public Dictionary<string, Shared> Variables { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, Constant?> Constants { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    // ---- What a name can mean ----

    private abstract record Meaning;

    private sealed record Local(int Number, VbaSlot Slot) : Meaning;

    private sealed record Shared(int Number, VbaSlot Slot, string Name, VbaSpot At, string Module) : Meaning
    {
        public (string Module, VbaSpot At)? ReadAt { get; set; }

        public bool IsWritten { get; set; }
    }

    /// <summary>A variable each thing of the class has for itself.</summary>
    private sealed record Field(int Number, VbaSlot Slot) : Meaning;

    private sealed record Constant(object? Value) : Meaning;

    private sealed record Own(Source Source, VbaProcedure Procedure) : Meaning;

    private sealed record SheetModule(string Name) : Meaning;

    private sealed record ModuleName(Source Source) : Meaning;

    private sealed record BuiltIn(VbaMember Member) : Meaning;

    private sealed record Refused(string Key, string What) : Meaning;

    private readonly VbaReading _reading = reading ?? new VbaReading();
    private readonly List<VbaProblem> _problems = [];
    private readonly HashSet<(string, int, int, string)> _said = [];
    private readonly Dictionary<string, Source> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(VbaModule, string, VbaAccess), int> _numbers = [];
    private readonly Queue<(Source Source, VbaProcedure Procedure, int Number)> _open = new();
    private readonly Dictionary<int, VbaRoutine?> _read = [];
    private VbaNames _names = null!;

    private HashSet<string> _enums => _names.Enums;

    private HashSet<string> _members => _names.Members;

    private bool _anyDefault => _names.AnyDefault;

    private bool _anyEach => _names.AnyEach;

    private bool _anyWindow => _names.AnyWindow;

    private VbaProgram _program = null!;

    /// <summary>What starts by itself may run, and variables keep what they hold: a "Static" one is no obstacle, nor one that gets its value elsewhere.</summary>
    private bool _remembers;

    /// <param name="module">Where the macro is.</param>
    /// <param name="procedure">Which one.</param>
    /// <param name="starts">What the user has allowed to start by itself; what the macro changes is told to it. Null when nothing is.</param>
    /// <param name="byItself">The procedure itself is one of that kind: it may want to be given cells.</param>
    public VbaProgram Compile(VbaModule module, VbaProcedure procedure, VbaSelfStarts? starts = null, bool byItself = false)
    {
        _remembers = starts is not null || byItself;
        _program = new VbaProgram(module, procedure, () => VbaProgram.DigestOf(project, module, procedure));
        var start = new VbaSpot(procedure.Line, 0, 0);
        try
        {
            if (!project.IsWhole)
            {
                // What is missing may be what matters.
                Problem(module, start, "macro.vba.notWhole");
            }
            if (!byItself && !VbaProgram.IsMacro(module, procedure))
            {
                Problem(module, start, "macro.vba.notMacro", procedure.Name);
            }
            foreach (var m in project.Modules)
            {
                if (_sources.ContainsKey(m.Name))
                {
                    Problem(module, start, "macro.vba.twice", m.Name);
                    continue;
                }
                _reading.Check();
                _sources[m.Name] = new Source(m, _reading.HeadOf(m), _reading.ListedOf(m));
            }
            _names = _reading.NamesOf(project);
            if (_problems.Count == 0)
            {
                NumberOf(_sources[module.Name], procedure, start);
                if (byItself)
                {
                    CheckGiven(module, procedure, 0);
                }
                foreach (var s in starts?.Listening ?? [])
                {
                    if (NumberOf(_sources[s.Module.Name], s.Procedure, start) is not { } number)
                    {
                        continue;
                    }
                    if (s.Module.IsOfBook)
                    {
                        _program.ChangeOfBook = number;
                    }
                    else
                    {
                        _program.ChangeOfSheets[s.Module.Name] = number;
                    }
                }
                while (_open.TryDequeue(out var next) && _problems.Count < VbaProgram.MostProblems)
                {
                    new Routine(this, next.Source, _program.Routines[next.Number]).Make(_read[next.Number]!);
                }
                foreach (var shared in _remembers ? [] : _sources.Values.SelectMany(s => s.Variables.Values).Where(v => v.ReadAt is not null && !v.IsWritten))
                {
                    // Excel remembers it from another macro that ran before; here every run begins with nothing.
                    Problem(_sources[shared.ReadAt!.Value.Module].Module, shared.ReadAt.Value.At, "macro.vba.kept", shared.Name);
                }
            }
        }
        catch (InsufficientExecutionStackException)
        {
            Problem(module, start, "macro.stop.deep");
        }
        catch (VbaReading.TooLongException)
        {
            Problem(module, start, "macro.vba.tooLong");
        }
        _program.Problems = _problems;
        return _program;
    }

    /// <summary>What starts by itself is given what Excel gives it, and takes just that.</summary>
    private void CheckGiven(VbaModule module, VbaProcedure procedure, int number)
    {
        if (number >= _program.Routines.Count)
        {
            return;
        }
        var given = _program.Routines[number].Given;
        VbaClass?[] wanted = procedure.Name.ToUpperInvariant() switch { "WORKSHEET_CHANGE" => [VbaClasses.Range], "WORKBOOK_SHEETCHANGE" => [null, VbaClasses.Range], _ => [] };
        if (given.Length != wanted.Length || given.Zip(wanted).Any(x => x.First.Rest || x.First.Slot.Bounds is not null || !(x.First.Slot.Type == VbaType.Variant || x.First.Slot.Type == VbaType.Object && (x.First.Slot.Kind.Class is null || x.First.Slot.Kind.Class == (x.Second ?? VbaClasses.Worksheet)))))
        {
            Problem(module, new VbaSpot(procedure.Line, 0, 0), "macro.vba.arguments", procedure.Name);
        }
    }

    private void Problem(VbaModule module, VbaSpot at, string key, params object[] args)
    {
        if (_problems.Count < VbaProgram.MostProblems && _said.Add((module.Name, at.Line, at.Start, key)))
        {
            _problems.Add(new VbaProblem(module.Name, at.Line, at.Start, at.Length, key, args));
        }
    }

    /// <summary>The number of a procedure; it is read when it is asked for the first time.</summary>
    private int? NumberOf(Source source, VbaProcedure procedure, VbaSpot from, VbaModule? asked = null)
    {
        if (_numbers.TryGetValue((source.Module, procedure.Name.ToUpperInvariant(), procedure.Access), out var number))
        {
            return number;
        }
        asked ??= source.Module;
        // "Property" has a procedure for each of what it does.
        if (source.Procedures[procedure.Name].Count(p => p.Access == procedure.Access || (p.Access == VbaAccess.None) != (procedure.Access == VbaAccess.None)) > 1)
        {
            Problem(asked, from, "macro.vba.twice", procedure.Name);
            return null;
        }
        if (_program.Routines.Count >= MostRoutines)
        {
            Problem(asked, from, "macro.vba.tooMany");
            return null;
        }
        if (source.Head.Problem is { } p)
        {
            Problem(source.Module, p.At, p.Key, p.Args);
            return null;
        }
        VbaRoutine read;
        try
        {
            _reading.Check();
            read = _reading.RoutineAt(source.Module, procedure.Line);
        }
        catch (VbaSyntaxException e)
        {
            Problem(source.Module, e.At, e.Key, e.Args);
            return null;
        }
        number = _program.Routines.Count;
        _program.Routines.Add(new VbaRoutineCode { Name = procedure.Name, Module = source.Module, ComparesText = source.Head.ComparesText, Base = source.Head.Base, SheetModule = source.Module is { Kind: VbaModuleKind.Document, IsOfBook: false } ? source.Module.Name : null, Class = source.IsClass ? LayoutOf(source) : null });
        _numbers[(source.Module, procedure.Name.ToUpperInvariant(), procedure.Access)] = number;
        _read[number] = read;
        _program.Routines[number].Given = [.. read.Parameters.Select(p => GivenAs(source, p))];
        _open.Enqueue((source, procedure, number));
        return number;
    }

    /// <summary>The words for something this program does not have.</summary>
    private static Refused Missing(string name, bool isMember)
    {
        var known = isMember ? VbaWords.Member.TryGetValue(name, out var m) || VbaWords.Free.TryGetValue(name, out m) : VbaWords.Free.TryGetValue(name, out m);
        var isOutside = known && m.Weight >= VbaWeight.Mild || VbaWords.IsCall(name) || name.Equals("Workbooks", StringComparison.OrdinalIgnoreCase);
        return new Refused(isOutside ? "macro.vba.outside" : known || (isMember ? VbaWords.KnowsMember(name) : VbaWords.Knows(name)) ? "macro.vba.unsupported" : "macro.vba.unknown", name);
    }

    // ---- Names that belong to the modules ----

    /// <summary>A name in the way a module knows it: its own things first, then the public ones of the others.</summary>
    private Meaning? InModules(Source home, string name)
    {
        if (OfModule(home, name, own: true) is { } mine)
        {
            return mine;
        }
        if (_names.Public.TryGetValue(name, out var others))
        {
            var from = others.Where(m => m != home.Module).Select(m => _sources[m.Name]).ToList();
            return from.Count switch
            {
                0 => null,
                1 => OfModule(from[0], name, own: false),
                _ => new Refused("macro.vba.twice", name),
            };
        }
        if (_sources.TryGetValue(name, out var module))
        {
            return module.Module.Kind switch
            {
                VbaModuleKind.Standard => new ModuleName(module),
                VbaModuleKind.Document => new SheetModule(module.Module.IsOfBook ? "" : module.Module.Name),
                VbaModuleKind.Class when module.Module.IsPredeclared => StandingFor(module),
                VbaModuleKind.Form => StandingFor(module),
                _ => new Refused("macro.vba.unsupported", name),
            };
        }
        return null;
    }

    private Meaning? OfModule(Source source, string name, bool own)
    {
        if (source.Variables.TryGetValue(name, out var known))
        {
            return own || source.VariablesByName[name].Any(v => v.IsPublic) ? known : null;
        }
        if (source.Head.Refused.TryGetValue(name, out var refused))
        {
            return new Refused(refused.Key, refused.What);
        }
        if (source.Fields.TryGetValue(name, out var field))
        {
            return own || source.VariablesByName[name].Any(v => v.IsPublic) ? field : null;
        }
        if (source.VariablesByName[name].FirstOrDefault(v => own || v.IsPublic) is { Variable: { } variable })
        {
            if (variable.Hears)
            {
                return Hearing(source, variable);
            }
            if (source.IsClass)
            {
                return FieldOf(source, SlotOf(source, variable), variable.Name);
            }
            var number = _program.Shared.Count;
            var slot = SlotOf(source, variable);
            _program.AddShared(slot, source.Module.Name + "." + variable.Name);
            return source.Variables[name] = new Shared(number, slot, variable.Name, variable.At, source.Module.Name);
        }
        if (source.ConstantsByName[name].Any(c => own || c.IsPublic))
        {
            return ConstantOf(source, name);
        }
        return source.Procedures[name].FirstOrDefault(p => own || !p.IsPrivate) is { } procedure ? new Own(source, procedure) : source.Module.Kind == VbaModuleKind.Form && LayoutOf(source).Find(name) is { } member ? new OnWindow(member) : null;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private Meaning ConstantOf(Source source, string name)
    {
        if (source.Constants.TryGetValue(name, out var known))
        {
            // One that is made of itself.
            return known ?? (Meaning)new Refused("macro.vba.unsupported", name);
        }
        source.Constants[name] = null;
        var (variable, value, _) = source.ConstantsByName[name].First();
        try
        {
            return source.Constants[name] = new Constant(Convert(Worked(value, n => InModules(source, n)), variable));
        }
        catch (Exception e) when (e is VbaError or VbaSyntaxException)
        {
            return new Refused("macro.vba.unsupported", name);
        }
    }

    private object? Convert(object? value, VbaVariable variable) => variable.Type == VbaType.Object ? _enums.Contains(variable.Said ?? "") ? Numbers.To(value, VbaType.Long) : throw new VbaError(13)
        : variable.Length is null ? Numbers.To(value, variable.Type) : throw new VbaError(13);

    private VbaConvert Numbers { get; } = new(book.Culture);

    /// <summary>Letters all the constants of a macro may be made of: they are put together before anybody has allowed anything.</summary>
    private const long MostLetters = 4_000_000;

    private long _letters, _places;

    /// <summary>How much work it was to read a macro with everything it calls: procedures, and letters its constants are made of.</summary>
    internal long Spent => _program.Routines.Count + _letters / 1_000;

    /// <summary>Whether what was worked out is still small enough.</summary>
    private object? Counted(object? value) => value is string s && (_letters += s.Length) > MostLetters ? throw new VbaError(7) : value;

    /// <summary>What a constant is, worked out before anything runs.</summary>
    private object? Worked(VbaExpr x, Func<string, Meaning?> names)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        return x switch
        {
            VbaLiteral l => l.Value,
            VbaParen p => Worked(p.Of, names),
            VbaName n => names(n.Name) is Constant c ? c.Value : VbaConstants.TryGet(n.Name, out var known) ? known : throw new VbaError(13),
            VbaDot { Of: VbaName, Name: var name } => names(name) is Constant c ? c.Value : VbaConstants.TryGet(name, out var known) ? known : throw new VbaError(13),
            VbaUnary u => u.IsNot ? Numbers.Not(Worked(u.Of, names)) : Numbers.Negate(Worked(u.Of, names), true),
            VbaBinary { Op: VbaOperator.And or VbaOperator.Or or VbaOperator.Xor } b => Numbers.Logic(b.Op, Worked(b.Left, names), Worked(b.Right, names)),
            VbaBinary { Op: <= VbaOperator.Concat } b => Counted(Numbers.Calculate(b.Op, Worked(b.Left, names), Worked(b.Right, names), true)),
            VbaApply { Of: VbaName { Name: var f }, Args: [{ Name: null, Value: { } value }] } when f.ToUpperInvariant() is "CHR" or "CHRW" => f.Length == 3 ? Numbers.Letter((int)Numbers.ToWhole(Worked(value, names), 0, 255)).ToString() : ((char)Numbers.ToWhole(Worked(value, names), 0, 0xFFFF)).ToString(),
            VbaApply { Of: VbaName { Name: var f }, Args: [{ Name: null, Value: { } r }, { Name: null, Value: { } g }, { Name: null, Value: { } b }] } when Same(f, "RGB") =>
                (int)(Numbers.ToWhole(Worked(r, names), 0, 255) | Numbers.ToWhole(Worked(g, names), 0, 255) << 8 | Numbers.ToWhole(Worked(b, names), 0, 255) << 16),
            _ => throw new VbaError(13),
        };
    }

    /// <summary>A variable with its type and its size, which have to be known beforehand.</summary>
    private VbaSlot SlotOf(Source source, VbaVariable v, Func<string, Meaning?>? names = null)
    {
        var kind = KindOf(source, v, names);
        if (v.IsNew)
        {
            if (v.Bounds is not null || kind.Class is not VbaUserClass && kind.Class != VbaClasses.Collection)
            {
                Problem(source.Module, v.At, "macro.vba.unsupported", "New " + v.Said);
            }
            else if (kind.Class is VbaUserClass made)
            {
                Creates(made);
            }
        }
        if (v.Bounds is null)
        {
            return new VbaSlot(kind, null, v.IsNew);
        }
        var bounds = new (int, int)[v.Bounds.Count];
        try
        {
            long count = 1;
            for (var i = 0; i < bounds.Length; i++)
            {
                var (low, high) = v.Bounds[i];
                Func<string, Meaning?> known = names ?? (n => InModules(source, n));
                bounds[i] = (low is null ? source.Head.Base : Numbers.ToInt(Worked(low, known)), Numbers.ToInt(Worked(high, known)));
                count *= Math.Max(1, (long)bounds[i].Item2 - bounds[i].Item1 + 1);
                if (bounds[i].Item2 < bounds[i].Item1 || count > VbaArray.Most)
                {
                    throw new VbaError(9);
                }
            }
            // Not one of them alone, but all of them together have to fit into the memory.
            if ((_places += count) > VbaArray.Most)
            {
                throw new VbaError(7);
            }
        }
        catch (VbaError)
        {
            Problem(source.Module, v.At, "macro.vba.size", v.Name);
            return new VbaSlot(kind, []);
        }
        return new VbaSlot(kind, bounds);
    }
}
