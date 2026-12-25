// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Vba.Forms;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// Windows of the macros. The module of a window is a class whose name stands for a thing that is there without having been made; besides what its author has written it has what every window
/// has, and everything that stands on it.
/// </summary>
internal sealed partial class VbaCompiler
{
    /// <summary>Something every window has, or a control on it: named alone in the module of the window, it is that of "Me".</summary>
    private sealed record OnWindow(VbaMember Member) : Meaning;

    /// <summary>There are windows in the project: what is on them counts when nobody knows what a variable holds.</summary>
    private bool _anyWindow;

    /// <summary>Whether its author has written this member, and it is not one all windows have.</summary>
    private bool IsWritten(VbaUserClass c, string name) => c.Window is null || OfModule(_classes[c], name, own: false) is not (null or OnWindow);

    /// <summary>What the class of a window can do: checked here, before anything of it is made.</summary>
    private void Dress(Source source, VbaUserClass made)
    {
        if (source.Module.Form is not { IsWhole: true } design)
        {
            Problem(source.Module, default, "macro.vba.form", source.Module.Name);
        }
        else if (design.Window.All.FirstOrDefault(c => c.Kind == VbaControlKind.Other) is { } other)
        {
            // It belongs to another program, which would have to be started for it.
            Problem(source.Module, default, "macro.vba.control", source.Module.Name + "." + other.Name);
        }
        else
        {
            VbaClasses.Dress(made, design);
        }
    }

    /// <summary>The procedures that hear what happens on a window: "Button1_Click". They may all be come to as soon as there is such a window.</summary>
    private void Listens(Source source, VbaUserClass made, VbaForm design)
    {
        _program.HasWindows = true;
        var kinds = new Dictionary<string, VbaControlKind>(StringComparer.OrdinalIgnoreCase) { ["UserForm"] = VbaControlKind.Form };
        foreach (var c in design.Window.All.Where(c => c.Kind is not (VbaControlKind.Form or VbaControlKind.Page)))
        {
            kinds.TryAdd(c.Name, c.Kind);
        }
        foreach (var p in source.Module.Procedures.Where(p => p.Kind == VbaProcedureKind.Sub))
        {
            var cut = p.Name.LastIndexOf('_');
            if (cut <= 0 || !kinds.TryGetValue(p.Name[..cut], out var kind) || p.Name[(cut + 1)..] is var name && name.ToUpperInvariant() is "INITIALIZE" or "TERMINATE" && kind == VbaControlKind.Form)
            {
                // For a control that is not there any more, for example: nobody ever calls it.
                continue;
            }
            var at = new VbaSpot(p.Line, 0, 0);
            if (!VbaFormEvents.For(kind).TryGetValue(name, out var takes))
            {
                if (VbaFormEvents.IsLeftOut(kind, name) && NumberOf(source, p, at) is { } unheard && _read[unheard]!.Body.Count > 0)
                {
                    Problem(source.Module, at, "macro.vba.unsupported", p.Name);
                }
                continue;
            }
            if (NumberOf(source, p, at) is { } number && _read[number]!.Body.Count > 0)
            {
                if (!VbaFormEvents.Fits(takes, _program.Routines[number].Given))
                {
                    Problem(source.Module, at, "macro.vba.arguments", p.Name);
                }
                made.Told[(p.Name[..cut], name)] = number;
            }
        }
    }

    /// <summary>A variable "WithEvents" for a control: one class can hear many of them in this way.</summary>
    private Dictionary<string, int> HeardOf(Source source, VbaVariable variable, VbaControlKind kind)
    {
        var hears = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var before = variable.Name + "_";
        foreach (var p in source.Module.Procedures.Where(p => p.Kind == VbaProcedureKind.Sub && p.Name.StartsWith(before, StringComparison.OrdinalIgnoreCase)))
        {
            var (name, at) = (p.Name[before.Length..], new VbaSpot(p.Line, 0, 0));
            if (VbaFormEvents.IsOfWindow(name) || !VbaFormEvents.For(kind).TryGetValue(name, out var takes))
            {
                if (VbaFormEvents.IsLeftOut(kind, name))
                {
                    Problem(source.Module, at, "macro.vba.unsupported", p.Name);
                }
                continue;
            }
            if (NumberOf(source, p, at) is { } number)
            {
                if (!VbaFormEvents.Fits(takes, _program.Routines[number].Given))
                {
                    Problem(source.Module, at, "macro.vba.arguments", p.Name);
                }
                hears[name] = number;
            }
        }
        _program.Tells = true;
        return hears;
    }
}
