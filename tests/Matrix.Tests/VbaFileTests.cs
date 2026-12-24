// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;

namespace Matrix.Tests;

/// <summary>Macros of Excel run in a file that has them: the buttons that start them, and that nothing of them changes in the file.</summary>
public class VbaFileTests
{
    private static readonly CultureInfo Hungarian = CultureInfo.GetCultureInfo("hu-HU");

    private static VbaRunner Run(Workbook book, Editor ed, string macro, Func<VbaQuestion, object?>? answer = null)
    {
        var (module, procedure) = VbaProgram.Find(book, macro)!.Value;
        var program = VbaProgram.Read(book, module, procedure);
        Assert.True(program.CanRun, string.Join("; ", program.Problems.Select(VbaTry.Said)));
        var runner = new VbaRunner(ed, program, book.Sheets[0], [Area.Of(0, 0)]);
        runner.RunAll(answer);
        return runner;
    }

    [Fact]
    public void TheMacrosStayAsTheyAre()
    {
        var bytes = VbaSample.Running();
        var book = XlsxReader.Read(bytes, Hungarian);
        var ed = new Editor(book);
        var said = new List<string>();
        Run(book, ed, "[0]!Összesít", q =>
        {
            said.Add(q.Title + "|" + q.Text);
            return null;
        });
        Assert.Equal(["Kész|Összesen: 13500 Ft"], said);
        var s = book.Sheets[0];
        Assert.Equal("=SZUM(C2:C4)", ed.EditText(s, 4, 2));
        // Neither opening the file nor what has changed in it has started anything.
        Assert.True(s.IsFreeAt(0, 6) && s.IsFreeAt(1, 6));
        var saved = XlsxWriter.Write(book, XlsxKind.MacroWorkbook);
        OoxmlPackage before = OoxmlPackage.Read(bytes), after = OoxmlPackage.Read(saved);
        foreach (var part in new[] { "xl/vbaProject.bin", "xl/drawings/drawing9.xml", "xl/ctrlProps/ctrlProp1.xml" })
        {
            Assert.True(before.Bytes(part).AsSpan().SequenceEqual(after.Bytes(part)), part);
        }
        var again = XlsxReader.Read(saved, Hungarian);
        Assert.Equal(13500, again.Sheets[0].ValueAt(4, 2).Number);
        Assert.Equal("[0]!Áremelés", (string?)again.Sheets[0].Xml.Descendants().First(e => e.Name.LocalName == "controlPr").Attribute("macro"));
        Assert.Equal(VbaProgram.Read(book, VbaProgram.Find(book, "Összesít")!.Value.Module, VbaProgram.Find(book, "Összesít")!.Value.Procedure).Digest, VbaProgram.Read(again, VbaProgram.Find(again, "Összesít")!.Value.Module, VbaProgram.Find(again, "Összesít")!.Value.Procedure).Digest);
        // As a plain workbook it goes without them, with what they have done.
        var plain = OoxmlPackage.Read(XlsxWriter.Write(book, XlsxKind.Workbook));
        Assert.Null(plain.Bytes("xl/vbaProject.bin"));
        Assert.All(Drawing.Of(XlsxReader.Read(XlsxWriter.Write(book, XlsxKind.Workbook), Hungarian).Sheets[0]), d => Assert.Null(d.Macro));
    }

    [Fact]
    public void ButtonsKnowTheirMacros()
    {
        var book = XlsxReader.Read(VbaSample.Running(), Hungarian);
        var drawings = Drawing.Of(book.Sheets[0]);
        Assert.Equal(["Összesítés|[0]!Összesít|True", "Levél küldése|[0]!Levél|True", "Régi gomb|[0]!NincsIlyen|True", "Áremelés|[0]!Áremelés|False"], drawings.Select(d => $"{d.MacroText}|{d.Macro}|{d.CanChange}"));
        Assert.Equal(["Összesít", "Levél", null, "Áremelés"], drawings.Select(d => VbaProgram.Find(book, d.Macro)?.Procedure.Name));
        Assert.Equal(new CellPos(10, 7), drawings[3].From);
        Assert.DoesNotContain("shapes", book.Notices);
        // One that belongs to another workbook is none of this one's.
        Assert.Null(VbaProgram.Find(book, "[1]!Összesít"));
        Assert.Null(VbaProgram.Find(book, "'C:\\Temp\\[masik.xlsm]'!Nincs"));
        Assert.Null(VbaProgram.Find(book, null));
        // Moved, its macro goes with it; undone, it is back.
        var ed = new Editor(book);
        Assert.Equal(4, drawings.Count);
        ed.DeleteDrawing(book.Sheets[0], drawings[0]);
        Assert.Equal(3, Drawing.Of(book.Sheets[0]).Count);
        Assert.NotNull(VbaProject.Of(book));
        book.History.Undo();
        Assert.Equal("[0]!Összesít", Drawing.Of(book.Sheets[0])[0].Macro);
    }

    /// <summary>What the user has agreed to is this macro as it is, with everything it could call.</summary>
    [Fact]
    public void ConsentIsForOneMacroAsItIs()
    {
        static (string First, string Second) Of(string text, string more = "")
        {
            var project = VbaTry.Project(text, new VbaSample.Module("Module2", VbaModuleKind.Standard, more));
            var c = new Calc();
            return (VbaTry.Read(c, project, "A").Digest, VbaTry.Read(c, project, "B").Digest);
        }
        const string Text = "Sub A()\nRange(\"A1\") = 1\nEnd Sub\nSub B()\nRange(\"A1\") = 2\nEnd Sub";
        var (a, b) = Of(Text);
        Assert.NotEqual(a, b);
        Assert.Equal(a, Of(Text).First);
        Assert.NotEqual(a, Of(Text.Replace("= 1", "= 3")).First);
        Assert.NotEqual(a, Of(Text, "Sub C()\nEnd Sub").First);
        // Even what is only a remark: somebody has been at it.
        Assert.NotEqual(a, Of(Text + "\n' x").First);
    }

    [Fact]
    public void QuestionsAreAskedOneAfterTheOther()
    {
        var book = XlsxReader.Read(VbaSample.Running(), Hungarian);
        var ed = new Editor(book);
        var before = Calc.State(book);
        var asked = new List<string>();
        var runner = Run(book, ed, "Áremelés", q =>
        {
            asked.Add($"{q.Text}|{q.WantsText}|{q.Initial}|{q.Chosen}");
            return q.WantsText ? "20" : 6;
        });
        Assert.Equal(["Hány százalékkal emeljem az összegeket?|True|10|0", "Biztosan emeljem 20%-kal?|False||7"], asked);
        Assert.Equal((4800, 7200, 4200), (book.Sheets[0].ValueAt(1, 2).Number, book.Sheets[0].ValueAt(2, 2).Number, book.Sheets[0].ValueAt(3, 2).Number));
        Assert.Equal(("Emelés", "B2:C3", new CellPos(1, 1)), (runner.LastSheet.Name, string.Join(",", runner.LastSelection!.Select(x => A1.Range(x))), runner.LastActive));
        book.History.Undo();
        Assert.Equal(before, Calc.State(book));
        // "No" and "Cancel" leave everything as it is.
        Assert.False(book.History.CanUndo);
        Run(book, ed, "Áremelés", q => q.WantsText ? "20" : 7);
        Run(book, ed, "Áremelés", _ => null);
        Assert.False(book.History.CanUndo);
        Assert.Equal(before, Calc.State(book));
    }
}
