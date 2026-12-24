// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.CompilerServices;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba;

/// <summary>Something a macro would do.</summary>
/// <param name="Act">What it is about.</param>
/// <param name="Weight">How much there is to think about.</param>
/// <param name="Reason">Why it is suspicious; <see cref="VbaReason.None"/> when it is not.</param>
/// <param name="What">The call, program or address, as it is written.</param>
/// <param name="Module">In which module; null when it is about the whole file.</param>
/// <param name="Procedure">In which procedure; null when it stands outside of them.</param>
/// <param name="Line">Where in the text, from 0.</param>
public sealed record VbaFinding(VbaAct Act, VbaWeight Weight, VbaReason Reason, string What, VbaModule? Module, VbaProcedure? Procedure, int Line);

public enum VbaStartKind { Opening, Closing, Event, Click, Button, Ribbon, Shortcut }

/// <summary>How a procedure comes to be run in Excel, besides being chosen from the list of macros.</summary>
/// <param name="Module">Where it is.</param>
/// <param name="Procedure">Which one.</param>
/// <param name="Kind">How.</param>
/// <param name="Sheet">The sheet with the button.</param>
/// <param name="Keys">What is pressed.</param>
public sealed record VbaStart(VbaModule Module, VbaProcedure Procedure, VbaStartKind Kind, Sheet? Sheet = null, string? Keys = null)
{
    /// <summary>Nobody has to press anything for it.</summary>
    public bool IsByItself => Kind is VbaStartKind.Opening or VbaStartKind.Closing or VbaStartKind.Event;
}

public enum VbaVerdict
{
    /// <summary>Nothing in them reaches out of the workbook, as far as can be seen.</summary>
    Calm,

    /// <summary>They reach out, or not all of them could be read.</summary>
    Caution,

    /// <summary>There is something in them that harmful macros do.</summary>
    Alarm,

    /// <summary>Nothing of them could be read.</summary>
    Unreadable,
}

/// <summary>
/// What the macros of a workbook would do in Excel, as far as their text tells. Nothing of them is run for it. It can be deceived
/// by somebody who takes pains, so it never says that a macro is safe, only what was seen in it.
/// </summary>
public sealed class VbaReport
{
    /// <summary>More places than these are counted but not listed.</summary>
    public const int MaxFindings = 3_000;

    private static readonly ConditionalWeakTable<OoxmlPackage, VbaReport> Known = [];

    /// <summary>The macros; null when there are only macro sheets of the old kind.</summary>
    public VbaProject? Project { get; init; }

    /// <summary>In the order of the texts. What stays in the workbook is listed once for each procedure.</summary>
    public required IReadOnlyList<VbaFinding> Findings { get; init; }

    /// <summary>How often each act was seen, also beyond what is listed.</summary>
    public required IReadOnlyDictionary<VbaAct, int> Counts { get; init; }

    public required IReadOnlyList<VbaStart> Starts { get; init; }

    /// <summary>Names of calls this program does not know, the most frequent ones first.</summary>
    public required IReadOnlyList<string> Unknown { get; init; }

    /// <summary>How many statements there are, and in how many of them everything is known.</summary>
    public required (int All, int Known) Statements { get; init; }

    /// <summary>Sheets with macros from the time before VBA. They cannot be shown here.</summary>
    public int OldSheets { get; init; }

    public VbaWeight Weight => Findings.Count == 0 ? VbaWeight.Inside : Findings.Max(f => f.Weight);

    public VbaVerdict Verdict => Weight == VbaWeight.Suspicious ? VbaVerdict.Alarm : Project is null or { IsUnreadable: true } ? VbaVerdict.Unreadable : Weight == VbaWeight.Outside || !IsComplete || IsUnclear ? VbaVerdict.Caution : VbaVerdict.Calm;

    /// <summary>Something starts by itself, and among the macros are calls that this program does not know, or that may lead to other files.</summary>
    private bool IsUnclear => Starts.Any(s => s.IsByItself) && (Weight == VbaWeight.Mild || Unknown.Count > 0);

    /// <summary>Everything could be read, so that what is not in the report was not seen either.</summary>
    public bool IsComplete => Project is { IsWhole: true };

    /// <summary>There is nothing in it that could ever be run.</summary>
    public bool IsEmpty => OldSheets == 0 && Project is { IsWhole: true, OnlyTranslated.Count: 0 } p && p.Modules.All(m => !m.HasCode);

    public IReadOnlyList<VbaReason> Reasons => [.. Findings.Where(f => f.Reason != VbaReason.None).Select(f => f.Reason).Distinct().Order()];

    /// <summary>What there is to say about the macros of a workbook; null when it has none at all.</summary>
    public static VbaReport? Of(Workbook book)
    {
        if (book.Package is not { MainPart: { } main } package)
        {
            return null;
        }
        var old = package.Rels(main).Count(r => r.Kind is "xlMacrosheet" or "xlIntlMacrosheet");
        if (VbaProject.PartOf(book) is null && old == 0)
        {
            return null;
        }
        return Known.GetValue(package, _ =>
        {
            try
            {
                return new VbaAnalyzer(VbaProject.Of(book), VbaStarts.Of(book), old).Report();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // Whatever somebody has thought of to trip this up, the workbook itself has to open; and the macros count as not read.
                return new VbaAnalyzer(VbaProject.Unreadable, [], old).Report();
            }
        });
    }

    /// <summary>The same for macros that are not in a workbook.</summary>
    public static VbaReport Of(VbaProject project) => new VbaAnalyzer(project, [], 0).Report();
}
