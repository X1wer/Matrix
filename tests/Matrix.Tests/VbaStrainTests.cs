// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Diagnostics;
using Matrix.Sheets.Macros;
using Xunit;

namespace Matrix.Tests;

/// <summary>Macros of Excel that ask for more than anybody has: the program goes on living, and says why it has stopped them.</summary>
[Collection(nameof(SpeedTests))]
public class VbaStrainTests
{
    private static Calc Us() => new Calc().Fill("A1", "Név|Érték/a|1/b|2");

    /// <summary>Small macros that ask for endless work in a single statement, where no step is counted: each is stopped in time, or refused.</summary>
    [Theory]
    // Arrays inside of each other: a copy of all of them would go down 200 000 steps, or make 2^40 copies.
    [InlineData("a = 1\nFor i = 1 To 200000\na = Array(a)\nNext\nb = a")]
    [InlineData("a = 1\nFor i = 1 To 45\na = Array(a, a)\nNext\nb = a")]
    [InlineData("Dim k As New Collection\na = Array(1)\nFor i = 1 To 45\na = Array(a, a)\nk.Add a\nNext")]
    [InlineData("Dim t(1)\nFor i = 1 To 200000\nt(0) = t\nNext")]
    [InlineData("Sub A()\nB 1\nEnd Sub\nSub B(ParamArray p())\np(0) = 1\nDim x\nx = p\nFor i = 1 To 100000\nx = C(x)\nNext\nEnd Sub\nFunction C(ParamArray p())\nC = p\nEnd Function")]
    // Many large areas at once: each of them would be allowed alone.
    [InlineData("Set u = Range(\"A1:A1000000\")\nFor i = 3 To 101 Step 2\nSet u = Union(u, Range(Cells(1, i), Cells(1000000, i)))\nNext\nu.Value = 1")]
    [InlineData("Set u = Range(\"A1:A1000000\")\nFor i = 3 To 101 Step 2\nSet u = Union(u, Range(Cells(1, i), Cells(1000000, i)))\nNext\nu.Value = Array(1)")]
    [InlineData("Set u = Range(\"A1:A1000000\")\nFor i = 3 To 101 Step 2\nSet u = Union(u, Range(Cells(1, i), Cells(1000000, i)))\nNext\nu.Font.Bold = True")]
    [InlineData("Set u = Range(\"A1:A1000000\")\nFor i = 3 To 101 Step 2\nSet u = Union(u, Range(Cells(1, i), Cells(1000000, i)))\nNext\nu.Interior.Color = 255")]
    [InlineData("Set u = Range(\"A1:A1000000\")\nFor i = 3 To 101 Step 2\nSet u = Union(u, Range(Cells(1, i), Cells(1000000, i)))\nNext\nu.Borders.LineStyle = 1")]
    [InlineData("Set u = Range(\"A1:A1000000\")\nu.NumberFormat = \"@\"\nFor i = 3 To 101 Step 2\nSet u = Union(u, Range(Cells(1, i), Cells(1000000, i)))\nNext\nu.Formula = \"=1\"")]
    [InlineData("Range(\"A1:A1000000\") = 1\nSet u = Range(\"B1:B1000000\")\nFor i = 4 To 102 Step 2\nSet u = Union(u, Range(Cells(1, i), Cells(1000000, i)))\nNext\nRange(\"A1:A1000000\").Copy\nu.PasteSpecial xlPasteValues")]
    // A sum with a million cells, lists of filters, sorting and filling, over and over.
    [InlineData("Range(\"A1:A1000000\") = 1\nRange(\"A1:A1000000\").Copy\nDo\nRange(\"B1\").PasteSpecial xlPasteValues, xlPasteSpecialOperationAdd\nLoop")]
    [InlineData("Range(\"A1:A1000000\") = 1\nRange(\"A1:A1000000\").Copy\nDo\nRange(\"B1\").Select\nActiveSheet.Paste Link:=True\nLoop")]
    [InlineData("Range(\"A1:A1000000\") = 1\nDo\nRange(\"A1:A1000000\").AutoFilter 1, Array(\"1\", \"2\"), xlFilterValues\nLoop")]
    [InlineData("Range(\"A1:A1000000\") = 1\nDo\nRange(\"A1:A1000000\").AutoFilter 1, 3, xlTop10Items\nLoop")]
    [InlineData("Range(\"A1\") = #1/5/2024#\nDo\nRange(\"A1\").AutoFill Range(\"A1:A1000000\"), xlFillWeekdays\nLoop")]
    [InlineData("Dim d(100001)\nFor i = 0 To 100000 Step 2\nd(i) = 2\nd(i + 1) = \"1/5/2024\"\nNext\nDo\nRange(\"A1:B3\").AutoFilter 1, , xlFilterValues, d\nLoop")]
    // Two ranges of very many pieces each.
    [InlineData("Set u = Range(\"A1\")\nSet v = Range(\"A1\")\nFor i = 1 To 60000\nSet u = Union(u, Cells(i * 2, 1 + i Mod 7))\nSet v = Union(v, Cells(i * 2, 2 + i Mod 5))\nNext\nFor i = 1 To 100\nSet w = Intersect(u, v)\nNext")]
    // Looking for a long text in a longer one that nearly has it everywhere.
    [InlineData("t = String(8000000, \"x\") & String(8000000, \"x\")\nw = String(4000000, \"x\") & \"y\" & String(4000000, \"x\")\nn = InStr(t, w)\nIf n = 0 Then Do: Loop")]
    [InlineData("t = String(16000000, \"x\")\nw = String(4000000, \"x\") & \"y\" & String(4000000, \"x\")\nn = InStr(1, t, w, vbTextCompare)\nIf n = 0 Then Do: Loop")]
    [InlineData("t = String(16000000, \"x\")\nw = String(4000000, \"x\") & \"y\" & String(4000000, \"x\")\nn = InStrRev(t, w)\nIf n = 0 Then Do: Loop")]
    [InlineData("t = String(16000000, \"x\")\nw = String(4000000, \"x\") & \"y\" & String(4000000, \"x\")\nn = InStrRev(t, w, -1, vbTextCompare)\nIf n = 0 Then Do: Loop")]
    [InlineData("t = String(16000000, \"x\")\nw = String(4000000, \"x\") & \"y\" & String(4000000, \"x\")\nn = Len(Replace(t, w, \"\"))\nIf n > 0 Then Do: Loop")]
    [InlineData("t = String(16000000, \"x\")\nw = String(4000000, \"x\") & \"y\" & String(4000000, \"x\")\nn = UBound(Split(t, w))\nIf n = 0 Then Do: Loop")]
    [InlineData("t = String(16000000, \"x\")\nw = String(4000000, \"x\") & \"y\" & String(4000000, \"x\")\nn = UBound(Filter(Array(t), w))\nIf n < 0 Then Do: Loop")]
    // Passwords, one after the other.
    [InlineData("Do\nActiveSheet.Protect \"a\"\nActiveSheet.Unprotect \"a\"\nLoop")]
    [InlineData("ActiveSheet.Protect \"a\"\nOn Error Resume Next\nDo\nActiveSheet.Unprotect String(16000000, \"x\")\nActiveWorkbook.Protect Space(16000000)\nLoop")]
    [InlineData("Range(\"A1\") = String(30000, \"x\")\nDo\nFor i = 1 To 30000 Step 2\nRange(\"A1\").Characters(i, 1).Font.Bold = True\nNext\nLoop")]
    [InlineData("Range(\"A1:A100000\") = \"xy\"\nDo\nRange(\"A1:A100000\").Characters(1, 1).Font.Bold = True\nRange(\"A1:A100000\").Characters(1, 1).Font.Bold = False\nLoop")]
    [InlineData("Do\nRange(\"A1:Z100000\").Style = \"Good\"\nn = Range(\"A1:Z100000\").Style.Name\nLoop")]
    // A set of letters as long as a book.
    [InlineData("s = \"[\" & String(8000000, \"b\") & \"]\"\nt = String(8000000, \"a\")\nx = t Like \"*\" & s")]
    // Many large texts in a row, none of them said to anybody.
    [InlineData("Dim k As New Collection\nDo\nk.Add Space(16000000)\nLoop")]
    [InlineData("Dim k As New Collection\ns = Space(16000000)\nDo\nk.Add StrReverse(s)\nLoop")]
    [InlineData("Dim k As New Collection\ns = Space(16000000)\nDo\nk.Add UCase(s)\nLoop")]
    [InlineData("Dim k As New Collection\ns = Space(16000000)\nDo\nk.Add Mid(s, 2)\nLoop")]
    [InlineData("Dim k As New Collection\ns = Space(16000000)\nDo\nk.Add Replace(s, \"x\", \"y\")\nLoop")]
    [InlineData("Dim k As New Collection\ns = Space(16000000)\nDo\nk.Add Join(Array(s))\nLoop")]
    [InlineData("Dim k As New Collection\nDo\nk.Add String(16000000, 65)\nLoop")]
    public void OneStatementCannotFreezeOrKill(string body)
    {
        var c = Us();
        var watch = Stopwatch.StartNew();
        var problem = VbaTry.Fails(c, body, new MacroLimits { Time = TimeSpan.FromSeconds(4), StepTime = TimeSpan.FromSeconds(2), Bytes = 400_000_000 });
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(25), watch.Elapsed + " " + problem.Key);
        Assert.True(problem.Key.StartsWith("macro.stop.", StringComparison.Ordinal) && problem.Key != "macro.stop.other" || problem is { Key: "macro.vba.error", Args: [7, ..] }, problem.Key + " " + string.Join(",", problem.Args));
    }

    /// <summary>What is worked out while a macro is only being looked at has its limits as well: nobody has allowed anything yet.</summary>
    [Fact]
    public void LookingAtMacrosIsQuick()
    {
        var c = Us();
        var doubled = string.Concat(Enumerable.Range(1, 60).Select(i => $"Const c{i} = c{i - 1} & c{i - 1}\n"));
        foreach (var body in new[]
        {
            "Const c0 = \"0123456789\"\n" + doubled + "x = c60",
            "Const c0 = \"0123456789\"\n" + doubled + "Sub A()\nx = c60\nEnd Sub",
            // Each of them is small enough, all of them together are not.
            "Const c0 = \"0123456789\"\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $"Const c{i} = c{i - 1} & c{i - 1}\n")) + string.Concat(Enumerable.Range(1, 5000).Select(i => $"Const d{i} = c12 & {i}\n")) + "x = d1",
            "Sub A()\nB\nEnd Sub\nSub B(Optional ByVal x = \"" + new string('x', 900) + "\" & \"" + string.Concat(Enumerable.Repeat("\" & \"y", 5000)) + "\")\nEnd Sub",
            string.Concat(Enumerable.Range(1, 100).Select(i => $"Dim t{i}(1 To 40000000) As Long\n")) + "t1(1) = 1",
            string.Concat(Enumerable.Range(1, 100).Select(i => $"Private t{i}(1 To 40000000) As Long\n")) + "Sub A()\n" + string.Concat(Enumerable.Range(1, 100).Select(i => $"t{i}(1) = 1\n")) + "End Sub",
            "Sub A()\nB 1\nEnd Sub\n" + "Sub B(n)\nDim t(1 To 50000000) As Byte, u(1 To 50000000) As Byte\nB n + 1\nEnd Sub",
        })
        {
            var watch = Stopwatch.StartNew();
            var memory = GC.GetTotalAllocatedBytes();
            var problems = VbaTry.Refused(c, body);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), watch.Elapsed + " " + body[..60]);
            Assert.True(GC.GetTotalAllocatedBytes() - memory < 600_000_000, body[..60]);
            Assert.Contains(problems, p => p.Key is "macro.vba.size" or "macro.vba.unsupported" or "macro.stop.deep");
        }
        // A statement with more words than anybody writes: a reason, not an error of the program.
        foreach (var body in new[] { "x = 1" + string.Concat(Enumerable.Repeat(" + 1", 15_000)), "Sub A()\nEnd Sub\n" + "Dim a" + string.Concat(Enumerable.Range(1, 12_000).Select(i => ", a" + i)), "Dim a" + string.Concat(Enumerable.Range(1, 12_000).Select(i => ", a" + i)) + "\nSub A()\nEnd Sub" })
        {
            Assert.NotNull(VbaTry.Read(c, VbaTry.Project(VbaTry.Whole(body))));
        }
        // What people write is far from all that.
        Assert.Equal(["Összesen: 30", "200000"], VbaTry.Do(c, "Const CÍM = \"Össze\" & \"sen: \", SOR = 5\nDim t(1 To 200000, 1 To 10) As Double\nMsgBox CÍM & SOR * 6\nMsgBox UBound(t)"));
    }
}
