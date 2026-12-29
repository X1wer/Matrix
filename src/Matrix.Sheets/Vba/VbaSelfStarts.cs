// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba.Run;

namespace Matrix.Sheets.Vba;

/// <summary>When something starts by itself here. Everything else Excel would start by itself (closing, saving, printing, going to another cell…) never does.</summary>
public enum VbaMoment
{
    /// <summary>The file was opened, and the user has said yes to what starts by itself.</summary>
    Opening,

    /// <summary>The content of cells was changed.</summary>
    Change,
}

/// <summary>A procedure Excel would start by itself.</summary>
/// <param name="Module">Where it is.</param>
/// <param name="Procedure">Which one.</param>
/// <param name="Moment">When it starts here; null when it never does.</param>
/// <param name="Sheet">The sheet it is about; null when it is about the whole workbook.</param>
public sealed record VbaSelfStart(VbaModule Module, VbaProcedure Procedure, VbaMoment? Moment, Sheet? Sheet)
{
    /// <summary>Why it cannot run here; null when it can.</summary>
    public VbaProblem? Problem { get; init; }

    /// <summary>It, or what it calls, has windows of its own.</summary>
    public bool HasWindows { get; init; }

    public bool Runs => Moment is not null && Problem is null;
}

/// <summary>
/// What would start by itself in a workbook. Finding it out runs nothing. Whether any of it may run is up to the user, anew each time the file is opened: that is never written into the
/// settings, and nothing here asks for it.
/// </summary>
public sealed class VbaSelfStarts
{
    private readonly Workbook _book;
    private readonly VbaProject _project;

    /// <summary>
    /// So many procedures are gone through in all: this is done when a file is opened, before anybody has agreed to anything, and each of a hundred sheets may call the same thousand procedures.
    /// </summary>
    private const long MostSpent = 20_000;

    private readonly VbaSelfStart _first;
    private readonly Dictionary<VbaSelfStart, VbaProgram> _programs = new(ReferenceEqualityComparer.Instance);

    /// <param name="book">The workbook.</param>
    /// <param name="project">Its macros.</param>
    /// <param name="all">As they are found.</param>
    private VbaSelfStarts(Workbook book, VbaProject project, IReadOnlyList<VbaSelfStart> all) =>
        (_book, _project, _first, All) = (book, project, all[0], [.. all.OrderBy(s => s.Runs ? 0 : 1).ThenBy(s => s.Moment ?? (VbaMoment)9)]);

    /// <summary>All of them, those that run here first.</summary>
    public IReadOnlyList<VbaSelfStart> All { get; }

    public IEnumerable<VbaSelfStart> Running => All.Where(s => s.Runs);

    /// <summary>Something of it can run here.</summary>
    public bool CanRun => All.Any(s => s.Runs);

    public bool HearsChanges => All.Any(s => s.Runs && s.Moment == VbaMoment.Change);

    /// <summary>What a workbook has of this kind; null when there is nothing at all.</summary>
    public static VbaSelfStarts? Of(Workbook book) => VbaProject.Of(book) is { } project && VbaReport.Of(book) is { } report ? Of(book, project, report) : null;

    internal static VbaSelfStarts? Of(Workbook book, VbaProject project, VbaReport report)
    {
        var found = report.Starts.Where(s => s.IsByItself && s.Module.Kind is VbaModuleKind.Standard or VbaModuleKind.Document).DistinctBy(s => (s.Module.Name.ToUpperInvariant(), s.Procedure.Name.ToUpperInvariant())).ToList();
        long spent = 0;
        var reading = new VbaReading().Within(VbaReading.MostForAll);
        var all = found.Select(s => Describe(book, project, s, reading, ref spent)).ToList();
        return all.Count == 0 ? null : new VbaSelfStarts(book, project, all);
    }

    private static VbaSelfStart Describe(Workbook book, VbaProject project, VbaStart start, VbaReading reading, ref long spent)
    {
        var (module, p) = (start.Module, start.Procedure);
        VbaMoment? moment = (p.Name.ToUpperInvariant(), module.Kind, module.IsOfBook) switch
        {
            ("WORKBOOK_OPEN", VbaModuleKind.Document, true) => VbaMoment.Opening,
            // Only this very name; "auto_open_2" is started by nobody.
            ("AUTO_OPEN", VbaModuleKind.Standard, _) => VbaMoment.Opening,
            ("WORKSHEET_CHANGE", VbaModuleKind.Document, false) or ("WORKBOOK_SHEETCHANGE", VbaModuleKind.Document, true) => VbaMoment.Change,
            _ => null,
        };
        var sheet = module is { Kind: VbaModuleKind.Document, IsOfBook: false } ? VbaRunner.SheetNamed(book, module.Name) : null;
        if (moment == VbaMoment.Change && !module.IsOfBook && sheet is null)
        {
            // The sheet it belonged to is gone, and with it everything that could start it.
            moment = null;
        }
        if (moment is null)
        {
            return new VbaSelfStart(module, p, null, sheet);
        }
        if (spent >= MostSpent)
        {
            return new VbaSelfStart(module, p, moment, sheet) { Problem = new VbaProblem(module.Name, p.Line, 0, 0, "macro.vba.tooMany") };
        }
        if (reading.IsOver)
        {
            return new VbaSelfStart(module, p, moment, sheet) { Problem = new VbaProblem(module.Name, p.Line, 0, 0, "macro.vba.tooLong") };
        }
        var compiler = new VbaCompiler(project, book, reading);
        var program = compiler.Compile(module, p, null, true);
        spent += compiler.Spent;
        return new VbaSelfStart(module, p, moment, sheet) { Problem = program.Problems.FirstOrDefault(), HasWindows = program.HasWindows };
    }

    /// <summary>The procedures that hear of changes.</summary>
    internal IEnumerable<VbaSelfStart> Listening => All.Where(s => s.Runs && s.Moment == VbaMoment.Change);

    /// <summary>One of them, ready to run.</summary>
    public VbaProgram Read(VbaSelfStart start)
    {
        if (!_programs.TryGetValue(start, out var program))
        {
            _programs[start] = program = new VbaCompiler(_project, _book).Compile(start.Module, start.Procedure, this, true);
        }
        return program;
    }

    /// <summary>A macro the user starts, together with what the changes it makes would start.</summary>
    public VbaProgram Read(VbaModule module, VbaProcedure procedure) => new VbaCompiler(_project, _book).Compile(module, procedure, this);

    /// <summary>What was asked about: the same texts, and nothing else, are what may start. A sheet that is gone does not make it different.</summary>
    public string Digest => VbaProgram.DigestOf(_project, _first.Module, _first.Procedure) + All.Count.ToString(CultureInfo.InvariantCulture);
}
