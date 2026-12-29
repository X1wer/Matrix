// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// What has been read of the texts of a project, for one macro or for several of them: each procedure is read once, however many call it. And how much of that there may be: it is done before
/// anybody has agreed to anything, some of it as soon as a file is opened, and a few kilobytes can be written so that they take minutes. It is counted and not timed: whether a macro can be run
/// must not depend on how busy the computer is.
/// </summary>
internal sealed class VbaReading
{
    /// <summary>Statements, procedures and modules that are gone through for one macro, and for all together that start by themselves. Ten thousand take some hundredths of a second.</summary>
    public const int Most = 2_000_000, MostForAll = 300_000;

    public sealed class TooLongException : Exception;

    private readonly Dictionary<VbaModule, VbaHead> _heads = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(VbaModule, int), VbaRoutine> _routines = [];
    private readonly Dictionary<VbaRoutine, HashSet<string>> _changed = new(ReferenceEqualityComparer.Instance);
    private int _most = Most, _count;

    /// <summary>From now on there may be so many.</summary>
    public VbaReading Within(int most)
    {
        (_most, _count) = (most, 0);
        return this;
    }

    public bool IsOver => _count >= _most;

    /// <summary>Called wherever something is gone through.</summary>
    public void Check()
    {
        if (++_count >= _most)
        {
            throw new TooLongException();
        }
    }

    public VbaHead HeadOf(VbaModule module)
    {
        if (!_heads.TryGetValue(module, out var head))
        {
            try
            {
                head = new VbaParser(module, 0).Head();
            }
            catch (VbaSyntaxException e)
            {
                // A single statement of twenty thousand words: nothing of this module can be used.
                head = new VbaHead { Problem = new VbaRefused(e.At, e.Key, e.Args) };
            }
            _heads[module] = head;
        }
        return head;
    }

    private readonly Dictionary<VbaModule, VbaListed> _listed = new(ReferenceEqualityComparer.Instance);

    /// <summary>What a module holds, by its names: put in order once, however many macros look for something in it.</summary>
    public VbaListed ListedOf(VbaModule module) => _listed.TryGetValue(module, out var known) ? known : _listed[module] = new VbaListed(module, HeadOf(module));

    private VbaNames? _names;

    /// <summary>The names all modules of a project can use.</summary>
    public VbaNames NamesOf(VbaProject project) => _names is { } known && ReferenceEquals(known.Project, project) ? known : _names = new VbaNames(project, this);

    /// <exception cref="VbaSyntaxException">It cannot be understood.</exception>
    public VbaRoutine RoutineAt(VbaModule module, int line) => _routines.TryGetValue((module, line), out var read) ? read : _routines[(module, line)] = new VbaParser(module, line).Routine();

    /// <summary>What a procedure changes, worked out once.</summary>
    public HashSet<string> ChangedIn(VbaRoutine read, Func<VbaRoutine, HashSet<string>> find) => _changed.TryGetValue(read, out var found) ? found : _changed[read] = find(read);
}

/// <summary>What stands in a module, by its name.</summary>
internal sealed class VbaListed(VbaModule module, VbaHead head)
{
    public ILookup<string, VbaTypeText> Types { get; } = head.Types.ToLookup(t => t.Name, StringComparer.OrdinalIgnoreCase);

    public ILookup<string, VbaProcedure> Procedures { get; } = module.Procedures.ToLookup(p => p.Name, StringComparer.OrdinalIgnoreCase);

    public ILookup<string, (VbaVariable Variable, bool IsPublic)> Variables { get; } = head.Variables.ToLookup(v => v.Variable.Name, StringComparer.OrdinalIgnoreCase);

    public ILookup<string, (VbaVariable As, VbaExpr Value, bool IsPublic)> Constants { get; } = head.Constants.ToLookup(c => c.As.Name, StringComparer.OrdinalIgnoreCase);
}

/// <summary>What the modules of a project have for each other.</summary>
internal sealed class VbaNames
{
    public VbaNames(VbaProject project, VbaReading reading)
    {
        Project = project;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in project.Modules.Where(m => seen.Add(m.Name)))
        {
            var head = reading.HeadOf(m);
            Enums.UnionWith(head.Enums);
            // The lists of constants of a class are for everybody; what else it has belongs to the things of it.
            var names = head.Constants.Where(c => c.IsPublic).Select(c => c.As.Name);
            if (m.Kind == VbaModuleKind.Standard)
            {
                names = names.Concat(m.Procedures.Where(p => !p.IsPrivate).Select(p => p.Name)).Concat(head.Variables.Where(v => v.IsPublic).Select(v => v.Variable.Name));
                foreach (var type in head.Types.Where(t => t.IsPublic).Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    (Types.TryGetValue(type, out var having) ? having : Types[type] = []).Add(m);
                }
            }
            else if (m.Kind is VbaModuleKind.Class or VbaModuleKind.Form)
            {
                Members.UnionWith(m.Procedures.Where(p => !p.IsPrivate).Select(p => p.Name).Concat(head.Variables.Where(v => v.IsPublic).Select(v => v.Variable.Name)));
                AnyDefault |= m.DefaultMember is not null;
                AnyEach |= m.EachMember is not null;
                if (m.Kind == VbaModuleKind.Form)
                {
                    AnyWindow = true;
                    Members.UnionWith((m.Form?.Window.All ?? []).Skip(1).Select(c => c.Name));
                }
            }
            foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                (Public.TryGetValue(name, out var list) ? list : Public[name] = []).Add(m);
            }
        }
    }

    public VbaProject Project { get; }

    public Dictionary<string, List<VbaModule>> Public { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, List<VbaModule>> Types { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Enums { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Members { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool AnyDefault { get; }

    public bool AnyEach { get; }

    public bool AnyWindow { get; }
}
