// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>
/// The protection of sheets and of the workbook: what it lets through, putting it on and taking it off. Everything that changes a workbook asks here. What Excel
/// lets through was asked of Excel itself, for each permission by itself (<c>Samples/protection-by-excel.txt</c>).
/// </summary>
public sealed partial class Editor
{
    // ---- What may be done ----

    /// <summary>The sheet is protected, also for the one who is at work.</summary>
    private bool IsGuarded(Sheet sheet) => sheet.IsProtected && !(IsFenced && sheet.IsOpenToMacros);

    private bool IsShut(Sheet sheet, Permissions may) => IsGuarded(sheet) && !sheet.Lock.May.HasFlag(may);

    private static EditRefusedException Shut(Sheet sheet) => new(sheet.Lock.HasPassword ? "refused.protectedPassword" : "refused.protected");

    /// <summary>For what no protected sheet lets through, whatever is allowed on it.</summary>
    private void CheckOpen(Sheet sheet)
    {
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        if (IsGuarded(sheet))
        {
            throw Shut(sheet);
        }
    }

    /// <summary>For what one of the permissions lets through.</summary>
    private void CheckMay(Sheet sheet, Permissions may)
    {
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        if (IsShut(sheet, may))
        {
            throw Shut(sheet);
        }
    }

    /// <summary>Rows and columns: whole ones only, and what is taken out must not have a locked cell in it.</summary>
    private void CheckLines(StructureEdit edit)
    {
        var sheet = edit.Sheet;
        if (!IsGuarded(sheet))
        {
            return;
        }
        var may = (edit.Rows, edit.Count > 0) switch { (true, true) => Permissions.InsertRows, (true, false) => Permissions.DeleteRows, (false, true) => Permissions.InsertColumns, _ => Permissions.DeleteColumns };
        if (edit.Within is not null || !sheet.Lock.May.HasFlag(may) || edit.Count < 0 && HasLocked(sheet, edit.Rows ? RowsOf(edit.Span.Row1, edit.Span.Row2) : ColsOf(edit.Span.Col1, edit.Span.Col2)))
        {
            throw Shut(sheet);
        }
    }

    /// <summary>Whether one of the cells is locked, and in no range that is open to everybody.</summary>
    private bool HasLocked(Sheet sheet, Area area)
    {
        var known = new Dictionary<int, bool>();
        bool IsLocked(int style)
        {
            if (!known.TryGetValue(style, out var locked))
            {
                known[style] = locked = Book.Styles[style].Locked;
            }
            return locked;
        }
        long filled = 0;
        foreach (var (row, col, cell) in sheet.Cells.In(area))
        {
            filled++;
            if (IsLocked(cell.Style) && !sheet.Lock.IsFree(row, col))
            {
                return true;
            }
        }
        if (filled == area.Count)
        {
            return false;
        }
        // The empty ones look like their row, or else like their column.
        const int Few = 200_000;
        if (area.Count <= Few)
        {
            for (var r = area.Row1; r <= area.Row2; r++)
            {
                for (var c = area.Col1; c <= area.Col2; c++)
                {
                    if (IsLocked(sheet.StyleAt(r, c)) && !sheet.Lock.IsFree(r, c))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
        // Of very many it is enough that there may be a locked one among them.
        return sheet.Cells.Rows(area.Row1, area.Row2).Any(r => r.Data.Props.Style is { } s && IsLocked(s)) || Enumerable.Range(area.Col1, area.Cols).Any(c => IsLocked(sheet.ColumnAt(c)?.Style ?? 0));
    }

    /// <summary>The formula of the cell is not to be seen as long as the sheet is protected.</summary>
    public bool IsFormulaHidden(Sheet sheet, int row, int col) => IsGuarded(sheet) && Book.Styles[sheet.StyleAt(row, col)].HidesFormula;

    /// <summary>The same for a formula that stands somewhere.</summary>
    internal static bool IsHidden(Formulas.Formula f) => f.Sheet is { IsProtected: true } sheet && sheet.Book.Styles[sheet.StyleAt(f.Row, f.Col)].HidesFormula;

    /// <summary>A cell as it may be copied: of a hidden formula only the result.</summary>
    private Cell? Seen(Sheet sheet, int row, int col) => sheet.Cells.Get(row, col) is not { } cell ? null : cell.Formula is not null && IsFormulaHidden(sheet, row, col) ? new Cell(cell.Value, null, cell.Style) : cell;

    /// <summary>
    /// On a protected sheet a cell stays as open or as shut as it was, whatever comes into it; and it keeps its looks where those may not be changed. Null when there is
    /// nothing to look after; otherwise to be called when everything has been put in.
    /// </summary>
    private Action? LocksOf(Sheet sheet, IReadOnlyList<Area> areas)
    {
        if (!IsGuarded(sheet))
        {
            return null;
        }
        var looks = !sheet.Lock.May.HasFlag(Permissions.Cells);
        var before = new Dictionary<CellPos, int>();
        foreach (var a in areas)
        {
            // Whole columns: what stands there, and what may come there from a copy, lies in the part that is used.
            var part = a.IsWholeCols || a.IsWholeRows ? a.Intersect(sheet.UsedArea) : a;
            for (var r = part?.Row1 ?? 0; part is not null && r <= part.Value.Row2; r++)
            {
                for (var c = part.Value.Col1; c <= part.Value.Col2; c++)
                {
                    before[new(r, c)] = sheet.StyleAt(r, c);
                }
            }
        }
        return () =>
        {
            foreach (var (at, was) in before)
            {
                var now = sheet.StyleAt(at.Row, at.Col);
                var (old, look) = (Book.Styles[was], Book.Styles[now]);
                var want = looks ? was : old.Locked == look.Locked && (look.HidesFormula || !old.HidesFormula) ? now : Book.Styles.With(now, new StyleChange { Locked = old.Locked, HidesFormula = old.HidesFormula || look.HidesFormula });
                if (want != now)
                {
                    Book.Put(sheet, at.Row, at.Col, sheet.Cells.Get(at.Row, at.Col)?.WithStyle(want) ?? new Cell(CellValue.Empty, null, want));
                }
            }
        };
    }

    // ---- Putting it on and taking it off ----

    /// <summary>
    /// Protects a sheet: from now on only cells that are not locked can be written into, and only what is allowed can be done. With a password only who knows it can
    /// take the protection off again. The password goes nowhere: neither into a recording nor into the steps that can be undone.
    /// </summary>
    /// <param name="sheet">The sheet.</param>
    /// <param name="may">What can be done nevertheless.</param>
    /// <param name="password">The password, if there is to be one.</param>
    /// <param name="open">It is meant for people only: macros can do everything. Like in Excel this is forgotten when the workbook is closed.</param>
    public void Protect(Sheet sheet, Permissions may, string? password = null, bool open = false)
    {
        password = string.IsNullOrEmpty(password) ? null : password;
        using var note = Note(sheet, [], () => password is null ? new ProtectStep([.. Enum.GetValues<Permissions>().Where(p => p is not (Permissions.None or Permissions.All) && may.HasFlag(p))]) : new SkippedStep("record.password"));
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        if (sheet.IsProtected)
        {
            throw new EditRefusedException("refused.isProtected");
        }
        CheckLength(password);
        var old = sheet.Element("sheetProtection");
        var now = Again(SheetLock.Write(may, password, old), sheet.LastLock, "", password);
        Do("undo.protect", sheet, Area.Of(0, 0), () => Book.SetLock(sheet, now, open));
    }

    /// <summary>Takes the protection off a sheet; with a wrong password it stays.</summary>
    public void Unprotect(Sheet sheet, string? password = null)
    {
        var old = sheet.Element("sheetProtection");
        using var note = Note(sheet, [], () => sheet.Lock.HasPassword ? new SkippedStep("record.password") : new UnprotectStep());
        if (!sheet.IsProtected)
        {
            note?.Keep();
            return;
        }
        CheckPassword(old, "", password);
        sheet.LastLock = old;
        Do("undo.unprotect", sheet, Area.Of(0, 0), () => Book.SetLock(sheet, null, sheet.IsOpenToMacros));
    }

    /// <summary>Protects the sheets of the workbook: none can be added, taken out, renamed, moved, hidden or shown.</summary>
    public void ProtectBook(string? password = null)
    {
        password = string.IsNullOrEmpty(password) ? null : password;
        var home = Home;
        using var note = Note(home, [], () => password is null ? new ProtectBookStep(true) : new SkippedStep("record.password"));
        if (Book.IsStructureLocked)
        {
            throw new EditRefusedException("refused.isProtected");
        }
        CheckLength(password);
        var old = Book.Lock;
        var now = new XElement(Sheet.Ns + "workbookProtection", PasswordSum.Make(password, "workbook"), old?.Attributes().Where(a => a.Name.LocalName is not "lockStructure" && !a.Name.LocalName.StartsWith("workbook", StringComparison.Ordinal)), new XAttribute("lockStructure", 1));
        now = Again(now, Book.LastLock, "workbook", password);
        Do("undo.protectBook", home, Area.Of(0, 0), () => Book.SetLock(BookLocked(now), now));
    }

    public void UnprotectBook(string? password = null)
    {
        var old = Book.Lock;
        using var note = Note(Home, [], () => PasswordSum.IsIn(old, "workbook") ? new SkippedStep("record.password") : new ProtectBookStep(false));
        if (!Book.IsStructureLocked)
        {
            note?.Keep();
            return;
        }
        CheckPassword(old, "workbook", password);
        Book.LastLock = old;
        // What else stands there (the lock of a list of changes) is not ours.
        var rest = new XElement(old!.Name, old.Attributes().Where(a => a.Name.LocalName is not ("lockStructure" or "lockWindows") && !a.Name.LocalName.StartsWith("workbook", StringComparison.Ordinal)));
        var now = rest.HasAttributes ? rest : null;
        Do("undo.unprotectBook", Home, Area.Of(0, 0), () => Book.SetLock(BookLocked(now), now));
    }

    private Sheet Home => Book.Sheets.FirstOrDefault(s => s.State == SheetState.Visible) ?? Book.Sheets[0];

    private XElement BookLocked(XElement? protection)
    {
        var xml = new XElement(Book.Xml ?? Book.Package?.Xml(Book.Package.MainPart!) ?? new XElement(Sheet.Ns + "workbook", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs.NamespaceName)));
        XlsxWriter.Place(xml, protection, "workbookProtection");
        return xml;
    }

    private static void CheckLength(string? password)
    {
        if (password is { Length: > PasswordSum.Longest })
        {
            throw new EditRefusedException("refused.passwordLong", PasswordSum.Longest);
        }
    }

    private static void CheckPassword(XElement? protection, string prefix, string? password)
    {
        if (!PasswordSum.IsIn(protection, prefix))
        {
            return;
        }
        switch (string.IsNullOrEmpty(password) ? PasswordAnswer.Wrong : PasswordSum.Check(protection, prefix, password))
        {
            case PasswordAnswer.Wrong: throw new EditRefusedException(string.IsNullOrEmpty(password) ? "refused.passwordNeeded" : "refused.passwordWrong");
            case PasswordAnswer.Unknown: throw new EditRefusedException("refused.passwordKind");
        }
    }

    /// <summary>
    /// The same password as before gets the same sum as before. So a macro that opens a sheet, works on it and shuts it again leaves it as locked as it was, and
    /// what it did can be undone without the password.
    /// </summary>
    private static XElement Again(XElement now, XElement? last, string prefix, string? password)
    {
        if (password is null || last is null || !PasswordSum.IsIn(last, prefix) || PasswordSum.Check(last, prefix, password) != PasswordAnswer.Right)
        {
            return now;
        }
        PasswordSum.Copy(last, now, prefix);
        return now;
    }
}
