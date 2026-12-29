// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Ooxml;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>What has come of reading another workbook again.</summary>
/// <param name="Changed">So many formulas show something else now.</param>
/// <param name="Kept">So many of those that read it still show what they did before, because this program cannot work them out, or because their sheet is gone.</param>
/// <param name="Waiting">So many still do because they read a third workbook as well, which has not been read again.</param>
public sealed record OthersReport(int Changed, int Kept, int Waiting = 0);

/// <summary>The values of other workbooks.</summary>
public sealed partial class Editor
{
    /// <summary>
    /// Takes over what has been read out of another workbook. Reading it is not done here, and nobody who works by himself (a macro, a recording) can ask for it: the user has pressed
    /// a button and has seen which file it is.
    /// </summary>
    /// <param name="other">Which one.</param>
    /// <param name="content">What was read.</param>
    /// <param name="sheet">The sheet the user is on.</param>
    /// <param name="address">Where it is from now on, when the user has chosen another file; null: where it was.</param>
    public OthersReport SetOther(OtherBook other, OtherReading content, Sheet sheet, string? address = null)
    {
        if (IsFenced || Book.Package is not { } package || !Book.Others.All.Contains(other) || package.Xml(other.Part) is not { } root || root.Elements().All(e => e.Name.LocalName != "externalBook"))
        {
            throw new EditRefusedException("refused.othersGone");
        }
        using var note = Note(sheet, [], () => new SkippedStep("undo.others"));
        var before = Book.Calculator.Outside.Where(f => !IsHidden(f) && Reads(f, other)).Select(f => (Formula: f, f.Result)).ToList();
        Do("undo.others", sheet, Area.Of(0, 0), () =>
        {
            var changed = package.Clone();
            string? id = null;
            if (address is not null)
            {
                // Everything that said where the old one was would lead there again.
                changed.SetRels(other.Part, []);
                id = changed.AddRel(other.Part, OoxmlPackage.OfficeRel + "/externalLinkPath", address, external: true);
            }
            changed.Set(other.Part, content.ToPart(root, id));
            Book.SetOthers(changed, now => now.Part == other.Part, content.Tell, other.Part);
        });
        return new OthersReport(before.Count(b => b.Formula.Result != b.Result), before.Count(b => b.Formula is { CanCalculate: false, KeepsLast: false }), before.Count(b => b.Formula.KeepsLast));
    }

    /// <summary>What the other workbooks are called a formula reads; of one that is hidden nothing is told.</summary>
    public IReadOnlyList<string> OthersOf(Sheet sheet, int row, int col)
    {
        var names = new List<string>();
        if (sheet.IsWorksheet && !IsHiddenAt(sheet, row, col) && FormulaTrace.OwnerOf(sheet, row, col) is { } f)
        {
            Book.Calculator.WishesOf(f, (mark, _) =>
            {
                var name = Book.Others.Of(mark)?.Name is { Length: > 0 } known ? known : mark;
                if (!names.Contains(name))
                {
                    names.Add(name);
                }
            });
        }
        return names;
    }

    private bool Reads(Formula f, OtherBook other)
    {
        var reads = false;
        Book.Calculator.WishesOf(f, (mark, _) => reads |= Book.Others.Of(mark) == other);
        return reads;
    }
}
