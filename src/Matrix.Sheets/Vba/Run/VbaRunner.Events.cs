// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// What starts by itself. A statement that has changed cells tells it at once, before the next one: first the sheet, then the workbook. Which statements tell what was measured in Excel:
/// clearing and new formats by "PasteSpecial" count, other looks, sorting and merging do not; cut cells are told before the place they get to. Only the macro's own workbook hears
/// anything, and only when the user has allowed it for this file.
/// </summary>
public sealed partial class VbaRunner
{
    /// <summary>One change that is made because of another one, and so on. Excel itself breaks down when that never ends.</summary>
    private const int MostNested = 60;

    /// <summary>What a macro says with "Application.EnableEvents"; it holds for the macros after it as well, as in Excel.</summary>
    public bool EventsAreOn { get; internal set; }

    /// <summary>Whether anybody hears of a change on this sheet.</summary>
    private bool IsHeard(Sheet sheet) => EventsAreOn && _program.Hears && sheet.Book == _home.Book && !_isOver && (_program.ChangeOfBook >= 0 || ChangeOf(sheet) >= 0);

    private int ChangeOf(Sheet sheet) => (string?)sheet.Element("sheetPr")?.Attribute("codeName") is { } code && _program.ChangeOfSheets.TryGetValue(code, out var routine) ? routine : -1;

    /// <summary>The content of these cells was changed by a statement.</summary>
    internal void Changed(Sheet sheet, IReadOnlyList<Area> areas)
    {
        if (areas.Count > 0 && IsHeard(sheet))
        {
            // Procedures of this kind belong to no thing; those of windows do.
            if (_frames.Count(x => x.Why == Reason.News && x.Me is null) >= MostNested)
            {
                throw new MacroRefusedException("macro.vba.again");
            }
            Perform(Changing(new VbaRange(this, sheet, areas)));
        }
    }

    internal void Changed(Sheet sheet, Area area) => Changed(sheet, [area]);

    private IEnumerable<Told> Changing(VbaRange cells)
    {
        // Looked up only now: the one before may have moved the cells, or taken the sheet away.
        if (IsStillHeard(cells) && ChangeOf(cells.Sheet) is >= 0 and var own)
        {
            yield return new Told(own, null, Boxed([cells]));
        }
        if (IsStillHeard(cells) && _program.ChangeOfBook is >= 0 and var all)
        {
            yield return new Told(all, null, Boxed([new VbaSheet(cells.Sheet), cells]));
        }
    }

    private bool IsStillHeard(VbaRange cells)
    {
        try
        {
            _ = cells.Areas;
            return IsHeard(cells.Sheet);
        }
        catch (VbaError)
        {
            return false;
        }
    }

    /// <summary>What the procedure that is started is given: the changed cells, and the sheet before them for the workbook.</summary>
    private object?[] GivenAtStart() => _around.Changed is not var (sheet, areas) || _program.Routines[0].Given.Length is not (> 0 and var count) ? []
        : count == 1 ? Boxed([new VbaRange(this, sheet, areas)]) : Boxed([new VbaSheet(sheet), new VbaRange(this, sheet, areas)]);

    // ---- What stays until the next macro ----

    private void Remember(int number)
    {
        if (_around.Memory is { } memory && _program.SharedNames[number] is { } name)
        {
            memory.GiveBack(name, _shared[number]);
        }
    }

    /// <summary>The macro has come to its end: what its modules hold is there for the next one.</summary>
    private void KeepShared()
    {
        if (_around.Memory is not { } memory)
        {
            return;
        }
        if (_isEnded)
        {
            memory.Clear();
            return;
        }
        long size = 0;
        for (var i = 0; i < _shared.Length; i++)
        {
            if (_program.SharedNames[i] is { } name && _shared[i] is { } box)
            {
                memory.Keep(name, box, ref size, _program.Ends);
            }
        }
    }

    private bool _isEnded;
}
