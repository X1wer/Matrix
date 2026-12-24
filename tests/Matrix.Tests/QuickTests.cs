// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Common.Files;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Xunit;

namespace Matrix.Tests;

/// <summary>What makes big files quick gives the same results as the slow way.</summary>
public class QuickTests
{
    // Numbers that look the same but are not quite, two zeros, letters that count as one or do not, what search signs mean, and what is no text at all.
    private static readonly string[] Hungarian = ["=0,1+0,2", "0,3", "=1/3", "0,333333333333333", "0,33333333333333", "0", "=0*-1", "-5", "=-5,00000000000001", "100", "'100", "alma", "ALMA", "Álma", "alma ", "a*a", "a?ma", "~*", "straße", "strasse", "STRASSE", "coop", "co-op", "IGAZ", "=1/0", "=HIÁNYZIK()", "", "1e300", "2026.12.24", "Kovács", "kovacs", "cs", "CS", "c", "zs"];
    private static readonly string[] Queries = [.. Hungarian, "al*", "?lma", "~*", "0,30000000000000004", "nincs", "*s", "'>5", "'<>alma", "'=100", "'>=0", "'<0", "'=", "'<>"];

    private static readonly string[] Formulas = ["=HOL.VAN({0};{1};0)", "=HAHIBA(FKERES({0};{2};2;HAMIS);\"-\")", "=XKERES({0};{1};{3};\"-\")", "=XKERES({0};{1};{3};\"-\";0;-1)", "=DARABTELI({1};{0})", "=SZUMHA({1};{0};{3})", "=SZUMHATÖBB({3};{1};{0};{3};\">10\")", "=HAHIBA(ÁTLAGHA({1};{0};{3});\"-\")"];

    private static string Formula(int kind, int row) => string.Format(CultureInfo.InvariantCulture, Formulas[kind], $"$D{row + 1}", "$A$1:$A$150", "$A$1:$B$150", "$B$1:$B$150");

    private static void List(Calc c, Func<int, string> at)
    {
        for (var r = 0; r < 150; r++)
        {
            c.Ed.SetInput(c.S, r, 0, at(r));
            c.Ed.SetInput(c.S, r, 1, (r + 1).ToString(CultureInfo.InvariantCulture));
        }
        for (var q = 0; q < Queries.Length; q++)
        {
            c.Ed.SetInput(c.S, q, 3, Queries[q]);
        }
    }

    /// <summary>Thousands of lookups in the same list use an index; a single one goes through the list. Both find the same.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TheIndexFindsWhatGoingThroughFinds(int seed)
    {
        var random = new Random(seed);
        var list = Enumerable.Range(0, 150).Select(_ => Hungarian[random.Next(Hungarian.Length)]).ToArray();
        var many = new Calc("hu-HU");
        List(many, r => list[r]);
        void Compare(string when)
        {
            var one = new Calc("hu-HU");
            List(one, r => list[r]);
            for (var kind = 0; kind < Formulas.Length; kind++)
            {
                for (var q = 0; q < Queries.Length; q++)
                {
                    // It is the only one that asks: the list is gone through. Another cell of the list drops what is known of it.
                    one.Ed.SetInput(one.S, 0, 5, Formula(kind, q));
                    var expected = Calc.Text(one.S.ValueAt(0, 5));
                    one.Ed.SetInput(one.S, 0, 5, "");
                    one.Ed.SetInput(one.S, 149, 0, "");
                    one.Ed.SetInput(one.S, 149, 0, list[149]);
                    Assert.True(expected == Calc.Text(many.S.ValueAt(q, 5 + kind)), $"{when}: {Formula(kind, q)} of [{Queries[q]}]: {expected}, but with the index {Calc.Text(many.S.ValueAt(q, 5 + kind))}");
                }
            }
        }
        // All of them at once, so that they share what is known.
        many.Book.History.Run("test", () =>
        {
            for (var kind = 0; kind < Formulas.Length; kind++)
            {
                for (var q = 0; q < Queries.Length; q++)
                {
                    many.Ed.SetInput(many.S, q, 5 + kind, Formula(kind, q));
                }
            }
        }, null);
        Compare("first");
        // The list changes: what was known of it is known no longer.
        for (var i = 0; i < 6; i++)
        {
            var (row, now) = (random.Next(150), Hungarian[random.Next(Hungarian.Length)]);
            list[row] = now;
            many.Ed.SetInput(many.S, row, 0, now);
        }
        Compare("changed");
        many.Book.History.Undo();
        many.Book.History.Redo();
        Compare("undone and redone");
    }

    /// <summary>Changes of cells are kept in blocks. Taken back one by one or together, everything is as it was.</summary>
    [Fact]
    public void ManySmallChangesAreTakenBackInTheirOrder()
    {
        var random = new Random(7);
        var c = new Calc("hu-HU");
        var second = c.Ed.AddSheet(1, "Másik");
        var states = new List<string> { Calc.State(c.Book) };
        for (var step = 0; step < 12; step++)
        {
            c.Book.History.Run("test", () =>
            {
                for (var i = 0; i < (step == 5 ? 5000 : 40); i++)
                {
                    // The same cell several times, two sheets in turn, and something else in between.
                    var sheet = random.Next(3) == 0 ? second : c.S;
                    var (row, col) = (random.Next(12), random.Next(4));
                    switch (random.Next(14))
                    {
                        case 3: c.Book.PutRow(sheet, row, sheet.Cells.Props(row).WithHidden(random.Next(2) == 0)); break;
                        case 4: c.Ed.SetStyle(sheet, [new Area(row, col, row, col)], new StyleChange { Bold = random.Next(2) == 0 }); break;
                        case 0: c.Ed.Merge(sheet, new Area(20 + row, 0, 20 + row, 2), false); break;
                        case 1: c.Ed.SetInput(sheet, row, col, "=SZUM(A20:A25)"); break;
                        case 2: c.Ed.SetInput(sheet, row, col, ""); break;
                        default: c.Ed.SetInput(sheet, row, col, random.Next(1000).ToString(CultureInfo.InvariantCulture)); break;
                    }
                }
            }, null);
            states.Add(Calc.State(c.Book));
        }
        for (var i = states.Count - 2; i >= 0; i--)
        {
            c.Book.History.Undo();
            Assert.Equal(states[i], Calc.State(c.Book));
        }
        for (var i = 1; i < states.Count; i++)
        {
            c.Book.History.Redo();
            Assert.Equal(states[i], Calc.State(c.Book));
        }
    }

    /// <summary>The search has a short way for plain letters. It finds what the comparison that knows all languages does.</summary>
    [Fact]
    public void TheQuickSearchFindsTheSame()
    {
        var random = new Random(11);
        const string Letters = "aAáÁeéiíoóöőuúüűbcsCSzßæıI019 .,:;/%+()=-'*?~";
        string Any(int most) => string.Concat(Enumerable.Range(0, random.Next(1, most)).Select(_ => Letters[random.Next(Letters.Length)]));
        foreach (var language in new[] { "hu-HU", "en-US" })
        {
            var c = new Calc(language);
            c.Book.History.Run("test", () =>
            {
                for (var r = 0; r < 260; r++)
                {
                    c.Book.Put(c.S, r, 0, new Cell(Any(7), null, 0));
                    c.Book.Put(c.S, r, 1, new Cell(random.Next(4) switch { 0 => random.Next(100_000) / 100.0, 1 => random.Next(60_000), 2 => random.NextDouble() * 1e25, _ => -random.Next(100) / 7.0 }, null, 0));
                }
            }, null);
            string[] formats = ["General", "#,##0", "0.00%", "#,##0.00\\ \"Ft\"", "yyyy/mm/dd", "0.0E+00", "[Red]0;\"mínusz\" 0", "mmmm d", "(0)", "@", "h:mm AM/PM", "[$-F800]dddd, mmmm dd, yyyy", "[$€-2] #,##0", "[$Ft-40E] 0", "General\" db\"", "yyyy.mm.dd h:mm", "\"ß\"0"];
            for (var i = 0; i < formats.Length; i++)
            {
                c.Ed.SetStyle(c.S, [new Area(i * 15, 1, (i * 15) + 14, 1)], new StyleChange { Format = formats[i] });
            }
            var compare = CultureInfo.InvariantCulture.CompareInfo;
            string[] words = ["ft", "Ft", "e", "E+", "mínusz", "minusz", "dec", "19", "1 0", ".", ",", "%", "(", "5e", "MÁJ", "maj", "ss", "ı", "i", "am", "PM", "m", "db", "day", "nap", "sze", "ber", "€", "ß", "s", "y"];
            foreach (var query in words.Concat(Enumerable.Range(0, 120).Select(_ => Any(4))).Where(q => q.IndexOfAny(['*', '?']) < 0))
            {
                foreach (var (matchCase, whole) in new[] { (false, false), (true, false), (false, true) })
                {
                    var flags = matchCase ? CompareOptions.None : CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
                    bool Fits(string text) => whole ? compare.Compare(text, query, flags) == 0 : compare.IndexOf(text, query, flags) >= 0;
                    var expected = c.S.Cells.In(Area.Whole).Where(x => Fits(x.Cell.Constant.IsText ? x.Cell.Constant.Text : c.Ed.Shown(c.S, x.Row, x.Col)) || x.Cell.Constant.IsNumber && Fits(c.Ed.EditText(c.S, x.Row, x.Col))).Select(x => A1.Cell(x.Row, x.Col));
                    var found = c.Ed.FindAll(c.S, new FindOptions(query) { MatchCase = matchCase, WholeCell = whole }).Select(x => A1.Cell(x.Row, x.Col));
                    Assert.True(expected.SequenceEqual(found), $"[{query}] {matchCase} {whole} {language}: {string.Join(" ", expected.Except(found).Take(3).Select(a => $"{a}[{c.Ed.Shown(c.S, Calc.At(a).Row, Calc.At(a).Col)}]"))} / {string.Join(" ", found.Except(expected).Take(3))}");
                }
            }
        }
    }

    /// <summary>The check before saving finds whatever is not the same in the file.</summary>
    [Fact]
    public void TheCheckFindsEveryKindOfDifference()
    {
        static Calc Make()
        {
            var c = new Calc("hu-HU").Fill("A1", "Mire|Mennyi|Nap/Tej|450|2026.01.02/Kenyér|890|2026.01.03/Alma|620|2026.01.04/|=SZUM(B2:B4)/IGAZ|=1/0|'012");
            c.Ed.Merge(c.S, Calc.Range("E1:F2"), false);
            c.Ed.AddSheet(1, "Másik");
            return c;
        }
        var file = XlsxWriter.Write(Make().Book);
        XlsxWriter.Verify(Make().Book, file);
        var changes = new Dictionary<string, Action<Calc>>
        {
            ["a number"] = c => c["B3"] = "891",
            ["the last digit"] = c => c.Ed.SetInput(c.S, 2, 1, "890,000000000001"),
            ["a text"] = c => c["A3"] = "kenyér",
            ["a space"] = c => c["A3"] = "Kenyér ",
            ["a number that was a text"] = c => c["C6"] = "12",
            ["a cell more"] = c => c["H40"] = "x",
            ["a cell less"] = c => c["A4"] = "",
            ["a formula"] = c => c["B5"] = "=SZUM(B2:B3)+620",
            ["a formula that was a value"] = c => c["B3"] = "=890",
            ["a value that was a formula"] = c => c["B5"] = "1960",
            ["a yes"] = c => c["A6"] = "HAMIS",
            ["an error"] = c => c["B6"] = "=HIÁNYZIK()",
            ["a colour"] = c => c.Ed.SetStyle(c.S, [Calc.Range("A3")], new StyleChange { Fill = 0xFF0000 }),
            ["the colour of an empty cell"] = c => c.Ed.SetStyle(c.S, [Calc.Range("D30")], new StyleChange { Fill = 0xFF0000 }),
            ["bold"] = c => c.Ed.SetStyle(c.S, [Calc.Range("A1:C1")], new StyleChange { Bold = true }),
            ["merged cells"] = c => c.Ed.Merge(c.S, Calc.Range("H1:I2"), false),
            ["the name of a sheet"] = c => c.Ed.RenameSheet(c.Book.Sheets[1], "Más"),
            ["a sheet"] = c => c.Ed.AddSheet(2, "Harmadik"),
            ["another sheet"] = c => c.Ed.SetInput(c.Book.Sheets[1], 0, 0, "x"),
        };
        foreach (var (what, change) in changes)
        {
            var c = Make();
            change(c);
            Assert.True(Record.Exception(() => XlsxWriter.Verify(c.Book, file)) is SaveCheckException, what);
            XlsxWriter.Verify(c.Book, XlsxWriter.Write(c.Book));
        }
    }
}
