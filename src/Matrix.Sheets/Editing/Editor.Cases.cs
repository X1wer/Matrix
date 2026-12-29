// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What showing a case would do to one cell.</summary>
/// <param name="At">The cell.</param>
/// <param name="Now">What stands there.</param>
/// <param name="Then">What would stand there.</param>
/// <param name="IsFormula">A formula stands there, and it is left alone unless the user says otherwise.</param>
/// <param name="IsUnclear">The case has a formula for it, and none ever comes out of a case.</param>
public sealed record CaseChange(CellPos At, CellValue Now, CellValue Then, bool IsFormula, bool IsUnclear)
{
    public bool IsSame => Now == Then;
}

/// <summary>What showing a case would do, before it is done.</summary>
/// <param name="Cells">Its cells.</param>
/// <param name="Results">What would come out in the cells that were asked for: now, and then.</param>
/// <param name="KeepsOriginal">The numbers of now are in no case: they are put into one of their own first.</param>
/// <param name="Loses">The numbers of now are in no case, and there already is one with older ones: only undoing brings these back.</param>
public sealed record CasePreview(IReadOnlyList<CaseChange> Cells, IReadOnlyList<(CellPos At, CellValue Now, CellValue Then)> Results, bool KeepsOriginal, bool Loses);

/// <summary>Cases: values for some cells under a name, to be looked at one after the other and beside each other (the scenarios of Excel).</summary>
public sealed partial class Editor
{
    private void CheckCases(Sheet sheet)
    {
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        CheckMay(sheet, Permissions.Scenarios);
    }

    private static List<CellPos> Tidy(Sheet sheet, IEnumerable<CellPos> cells) => [.. cells.Select(p => First(sheet, p)).Distinct()];

    /// <summary>Whether a case could change the cell: it holds no formula, and shows no part of the result of one.</summary>
    public static bool CanBeInCase(Sheet sheet, CellPos at) => sheet.IsWorksheet && First(sheet, at) is var p && FormulaTrace.OwnerOf(sheet, p.Row, p.Col) is null;

    /// <summary>Keeps values for some cells under a name; one of that name gets the new ones.</summary>
    /// <param name="sheet">The sheet with the cells.</param>
    /// <param name="name">What it is called.</param>
    /// <param name="cells">The cells and their values; null: what they hold now.</param>
    /// <param name="comment">Something about it.</param>
    /// <param name="instead">The name it had until now.</param>
    public void SaveCase(Sheet sheet, string name, IReadOnlyList<(CellPos At, CellValue? Value)> cells, string comment = "", string? instead = null)
    {
        name = name.Trim();
        using var note = Note(sheet, [], () => new CaseStep(name, [.. cells.Select(c => new CaseValue(c.At, c.Value is { } v ? Written(sheet, First(sheet, c.At), v, System.Globalization.CultureInfo.InvariantCulture) : null))], comment.Length > 0 ? comment : null) { Instead = instead });
        CheckCases(sheet);
        if (name.Length is 0 or > SheetCases.MostLetters)
        {
            throw new EditRefusedException("refused.caseName");
        }
        var all = new List<CaseCell>();
        foreach (var (given, value) in cells)
        {
            var at = First(sheet, given);
            if (all.Exists(c => c.At == at))
            {
                continue;
            }
            if (!CanBeInCase(sheet, at))
            {
                throw new EditRefusedException("refused.caseFormula", at);
            }
            var v = value ?? sheet.ValueAt(at.Row, at.Col);
            if (v is { IsText: true, Text.Length: > 32767 })
            {
                throw new EditRefusedException("refused.caseText", at);
            }
            all.Add(new CaseCell(at, Written(sheet, at, v)));
        }
        if (all.Count is 0 or > SheetCases.MostCells)
        {
            throw new EditRefusedException(all.Count == 0 ? "refused.caseEmpty" : "refused.caseMany", SheetCases.MostCells);
        }
        var old = instead is null ? null : sheet.Cases.Named(instead) ?? throw new EditRefusedException("refused.caseGone", instead);
        var other = sheet.Cases.Named(name);
        if (other is not null && old is not null && !ReferenceEquals(other, old))
        {
            throw new EditRefusedException("refused.caseTwice", other.Name);
        }
        if (other is null && old is null && sheet.Cases.All.Count >= SheetCases.MostCases)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        old ??= other;
        if (old is not null)
        {
            CheckCase(sheet, old);
        }
        note?.Keep();
        ChangeCases("undo.case", sheet, e => PutCase(e, old, name, all, comment));
    }

    /// <summary>A text that would be read as something else gets a sign in front, as one would type it.</summary>
    private static string Written(Sheet sheet, CellPos at, CellValue v, System.Globalization.CultureInfo? region = null) =>
        SheetCases.TextOf(v, region) is var text && v.IsText && (text.StartsWith('=') || sheet.Cases.ValueOf(new CaseCell(at, text)) != v) ? "'" + text : text;

    /// <summary>One that is locked cannot be changed on a protected sheet.</summary>
    private void CheckCase(Sheet sheet, Case c)
    {
        if (c.IsLocked && IsShut(sheet, Permissions.Scenarios))
        {
            throw Shut(sheet);
        }
    }

    private static void PutCase(XElement all, Case? old, string name, IReadOnlyList<CaseCell> cells, string comment)
    {
        var n = Sheet.Ns;
        var e = old is null ? null : all.Elements().FirstOrDefault(x => string.Equals((string?)x.Attribute("name"), old.Name, StringComparison.OrdinalIgnoreCase));
        if (e is null)
        {
            all.Add(e = new XElement(n + "scenario", new XAttribute("name", name), new XAttribute("locked", 1)));
        }
        // What is not changed keeps what else the file says of it.
        var known = e.Elements().Where(c => c.Name.LocalName == "inputCells").GroupBy(c => (string?)c.Attribute("r") ?? "").ToDictionary(g => g.Key, g => g.First());
        e.SetAttributeValue("name", name);
        e.SetAttributeValue("count", cells.Count);
        e.SetAttributeValue("comment", comment.Length == 0 ? null : comment.Length > SheetCases.MostLetters ? comment[..SheetCases.MostLetters] : comment);
        e.Elements().Where(c => c.Name.LocalName == "inputCells").Remove();
        e.AddFirst(cells.Select(c =>
        {
            var place = A1.Cell(c.At.Row, c.At.Col);
            return known.TryGetValue(place, out var was) && (string?)was.Attribute("val") == c.Text ? was : new XElement(n + "inputCells", new XAttribute("r", place), new XAttribute("val", OoxmlPackage.Proper(c.Text)));
        }));
    }

    private bool ChangeCases(string name, Sheet sheet, Action<XElement> change, Area? where = null, Action? more = null) => Do(name, sheet, where ?? Area.Of(0, 0), () =>
    {
        more?.Invoke();
        var all = sheet.Element("scenarios") is { } old ? new XElement(old) : new XElement(Sheet.Ns + "scenarios");
        change(all);
        var left = new XElement("holder", all);
        XmlReferences.TidyCases(all);
        var now = left.Elements().FirstOrDefault();
        if (!XNode.DeepEquals(now, sheet.Element("scenarios")))
        {
            now?.Remove();
            Book.SetXml(sheet, "scenarios", now);
        }
    });

    public void DeleteCase(Sheet sheet, string name)
    {
        using var note = Note(sheet, [], () => new DropCaseStep(name));
        CheckCases(sheet);
        var c = sheet.Cases.Named(name) ?? throw new EditRefusedException("refused.caseGone", name);
        CheckCase(sheet, c);
        ChangeCases("undo.dropCase", sheet, all => all.Elements().Where(e => string.Equals((string?)e.Attribute("name"), c.Name, StringComparison.OrdinalIgnoreCase)).Remove());
    }

    /// <summary>The results that are shown for each case. The file remembers them, as Excel does.</summary>
    public void SetCaseResults(Sheet sheet, IReadOnlyList<CellPos> results)
    {
        using var note = Note(sheet, [], () => new CaseResultsStep([.. results]));
        CheckCases(sheet);
        if (results.Except(sheet.Cases.Results).Where(r => Book.Calculator.ReadsTables(sheet, r.Row, r.Col)).Select(r => (CellPos?)r).FirstOrDefault() is { } bad)
        {
            throw new EditRefusedException("refused.caseTable", bad);
        }
        note?.Keep();
        if (sheet.Cases.All.Count > 0 && !results.SequenceEqual(sheet.Cases.Results))
        {
            ChangeCases("undo.caseResults", sheet, all => all.SetAttributeValue("sqref", results.Count == 0 ? null : string.Join(' ', results.Take(100).Select(r => A1.Cell(r.Row, r.Col)))));
        }
    }

    // ---- Looking at them ----

    /// <summary>Those that can be told before: what comes out of a "what if" table is only known when the case is shown.</summary>
    private List<CellPos> Known(Sheet sheet, IReadOnlyList<CellPos> results) => [.. results.Where(r => !Book.Calculator.ReadsTables(sheet, r.Row, r.Col))];

    private IEnumerable<CaseChange> ChangesOf(Sheet sheet, Case c) => c.Cells.Select(x => (Cell: x, At: First(sheet, x.At))).Select(x =>
        new CaseChange(x.At, sheet.ValueAt(x.At.Row, x.At.Col), x.Cell.IsFormula ? sheet.ValueAt(x.At.Row, x.At.Col) : sheet.Cases.ValueOf(x.Cell), FormulaTrace.OwnerOf(sheet, x.At.Row, x.At.Col) is not null, x.Cell.IsFormula));

    /// <summary>What would be seen if the case were shown. Nothing is changed.</summary>
    /// <param name="overFormulas">Formulas give way to its values.</param>
    public CasePreview LookAtCase(Sheet sheet, string name, IReadOnlyList<CellPos> results, bool overFormulas = false)
    {
        var c = sheet.Cases.Named(name) ?? throw new EditRefusedException("refused.caseGone", name);
        results = Known(sheet, results);
        var cells = ChangesOf(sheet, c).ToList();
        var used = cells.Where(x => !x.IsUnclear && (overFormulas || !x.IsFormula)).ToList();
        var then = Book.Calculator.WhatIf([.. used.Select(x => ((sheet, x.At.Row, x.At.Col), x.Then))], [.. results.Select(r => (sheet, r.Row, r.Col))]);
        var (kept, loses) = Before(sheet, c, used);
        return new CasePreview(cells, [.. results.Select((r, i) => (r, sheet.ValueAt(r.Row, r.Col), then[i]))], kept.Count > 0, loses);
    }

    /// <summary>What becomes of the numbers that stand there now: which of them have to be put into the case that keeps them, and whether some cannot be kept at all.</summary>
    private (IReadOnlyList<CaseChange> Kept, bool Loses) Before(Sheet sheet, Case shown, IReadOnlyList<CaseChange> used)
    {
        var changed = used.Where(x => !x.IsSame && !x.IsFormula).ToList();
        var others = sheet.Cases.All.Where(c => !ReferenceEquals(c, shown)).ToList();
        if (changed.Count == 0 || others.Exists(c => changed.TrueForAll(x => Holds(sheet, c, x.At, x.Now))))
        {
            return ([], false);
        }
        var original = sheet.Cases.Original;
        // The first time all of them are kept together; later only those no case knows.
        var wanted = original is null ? changed : [.. changed.Where(x => !others.Exists(c => Holds(sheet, c, x.At, x.Now)))];
        if (ReferenceEquals(original, shown) || IsShut(sheet, Permissions.Scenarios))
        {
            return ([], wanted.Count > 0);
        }
        // Not every value comes back out of a case as it was: a number in a cell for texts does not.
        var kept = wanted.Where(x => original?.Cells.Any(o => First(sheet, o.At) == x.At) != true && Holds(sheet, new Case("", [new CaseCell(x.At, Written(sheet, x.At, x.Now))], ""), x.At, x.Now)).ToList();
        if ((original?.Cells.Count ?? 0) + kept.Count > SheetCases.MostCells || original is null && sheet.Cases.All.Count >= SheetCases.MostCases)
        {
            kept = [];
        }
        return (kept, kept.Count < wanted.Count);
    }

    private static bool Holds(Sheet sheet, Case c, CellPos at, CellValue value) => c.Cells.FirstOrDefault(x => First(sheet, x.At) == at) is { } own && sheet.Cases.ValueOf(own) is var v && (v == value || v.IsEmpty && value.IsEmpty);

    /// <summary>
    /// Puts the values of a case into their cells. A formula is never replaced without being told to; and the numbers that stood there before, if no case has them, are kept in one of their own in the same step.
    /// </summary>
    /// <returns>How many cells hold something else now.</returns>
    public int ShowCase(Sheet sheet, string name, bool overFormulas = false, bool accept = false)
    {
        using var note = Note(sheet, [], () => new ShowCaseStep(name) { OverFormulas = overFormulas ? true : null, Accept = accept ? true : null });
        if (!sheet.IsWorksheet)
        {
            throw new EditRefusedException("refused.notWorksheet");
        }
        var c = sheet.Cases.Named(name) ?? throw new EditRefusedException("refused.caseGone", name);
        var used = ChangesOf(sheet, c).Where(x => !x.IsUnclear && (overFormulas || !x.IsFormula)).ToList();
        var changed = used.Where(x => !x.IsSame || x.IsFormula).ToList();
        note?.Keep();
        foreach (var x in changed)
        {
            CheckCells(sheet, Area.Of(x.At.Row, x.At.Col));
        }
        if (changed.Count == 0)
        {
            return 0;
        }
        var (kept, _) = Before(sheet, c, used);
        Area where = Area.Of(changed[0].At.Row, changed[0].At.Col);
        DoChecked("undo.showCase", sheet, where, changed.Select(x => x.At), accept, () =>
        {
            foreach (var x in changed)
            {
                Book.Put(sheet, x.At.Row, x.At.Col, new Cell(x.Then, null, sheet.StyleAt(x.At.Row, x.At.Col)));
            }
            HearAgain(sheet, [.. changed.Select(x => Area.Of(x.At.Row, x.At.Col))]);
            ChangeCases("undo.showCase", sheet, all =>
            {
                if (kept.Count > 0)
                {
                    KeepOriginal(sheet, all, kept);
                }
                var index = all.Elements().TakeWhile(e => !string.Equals((string?)e.Attribute("name"), c.Name, StringComparison.OrdinalIgnoreCase)).Count();
                all.SetAttributeValue("current", index);
                all.SetAttributeValue("show", index);
            }, where);
        });
        return changed.Count;
    }

    private void KeepOriginal(Sheet sheet, XElement all, IReadOnlyList<CaseChange> kept)
    {
        var original = sheet.Cases.Original;
        List<CaseCell> cells = [.. original?.Cells ?? [], .. kept.Select(b => new CaseCell(b.At, Written(sheet, b.At, b.Now)))];
        PutCase(all, original, original?.Name ?? SheetCases.Originals[Hungarian ? 0 : 1], cells, original?.Comment ?? (Hungarian ? "Ami az esetek megmutatása előtt állt a cellákban." : "What stood in the cells before a case was shown."));
    }

    /// <summary>The end results that depend on some cells: formulas nothing else reads, those of the same sheet first. They are what somebody most likely wants to see.</summary>
    public IReadOnlyList<CellPos> ResultsOf(Sheet sheet, IEnumerable<CellPos> cells, int most = 6)
    {
        var seen = new HashSet<Formula>(ReferenceEqualityComparer.Instance);
        var open = new Queue<(int Row, int Col)>(cells.Select(c => (c.Row, c.Col)));
        List<Formula> ends = [];
        for (var i = 0; i < 3000 && open.TryDequeue(out var at); i++)
        {
            foreach (var f in Book.Calculator.SomeUsersOf(sheet, at.Row, at.Col).Take(200))
            {
                // What goes on to another sheet and comes back is not followed.
                if (f.Sheet != sheet || f.Kind == FormulaKind.DataTable || !seen.Add(f) || IsHiddenAt(sheet, f.Row, f.Col))
                {
                    continue;
                }
                open.Enqueue((f.Row, f.Col));
                if (!Book.Calculator.SomeUsersOf(sheet, f.Row, f.Col).Any(u => u.Sheet == sheet && u.Kind != FormulaKind.DataTable))
                {
                    ends.Add(f);
                }
            }
        }
        return [.. ends.Where(f => !Book.Calculator.ReadsTables(sheet, f.Row, f.Col)).OrderBy(f => Sheet.Key(f.Row, f.Col)).Take(most).Select(f => new CellPos(f.Row, f.Col))];
    }

    /// <summary>The cases of a sheet; those somebody has hidden are not among them while it is protected.</summary>
    public IReadOnlyList<Case> CasesOf(Sheet sheet) => !sheet.IsWorksheet ? [] : [.. sheet.Cases.All.Where(c => !(c.IsHidden && IsShut(sheet, Permissions.Scenarios)))];

    /// <summary>A value as it could be typed into the cell.</summary>
    public string TypedText(Sheet sheet, CellPos at, CellValue value) => InputText(value, Book.Styles[sheet.StyleAt(at.Row, at.Col)]);

    /// <summary>The value a text would become if it were typed into the cell. Nothing is a formula here.</summary>
    public CellValue ReadTyped(Sheet sheet, CellPos at, string text) => Read(sheet, at.Row, at.Col, text, false).Constant;

    // ---- Beside each other ----

    /// <summary>What the results are in every case. Nothing is changed.</summary>
    public IReadOnlyList<(Case Case, IReadOnlyList<CellValue> Results)> CompareCases(Sheet sheet, IReadOnlyList<CellPos> results)
    {
        var all = new List<(Case, IReadOnlyList<CellValue>)>();
        foreach (var c in CasesOf(sheet))
        {
            WorkGuard.Tick();
            var used = ChangesOf(sheet, c).Where(x => !x.IsUnclear && !x.IsFormula).ToList();
            all.Add((c, Book.Calculator.WhatIf([.. used.Select(x => ((sheet, x.At.Row, x.At.Col), x.Then))], [.. results.Select(r => (sheet, r.Row, r.Col))])));
        }
        return all;
    }

    /// <summary>Puts all cases beside each other on a new sheet, as finished numbers.</summary>
    /// <param name="sheet">The sheet with the cases.</param>
    /// <param name="results">The results to be told.</param>
    /// <param name="labels">What the cells are called, those of the cases and the results.</param>
    /// <param name="name">What the new sheet is to be called.</param>
    public Sheet ReportCases(Sheet sheet, IReadOnlyList<CellPos> results, IReadOnlyDictionary<CellPos, string> labels, string name)
    {
        var made = new Sheet(Book, FreeName(name)) { SheetId = NextSheetId, Changed = true };
        using var note = Note(sheet, [], () => new ReportCasesStep([.. results], [.. labels.Select(l => new CellLabel(l.Key, l.Value))], name, made.Name));
        CheckStructure();
        results = Known(sheet, Tidy(sheet, results));
        var all = CompareCases(sheet, results);
        if (all.Count == 0)
        {
            throw new EditRefusedException("refused.caseNone");
        }
        var cells = all.SelectMany(c => c.Case.Cells).Select(c => First(sheet, c.At)).Distinct().OrderBy(c => Sheet.Key(c.Row, c.Col)).ToList();
        string Label(CellPos p) => labels.GetValueOrDefault(p) is { Length: > 0 } l ? l : A1.Cell(p.Row, p.Col);
        const int Grey = 0xE8EEF4;
        int head = Book.Styles.With(0, new StyleChange { Bold = true, Fill = Grey, Wrap = true, HAlign = HAlign.Center }), side = Book.Styles.With(0, new StyleChange { Bold = true, Fill = Grey }), title = Book.Styles.With(0, new StyleChange { Bold = true, FontSize = 14 });
        Do("undo.reportCases", made, new Area(0, 0, cells.Count + results.Count + 5, all.Count + 1), () =>
        {
            Book.InsertSheet(Book.Sheets.IndexOf(sheet) + 1, made);
            void Put(int row, int col, CellValue v, int style) => Book.Put(made, row, col, new Cell(v, null, style));
            Put(0, 0, Hungarian ? "Esetek egymás mellett" : "Cases beside each other", title);
            Put(1, 0, Hungarian ? "Kész számok: ha a táblázat változik, készítsd el újra." : "These are finished numbers: make it again when the sheet changes.", 0);
            var row = 3;
            Put(row, 0, CellValue.Empty, head);
            Put(row, 1, Hungarian ? "Most" : "Now", head);
            for (var i = 0; i < all.Count; i++)
            {
                Put(row, i + 2, all[i].Case.Name, head);
            }
            row = Section(row + 1, Hungarian ? "Ami változik" : "What changes");
            foreach (var p in cells)
            {
                var style = StyleFor(sheet, p);
                Put(row, 0, Label(p), 0);
                Put(row, 1, Bare(sheet.ValueAt(p.Row, p.Col)), style);
                for (var i = 0; i < all.Count; i++)
                {
                    var own = all[i].Case.Cells.FirstOrDefault(c => First(sheet, c.At) == p);
                    // A case that says nothing about a cell leaves it as it is.
                    var v = own is null || own.IsFormula || FormulaTrace.OwnerOf(sheet, p.Row, p.Col) is not null ? sheet.ValueAt(p.Row, p.Col) : sheet.Cases.ValueOf(own);
                    Put(row, i + 2, Bare(v), own is null ? Book.Styles.With(style, new StyleChange { Color = 0x595959 }) : style);
                }
                row++;
            }
            if (results.Count > 0)
            {
                row = Section(row, Hungarian ? "Ami kijön" : "What comes out");
                for (var k = 0; k < results.Count; k++, row++)
                {
                    var style = Book.Styles.With(StyleFor(sheet, results[k]), new StyleChange { Bold = true });
                    Put(row, 0, Label(results[k]), side == 0 ? 0 : Book.Styles.With(0, new StyleChange { Bold = true }));
                    Put(row, 1, Bare(sheet.ValueAt(results[k].Row, results[k].Col)), style);
                    for (var i = 0; i < all.Count; i++)
                    {
                        Put(row, i + 2, Bare(all[i].Results[k]), style);
                    }
                }
            }
            Book.PutColumns(made, 0, 0, x => x with { Width = Math.Clamp(cells.Concat(results).Max(p => Label(p).Length) + 4, 18, 50) });
            Book.PutColumns(made, 1, all.Count + 1, x => x with { Width = 16 });

            int Section(int at, string text)
            {
                for (var c = 0; c < all.Count + 2; c++)
                {
                    Put(at, c, c == 0 ? text : CellValue.Empty, side);
                }
                return at + 1;
            }
        });
        return made;

        static CellValue Bare(CellValue v) => v is { IsError: true, Error: > ErrorCode.GettingData } ? ErrorCode.Value : v;
    }

    /// <summary>The number format of a cell, and nothing else of its looks.</summary>
    private int StyleFor(Sheet sheet, CellPos p) => Book.Styles[sheet.StyleAt(p.Row, p.Col)].Format is { } code && !NumberFormat.For(code).IsGeneral ? Book.Styles.With(0, new StyleChange { Format = code }) : 0;

    /// <summary>Cells of a case that were moved are still the ones it means; those something was put over are not.</summary>
    private void MoveCases(Sheet from, Area source, Sheet sheet, Area target, int down, int right)
    {
        foreach (var s in new[] { from, sheet }.Distinct().Where(s => s.Element("scenarios") is not null))
        {
            var all = new XElement(s.Element("scenarios")!);
            foreach (var e in all.Elements().Elements().Where(e => e.Name.LocalName == "inputCells").ToList())
            {
                if (!A1.TryCell((string?)e.Attribute("r") ?? "", out var r, out var c))
                {
                    continue;
                }
                if (s == from && source.Contains(r, c))
                {
                    if (from == sheet)
                    {
                        e.SetAttributeValue("r", A1.Cell(r + down, c + right));
                    }
                    else
                    {
                        // A case has only cells of its own sheet.
                        e.Remove();
                    }
                }
                else if (s == sheet && target.Contains(r, c))
                {
                    e.Remove();
                }
            }
            var holder = new XElement("holder", all);
            XmlReferences.TidyCases(all);
            var now = holder.Elements().FirstOrDefault();
            if (!XNode.DeepEquals(now, s.Element("scenarios")))
            {
                now?.Remove();
                Book.SetXml(s, "scenarios", now);
            }
        }
    }
}
