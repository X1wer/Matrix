// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba.Run;

/// <summary>What the author of the macros has made himself: types with several values, and classes.</summary>
internal sealed partial class VbaCompiler
{
    /// <summary>What "For Each" asks a class for: no name can be like this.</summary>
    internal const string Each = "\0";

    /// <summary>Types inside of types. They are made and copied one inside of the other.</summary>
    private const int MostInside = 40;


    private readonly Dictionary<VbaClass, Source> _classes = [];
    private readonly Dictionary<VbaShape, int> _inside = [];

    // Which classes things are made of, and which members are asked for: a member is only looked at when both come together, so what no macro uses cannot keep one from running.
    private readonly List<VbaUserClass> _made = [];
    private readonly List<(VbaUserClass? As, string Name, VbaAccess Access)> _asked = [];
    private readonly HashSet<(VbaUserClass?, string, VbaAccess)> _askedAlready = [];

    /// <summary>What a variable holds, from the words behind its "As".</summary>
    private VbaKind KindOf(Source source, VbaVariable v, Func<string, Meaning?>? names = null)
    {
        if (v.Said is not { } said)
        {
            if (v.Length is not { } length)
            {
                return v.Type;
            }
            try
            {
                if (Numbers.ToInt(Worked(length, names ?? (n => InModules(source, n)))) is >= 1 and <= 65_526 and var letters)
                {
                    return new VbaKind(VbaType.String, Length: letters);
                }
            }
            catch (VbaError)
            {
            }
            Problem(source.Module, v.At, "macro.vba.size", v.Name);
            return VbaType.String;
        }
        if (Named(source, said, v.At) is { } own)
        {
            return own;
        }
        var name = said[(said.LastIndexOf('.') + 1)..];
        if (_enums.Contains(name))
        {
            return VbaType.Long;
        }
        if (VbaClasses.Find(said) is { } known)
        {
            return new VbaKind(VbaType.Object, known);
        }
        if (name.StartsWith("Xl", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Vb", StringComparison.OrdinalIgnoreCase) || name.StartsWith("fm", StringComparison.OrdinalIgnoreCase))
        {
            return VbaType.Long;
        }
        if (!Same(name, "IUnknown"))
        {
            for (var i = 0; i < _sources.Count; i++)
            {
                _reading.Check();
            }
            var missing = _sources.Values.Select(s => s.Head.Refused.TryGetValue(said, out var r) ? new Refused(r.Key, r.What) : null).FirstOrDefault(r => r is not null) ?? Missing(name, false);
            Problem(source.Module, v.At, missing.Key == "macro.vba.unknown" ? "macro.vba.unsupported" : missing.Key, missing.What == name ? said : missing.What);
        }
        return VbaType.Object;
    }

    /// <summary>A type or a class of the project itself; those come before the ones of Excel with the same name.</summary>
    private VbaKind? Named(Source source, string said, VbaSpot at)
    {
        var dot = said.LastIndexOf('.');
        var (from, name) = dot < 0 ? (null, said) : (said[..dot], said[(dot + 1)..]);
        Source? only = null;
        if (from is not null && !_sources.TryGetValue(from, out only) && !Same(from, project.Name))
        {
            return null;
        }
        if ((only is null || only == source) && source.TypesByName.Contains(name))
        {
            return new VbaKind(VbaType.Record, Shape: ShapeOf(source, name, at));
        }
        if (_names.Types.TryGetValue(name, out var having) && having.Select(m => _sources[m.Name]).Where(s => only is null || only == s).ToList() is { Count: > 0 } found)
        {
            if (found.Count > 1)
            {
                Problem(source.Module, at, "macro.vba.twice", name);
            }
            return new VbaKind(VbaType.Record, Shape: ShapeOf(found[0], name, at));
        }
        return only is null && _sources.TryGetValue(name, out var module) && module.IsClass ? new VbaKind(VbaType.Object, LayoutOf(module)) : null;
    }

    private VbaShape ShapeOf(Source source, string name, VbaSpot at)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var text = source.TypesByName[name].First();
        if (source.Shapes.TryGetValue(name, out var known))
        {
            if (known is null)
            {
                // It would have itself inside of it.
                Problem(source.Module, text.At, "macro.vba.unsupported", "Type " + text.Name);
            }
            return known ?? new VbaShape(name);
        }
        source.Shapes[name] = null;
        var shape = new VbaShape(text.Name);
        if (source.TypesByName[name].Count() > 1)
        {
            Problem(source.Module, at, "macro.vba.twice", name);
        }
        var inside = 0;
        foreach (var field in text.Fields)
        {
            if (field.IsNew)
            {
                Problem(source.Module, field.At, "macro.vba.unsupported", "New " + field.Said);
            }
            var slot = SlotOf(source, field with { IsNew = false });
            inside = Math.Max(inside, slot.Kind.Shape is { } inner ? _inside.GetValueOrDefault(inner) + 1 : 0);
            if (!shape.Add(field.Name, slot))
            {
                Problem(source.Module, field.At, "macro.vba.twice", field.Name);
            }
            if (shape.Places > VbaShape.MostPlaces || inside > MostInside)
            {
                Problem(source.Module, field.At, "macro.vba.size", text.Name);
                break;
            }
        }
        _inside[shape] = inside;
        return source.Shapes[name] = shape;
    }

    // ---- Classes ----

    private VbaUserClass LayoutOf(Source source)
    {
        if (source.Class is { } known)
        {
            return known;
        }
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        var isWindow = source.Module.Kind == VbaModuleKind.Form;
        var made = source.Class = new VbaUserClass(source.Module.Name) { DefaultMember = isWindow ? null : source.Module.DefaultMember, EachMember = source.Module.EachMember, Window = isWindow ? source.Module.Form : null };
        _classes[made] = source;
        if (isWindow)
        {
            Dress(source, made);
        }
        if (source.Head.Problem is { } p)
        {
            Problem(source.Module, p.At, p.Key, p.Args);
        }
        foreach (var (at, name) in source.Head.Implements)
        {
            if (Named(source, name, at) is { Class: VbaUserClass other } && other != made)
            {
                made.Interfaces.Add(other);
            }
            else
            {
                Problem(source.Module, at, "macro.vba.unsupported", "Implements " + name);
            }
        }
        return made;
    }

    private Field FieldOf(Source source, VbaSlot slot, string name)
    {
        var slots = LayoutOf(source).Slots;
        slot = slot with { Rank = source.Head.RankOf(name) };
        slots.Add(slot);
        return source.Fields[name] = new Field(slots.Count - 1, slot);
    }

    /// <summary>The thing of a class that is there without having been made, under the name of the class.</summary>
    private Shared StandingFor(Source source)
    {
        if (source.Variables.TryGetValue(Each, out var known))
        {
            return known;
        }
        var made = LayoutOf(source);
        Creates(made);
        var slot = new VbaSlot(new VbaKind(VbaType.Object, made), null, true) { IsStanding = true };
        // A window is another one each time; what a class of this kind has kept must not be taken for empty.
        _program.AddShared(slot, source.Module.Kind == VbaModuleKind.Class ? source.Module.Name + "." + source.Module.Name : null);
        return source.Variables[Each] = new Shared(_program.Shared.Count - 1, slot, made.Name, default, source.Module.Name) { IsWritten = true };
    }

    /// <summary>A variable "WithEvents". Things of the project's own classes can be heard here, and the controls on its windows; Excel itself tells nothing.</summary>
    private Meaning Hearing(Source source, VbaVariable variable)
    {
        if (source.Module.Kind == VbaModuleKind.Standard || variable.Bounds is not null || variable.IsNew || variable.Said is not { } said)
        {
            return new Refused("macro.vba.unsupported", "WithEvents");
        }
        var kind = Named(source, said, variable.At);
        var control = kind is null && _anyWindow && VbaClasses.Find(said) is { } known ? VbaClasses.ControlOf(known) : null;
        if (control is not null)
        {
            kind = new VbaKind(VbaType.Object, VbaClasses.Find(said));
        }
        else if (kind is not { Class: VbaUserClass })
        {
            return new Refused("macro.vba.unsupported", "WithEvents");
        }
        var hears = control is { } heard ? HeardOf(source, variable, heard) : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var slot = new VbaSlot(kind) { Hears = hears };
        Meaning made;
        if (source.IsClass)
        {
            made = FieldOf(source, slot, variable.Name);
        }
        else
        {
            _program.AddShared(slot, null);
            made = source.Variables[variable.Name] = new Shared(_program.Shared.Count - 1, slot, variable.Name, variable.At, source.Module.Name);
        }
        foreach (var e in kind.Class is VbaUserClass teller ? _classes[teller].Head.Events : [])
        {
            var from = (VbaUserClass)kind.Class!;
            if (source.Procedures[variable.Name + "_" + e.Name].FirstOrDefault(p => p.Kind == VbaProcedureKind.Sub) is { } procedure && NumberOf(source, procedure, variable.At) is { } number)
            {
                var given = _program.Routines[number].Given;
                var told = e.Parameters.Select(p => GivenAs(_classes[from], p)).ToList();
                if (given.Length != told.Count || !given.Zip(told).All(x => x.First.ByVal == x.Second.ByVal && x.First.Slot.Kind == x.Second.Slot.Kind && (x.First.Slot.Bounds is null) == (x.Second.Slot.Bounds is null)))
                {
                    Problem(source.Module, new VbaSpot(procedure.Line, 0, 0), "macro.vba.arguments", procedure.Name);
                }
                hears[e.Name] = number;
            }
        }
        return made;
    }

    /// <summary>What stands for a default value that could not be worked out: only who leaves it out has to know.</summary>
    internal static readonly object NoDefault = new();

    private VbaGiven GivenAs(Source source, VbaParameter p)
    {
        if (p.Rest)
        {
            return new VbaGiven(p.Variable.Name, new VbaSlot(VbaType.Variant, []), false, true, true, null);
        }
        var slot = new VbaSlot(KindOf(source, p.Variable), p.Variable.Bounds is null ? null : []);
        var value = slot.Kind is { Type: VbaType.Variant } ? VbaMissing.Value : slot.Kind.Type == VbaType.Record ? NoDefault : slot.Kind.Empty();
        if (p.Default is { } written)
        {
            try
            {
                value = Worked(written, n => InModules(source, n)) is var worked && slot.Type == VbaType.Object ? worked is VbaObject ? worked : NoDefault : slot.Kind.Fit(Numbers, worked);
            }
            catch (Exception e) when (e is VbaError or VbaSyntaxException)
            {
                value = NoDefault;
            }
        }
        return new VbaGiven(p.Variable.Name, slot, p.ByVal, p.Optional, false, value);
    }

    /// <summary>The macro makes things of this class.</summary>
    private void Creates(VbaUserClass made)
    {
        if (_made.Contains(made))
        {
            return;
        }
        _made.Add(made);
        var source = _classes[made];
        int Of(string name) => source.Procedures[name].FirstOrDefault(p => p is { Kind: VbaProcedureKind.Sub, NeedsValues: false }) is { } p && NumberOf(source, p, new VbaSpot(p.Line, 0, 0)) is { } n && _read[n]!.Body.Count > 0 ? n : -1;
        var called = made.Window is null ? "Class" : "UserForm";
        made.Initialize = Of(called + "_Initialize");
        made.Terminate = Of(called + "_Terminate");
        _program.Ends |= made.Terminate >= 0;
        if (made.Window is { } design)
        {
            Listens(source, made, design);
        }
        for (var i = 0; i < _asked.Count; i++)
        {
            Answer(made, _asked[i]);
        }
    }

    /// <summary>The macro asks for this member, of a thing of this class or (null) of one nobody knows.</summary>
    private void Asks(VbaUserClass? of, string name, VbaAccess access)
    {
        if (_askedAlready.Add((of, name.ToUpperInvariant(), access)))
        {
            _asked.Add((of, name, access));
            for (var i = 0; i < _made.Count; i++)
            {
                Answer(_made[i], (of, name, access));
            }
        }
    }

    /// <summary>Finds the member in a class, when it has it.</summary>
    private void Answer(VbaUserClass c, (VbaUserClass? As, string Name, VbaAccess Access) asked)
    {
        var source = _classes[c];
        // What it has for another class it stands for is kept under both names.
        var isOther = asked.As is not null && asked.As != c;
        if (isOther && !c.Interfaces.Contains(asked.As!))
        {
            return;
        }
        var name = asked.Name switch { "" => c.DefaultMember, Each => c.EachMember, var n => isOther ? asked.As!.Name + "_" + n : n };
        if (name is null)
        {
            return;
        }
        var key = isOther ? name : asked.Name;
        VbaUserMember Member() => c.Asked.TryGetValue(key, out var m) ? m : c.Asked[key] = new VbaUserMember();
        if (!isOther && source.VariablesByName[name].Any(v => v.IsPublic))
        {
            if (OfModule(source, name, own: false) is Field f)
            {
                Member().Field = f.Number;
            }
            return;
        }
        var wanted = asked.Access == VbaAccess.Get ? VbaAccess.None : asked.Access;
        if (source.Procedures[name].FirstOrDefault(p => (p.Access == asked.Access || p.Access == wanted) && (isOther || !p.IsPrivate)) is not { } procedure)
        {
            if (isOther)
            {
                Problem(source.Module, source.Head.Implements.FirstOrDefault().At, "macro.vba.unsupported", "Implements " + asked.As!.Name + ": " + asked.Name);
            }
            return;
        }
        if (NumberOf(source, procedure, new VbaSpot(procedure.Line, 0, 0)) is not { } number)
        {
            return;
        }
        var member = Member();
        switch (asked.Access)
        {
            case VbaAccess.Let:
                member.Let = number;
                break;
            case VbaAccess.Set:
                member.Set = number;
                break;
            default:
                member.Get = number;
                break;
        }
        if (isOther && _classes[asked.As!].Procedures[asked.Name].FirstOrDefault(p => p.Access == procedure.Access) is { } model && NumberOf(_classes[asked.As!], model, new VbaSpot(model.Line, 0, 0)) is { } first)
        {
            // Whoever calls it goes by the other class: it has to take the same.
            var (mine, theirs) = (_program.Routines[number].Given, _program.Routines[first].Given);
            if (mine.Length != theirs.Length || !mine.Zip(theirs).All(x => x.First.ByVal == x.Second.ByVal && x.First.Rest == x.Second.Rest && x.First.Slot.Kind == x.Second.Slot.Kind && (x.First.Slot.Bounds is null) == (x.Second.Slot.Bounds is null)))
            {
                Problem(source.Module, new VbaSpot(procedure.Line, 0, 0), "macro.vba.arguments", procedure.Name);
            }
        }
    }
}
