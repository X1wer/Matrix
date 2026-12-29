// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// A macro of Excel, made ready to run here: it and every procedure it can come to. If there is anything in them that this program
/// does not know, or that would reach out of the workbook, the macro does not start at all, and <see cref="Problems"/> says why.
/// </summary>
public sealed class VbaProgram
{
    /// <summary>More reasons than these are not collected.</summary>
    public const int MostProblems = 50;

    private readonly Func<string> _digest;

    internal VbaProgram(VbaModule module, VbaProcedure procedure, Func<string> digest)
    {
        (Module, Procedure, _digest) = (module, procedure, digest);
    }

    public VbaModule Module { get; }

    public VbaProcedure Procedure { get; }

    /// <summary>
    /// The user's consent is for this: the macro by its name, and all texts of the project, for it can call the others. Any change
    /// makes another one of it.
    /// </summary>
    public string Digest => field ??= _digest();

    /// <summary>Why it cannot run here; empty when it can.</summary>
    public IReadOnlyList<VbaProblem> Problems { get; internal set; } = [];

    public bool CanRun => Problems.Count == 0;

    /// <summary>The names of the other procedures it can come to.</summary>
    public IReadOnlyList<string> Calls => [.. Routines.Skip(1).Select(r => r.Name)];

    internal List<VbaRoutineCode> Routines { get; } = [];

    /// <summary>One of its classes has a procedure for the end of its things: it has to be known when nobody holds them any more.</summary>
    internal bool Ends { get; set; }

    /// <summary>Things of its classes tell what happens to them.</summary>
    internal bool Tells { get; set; }

    /// <summary>It opens windows of its own.</summary>
    public bool HasWindows { get; internal set; }

    /// <summary>The variables that belong to the modules.</summary>
    internal List<VbaSlot> Shared { get; } = [];

    /// <summary>What each of them is called, with its module (and its procedure) before it; null for one that is not kept from one macro to the next.</summary>
    internal List<string?> SharedNames { get; } = [];

    internal void AddShared(VbaSlot slot, string? name)
    {
        Shared.Add(slot);
        SharedNames.Add(name);
    }

    /// <summary>The procedures that hear when cells are changed: those of the sheets, by the names of their modules, and that of the workbook. Only there when the user has allowed them.</summary>
    internal Dictionary<string, int> ChangeOfSheets { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal int ChangeOfBook { get; set; } = -1;

    internal bool Hears => ChangeOfBook >= 0 || ChangeOfSheets.Count > 0;

    /// <summary>Whether a procedure is a macro: something the user can start.</summary>
    public static bool IsMacro(VbaModule module, VbaProcedure p) => p is { Kind: VbaProcedureKind.Sub, NeedsValues: false } && module.Kind is VbaModuleKind.Standard or VbaModuleKind.Document;

    /// <summary>Looks at a macro. Never throws, whatever is in it; nothing of it runs.</summary>
    public static VbaProgram Read(Workbook book, VbaModule module, VbaProcedure procedure)
    {
        var project = VbaProject.Of(book) ?? VbaProject.Unreadable;
        return new VbaCompiler(project, book).Compile(module, procedure);
    }

    /// <summary>The macro a button or a picture names: "[0]!Module1.Macro1".</summary>
    public static (VbaModule Module, VbaProcedure Procedure)? Find(Workbook book, string? macro)
    {
        if (VbaStarts.NameOf(macro) is not { } name || VbaProject.Of(book) is not { } project)
        {
            return null;
        }
        var dot = name.LastIndexOf('.');
        var (of, called) = dot > 0 ? (name[..dot], name[(dot + 1)..]) : (null, name);
        var found = (from m in project.Modules
                     where of is null ? m.Kind == VbaModuleKind.Standard : string.Equals(m.Name, of, StringComparison.OrdinalIgnoreCase)
                     from p in m.Procedures
                     where string.Equals(p.Name, called, StringComparison.OrdinalIgnoreCase) && p.Kind == VbaProcedureKind.Sub
                     select (m, p)).Take(2).ToList();
        // Two of the same name: nobody can tell which one is meant.
        return found is [var one] ? one : null;
    }

    internal static string DigestOf(VbaProject project, VbaModule module, VbaProcedure procedure) =>
        Recording.DigestOf("vba:" + module.Name + "." + procedure.Name + "\n" + string.Concat(project.Modules.Select(m => m.Name.Length + ":" + m.Name + (int)m.Kind + m.Text.Length + ":" + m.Text + Marks(m))));

    /// <summary>What is not seen in the text of a class, and still says what it does; for a window, everything about its look: another button in the place of one is another macro.</summary>
    private static string Marks(VbaModule m) => m.Kind == VbaModuleKind.Form ? "|" + m.Form?.Mark + "|" + (m.EachMember is null ? "" : m.EachMember + "|") : m.Kind != VbaModuleKind.Class || m is { IsPredeclared: false, DefaultMember: null, EachMember: null } ? "" : $"|{m.IsPredeclared}|{m.DefaultMember}|{m.EachMember}|";
}
