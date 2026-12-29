// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Editing;
using Matrix.Common.Forms;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Forms;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;
using Matrix.Sheets.Vba.Run;
using Xunit;
using Module = Matrix.Tests.VbaSample.Module;

namespace Matrix.Tests;

/// <summary>What the very last review of the engine before 0.4 has found.</summary>
public class EngineLastTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US"), Hu = CultureInfo.GetCultureInfo("hu-HU");

    private static Workbook Again(Workbook book) => XlsxReader.Read(XlsxWriter.Write(book), book.Culture);

    // ---- Findings ----

    /// <summary>1. The years of Thailand, Taiwan and Japan: Excel writes such formats itself, takes them (formats-by-excel.txt), and opening the workbook makes words of them, for good.</summary>
    [Theory]
    [InlineData("[$-411]ggge\"年\"m\"月\"d\"日\";@")]
    [InlineData("[$-ja-JP-x-gannen]ggge\"年\"m\"月\"d\"日\";@")]
    [InlineData("[$-404]e\"年\"m\"月\"d\"日\";@")]
    [InlineData("[$-41E]d mmmm bbbb")]
    [InlineData("d/m/bbbb")]
    [InlineData("eee")]
    [InlineData("ggge")]
    [InlineData("yyyyb")]
    public void AGoodFormatOfExcelStays(string code)
    {
        Assert.False(FormatRules.IsDamaged(code));
        var c = new Calc();
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Format = "0.0000001" });
        c["A1"] = "46379";
        var file = Changed(XlsxWriter.Write(c.Book), "xl/styles.xml", x => x.Replace("0.0000001", System.Security.SecurityElement.Escape(code)));
        var book = XlsxReader.Read(file, En);
        Assert.Equal(code, book.Styles[book.Sheets[0].StyleAt(0, 0)].Format);
        new Editor(book).SetInput(book.Sheets[0], 5, 5, "1");
        Assert.Equal(code, Again(book) is var again ? again.Styles[again.Sheets[0].StyleAt(0, 0)].Format : "");
    }

    /// <summary>1. And no macro may set them, though Excel takes every one.</summary>
    [Fact]
    public void WhatExcelTakesAMacroMaySet() => Assert.Equal(["0 d/m/bbbb"], VbaTry.Do(new Calc(), "On Error Resume Next\nRange(\"A1\").NumberFormat = \"d/m/bbbb\"\nMsgBox Err.Number & \" \" & Range(\"A1\").NumberFormat"));

    /// <summary>2. A drawing beside the list is gone after everything to the right of the list (or below it) was hidden and shown again.</summary>
    [Theory]
    [InlineData("oneCell", false)]
    [InlineData("oneCell", true)]
    [InlineData("absolute", false)]
    [InlineData("absolute", true)]
    [InlineData("twoCell", false)]
    [InlineData("twoCell", true)]
    public void WhatWasHiddenUpToTheEndIsThereAgain(string way, bool isRows)
    {
        var c = Three((way, 700, 300, 200, 100), (way, 100, 100, 300, 150));
        var before = Boxes(c);
        foreach (var hidden in new[] { true, false })
        {
            if (isRows)
            {
                c.Ed.HideRows(c.S, 10, A1.MaxRows - 1, hidden);
            }
            else
            {
                c.Ed.HideCols(c.S, 4, A1.MaxCols - 1, hidden);
            }
        }
        Assert.Equal(before, Boxes(c));
    }

    /// <summary>3. A whole column (row) of another workbook takes the place of the whole column: what stood below the end of the shorter list must not go on standing there.</summary>
    [Theory]
    [InlineData("A:A", "C:C", "a,b,,d,,,,")]
    [InlineData("A:A", "C1", "a,b,,d,,,,")]
    [InlineData("A:B", "B:C", "1,2,,4,,,,")]
    public void AWholeColumnReplacesAWholeColumn(string from, string to, string expected)
    {
        var (source, target) = (new Calc().Fill("A1", "a|1/b|2//d|4"), new Calc().Fill("C1", "x/x/x/x/x/x/x/x"));
        target.Ed.Paste(source.Ed.Copy(source.S, Calc.Range(from)).For(target.Book), target.S, Calc.Range(to), new PasteHow());
        Assert.Equal(expected, Col(target, "C1:C8"));
        target.Book.History.Undo();
        Assert.Equal("x,x,x,x,x,x,x,x", Col(target, "C1:C8"));
    }

    [Fact]
    public void AWholeRowReplacesAWholeRow()
    {
        var (source, target) = (new Calc().Fill("A1", "a|1"), new Calc().Fill("A3", "x|x|x|x|x"));
        target.Ed.Paste(source.Ed.Copy(source.S, Calc.Range("1:1")).For(target.Book), target.S, Calc.Range("3:3"), new PasteHow());
        Assert.Equal("a|1|||", Col(target, "A3:E3"));
    }

    /// <summary>4. The case goes along with the end of the list, what it is about does not: the report shows a row of the list as the result.</summary>
    [Fact]
    public void TheResultsOfACaseFollowTheListAsItsCellsDo()
    {
        var r = Recorded(new Calc().Fill("A1", "Név|Ár/alma|10/körte|20/szilva|30/|=SUM(B2:B4)"), x =>
        {
            x.Ed.SaveCase(x.S, "Egy", [(P("B4"), (CellValue)100.0)]);
            x.Ed.SetCaseResults(x.S, [P("B5")]);
            x.Ed.ReportCases(x.S, [P("B5")], new Dictionary<CellPos, string> { [P("B5")] = "Összesen" }, "Esetek");
        });
        var d = new Calc().Fill("A1", "Név|Ár/alma|10/körte|20/szilva|30/dió|40/mandula|50/|=SUM(B2:B6)");
        new Player(d.Ed, r, d.S, default).PlayAll();
        Assert.Equal((P("B6"), P("B7")), (d.S.Cases.All[0].Cells[0].At, d.S.Cases.Results[0]));
        var made = d.Book.Sheets[1];
        Assert.Equal("Összesen|150|200", string.Join("|", Enumerable.Range(0, 3).Select(k => Calc.Text(made.ValueAt(7, k)))));
    }

    /// <summary>5. "008" in a cell for texts becomes 8 when the recording is played from the selected cell: the format of the old place is looked at.</summary>
    [Fact]
    public void ATextOfACaseStaysOneInItsNewPlace()
    {
        static Calc With(string at)
        {
            var c = new Calc();
            c.Ed.SetStyle(c.S, [Calc.Range(at)], new StyleChange { Format = "@" });
            c[at] = "007";
            return c;
        }
        var r = Recorded(With("A1"), x => x.Ed.SaveCase(x.S, "Egy", [(P("A1"), (CellValue)"008")]));
        var d = With("C5");
        new Player(d.Ed, r with { Where = PlayWhere.FromCell }, d.S, P("C5")).PlayAll();
        d.Ed.ShowCase(d.S, "Egy", false, true);
        Assert.Equal("008", d["C5"]);
    }

    /// <summary>6. Cells of a file with a format Excel does not take, copied into a good workbook, make that one a damaged file, too.</summary>
    [Fact]
    public void ABadFormatDoesNotComeAlongWithCopiedCells()
    {
        var c = new Calc();
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Format = "0.0000001" });
        c["A1"] = "5";
        var from = new Calc(XlsxReader.Read(Changed(XlsxWriter.Write(c.Book), "xl/styles.xml", x => x.Replace("0.0000001", "TT.MM.JJJJ")), En));
        var to = new Calc();
        to.Ed.Paste(from.Ed.Copy(from.S, Calc.Range("A1")).For(to.Book), to.S, Calc.Range("B2"), new PasteHow());
        var formats = XElement.Parse(Part(XlsxWriter.Write(to.Book), "xl/styles.xml")).Descendants().Where(e => e.Name.LocalName == "numFmt").Select(e => (string)e.Attribute("formatCode")!).ToList();
        Assert.All(formats, f => Assert.True(FormatRules.IsTaken(f), f));
    }

    /// <summary>6. But good ones stay what they are on the way, also those the rules here do not know.</summary>
    [Theory]
    [InlineData("yyyy年m月d日")]
    [InlineData("B2yyyy/mm/dd")]
    [InlineData("0\n\"x\"")]
    [InlineData("ggge\"年\"")]
    [InlineData("# ##0")]
    public void AGoodFormatComesAlong(string code)
    {
        var c = new Calc();
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Format = "0.0000001" });
        c["A1"] = "5";
        var from = new Calc(XlsxReader.Read(Changed(XlsxWriter.Write(c.Book), "xl/styles.xml", x => x.Replace("0.0000001", System.Security.SecurityElement.Escape(code).Replace("\n", "&#10;"))), En));
        var to = new Calc();
        to.Ed.Paste(from.Ed.Copy(from.S, Calc.Range("A1")).For(to.Book), to.S, Calc.Range("B2"), new PasteHow());
        Assert.Equal(code, to.Book.Styles[to.S.StyleAt(1, 1)].Format);
    }

    /// <summary>7. "yyyy年m月d日" out of a macro or a web page: Excel shows a day, here the cell shows the code itself.</summary>
    [Fact]
    public void ADayWithEasternSignsIsADay()
    {
        var c = new Calc();
        c["A1"] = "46379";
        VbaTry.Do(c, "Range(\"A1\").NumberFormat = \"yyyy\" & ChrW(24180) & \"m\" & ChrW(26376) & \"d\" & ChrW(26085)");
        Assert.Equal("2026年12月23日", c.Shown("A1"));
    }

    /// <summary>8. "Sz. 1235", and not "Sz1234, 5": the point behind a word is no decimal point.</summary>
    [Theory]
    [InlineData("Sz. 0", "Sz. 1235")]
    [InlineData("No. 000000", "No. 001235")]
    public void APointBehindAWordBelongsToIt(string typed, string shown) => Assert.Equal(shown, NumberFormat.For(FormatRules.FromUser(typed, Hu)!).Format(1234.6, Hu, false).Text);

    /// <summary>9. A macro deletes a row further up. The record of the form is still there, only its running number is another one now: what was typed is thrown away, and the next record is shown.</summary>
    [Theory]
    [InlineData("=ROW()-1", "=ROW()-1", 0)]
    [InlineData("=SUM(C$2:C2)", "=SUM(C$2:C2)", 0)]
    [InlineData("x", "x", 0)]
    [InlineData("=ROW()-1", "=ROW()-1", 1)]
    public void ARecordWithACalculatedFieldIsFoundAgain(string head, string formula, int way)
    {
        _ = head;
        var c = new Calc("hu-HU").Fill("A1", "Név|Megjegyzés|Összeg|Állás/Anna|a|10|/Béla|b|20|/Csaba|c|30|/Dóra|d|40|");
        c.Ed.MakeTable(c.S, Calc.Range("A1:D5"), true);
        for (var r = 2; r <= 5; r++)
        {
            c["D" + r] = formula == "x" ? "x" : formula.Replace("ROW()", "SOR()").Replace("SUM(", "SZUM(").Replace("C2)", $"C{r})");
        }
        c.Ed.SetCheck(c.S, null, [Calc.Range("B2:B5")], new CheckDraft(CheckKind.Length) { Comparison = Comparison.AtMost, First = "3" });
        var s = new RecordSession(new TableRecords(c.Ed, c.Book.Tables[0], e => ("", e is EditRefusedException r ? r.Key : e.GetType().Name)), 2);
        Assert.Equal("Csaba", s.Entries[0].Value.Typed);
        s.Entries[1].Text = "hosszú szöveg";
        Assert.NotNull(s.Take(s.Entries[1]));
        var mark = s.Mark();
        if (way == 0)
        {
            c.Ed.DeleteRows(c.S, 1, 1);
        }
        else
        {
            c.Ed.InsertRows(c.S, 1, 1);
        }
        var found = s.Follow(mark);
        Assert.Equal((true, "Csaba", "hosszú szöveg"), (found, s.Entries[0].Value.Typed, s.Entries[1].Text));
    }

    /// <summary>10. The first saving of a workbook fails (the check, a full disk, called off): the unfinished file under its passing name stays in the folder of the user for good.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NothingIsLeftBehindWhenANewFileCannotBeWritten(bool isNew)
    {
        var folder = Directory.CreateTempSubdirectory("matrix-8a").FullName;
        try
        {
            var path = Path.Combine(folder, "a.xlsx");
            if (!isNew)
            {
                File.WriteAllText(path, "old");
            }
            Assert.Throws<IOException>(() => Matrix.Common.Files.SafeFile.Write(path, new byte[1000], _ => throw new IOException("no")));
            Assert.Equal(isNew ? [] : ["a.xlsx"], Directory.GetFiles(folder).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>11. Shapes over B:C to the very line; D:E beside them are hidden: nothing of the shapes is, but they cannot be put into a group "because of hidden columns". Over a hidden column they still cannot.</summary>
    [Theory]
    [InlineData(3, 4, false)]
    [InlineData(2, 2, true)]
    [InlineData(4, 4, false)]
    public void HiddenColumnsBesideAShapeAreNoReason(int first, int last, bool isRefused)
    {
        var c = Three(("twoCell", 64, 40, 128, 40), ("twoCell", 64, 100, 128, 40));
        c.Ed.HideCols(c.S, first, last, true);
        var e = Xunit.Record.Exception(() => c.Ed.GroupShapes(c.S, Drawing.Of(c.S)));
        Assert.Equal(isRefused ? "refused.group.not.hidden" : null, (e as EditRefusedException)?.Key);
    }

    /// <summary>12. A list of many things kept in a module variable: none of them has an end that would have to be told, but the next macro that begins a new list is stopped ("forgotten").</summary>
    [Theory]
    [InlineData(4000)]
    [InlineData(6000)]
    public void AnotherListMayTakeThePlaceOfALongOne(int count)
    {
        Module[] row = [new Module("Sor", VbaModuleKind.Class, "Public n As Long")];
        var s = new SelfStarter($"Public lista As Collection\nSub Auto_Open()\nDim i As Long, x As Sor\nSet lista = New Collection\nFor i = 1 To {count}\nSet x = New Sor\nx.n = i\nlista.Add x\nNext\nEnd Sub",
            "Private Sub Worksheet_Change(ByVal Target As Range)\nSet lista = New Collection\nlista.Add 5\nMsgBox lista.Count\nEnd Sub", others: row);
        s.Open();
        s.Type("A1", "x");
        Assert.Equal(["1"], s.Said);
    }

    /// <summary>13. An array formula of Excel over several cells is in a circle: D1 = A2 shows 0 beside a 1 in A2, without any error, or an error, whichever was entered first; and after opening zeros without an error.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnArrayOverSeveralCellsInACircleSaysSo(bool isArrayFirst)
    {
        var c = new Calc();
        void Array() => c.Book.History.Run("test", () => c.Book.Put(c.S, 0, 0, new Cell(CellValue.Empty, new Formula(Parser.Parse("D1:D3+1", FormulaSyntax.InFile, 0, 0), null, FormulaKind.Array, Calc.Range("A1:A3")), 0)));
        if (isArrayFirst)
        {
            Array();
        }
        c["D1"] = "=A2";
        if (!isArrayFirst)
        {
            Array();
        }
        Assert.Equal("#CIRCULAR!", c["A1"]);
        var again = new Calc(Again(c.Book));
        Assert.Equal("#CIRCULAR!", again["A1"]);
        again.Book.Calculator.RecalculateAll();
        Assert.Equal("#CIRCULAR!", again["A1"]);
        // And when the circle is broken, both are worked out.
        c["D1"] = again["D1"] = "6";
        Assert.Equal((State(c.Book), "7", "1"), (State(again.Book), again["A1"], again["A3"]));
    }

    /// <summary>15. A goal sought, and the value taken although the check of its cell warned against it: the recording of that stops every time it is played.</summary>
    [Fact]
    public void AGoalAcceptedAgainstACheckCanBePlayed()
    {
        static Calc Fresh()
        {
            var c = new Calc().Fill("A1", "1|=A1*2");
            c.Ed.SetCheck(c.S, null, [Calc.Range("A1")], new CheckDraft(CheckKind.Whole) { Comparison = Comparison.AtMost, First = "5", Level = CheckLevel.Ask });
            return c;
        }
        static void Seek(Calc c)
        {
            var search = c.Ed.SeekGoal(c.S, P("B1"), 20, c.S, P("A1")).Run();
            c.Ed.SetGoal(search, accept: true);
        }
        var first = Fresh();
        var r = Recorded(first, Seek);
        Assert.Equal("10", first["A1"]);
        var d = Fresh();
        new Player(d.Ed, r, d.S, default).PlayAll();
        Assert.Equal("10", d["A1"]);
    }

    /// <summary>16. A GROUPBY of our own that stands in its own list is taken for one of Excel after opening, and never worked out again, also when the circle is broken.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGroupingInACircleIsNotFrozenAfterOpening(bool isOwn)
    {
        var c = new Calc().Fill("A1", "a|1/b|2/a|3");
        c["B8"] = "=GROUPBY(A1:A10,B1:B10,SUM)";
        Assert.Equal("#CIRCULAR!", c["B8"]);
        var file = XlsxWriter.Write(c.Book);
        var book = XlsxReader.Read(isOwn ? file : Changed(file, "docProps/app.xml", x => x.Replace(XlsxWriter.Application, "Microsoft Excel")), En);
        var f = book.Sheets[0].Cells.Get(7, 1)!.Formula!;
        Assert.Equal((false, "#CIRCULAR!"), (f.KeepsLast, Calc.Text(book.Sheets[0].ValueAt(7, 1))));
    }

    private static string Part(byte[] file, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(file));
        using var r = new StreamReader(zip.GetEntry(name)!.Open());
        return r.ReadToEnd();
    }

    private static byte[] Changed(byte[] file, string part, Func<string, string> change)
    {
        var ms = new MemoryStream();
        ms.Write(file);
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            var text = change(Part(file, part));
            zip.GetEntry(part)!.Delete();
            using var w = new StreamWriter(zip.CreateEntry(part).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        return ms.ToArray();
    }

    // ---- Trials ----

    private static List<string> Boxes(Calc c) => [.. c.Ed.Layout!.BoxesOf(c.S, Drawing.Of(c.S)).Select(b => $"{b.X / Dot:0} {b.Y / Dot:0} {b.Width / Dot:0} {b.Height / Dot:0}")];

    private static string Col(Calc c, string a) => string.Join(",", Calc.Range(a) is var r ? Enumerable.Range(r.Row1, r.Rows).Select(i => string.Join("|", Enumerable.Range(r.Col1, r.Cols).Select(k => Calc.Text(c.S.ValueAt(i, k))))) : []);

    private static readonly string[] Long =
    [
        "=SUM(--(A1:A80={c}))", "=SUM(--({c}<>A1:A80))", "=SUM(IF(A1:A80=\"k\",B1:B80,0))", "=SUM(IF(A1:A80={c},B1:B80,C1:C80))", "=SUM(--(A1:A80>\"b\"))", "=SUM(--(UPPER(A1:A80)=\"K\"))", "=FILTER(B1:B80,A1:A80={c},\"no\")", "=SUMPRODUCT((A1:A80=\"K\")*(B1:B80>2))",
        "=SUM(IF(B1:B80>{c},B1:B80*2,C1:C80))", "=MATCH({c},A1:A80,0)", "=SORT(UNIQUE(A1:A80))", "=nevA", "=SUM(nevB)", "=SUM(nevC)+nevA", "=SUM(IF(ISNUMBER(B1:B80),B1:B80))", "=SUM(INDIRECT(\"B1:B80\")*1)", "=SUM((A1:A80={c})*OFFSET(B1,0,0,80,1))",
        "=SUM(C1:C80)", "=REDUCE(0,C1:C80,LAMBDA(a,b,a+N(b)))", "=SUM(MAP(A1:A80,LAMBDA(x,--(x={c}))))", "=IF({c}=\"k\",A1:A5,B1:B5)", "=IF(A1:A3={c},B1:C1,\"-\")", "=SUM(IF(E1:E80=\"k\",1,0))", "=SUM(IF(F1:H30={c},1,0))", "=SUM(--(F1:H30={c}))", "=COUNTA(F1:H30)", "={A}#", "=SUM(E1:H30)",
        "=GROUPBY(A1:A80,B1:B80,SUM)", "=VSTACK({A},A1:A4)", "=TRANSPOSE(A1:A3)", "=SEQUENCE(MOD(N({c}),4)+1,2)", "=SUM(INDIRECT(\"E1:H30\"))", "=SUM(OFFSET(E1,0,0,30,3))", "=IF(F1:G4={c},{A},0)", "=E1:F70=\"k\"", "=IF(E1:F70>2,E1:F70,\"-\")", "=XLOOKUP({c},A1:A80,B1:B80,\"-\")", "=SUM(IF(E1:F70>{c},E1:F70))", "={A}+1",
    ];

    private static CellPos P(string a1) => new(Calc.At(a1).Row, Calc.At(a1).Col);

    private static Recording Recorded(Calc c, Action<Calc> what)
    {
        using var recorder = new Recorder(c.Ed, c.S, default);
        what(c);
        return recorder.ToRecording("Próba")!;
    }

    private static string State(Workbook book, bool asInFile = false) => string.Join(' ', book.Sheets[0].Cells.In(Area.Whole).Where(x => !x.Cell.IsBlank).Select(x => Sheet.Key(x.Row, x.Col)).Concat(book.Sheets[0].Spills.Keys).Distinct().Order()
        .Select(k => (Row: (int)(k >> 14), Col: (int)(k & 16383))).Where(p => p.Col > 2 || p.Row < 8).Select(p => A1.Cell(p.Row, p.Col) + "=" + (book.Sheets[0].ValueAt(p.Row, p.Col) is var v && asInFile && v is { IsError: true, Error: > ErrorCode.GettingData } ? "#VALUE!" : v.IsNumber ? Math.Round(v.Number, 6).ToString(CultureInfo.InvariantCulture) : v.ToString())));

    /// <summary>Three shapes: sized with the cells, moved with them, fixed.</summary>
    private static Calc Three(params (string As, double X, double Y, double W, double H)[] shapes)
    {
        var c = new Calc();
        c.Ed.Layout = new PlainLayout();
        c["A1"] = "x";
        foreach (var s in shapes)
        {
            c.Ed.AddShape(c.S, "rect", c.Ed.Layout.PlacesOf(c.S, [new Matrix.Sheets.Shapes.ShapeBox(s.X * Dot, s.Y * Dot, s.W * Dot, s.H * Dot)])[0]);
        }
        var package = c.Book.Package!.Clone();
        var part = package.RelOfKind(c.S.Part!, "drawing")!.Target;
        var root = package.Xml(part)!;
        foreach (var (a, s) in root.Elements().Zip(shapes))
        {
            a.SetAttributeValue("editAs", s.As);
        }
        package.Set(part, root);
        c.Book.History.Run("test", () => c.Book.SetPackage(package));
        return c;
    }

    private const double Dot = 9525;
}
