// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Formats;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Macros;

/// <summary>
/// The words of the macro language, Hungarian and English. Both are understood everywhere, with or without accents and
/// in capital or small letters; the English form is also the name a command has in the program.
/// </summary>
internal static class MacroWords
{
    /// <summary>What a line can begin with.</summary>
    public static readonly IReadOnlyList<(string Hungarian, string English)> Commands =
    [
        ("ha", "if"), ("különben", "else"), ("vége", "end"), ("ismételd", "repeat"), ("minden", "for"), ("minden", "for each"), ("amíg", "while"),
        ("kilép", "break"), ("tovább", "continue"), ("állj", "stop"), ("legyen", "let"), ("hely", "place"), ("üzenet", "message"),
        ("töröld", "clear"), ("töröld a formázást", "clear format"), ("képlet", "formula"), ("másold", "copy"), ("helyezd át", "move"), ("töltsd ki", "fill"),
        ("rendezd", "sort"), ("szűrd", "filter"), ("minden látszik", "show all"), ("szűrő ki", "filter off"),
        ("új sor", "new row"), ("új oszlop", "new column"), ("új lap", "new sheet"), ("töröld a sort", "delete row"), ("töröld az oszlopot", "delete column"), ("töröld a lapot", "delete sheet"),
        ("formázd", "format"), ("számformátum", "number format"), ("oszlopszélesség", "column width"), ("sormagasság", "row height"),
        ("rejtsd el", "hide"), ("mutasd", "show"), ("rejtsd el a lapot", "hide sheet"), ("mutasd a lapot", "show sheet"),
        ("egyesítsd", "merge"), ("válaszd szét", "unmerge"), ("lap", "sheet"), ("lapnév", "sheet name"), ("jegyzet", "note"), ("rögzítsd", "freeze"), ("lejátszd", "play"),
    ];

    /// <summary>What stands between the parts of a line. No variable can be called like these.</summary>
    public static readonly IReadOnlyList<(string Hungarian, string English)> Links =
    [
        ("akkor", "then"), ("ebben", "in"), ("lépés", "step"), ("alkalommal", "times"), ("ide", "to"), ("eddig", "to"), ("eszerint", "by"), ("ahol", "where"), ("és", "and"),
    ];

    /// <summary>What is hung on a number: 2-től 10-ig, 5-ször.</summary>
    public static readonly IReadOnlyList<string> Endings = ["tól", "től", "ig", "szor", "szer", "ször"];

    /// <summary>What may stand at the end of a line.</summary>
    public static readonly IReadOnlyList<(string Hungarian, string English)> Ways =
    [
        ("csökkenő", "descending"), ("növekvő", "ascending"), ("csak értéket", "values only"), ("csak képletet", "formulas only"), ("csak formázást", "format only"), ("elforgatva", "turned"),
        ("hozzáadva", "added"), ("kivonva", "subtracted"), ("szorozva", "multiplied"), ("osztva", "divided"), ("üresek nélkül", "without blanks"), ("hivatkozásként", "as links"),
        ("automatikus", "automatic"),
    ];

    /// <summary>The cells that were selected when the macro was started.</summary>
    public static readonly (string Hungarian, string English) Selection = ("kijelölés", "selection");

    private static readonly Dictionary<string, string> ByWords = Named(Commands);

    private static readonly int MostWords = Commands.Max(c => Math.Max(c.Hungarian.Split(' ').Length, c.English.Split(' ').Length));

    /// <summary>Folded words no variable may be called like.</summary>
    private static readonly HashSet<string> Reserved = [.. new[] { "if", "else", "end", "repeat", "for", "while", "break", "continue", "stop", "let", "place" }.SelectMany(k => Commands.Where(c => c.English == k)).Concat(Links).Append(Selection)
        .SelectMany(c => new[] { c.Hungarian, c.English }).Concat(Endings).Concat(["igaz", "hamis", "true", "false", "each"]).Select(Fold)];

    private static readonly Dictionary<string, string> ByWay = Named(Ways);

    private static Dictionary<string, string> Named(IEnumerable<(string Hungarian, string English)> words)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (hungarian, english) in words)
        {
            all.TryAdd(Fold(hungarian), english);
            all.TryAdd(Fold(english), english);
        }
        return all;
    }

    /// <summary>Small letters without accents: "Különben" and "kulonben" are the same word.</summary>
    public static string Fold(string word)
    {
        var sb = new StringBuilder(word.Length);
        foreach (var c in word.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        return sb.ToString();
    }

    private static readonly HashSet<string> LinkWords = [.. Links.Concat(Ways).Append((Hungarian: "különben", English: "else")).SelectMany(l => new[] { l.Hungarian, l.English }).SelectMany(l => l.Split(' ')).Select(Fold)];

    /// <summary>Whether a word stands between or behind the parts of a line.</summary>
    public static bool IsLink(string word) => word.Length <= 20 && LinkWords.Contains(Fold(word));

    public static bool IsReserved(string name) => Reserved.Contains(Fold(name));

    public static bool IsLetter(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>The words from a place on, each with where it is; only spaces may stand between them.</summary>
    public static List<(int Start, int End, string Folded)> WordsAt(string line, int start, int end, int most)
    {
        var words = new List<(int, int, string)>();
        while (words.Count < most)
        {
            while (start < end && char.IsWhiteSpace(line[start]))
            {
                start++;
            }
            var from = start;
            while (start < end && IsLetter(line[start]))
            {
                start++;
            }
            if (start == from)
            {
                break;
            }
            words.Add((from, start, Fold(line[from..start])));
        }
        return words;
    }

    /// <summary>The command a line begins with: the longest one that fits.</summary>
    public static (string Name, int End)? CommandAt(string line, int start, int end) => Longest(ByWords, WordsAt(line, start, end, MostWords));

    /// <summary>One of the <see cref="Ways"/>.</summary>
    public static (string Name, int End)? WayAt(string line, int start, int end) => Longest(ByWay, WordsAt(line, start, end, 2));

    private static (string Name, int End)? Longest(Dictionary<string, string> all, List<(int Start, int End, string Folded)> words)
    {
        for (var n = words.Count; n > 0; n--)
        {
            if (all.TryGetValue(string.Join(' ', words.Take(n).Select(w => w.Folded)), out var name))
            {
                return (name, words[n - 1].End);
            }
        }
        return null;
    }

    // ---- How cells look ----

    public static readonly IReadOnlyList<(string Hungarian, string English, int Rgb)> Colors =
    [
        ("fekete", "black", 0x000000), ("fehér", "white", 0xFFFFFF), ("piros", "red", 0xE00000), ("kék", "blue", 0x1F5FBF), ("zöld", "green", 0x1E8A3C), ("sárga", "yellow", 0xFFE600),
        ("narancs", "orange", 0xF28C00), ("lila", "purple", 0x7B3FA0), ("rózsaszín", "pink", 0xF06CA8), ("barna", "brown", 0x8B5A2B), ("szürke", "gray", 0x808080),
        ("világoskék", "light blue", 0xDCEBFA), ("világoszöld", "light green", 0xDDF2DD), ("világossárga", "light yellow", 0xFFF8CC), ("világospiros", "light red", 0xFADADA), ("világosszürke", "light gray", 0xE8E8E8),
        ("sötétkék", "dark blue", 0x12355B), ("sötétzöld", "dark green", 0x0F4D22), ("sötétpiros", "dark red", 0x8B0000), ("sötétszürke", "dark gray", 0x404040),
    ];

    /// <summary>What cells can look like, without the colours.</summary>
    public static readonly IReadOnlyList<(string Hungarian, string English, Action<MacroLook> Set)> Looks =
    [
        ("félkövér", "bold", l => l.Change = l.Change with { Bold = true }), ("nem félkövér", "not bold", l => l.Change = l.Change with { Bold = false }),
        ("dőlt", "italic", l => l.Change = l.Change with { Italic = true }), ("nem dőlt", "not italic", l => l.Change = l.Change with { Italic = false }),
        ("aláhúzott", "underlined", l => l.Change = l.Change with { Underline = Underline.Single }), ("nem aláhúzott", "not underlined", l => l.Change = l.Change with { Underline = Underline.None }),
        ("áthúzott", "struck out", l => l.Change = l.Change with { Strike = true }), ("nem áthúzott", "not struck out", l => l.Change = l.Change with { Strike = false }),
        ("balra", "left", l => l.Change = l.Change with { HAlign = HAlign.Left }), ("középre", "center", l => l.Change = l.Change with { HAlign = HAlign.Center }), ("jobbra", "right", l => l.Change = l.Change with { HAlign = HAlign.Right }),
        ("felülre", "top", l => l.Change = l.Change with { VAlign = VAlign.Top }), ("alulra", "bottom", l => l.Change = l.Change with { VAlign = VAlign.Bottom }),
        ("sortöréssel", "wrapped", l => l.Change = l.Change with { Wrap = true }), ("sortörés nélkül", "not wrapped", l => l.Change = l.Change with { Wrap = false }),
        ("nincs háttér", "no background", l => l.Change = l.Change with { Fill = -1 }),
        ("szegély", "borders", l => l.Border = BorderKind.All), ("keret", "outline", l => l.Border = BorderKind.Outline), ("nincs szegély", "no borders", l => l.Border = BorderKind.None),
    ];

    /// <summary>What follows a colour.</summary>
    public static readonly (string Hungarian, string English) Letters = ("betű", "text"), Background = ("háttér", "background"), Size = ("betűméret", "size");

    private static readonly Dictionary<string, Action<MacroLook>> ByLook = Looks.SelectMany(l => new[] { (Fold(l.Hungarian), l.Set), (Fold(l.English), l.Set) }).ToDictionary(l => l.Item1, l => l.Set);

    private static readonly Dictionary<string, int> ByColor = Colors.SelectMany(c => new[] { (Fold(c.Hungarian), c.Rgb), (Fold(c.English), c.Rgb) }).Append(("grey", 0x808080)).ToDictionary(c => c.Item1, c => c.Item2);

    /// <summary>Reads one description of a look, "yellow background" or "size 14"; false when it is none.</summary>
    public static bool TryLook(string text, MacroLook look)
    {
        var folded = Fold(string.Join(' ', text.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries)));
        if (ByLook.TryGetValue(folded, out var set))
        {
            set(look);
            return true;
        }
        var mark = folded.LastIndexOf(' ');
        if (mark < 0)
        {
            return false;
        }
        string first = folded[..mark], last = folded[(mark + 1)..];
        if (first == Fold(Size.Hungarian) || first == Size.English)
        {
            if (!double.TryParse(last.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var size) || size is < 1 or > 409)
            {
                return false;
            }
            look.Change = look.Change with { FontSize = size };
            return true;
        }
        int rgb;
        if (first is ['#', ..] && first.Length == 7 && first.Skip(1).All(char.IsAsciiHexDigit))
        {
            rgb = int.Parse(first.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }
        else if (!ByColor.TryGetValue(first, out rgb))
        {
            return false;
        }
        if (last == Fold(Letters.Hungarian) || last == Letters.English)
        {
            look.Change = look.Change with { Color = rgb };
        }
        else if (last == Fold(Background.Hungarian) || last == Background.English)
        {
            look.Change = look.Change with { Fill = rgb };
        }
        else
        {
            return false;
        }
        return true;
    }

    /// <summary>Whether a look can begin with these words; so it is known where the cells end and their look begins.</summary>
    public static bool BeginsLook(string line, int start, int end)
    {
        if (start < end && line[start] == '#')
        {
            return true;
        }
        var words = WordsAt(line, start, end, 2);
        return words.Count > 0 && (LookStarts.Contains(words[0].Folded) || words.Count > 1 && LookStarts.Contains(words[0].Folded + " " + words[1].Folded));
    }

    private static readonly HashSet<string> LookStarts = [.. ByLook.Keys, .. ByColor.Keys, Fold(Size.Hungarian), Size.English];

    // ---- Kinds of numbers ----

    public static readonly IReadOnlyList<(string Hungarian, string English, string HungarianCode, string EnglishCode)> Formats =
    [
        ("általános", "general", "General", "General"), ("szám", "number", "#,##0.00", "#,##0.00"), ("egész", "whole", "#,##0", "#,##0"), ("pénz", "money", "#,##0\\ \"Ft\"", "\"$\"#,##0.00"),
        ("százalék", "percent", "0%", "0%"), ("dátum", "date", BuiltInFormats.ShortDate, BuiltInFormats.ShortDate), ("idő", "time", "h:mm", "h:mm"), ("szöveg", "text", "@", "@"),
    ];

    /// <summary>The code for a kind of number: by its name, or the code itself as people type it; null when it is neither.</summary>
    /// <param name="text">What the macro says.</param>
    /// <param name="culture">Of the workbook: "0,00" is typed in a Hungarian one.</param>
    public static string? FormatCode(string text, CultureInfo culture)
    {
        var hungarian = culture.TwoLetterISOLanguageName == "hu";
        var folded = Fold(text.Trim());
        foreach (var f in Formats)
        {
            if (Fold(f.Hungarian) == folded || f.English == folded)
            {
                return hungarian ? f.HungarianCode : f.EnglishCode;
            }
        }
        var code = LocalFormat.ToFile(text, culture);
        return NumberFormat.IsWellFormed(code) ? code : null;
    }
}

/// <summary>What a macro makes of the look of cells.</summary>
internal sealed class MacroLook
{
    public StyleChange Change { get; set; } = new();

    public BorderKind? Border { get; set; }
}
