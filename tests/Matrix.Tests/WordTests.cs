// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;
using Xunit;

namespace Matrix.Tests;

/// <summary>Lists of the user's own for filling, and going through the words of a sheet.</summary>
public class WordTests
{
    // ---- Lists ----

    private static Calc WithLists(params string[] lists)
    {
        var c = new Calc("hu-HU");
        c.Ed.OwnLists = [.. lists.Select(l => l.Split('|'))];
        return c;
    }

    private static string Filled(Calc c, string from, string to)
    {
        c.Ed.Fill(c.S, Calc.Range(from), Calc.Range(to));
        var a = Calc.Range(to);
        return string.Join("|", Enumerable.Range(0, (int)a.Count).Select(i => c.Shown(A1.Cell(a.Row1 + i / a.Cols, a.Col1 + i % a.Cols))));
    }

    [Theory]
    [InlineData("Apa", "A1", "A1:A6", "Apa|Zsófi|Bence|Anya|Apa|Zsófi")]
    [InlineData("apa", "A1", "A1:A4", "apa|zsófi|bence|anya")]
    [InlineData("APA", "A1", "A1:A3", "APA|ZSÓFI|BENCE")]
    [InlineData("Anya/Zsófi", "A1:A2", "A1:A6", "Anya|Zsófi|Anya|Zsófi|Anya|Zsófi")]
    [InlineData("Anya/Bence", "A1:A2", "A1:A4", "Anya|Bence|Zsófi|Apa")]
    [InlineData("Valaki", "A1", "A1:A3", "Valaki|Valaki|Valaki")]
    [InlineData("hétfő", "A1", "A1:A3", "hétfő|kedd|szerda")]
    public void AListOfOnesOwnGoesOn(string given, string from, string to, string expected)
    {
        var c = WithLists("Anya|Apa|Zsófi|Bence").Fill("A1", given);
        Assert.Equal(expected, Filled(c, from, to));
    }

    [Fact]
    public void ItGoesUpToo()
    {
        var c = WithLists("Anya|Apa|Zsófi|Bence").Fill("A5", "Zsófi");
        Assert.Equal("Apa|Zsófi|Bence|Anya|Apa|Zsófi".Split('|')[^2..], Filled(c, "A5", "A4:A5").Split('|')[..2]);
        Assert.Equal("Zsófi|Bence|Anya", Filled(c, "A5", "A5:C5"));
    }

    /// <summary>One's own lists come before those that are there anyway, and copying stays copying.</summary>
    [Fact]
    public void OnesOwnComesFirst()
    {
        var c = WithLists("Hétfő|Szerda|Péntek").Fill("A1", "Hétfő");
        Assert.Equal("Hétfő|Szerda|Péntek|Hétfő", Filled(c, "A1", "A1:A4"));
        c.Ed.Fill(c.S, Calc.Range("A1"), Calc.Range("A1:C1"), FillHow.Copy);
        Assert.Equal("Hétfő|Hétfő", $"{c["B1"]}|{c["C1"]}");
    }

    /// <summary>A macro takes the list along, and does not use one of the computer it is played on.</summary>
    [Fact]
    public void AMacroTakesItsListAlong()
    {
        var c = WithLists("Anya|Apa|Zsófi").Fill("A1", "Anya");
        var step = Assert.IsType<FillStep>(Assert.Single(MacroTests.Record(c, () => c.Ed.Fill(c.S, Calc.Range("A1"), Calc.Range("A1:A3"))).Steps));
        Assert.Equal(["Anya", "Apa", "Zsófi"], step.Words!);
        Assert.True(step.IsSound());
        Assert.False((step with { Words = ["egy"] }).IsSound());
        Assert.False((step with { Words = ["egy", ""] }).IsSound());
    }

    // ---- Words ----

    private static readonly DrawingPlace OnSheet = new(new CellPos(5, 1), (0, 0), new CellPos(8, 3), (0, 0), (0, 0), (200, 80));

    private static readonly HashSet<string> Right = [.. "alma körte szilva a kosárban van és kék piros nagyon szép márc".Split(' ')];

    private static IReadOnlyList<(int Start, int Length)> Check(string text)
    {
        var all = new List<(int, int)>();
        for (var i = 0; i < text.Length; i++)
        {
            var from = i;
            while (i < text.Length && char.IsLetterOrDigit(text[i]))
            {
                i++;
            }
            if (i > from && !Right.Contains(text[from..i].ToLowerInvariant()))
            {
                all.Add((from, i - from));
            }
        }
        return all;
    }

    private static SpellWalk Walk(Calc c, string? where = null, params string[] known) => new(c.Ed, c.S, where is null ? null : [Calc.Range(where)], Check, known.Contains);

    private static string All(SpellWalk w)
    {
        var all = new List<string>();
        while (w.Next() is { } hit)
        {
            all.Add((hit.Cell?.ToString() ?? "shape") + ":" + hit.Word);
            w.Skip();
            Assert.True(all.Count < 1000);
        }
        return string.Join(" ", all);
    }

    [Fact]
    public void ItGoesFromWordToWord()
    {
        var c = new Calc("hu-HU").Fill("A1", "Alma almma|körrte/12|=\"hibbás\"/A körte szépp és pirros|szilva");
        c.Ed.AddShape(c.S, "rect", OnSheet, "Szépp alma");
        Assert.Equal("A1:almma B1:körrte A3:szépp A3:pirros shape:Szépp", All(Walk(c)));
        Assert.Equal("B1:körrte", All(Walk(c, "B1:B3")));
        Assert.Equal("A1:almma A3:pirros", All(Walk(c, null, "körrte", "szépp", "Szépp")));
        var w = Walk(c);
        w.Next();
        w.Skip();
        w.Next();
        w.Skip();
        Assert.Equal("szépp", w.Next()!.Word);
        w.SkipAll();
        // Said once, it goes for both, whatever its first letter is.
        Assert.Equal("pirros", w.Next()!.Word);
        w.Skip();
        Assert.Null(w.Next());
    }

    [Theory]
    [InlineData("ABC-kód")]
    [InlineData("valaki@peldda.hu")]
    [InlineData("https://peldda.hu/valammi")]
    [InlineData("www.peldda.hu")]
    [InlineData("C:\\Mappaa\\fajll")]
    [InlineData("AB12c")]
    public void CodesAndAddressesAreNoWords(string text)
    {
        var c = new Calc("hu-HU");
        c["A1"] = text;
        Assert.DoesNotContain(":ABC", All(Walk(c)));
        Assert.True(text.StartsWith("ABC", StringComparison.Ordinal) || All(Walk(c)).Length == 0, All(Walk(c)));
    }

    [Fact]
    public void AWordIsPutRight()
    {
        var c = new Calc("hu-HU").Fill("A1", "Almma és almma/almma/almmafa");
        var before = c.Book.History.Position;
        var w = Walk(c);
        w.Next();
        w.Fix("Alma");
        Assert.Equal("Alma és almma", c["A1"]);
        Assert.Equal(before + 1, c.Book.History.Position);
        Assert.Equal("almma", w.Next()!.Word);
        Assert.Equal(8, w.Current!.Start);
        Assert.Equal(2, w.FixAll("alma"));
        Assert.Equal("Alma és alma|alma|almmafa", $"{c["A1"]}|{c["A2"]}|{c["A3"]}");
        Assert.Equal((before + 2, "undo.spelling"), (c.Book.History.Position, c.Book.History.UndoName));
        c.Book.History.Undo();
        Assert.Equal("Alma és almma|almma", $"{c["A1"]}|{c["A2"]}");
        Assert.Equal("almmafa", Walk(c, "A3").Next()!.Word);
    }

    /// <summary>Corrected, words stay words, and letters keep their look.</summary>
    [Fact]
    public void WhatIsPutRightStaysAText()
    {
        var c = new Calc("hu-HU");
        c["A1"] = "márcc 5";
        c["A2"] = "'almma";
        c["A3"] = "almma szép";
        c.Ed.SetLetters(c.S, 2, 0, 6, 4, new StyleChange { Bold = true });
        var w = Walk(c);
        w.Next();
        w.Fix("márc");
        Assert.Equal("márc 5", c["A1"]);
        Assert.True(c.S.ValueAt(0, 0).IsText);
        w.Next();
        w.Fix("=1+1");
        Assert.Equal("=1+1", c["A2"]);
        Assert.Null(c.S.Cells.Get(1, 0)!.Formula);
        w.Next();
        w.Fix("alma");
        Assert.Equal("alma szép", c["A3"]);
        Assert.True(c.S.Cells.Get(2, 0)!.Extra?.Rich is not null);
        Assert.Equal(3, c.Book.History.Position - 5 + 1);
    }

    [Fact]
    public void WordsOnShapesArePutRight()
    {
        var c = new Calc("hu-HU").Fill("A1", "pirros");
        c.Ed.AddShape(c.S, "rect", OnSheet, "pirros alma\nszépp", new ShapeDress { Bold = true });
        var w = Walk(c);
        w.Next();
        Assert.Equal(2, w.FixAll("piros"));
        Assert.Equal("szépp", w.Next()!.Word);
        w.Fix("szép");
        Assert.Null(w.Next());
        var part = ShapePicture.Of(c.S, Drawing.Of(c.S))[0];
        Assert.Equal("piros alma\nszép", part.Text!.Plain);
        Assert.True(part.Text.Paragraphs[0].Runs[0].Bold);
    }

    /// <summary>What has been changed or deleted meanwhile is no trouble.</summary>
    [Fact]
    public void ChangesMeanwhileAreSeen()
    {
        var c = new Calc("hu-HU").Fill("A1", "almma/körrte/szilvva");
        var w = Walk(c);
        w.Next();
        c["A1"] = "7";
        w.Fix("alma");
        Assert.Equal("7", c["A1"]);
        c["A2"] = "körte";
        Assert.Equal("szilvva", w.Next()!.Word);
        c.Ed.DeleteRows(c.S, 0, 3);
        w.FixAll("szilva");
        Assert.Null(w.Next());
    }

    [Fact]
    public void AProtectedCellIsRefusedAndNothingIsLost()
    {
        var c = new Calc("hu-HU").Fill("A1", "almma/almma");
        c.Ed.Protect(c.S, Permissions.None);
        var w = Walk(c);
        w.Next();
        Assert.Throws<EditRefusedException>(() => w.Fix("alma"));
        Assert.Throws<EditRefusedException>(() => w.FixAll("alma"));
        Assert.Equal("almma", w.Next()!.Word);
        w.SkipAll();
        Assert.Null(w.Next());
    }
}
