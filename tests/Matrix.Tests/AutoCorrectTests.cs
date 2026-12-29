// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using System.Diagnostics;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Pivots;
using Matrix.Shell;
using Xunit;

namespace Matrix.Tests;

/// <summary>Slips that are put right by themselves, words that get a line, and asking the dictionary beside everything else.</summary>
public class AutoCorrectTests
{
    private static readonly Dictionary<string, string> Own = new(StringComparer.OrdinalIgnoreCase) { ["kf"] = "Kovács Ferenc", ["áfa"] = "ÁFA", ["bf"] = "Budapest, Fő utca" };

    private static AutoCorrect Slips(string language = "hu-HU", Func<string, bool>? isLeft = null, Func<string, bool?>? isRight = null, bool capitals = true) => new(language, Own, isLeft ?? (_ => false), isRight ?? (_ => null)) { WithCapitals = capitals };

    private static string? Of(string text, string before = "", AutoCorrect? slips = null) => (slips ?? Slips()).Of(text, before)?.Text;

    // ---- Texts ----

    [Theory]
    [InlineData("hgoy", "hogy")]
    [InlineData("Hgoy van?", "Hogy van?")]
    [InlineData("azt mondta, hgoy („hgoy”) jön.", "azt mondta, hogy („hogy”) jön.")]
    [InlineData("  öszesen:\n\tköltésg  ", "  összesen:\n\tköltség  ")]
    [InlineData("pl kf", "pl Kovács Ferenc")]
    [InlineData("kf és bf", "Kovács Ferenc és Budapest, Fő utca")]
    [InlineData("Kf.", "Kovács Ferenc.")]
    [InlineData("12 kg öszesen", "12 kg összesen")]
    public void ASlipIsPutRight(string typed, string expected) => Assert.Equal(expected, Of(typed));

    [Theory]
    [InlineData("hogy")]
    [InlineData("HGOY")]
    [InlineData("KF")]
    [InlineData("hGoy")]
    [InlineData("hgoy2")]
    [InlineData("hgoy-2")]
    [InlineData("AB-hgoy")]
    [InlineData("hgoy/12")]
    [InlineData("hgoy_1")]
    [InlineData("hgoy.hu")]
    [InlineData("www.hgoy.hu")]
    [InlineData("https://hgoy.hu/hgoy")]
    [InlineData("hgoy@peldda.hu")]
    [InlineData("C:\\hgoy\\öszesen")]
    [InlineData("\\\\hgoy\\öszesen")]
    [InlineData("#hgoy")]
    [InlineData("hgoyan")]
    [InlineData("h g o y")]
    [InlineData("")]
    [InlineData("   ")]
    public void AnythingElseIsLeftAlone(string typed) => Assert.Null(Of(typed));

    /// <summary>Where the new words are is needed for the line under them.</summary>
    [Fact]
    public void ItTellsWhatItHasDone()
    {
        var made = Slips().Of("Azt, hgoy kf „öszesen” bf")!;
        Assert.Equal("Azt, hogy Kovács Ferenc „összesen” Budapest, Fő utca", made.Text);
        Assert.Equal(["hgoy>hogy", "kf>Kovács Ferenc", "öszesen>összesen", "bf>Budapest, Fő utca"], made.Changes.Select(c => $"{c.From}>{c.To}"));
        Assert.All(made.Changes, c => Assert.Equal(c.To, made.Text.Substring(c.Start, c.To.Length)));
    }

    /// <summary>What was there before was not typed now; what the user has taken back stays; and what the dictionary knows is no slip.</summary>
    [Fact]
    public void WhatTheUserWantsStays()
    {
        Assert.Null(Of("hgoy van", "hgoy"));
        Assert.Equal("hgoy összesen", Of("hgoy öszesen", "ez a hgoy régi"));
        Assert.Null(Of("Hgoy", slips: Slips(isLeft: w => w.Equals("hgoy", StringComparison.OrdinalIgnoreCase))));
        Assert.Null(Of("hgoy", slips: Slips(isRight: w => w == "hgoy")));
        Assert.Equal("hogy", Of("hgoy", slips: Slips(isRight: w => w == "hogy")));
        // His own replacements are no slips: a dictionary has nothing to say about them.
        Assert.Equal("ÁFA", Of("áfa", slips: Slips(isRight: _ => true)));
    }

    /// <summary>Lists of names are left as they are: some slips are the names of people.</summary>
    [Fact]
    public void NamesAreLeftAlone()
    {
        Assert.Null(Of("Erös Ágnes"));
        Assert.Null(Of("Ágnes Erös"));
        Assert.Null(Of("Erös"));
        Assert.Null(Of("tegnap Öszesen úr járt itt"));
        Assert.Null(Of("Vlami Kft"));
        Assert.Equal("erős", Of("erös"));
        Assert.Equal("Összesen: 5", Of("Öszesen: 5"));
        Assert.Null(Of("Teh Wei Ling", slips: Slips("en-US")));
        Assert.Null(Of("Teh", slips: Slips("en-US")));
        foreach (var real in new[] { "Valkai Péter", "valkai", "Nemtudom szilva", "mégegyszer akkora", "a fizetsé" })
        {
            Assert.Null(Of(real));
        }
        Assert.Null(Of("Mr Thier", slips: Slips("en-US")));
        // Capitals inside a name.
        foreach (var name in new[] { "OBrien", "DArcy", "LAmour", "XBox" })
        {
            Assert.Null(Of(name, slips: Slips("en-US", isRight: w => !char.IsUpper(w[1]))));
        }
        // What the user has asked for himself is done everywhere.
        Assert.Equal("Dr. Kovács Ferenc Úr", Of("Dr. Kf Úr"));
    }

    /// <summary>KJanos may be the name of a user: only a dictionary can tell.</summary>
    [Fact]
    public void TwoCapitals()
    {
        bool? Knows(string w) => w is "Alma" or "Szilva" or "ÉRme";
        Assert.Equal("Alma. Szilva", Of("ALma. SZilva", slips: Slips(isRight: Knows)));
        Assert.Null(Of("ez itt SZilva úr", slips: Slips(isRight: Knows)));
        Assert.Null(Of("ALma", slips: Slips()));
        Assert.Null(Of("ALma", slips: Slips(isRight: Knows, capitals: false)));
        foreach (var other in new[] { "KJanos", "ALMa", "aLma", "KFt", "CDk", "ÉRme", "AlMa" })
        {
            Assert.Null(Of(other, slips: Slips(isRight: Knows)));
        }
        // A code stays one, whatever a dictionary makes of its parts.
        foreach (var code in new[] { "ALma-2", "ALma/körte", "ALma_új", "ALma.hu", "ALma2", "MBytes" })
        {
            Assert.Null(Of(code, slips: Slips(isRight: w => w[1] == char.ToLowerInvariant(w[1]))));
        }
    }

    [Fact]
    public void EachLanguageHasItsOwnSlips()
    {
        Assert.Equal("the total on Wednesday", Of("teh toatl on wensday", slips: Slips("en-US")));
        Assert.Equal("the", Of("teh", slips: Slips("en-GB")));
        Assert.Null(Of("teh"));
        Assert.Null(Of("hgoy", slips: Slips("en-US")));
        Assert.Null(Of("teh hgoy", slips: Slips("de-DE")));
        Assert.Equal("Kovács Ferenc", Of("kf", slips: Slips("de-DE")));
        Assert.Null(Of("teh", slips: Slips("")));
        Assert.Null(Of("teh", slips: Slips("nonsense")));
    }

    /// <summary>No slip leads to another one, and none of them is in the list as a right word.</summary>
    [Theory]
    [InlineData("hu-HU")]
    [InlineData("en-US")]
    public void TheListIsSound(string language)
    {
        var all = AutoCorrect.SlipsOf(language);
        Assert.True(all.Count > 60);
        foreach (var (from, to) in all)
        {
            Assert.True(AutoCorrect.IsPair(from, to), from);
            Assert.False(string.Equals(from, to, StringComparison.OrdinalIgnoreCase), from);
            Assert.All(to.Split(' '), w => Assert.False(all.ContainsKey(w), $"{from} → {to}"));
            Assert.Equal(to.ToLowerInvariant(), Slips(language).Of(from)!.Text.ToLowerInvariant());
        }
        // Slips are close to what was meant: anything else would be a slip in the list itself.
        Assert.All(all, p => Assert.True(Distance(p.Key.ToLowerInvariant(), p.Value.ToLowerInvariant()) <= 3, $"{p.Key} → {p.Value}"));
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var (corner, left) = (row[0], i);
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                (left, corner) = (Math.Min(Math.Min(left, row[j]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)), row[j]);
                row[j] = left;
            }
        }
        return row[^1];
    }

    /// <summary>Where Windows has the dictionary, it is asked: every slip is wrong, and everything put in its place is right.</summary>
    [Fact]
    public void WindowsAgreesWithTheEnglishList()
    {
        var windows = new WindowsSpelling();
        if (!windows.Knows("en-US"))
        {
            return;
        }
        Assert.Equal([], AutoCorrect.SlipsOf("en-US").Where(p => windows.Check("en-US", p.Key).Count == 0).Select(p => p.Key));
        Assert.Equal([], AutoCorrect.SlipsOf("en-US").Where(p => windows.Check("en-US", p.Value).Count > 0).Select(p => p.Value));
        // Two capitals are something it knows about as well.
        bool? IsRight(string w) => windows.Check("en-US", w).Count == 0;
        Assert.Equal("This is it. Garden", new AutoCorrect("en-US", new Dictionary<string, string>(), _ => false, IsRight).Of("THis is it. GArden")?.Text);
        Assert.Null(new AutoCorrect("en-US", new Dictionary<string, string>(), _ => false, IsRight).Of("CDs IDs PCs TVs KJanos MBytes"));
    }

    [Theory]
    [InlineData("kf", "Kovács", true)]
    [InlineData("k", "Kovács", false)]
    [InlineData("k f", "Kovács", false)]
    [InlineData("k1", "Kovács", false)]
    [InlineData("kf", "", false)]
    [InlineData("kf", "kf", false)]
    [InlineData("kf", "=A1", false)]
    [InlineData("kf", "'x", false)]
    [InlineData("kf", " x", false)]
    [InlineData("kf", "a\tb", false)]
    [InlineData("Kf", "Kovács", true)]
    [InlineData("KF", "Kovács", false)]
    [InlineData("eMail", "e-mail", false)]
    [InlineData("öt", "5", false)]
    [InlineData("minusz", "-B1", false)]
    [InlineData("minusz", "@B1", false)]
    public void WhatCanBeReplaced(string from, string to, bool can) => Assert.Equal(can, AutoCorrect.IsPair(from, to));

    // ---- Cells ----

    /// <summary>As the window does it: what was typed is a step, and what is put right another one.</summary>
    private static string? Type(Calc c, string at, string text, AutoCorrect? slips = null)
    {
        var (r, col) = Calc.At(at);
        var before = c.Ed.EditText(c.S, r, col);
        c.Ed.SetInput(c.S, r, col, text);
        if (c.Ed.CorrectionFor(c.S, new CellPos(r, col), text, before, slips ?? Slips()) is not { } right)
        {
            return null;
        }
        c.Ed.CorrectTyped(c.S, new CellPos(r, col), null, right.Text);
        return right.Text;
    }

    [Fact]
    public void TakingItBackLeavesWhatWasTyped()
    {
        var c = new Calc("hu-HU");
        c["A1"] = "régi";
        var before = c.Book.History.Position;
        Assert.Equal("hogy összesen", Type(c, "A1", "hgoy öszesen"));
        Assert.Equal("hogy összesen", c["A1"]);
        Assert.Equal((before + 2, Editor.AutoCorrectStep), (c.Book.History.Position, c.Book.History.UndoName));
        c.Book.History.Undo();
        Assert.Equal("hgoy öszesen", c["A1"]);
        c.Book.History.Undo();
        Assert.Equal("régi", c["A1"]);
        c.Book.History.Redo();
        c.Book.History.Redo();
        Assert.Equal("hogy összesen", c["A1"]);
    }

    /// <summary>Numbers, days, formulas, times, codes and what is a text by its sign are what was typed, to the last letter.</summary>
    [Theory]
    [InlineData("12,5")]
    [InlineData("2026.12.24")]
    [InlineData("január 5")]
    [InlineData("12:30")]
    [InlineData("50%")]
    [InlineData("1 200 Ft")]
    [InlineData("igaz")]
    [InlineData("=1+1")]
    [InlineData("=\"hgoy\"")]
    [InlineData("=HA(1=1;\"hgoy\";\"öszesen\")")]
    [InlineData("+hgoy")]
    [InlineData("-hgoy öszesen")]
    [InlineData("@hgoy")]
    [InlineData("'hgoy")]
    [InlineData("'=hgoy")]
    [InlineData("AB-hgoy-12")]
    [InlineData("jaunár 5")]
    [InlineData("jaunár 5.")]
    public void WhatIsNoPlainTextIsLeftAlone(string typed)
    {
        var c = new Calc("hu-HU");
        Assert.Null(Type(c, "B2", typed));
        var plain = new Calc("hu-HU");
        plain["B2"] = typed;
        Assert.Equal(plain.S.ValueAt(1, 1), c.S.ValueAt(1, 1));
        Assert.Equal(plain.Formula("B2"), c.Formula("B2"));
        Assert.Equal(1, c.Book.History.Position);
    }

    /// <summary>Of two columns with the same name one would become "Összeg2": what was typed is better than that.</summary>
    [Fact]
    public void TheHeadingsOfATableStayApart()
    {
        var c = new Calc("hu-HU").Fill("A1", "Összeg|Más/1|2/3|4");
        c.Ed.MakeTable(c.S, Calc.Range("A1:B3"), true);
        Assert.Null(Type(c, "B1", "Összge"));
        Assert.Equal("Összge", c["B1"]);
        Assert.Equal("Költség", Type(c, "B1", "Költésg"));
        Assert.Equal(["Összeg", "Költség"], c.Book.Tables[0].Columns);
    }

    /// <summary>In a cell for texts "január 5" is no day, so there it can be put right.</summary>
    [Fact]
    public void ACellForTexts()
    {
        var c = new Calc("hu-HU");
        c.Ed.SetStyle(c.S, [Calc.Range("A1")], new StyleChange { Format = "@" });
        Assert.Equal("január 5", Type(c, "A1", "jaunár 5"));
        Assert.True(c.S.ValueAt(0, 0).IsText);
    }

    /// <summary>What a rule of the cell has let in is not made something else, and a list keeps its end.</summary>
    [Fact]
    public void RulesAndTablesComeFirst()
    {
        var c = new Calc("hu-HU");
        c.Ed.SetCheck(c.S, null, [Calc.Range("A1:A3")], new CheckDraft(CheckKind.List) { Items = ["hgoy", "más"] });
        Assert.Null(Type(c, "A1", "hgoy"));
        c.Fill("D1", "Mi|Ár/Alma|5/Körte|6");
        c.Ed.MakeTable(c.S, Calc.Range("D1:E3"), true);
        // Typed under it, it has become a row; "Összesen" would have been no part of the table.
        Assert.Null(Type(c, "D4", "Összesne"));
        Assert.Equal("Összesne", c["D4"]);
        Assert.Equal("Költség", Type(c, "D5", "Költésg"));
        Assert.Equal(Calc.Range("D1:E5"), c.Book.Tables[0].Area);
    }

    /// <summary>Several sheets that are together are none of its business: only one of them would get it.</summary>
    [Fact]
    public void SheetsThatAreTogetherAreLeftAlone()
    {
        var c = new Calc("hu-HU").Fill("A1", "hgoy");
        var other = c.Ed.AddSheet(1, "Másik");
        c.Ed.SetInput(other, 0, 0, "hgoy");
        c.Ed.SetNote(c.S, new CellPos(0, 0), "hgoy");
        c.Ed.SetTogether([c.S, other]);
        Assert.Throws<EditRefusedException>(() => c.Ed.CorrectTyped(c.S, new CellPos(0, 0), null, "hogy"));
        Assert.Throws<EditRefusedException>(() => c.Ed.CorrectNote(c.S, new CellPos(0, 0), "hogy"));
        Assert.Throws<EditRefusedException>(() => c.Ed.PutRight(c.S, new CellPos(0, 0), "hgoy", 0, "hgoy", "hogy"));
        Assert.Equal("hgoy|hgoy", c["A1"] + "|" + other.ValueAt(0, 0).Text);
        Assert.Equal("hgoy", c.S.Notes.At(0, 0)!.Body);
    }

    [Fact]
    public void ManyCellsAtOnce()
    {
        var c = new Calc("hu-HU");
        var where = new[] { Calc.Range("A1:B3"), Calc.Range("D5") };
        c.Ed.SetInputs(c.S, where, new CellPos(0, 0), "öszesen");
        c.Ed.CorrectTyped(c.S, new CellPos(0, 0), where, "összesen");
        Assert.Equal(7, c.S.Cells.In(Area.Whole).Count(x => x.Cell.Constant.Text == "összesen"));
        c.Book.History.Undo();
        Assert.Equal(7, c.S.Cells.In(Area.Whole).Count(x => x.Cell.Constant.Text == "öszesen"));
    }

    [Fact]
    public void ANoteIsPutRightAsAStepOfItsOwn()
    {
        var c = new Calc("hu-HU");
        c.Ed.SetNote(c.S, new CellPos(0, 0), "hgoy");
        c.Ed.CorrectNote(c.S, new CellPos(0, 0), "hogy");
        Assert.Equal(("hogy", Editor.AutoCorrectStep), (c.S.Notes.At(0, 0)!.Body, c.Book.History.UndoName));
        c.Book.History.Undo();
        Assert.Equal("hgoy", c.S.Notes.At(0, 0)!.Body);
        c.Book.History.Undo();
        Assert.True(c.S.Notes.IsEmpty);
    }

    /// <summary>One word out of a menu: only if it still stands there, and as one step that shows its cell again.</summary>
    [Fact]
    public void OneWordOfACell()
    {
        var c = new Calc("hu-HU").Fill("B2", "almma és almma");
        var at = new CellPos(1, 1);
        Assert.False(c.Ed.PutRight(c.S, at, "más szöveg", 0, "almma", "alma"));
        Assert.False(c.Ed.PutRight(c.S, at, "almma és almma", 1, "almma", "alma"));
        Assert.False(c.Ed.PutRight(c.S, at, "almma és almma", 12, "almma", "alma"));
        var before = c.Book.History.Position;
        Assert.True(c.Ed.PutRight(c.S, at, "almma és almma", 9, "almma", "alma"));
        Assert.Equal(("almma és alma", before + 1, "undo.spelling"), (c["B2"], c.Book.History.Position, c.Book.History.UndoName));
        Assert.Equal(Calc.Range("B2"), ((Editor.Place)c.Book.History.Undo()!.Before!).Area);
        // Words stay words.
        c["B2"] = "márcc 5";
        Assert.True(c.Ed.PutRight(c.S, at, "márcc 5", 0, "márcc", "márc"));
        Assert.True(c.S.ValueAt(1, 1) is { IsText: true, Text: "márc 5" });
        // Nor is a day left behind in the look of the cell: 12 typed there later is a 12.
        Assert.Equal("General", c.Book.Styles[c.S.StyleAt(1, 1)].Format);
        var recording = MacroTests.Record(c, () =>
        {
            c.Ed.SetInput(c.S, 4, 4, "márcc 5");
            c.Ed.PutRight(c.S, new CellPos(4, 4), "márcc 5", 0, "márcc", "márc");
        });
        Assert.Equal(["márcc 5", "'márc 5"], recording.Steps.Select(s => Assert.IsType<TypeStep>(s).Text));
    }

    [Fact]
    public void WhatCannotBeChangedGetsNoLine()
    {
        var c = new Calc("hu-HU").Fill("A1", "Mi|Hol|Ár/almma|Bolt|5/almma|Piac|6");
        Assert.True(c.Ed.MayPutRight(c.S, new CellPos(1, 0)));
        c.Ed.AddPivot(c.Ed.PivotSourceOf(c.Ed.ListAt(c.S, Calc.Range("A1"))), new PivotPlan { Rows = [new PivotBy(0)], Values = [new PivotAsk(2)] }, "Tábla");
        var pivot = c.Book.Sheets.First(s => s.Pivots.All.Any());
        var body = pivot.Pivots.All.First().Full;
        Assert.False(c.Ed.MayPutRight(pivot, body.TopLeft));
        c.Ed.SetStyle(c.S, [Calc.Range("A3")], new StyleChange { Locked = false });
        c.Ed.Protect(c.S, Permissions.None);
        Assert.False(c.Ed.MayPutRight(c.S, new CellPos(1, 0)));
        Assert.True(c.Ed.MayPutRight(c.S, new CellPos(2, 0)));
    }

    /// <summary>A recording has what stands in the cell in the end, wherever it is played.</summary>
    [Fact]
    public void ARecordingHasIt()
    {
        var c = new Calc("hu-HU");
        var recording = MacroTests.Record(c, () => Type(c, "A1", "hgoy"));
        Assert.Equal(["hgoy", "hogy"], recording.Steps.Select(s => Assert.IsType<TypeStep>(s).Text));
    }

    // ---- Which words get a line ----

    [Theory]
    [InlineData("almma", "almma")]
    [InlineData("Almma és körrte", "Almma körrte")]
    [InlineData("Jó. Almma! „körrte” (szilvva)", "Almma körrte szilvva")]
    [InlineData("- Almma\n- Körrte", "Almma Körrte")]
    [InlineData("két almma, három körrte.", "almma három körrte")]
    [InlineData("Kovács János", "")]
    [InlineData("Nagy-Kovács Éva", "")]
    [InlineData("Tegnap Kovács jött", "jött")]
    [InlineData("Tegnap a Kovács jött", "Tegnap jött")]
    [InlineData("db kg Ft", "")]
    [InlineData("ALMMA", "")]
    [InlineData("iPhonne LibreOffice", "")]
    [InlineData("ab12 AB-12-almma almma/2 almma.hu almma@x.hu", "")]
    [InlineData("C:\\almma\\körrte", "")]
    [InlineData("https://almma.hu/körrte", "")]
    [InlineData("almma-körrte", "almma körrte")]
    public void WordsThatGetALine(string text, string expected) => Assert.Equal(expected, string.Join(" ", Words(text).Where(w => WordRules.IsMarked(text, w.Start, w.Length, "hu-HU")).Select(w => text.Substring(w.Start, w.Length))));

    /// <summary>All words, as if the dictionary knew none of them but "két", "Jó" and "és".</summary>
    private static List<(int Start, int Length)> Words(string text)
    {
        var all = new List<(int, int)>();
        for (var i = 0; i < text.Length; i++)
        {
            var from = i;
            while (i < text.Length && char.IsLetterOrDigit(text[i]))
            {
                i++;
            }
            if (i > from && text[from..i] is not ("két" or "Jó" or "és"))
            {
                all.Add((from, i - from));
            }
        }
        return all;
    }

    [Fact]
    public void InGermanACapitalIsNoName()
    {
        Assert.True(WordRules.IsMarked("ein Hauss hier", 4, 5, "de-DE"));
        Assert.False(WordRules.IsMarked("egy Hauss itt", 4, 5, "hu-HU"));
    }

    [Fact]
    public void WordsAreCounted()
    {
        Assert.Equal(3, WordRules.Count("Kovács János, 12 kg almma"));
        Assert.Equal(0, WordRules.Count("12 kg, AB1"));
        Assert.Equal(0, WordRules.Count(""));
    }

    /// <summary>Whatever a text is like, nothing breaks, and what is not a slip stays where it is.</summary>
    [Fact]
    public void AnyTextWillDo()
    {
        var random = new Random(42);
        string[] pieces = ["hgoy", "Öszesen", " ", "\n", "\t", ".", "„", "”", "(", "-", "12", "=", "@", "😀", "é", "a\u0301", "\0", "ß", "kf", "\r", "'", "/", "\ud83d"];
        for (var i = 0; i < 20_000; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(12)).Select(_ => pieces[random.Next(pieces.Length)]));
            if (Slips().Of(text) is { } made)
            {
                var back = made.Text;
                foreach (var c in made.Changes.Reverse())
                {
                    Assert.Equal(c.To, made.Text.Substring(c.Start, c.To.Length));
                    back = back[..c.Start] + c.From + back[(c.Start + c.To.Length)..];
                }
                Assert.Equal(text, back);
            }
            foreach (var (start, length) in Words(text))
            {
                WordRules.IsMarked(text, start, length, "hu-HU");
            }
        }
    }

    // ---- Asking the dictionary beside everything else ----

    private sealed class Counted(ISpelling inner, int wait = 0) : ISpelling
    {
        public ConcurrentQueue<string> Asked { get; } = [];

        public bool Knows(string language) => inner.Knows(language);

        public IReadOnlyList<(int Start, int Length)> Check(string language, string text)
        {
            Asked.Enqueue(text);
            Thread.Sleep(wait);
            return text == "boom" ? throw new InvalidOperationException("boom") : inner.Check(language, text);
        }

        public IReadOnlyList<string> Suggest(string language, string word) => inner.Suggest(language, word);
    }

    private static Counted Dictionary(int wait = 0)
    {
        var words = new TestSpelling();
        words.Words["hu-HU"] = ["alma", "körte"];
        return new Counted(words, wait);
    }

    private static void Until(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.ElapsedMilliseconds < 20_000, "it never came");
            Thread.Sleep(2);
        }
    }

    [Fact]
    [Trait("Category", "Speed")]
    public void NobodyWaitsForTheDictionary()
    {
        // Long enough to be told from a computer that is busy with other tests.
        var words = Dictionary(wait: 600);
        var told = 0;
        using var watch = new SpellWatch(() => words, act => act());
        watch.Learned += () => Interlocked.Increment(ref told);
        var clock = Stopwatch.StartNew();
        Assert.Null(watch.Known("hu-HU", "almma"));
        Assert.Null(watch.Has("hu-HU"));
        watch.Want("me", "hu-HU", ["almma", "körte"]);
        Assert.True(clock.ElapsedMilliseconds < 500, $"{clock.ElapsedMilliseconds} ms");
        Until(() => watch.IsIdle);
        Assert.Equal([(0, 5)], watch.Known("hu-HU", "almma")!);
        Assert.Equal([], watch.Known("hu-HU", "körte")!);
        Assert.True(watch.Has("hu-HU") == true && told > 0);
        // It is remembered, and in another language it is another question.
        watch.Want("me", "hu-HU", ["almma"]);
        Until(() => watch.IsIdle);
        Assert.Equal(2, words.Asked.Count);
        Assert.Null(watch.Known("en-US", "almma"));
    }

    /// <summary>Who has gone past a text does not make the others wait for it.</summary>
    [Fact]
    [Trait("Category", "Speed")]
    public void OnlyWhatIsStillSeenIsLookedAt()
    {
        var words = Dictionary(wait: 20);
        using var watch = new SpellWatch(() => words, act => act());
        for (var i = 0; i < 50; i++)
        {
            watch.Want("me", "hu-HU", [.. Enumerable.Range(0, 40).Select(n => $"page {i} line {n}")]);
        }
        Until(() => watch.IsIdle);
        Assert.NotNull(watch.Known("hu-HU", "page 49 line 0"));
        Assert.NotNull(watch.Known("hu-HU", "page 49 line 39"));
        Assert.True(words.Asked.Count < 100, $"{words.Asked.Count} texts of 2000");
    }

    /// <summary>A dictionary that fails has not said that a text is right. It is not asked all the time either.</summary>
    [Fact]
    public void AFailureIsNoAnswer()
    {
        var words = Dictionary();
        using var watch = new SpellWatch(() => words, act => act());
        watch.Want("me", "hu-HU", ["boom"]);
        Until(() => watch.IsIdle);
        Assert.Equal([], watch.Known("hu-HU", "boom")!);
        SpellWatch.AskAgain = 1;
        try
        {
            Thread.Sleep(30);
            Assert.Null(watch.Known("hu-HU", "boom"));
        }
        finally
        {
            SpellWatch.AskAgain = 20_000;
        }
    }

    /// <summary>Two who ask do not take each other's questions away, and a text nothing can be said about stops nobody.</summary>
    [Fact]
    public void SeveralAskAtOnce()
    {
        var words = Dictionary();
        using var watch = new SpellWatch(() => words, act => act());
        watch.Want("one", "hu-HU", ["boom", "almma"]);
        watch.Want("two", "hu-HU", ["körrte"]);
        Until(() => watch.IsIdle);
        Assert.Equal([], watch.Known("hu-HU", "boom")!);
        Assert.Single(watch.Known("hu-HU", "almma")!);
        Assert.Single(watch.Known("hu-HU", "körrte")!);
        Assert.Contains("alma", watch.Ask(s => s.Suggest("hu-HU", "almma"), 5000, []));
        Assert.Equal(["late"], watch.Ask(s =>
        {
            Thread.Sleep(300);
            return s.Suggest("hu-HU", "almma");
        }, 20, ["late"]));
    }

    /// <summary>The dictionary of Windows, where there is one, asked from several threads at once.</summary>
    [Fact]
    public void WindowsIsAskedOnAnotherThread()
    {
        var windows = new WindowsSpelling();
        if (!windows.Knows("en-US"))
        {
            return;
        }
        using var watch = new SpellWatch(() => windows, act => act());
        watch.Want("me", "en-US", [.. Enumerable.Range(0, 200).Select(i => $"This is a tset of words {i}")]);
        for (var i = 0; i < 50; i++)
        {
            Assert.Equal([(8, 4)], windows.Check("en-US", $"Another tset {i}"));
        }
        Until(() => watch.IsIdle);
        Assert.All(Enumerable.Range(0, 200), i => Assert.Equal([(10, 4)], watch.Known("en-US", $"This is a tset of words {i}")!));
        Assert.Contains("test", watch.Ask(s => s.Suggest("en-US", "tset"), 10_000, []));
    }

    /// <summary>Without a dictionary nothing is wrong, and nothing is asked again and again.</summary>
    [Fact]
    public void WithoutADictionaryNothingIsWrong()
    {
        var words = Dictionary();
        using var watch = new SpellWatch(() => words, act => act());
        watch.Want("me", "de-DE", ["Hauss", "Baumm"]);
        Until(() => watch.IsIdle && watch.Has("de-DE") is not null);
        Assert.False(watch.Has("de-DE"));
        Assert.Null(watch.Known("de-DE", "Hauss"));
        Assert.Empty(words.Asked);
        // The user has installed one, and wants it to be seen.
        ((ISpelling)words).Knows("de-DE");
        watch.Forget();
        Assert.Null(watch.Has("de-DE"));
    }
}
