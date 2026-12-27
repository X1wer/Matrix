// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using Matrix.Common.Forms;
using Matrix.Sheets.Formulas;

namespace Matrix.Sheets.Editing;

/// <summary>How the letters of a piece are changed. The plain ones have lost their accents as well: "Kovács" becomes "kovacs".</summary>
public enum LetterCase { AsIs, Lower, Upper, Words, First, PlainLower, Plain }

/// <summary>What of a cell is used: its text, or for a day a part of it, for a number the number without its format.</summary>
public enum CellView { Text, Year, Month, MonthTwo, MonthName, MonthShort, Day, DayTwo, Weekday, WeekdayShort, Number }

/// <summary>Where a piece of a text begins or ends.</summary>
/// <param name="Kind">How the place is found.</param>
/// <param name="Number">The how-manieth one, from 1; counted from the end when negative. For <see cref="CutKind.Count"/> how many letters.</param>
/// <param name="Sign">The sign, for <see cref="CutKind.Sign"/>.</param>
public readonly record struct Cut(CutKind Kind, int Number = 0, char Sign = '\0');

public enum CutKind
{
    /// <summary>The beginning of the text, or its end.</summary>
    Edge,

    /// <summary>What stands between spaces.</summary>
    Word,

    /// <summary>Letters beside each other, without signs between them.</summary>
    Letters,

    /// <summary>Digits beside each other.</summary>
    Digits,

    /// <summary>A number with its decimals: "12,5".</summary>
    Amount,

    /// <summary>A sign that is neither a letter nor a digit: a piece begins after it, or ends before it.</summary>
    Sign,

    /// <summary>So many letters from the beginning (of the piece, for its end).</summary>
    Count,
}

/// <summary>A part of a result: words that are the same everywhere, or a piece of a cell.</summary>
public abstract record ExamplePiece
{
    internal abstract string? Of(ExampleRow row);
}

public sealed record SamePiece(string Text) : ExamplePiece
{
    internal override string? Of(ExampleRow row) => Text;
}

/// <param name="Column">Which cell of the row.</param>
/// <param name="View">What of it.</param>
/// <param name="From">Where the piece begins.</param>
/// <param name="To">Where it ends.</param>
/// <param name="Case">How its letters are changed.</param>
public sealed record TakenPiece(int Column, CellView View, Cut From, Cut To, LetterCase Case) : ExamplePiece
{
    internal override string? Of(ExampleRow row)
    {
        if (row.Text(Column, View) is not { } text || text.Place(From, null) is not { } begin || text.Place(To, begin) is not { } end || end <= begin)
        {
            return null;
        }
        return ExampleFill.Changed(text.Value[begin..end], Case);
    }

    /// <summary>Its words cut an amount in two: "2 199 Ft" has a space in its number, and nobody means the 2.</summary>
    internal bool Halves(ExampleRow row)
    {
        if (From.Kind != CutKind.Word && To.Kind != CutKind.Word || row.Text(Column, View) is not { } text || text.Place(From, null) is not { } begin || text.Place(To, begin) is not { } end)
        {
            return false;
        }
        return text.Parts(CutKind.Amount).Exists(a => a.Begin < begin && a.End > begin || a.Begin < end && a.End > end);
    }
}

/// <summary>A text and the places in it, worked out once.</summary>
internal sealed class ExampleText(string value)
{
    public bool HasSpaces { get; } = value.Any(char.IsWhiteSpace);

    private readonly Dictionary<CutKind, List<(int Begin, int End)>> _parts = [];

    public string Value => value;

    public List<(int Begin, int End)> Parts(CutKind kind)
    {
        if (_parts.TryGetValue(kind, out var known))
        {
            return known;
        }
        var all = new List<(int, int)>();
        for (var i = 0; i < value.Length && all.Count < 200;)
        {
            var end = EndOf(kind, i);
            if (end > i)
            {
                all.Add((i, end));
                i = end;
            }
            else
            {
                i++;
            }
        }
        return _parts[kind] = all;
    }

    private int EndOf(CutKind kind, int i)
    {
        var from = i;
        switch (kind)
        {
            case CutKind.Word:
                while (i < value.Length && !char.IsWhiteSpace(value[i]))
                {
                    i++;
                }
                return i;
            case CutKind.Letters:
                while (i < value.Length && char.IsLetter(value[i]))
                {
                    i++;
                }
                return i;
            case CutKind.Digits:
                while (i < value.Length && char.IsAsciiDigit(value[i]))
                {
                    i++;
                }
                return i;
            default:
                // Groups of three with a space between them, and decimals: "2 199", "12,5".
                while (i < value.Length && char.IsAsciiDigit(value[i]))
                {
                    i++;
                }
                if (i == from)
                {
                    return i;
                }
                while (i + 3 < value.Length && char.IsWhiteSpace(value[i]) && char.IsAsciiDigit(value[i + 1]) && char.IsAsciiDigit(value[i + 2]) && char.IsAsciiDigit(value[i + 3]) && (i + 4 >= value.Length || !char.IsAsciiDigit(value[i + 4])))
                {
                    i += 4;
                }
                if (i + 1 < value.Length && value[i] is ',' or '.' && char.IsAsciiDigit(value[i + 1]))
                {
                    i++;
                    while (i < value.Length && char.IsAsciiDigit(value[i]))
                    {
                        i++;
                    }
                }
                return i;
        }
    }

    /// <param name="cut">The place.</param>
    /// <param name="begin">For an end, where the piece begins; null for a beginning.</param>
    public int? Place(Cut cut, int? begin)
    {
        switch (cut.Kind)
        {
            case CutKind.Edge:
                return begin is null ? 0 : value.Length;
            case CutKind.Count:
                var at = cut.Number < 0 ? value.Length + cut.Number : (begin ?? 0) + cut.Number;
                return at >= 0 && at <= value.Length ? at : null;
            case CutKind.Sign:
                var n = cut.Number;
                if (n > 0)
                {
                    for (var i = 0; i < value.Length; i++)
                    {
                        if (value[i] == cut.Sign && --n == 0)
                        {
                            return begin is null ? i + 1 : i;
                        }
                    }
                }
                else
                {
                    for (var i = value.Length - 1; i >= 0; i--)
                    {
                        if (value[i] == cut.Sign && ++n == 0)
                        {
                            return begin is null ? i + 1 : i;
                        }
                    }
                }
                return null;
            default:
                var parts = Parts(cut.Kind);
                var index = cut.Number > 0 ? cut.Number - 1 : parts.Count + cut.Number;
                return index >= 0 && index < parts.Count ? begin is null ? parts[index].Begin : parts[index].End : null;
        }
    }
}

/// <summary>The cells beside a result, as texts.</summary>
internal sealed class ExampleRow(Func<int, CellView, string?> text)
{
    private readonly Dictionary<(int, CellView), ExampleText?> _texts = [];

    public ExampleText? Text(int column, CellView view)
    {
        if (!_texts.TryGetValue((column, view), out var known))
        {
            _texts[(column, view)] = known = text(column, view) is { Length: > 0 } t ? new ExampleText(t) : null;
        }
        return known;
    }
}

/// <summary>
/// Finds out how a column is made of the ones beside it from one or two results: "Kovács János" beside "K. J." is the first letter of each word with a point after it.
/// All ways of putting the first result together out of pieces of the cells and of words that are the same everywhere are gone through, the simplest first; what
/// does not give the other results is out, and of the rest the one that has an answer for the most rows is taken.
/// </summary>
internal static class ExampleFill
{
    /// <summary>A result longer than this is no example but a text of its own.</summary>
    private const int Longest = 250;

    /// <summary>Nor is a text longer than this something to take a word from: every place in it would be tried.</summary>
    private const int LongestText = 1000;

    private const int MostSteps = 60_000;

    public static string Changed(string text, LetterCase how)
    {
        switch (how)
        {
            case LetterCase.Lower: return text.ToLower(CultureInfo.CurrentCulture);
            case LetterCase.Upper: return text.ToUpper(CultureInfo.CurrentCulture);
            case LetterCase.PlainLower: return PlainText.Of(text);
            case LetterCase.Plain: return string.Create(text.Length, text, static (to, from) =>
            {
                for (var i = 0; i < to.Length; i++)
                {
                    to[i] = char.IsUpper(from[i]) ? char.ToUpperInvariant(PlainText.Of(from[i])) : PlainText.Of(from[i]);
                }
            });
            case LetterCase.Words or LetterCase.First:
                var b = new StringBuilder(text.Length);
                var begins = true;
                foreach (var c in text)
                {
                    b.Append(char.IsLetter(c) && begins ? char.ToUpper(c, CultureInfo.CurrentCulture) : char.ToLower(c, CultureInfo.CurrentCulture));
                    begins = how == LetterCase.Words ? !char.IsLetterOrDigit(c) : begins && !char.IsLetterOrDigit(c);
                }
                return b.ToString();
            default: return text;
        }
    }

    private static readonly LetterCase[] Cases = Enum.GetValues<LetterCase>();

    private sealed record Way(int[] At, double Cost, Way? Before, ExamplePiece? Piece);

    /// <param name="examples">The rows that have a result, with it.</param>
    /// <param name="columns">The columns that may be used, the nearest first.</param>
    /// <param name="others">Rows that are to be filled, or some of them.</param>
    /// <returns>The pieces; null when there is no common way.</returns>
    public static IReadOnlyList<ExamplePiece>? Find(IReadOnlyList<(ExampleRow Row, string Result)> examples, IReadOnlyList<int> columns, IReadOnlyList<ExampleRow> others)
    {
        if (examples.Count == 0 || examples.Any(e => e.Result.Length is 0 or > Longest))
        {
            return null;
        }
        // The first few say what it is about; the others only have to agree.
        var known = examples.DistinctBy(e => e.Result).Take(6).ToList();
        var first = known[0];
        var open = new PriorityQueue<Way, double>();
        var visits = new Dictionary<string, int>();
        open.Enqueue(new Way(new int[known.Count], 0, null, null), 0);
        (IReadOnlyList<ExamplePiece> Pieces, double Worth)? best = null;
        var found = 0;
        var pieces = new Dictionary<int, List<(ExamplePiece Piece, double Cost, string?[] Texts)>>();
        for (var steps = 0; steps < MostSteps && open.TryDequeue(out var way, out _); steps++)
        {
            WorkGuard.Tick();
            if (way.At.Select((a, i) => a == known[i].Result.Length).All(x => x))
            {
                var all = new List<ExamplePiece>();
                for (var w = way; w.Piece is not null; w = w.Before!)
                {
                    all.Insert(0, w.Piece);
                }
                // The same for every row is no way of making something of it.
                if (all.TrueForAll(p => p is SamePiece) || examples.Any(e => Of(all, e.Row) != e.Result))
                {
                    continue;
                }
                var missing = others.Count == 0 ? 0 : others.Count(r => Of(all, r) is null) / (double)others.Count;
                var worth = way.Cost + (missing * 12) + (others.Any(r => all.Exists(p => p is TakenPiece t && t.Halves(r))) ? 0.3 : 0);
                if (best is null || worth < best.Value.Worth)
                {
                    best = (all, worth);
                }
                if (++found >= 24 || missing == 0 && way.Cost > best.Value.Worth + 1)
                {
                    break;
                }
                continue;
            }
            if (best is { } b && way.Cost >= b.Worth)
            {
                break;
            }
            var key = string.Join(',', way.At);
            if ((visits[key] = visits.GetValueOrDefault(key) + 1) > 8 || way.At[0] >= first.Result.Length)
            {
                continue;
            }
            if (!pieces.TryGetValue(way.At[0], out var next))
            {
                pieces[way.At[0]] = next = PiecesAt(first, way.At[0], columns, known);
            }
            foreach (var (piece, cost, texts) in next)
            {
                // Two pieces of the same words in a row are one.
                if (piece is SamePiece && way.Piece is SamePiece)
                {
                    continue;
                }
                var at = new int[known.Count];
                var fits = true;
                for (var i = 0; i < known.Count && fits; i++)
                {
                    fits = texts[i] is { } t && string.CompareOrdinal(known[i].Result, way.At[i], t, 0, t.Length) == 0;
                    at[i] = way.At[i] + (texts[i]?.Length ?? 0);
                }
                if (fits)
                {
                    open.Enqueue(new Way(at, way.Cost + cost, way, piece), way.Cost + cost);
                }
            }
        }
        return best?.Pieces;
    }

    public static string? Of(IReadOnlyList<ExamplePiece> pieces, ExampleRow row)
    {
        var b = new StringBuilder();
        foreach (var p in pieces)
        {
            if (p.Of(row) is not { } t)
            {
                return null;
            }
            b.Append(t);
        }
        return b.ToString();
    }

    /// <summary>Everything the rest of the first result can begin with, and what each of them is in the other rows.</summary>
    private static List<(ExamplePiece, double, string?[])> PiecesAt((ExampleRow Row, string Result) first, int at, IReadOnlyList<int> columns, List<(ExampleRow Row, string Result)> known)
    {
        var all = new Dictionary<ExamplePiece, double>();
        void Add(ExamplePiece piece, double cost)
        {
            if (!all.TryGetValue(piece, out var before) || before > cost)
            {
                all[piece] = cost;
            }
        }
        var rest = first.Result[at..];
        // Words of its own: signs come easily, letters and digits are more likely to come from somewhere.
        var beside = string.Join('\n', columns.Select(c => first.Row.Text(c, CellView.Text)?.Value ?? "").Select(PlainText.Of));
        for (var n = 1; n <= rest.Length; n++)
        {
            var own = rest[..n];
            var solid = own.Count(char.IsLetterOrDigit);
            // What stands in the cells beside it as well is hardly the same everywhere.
            var isBeside = false;
            for (var i = 0; i < n && !isBeside; i++)
            {
                var end = i;
                while (end < n && char.IsLetterOrDigit(own[end]))
                {
                    end++;
                }
                isBeside = end > i && beside.Contains(PlainText.Of(own[i..end]), StringComparison.Ordinal);
                i = end;
            }
            Add(new SamePiece(own), 1.2 + (solid * 0.9) + ((n - solid) * 0.15) + (own.Any(char.IsDigit) ? 1.5 : 0) + (isBeside ? Math.Max(3, solid * 1.5) : 0));
        }
        for (var c = 0; c < columns.Count; c++)
        {
            var far = Math.Min(1, c * 0.08);
            foreach (var view in Enum.GetValues<CellView>())
            {
                if (first.Row.Text(columns[c], view) is not { } text)
                {
                    continue;
                }
                if (view != CellView.Text)
                {
                    foreach (var how in Cases)
                    {
                        if (rest.StartsWith(Changed(text.Value, how), StringComparison.Ordinal))
                        {
                            Add(new TakenPiece(columns[c], view, new Cut(CutKind.Edge), new Cut(CutKind.Edge), how), 1.6 + far + CostOf(how));
                            break;
                        }
                    }
                    continue;
                }
                Pieces(text, rest, (from, to, how, cost) => Add(new TakenPiece(columns[c], view, from, to, how), cost + far + CostOf(how)));
            }
        }
        return [.. all.Select(p => (p.Key, p.Value, known.Select(k => p.Key.Of(k.Row)).ToArray()))];
    }

    private static double CostOf(LetterCase how) => how switch { LetterCase.AsIs => 0, LetterCase.PlainLower => 1.1, LetterCase.Plain => 0.9, _ => 0.7 };

    private static void Pieces(ExampleText text, string rest, Action<Cut, Cut, LetterCase, double> add)
    {
        var value = text.Value;
        if (value.Length > LongestText)
        {
            return;
        }
        string plain = PlainText.Of(value), wanted = PlainText.Of(rest);
        for (var i = 0; i < value.Length; i++)
        {
            WorkGuard.Tick();
            if (plain[i] != wanted[0])
            {
                continue;
            }
            var longest = 1;
            while (i + longest < value.Length && longest < wanted.Length && plain[i + longest] == wanted[longest])
            {
                longest++;
            }
            var begins = Begins(text, i);
            for (var n = 1; n <= longest; n++)
            {
                WorkGuard.Tick(4);
                LetterCase? how = null;
                foreach (var x in Cases)
                {
                    if (string.CompareOrdinal(Changed(value.Substring(i, n), x), 0, rest, 0, n) == 0)
                    {
                        how = x;
                        break;
                    }
                }
                if (how is not { } letters)
                {
                    continue;
                }
                foreach (var (to, end) in Ends(text, i, i + n))
                {
                    foreach (var (from, begin) in begins)
                    {
                        // The beginning and the end of one and the same word belong together; so do "from the beginning" and "to the end".
                        var isOne = from.Kind == to.Kind && from.Kind is not (CutKind.Sign or CutKind.Count or CutKind.Edge) && from.Number == to.Number;
                        var isPair = from.Kind == CutKind.Sign && to.Kind == CutKind.Sign && (from.Sign, to.Sign) is ('(', ')') or ('[', ']') or ('„', '”') or ('"', '"');
                        var cost = isPair ? 1.0 + begin : isOne ? 1.0 + begin : from.Kind == CutKind.Edge && to.Kind == CutKind.Edge ? 0.8 : 1.3 + begin + end;
                        add(from, to, letters, cost);
                    }
                }
            }
        }
    }

    private static readonly (CutKind Kind, double Cost)[] Parts = [(CutKind.Word, 0.1), (CutKind.Amount, 0.15), (CutKind.Digits, 0.2), (CutKind.Letters, 0.3)];

    private static List<(Cut, double)> Begins(ExampleText text, int at)
    {
        var all = new List<(Cut, double)>();
        if (at == 0)
        {
            all.Add((new Cut(CutKind.Edge), 0));
        }
        foreach (var (kind, cost) in Parts)
        {
            var parts = text.Parts(kind);
            var i = parts.FindIndex(p => p.Begin == at);
            if (i >= 0)
            {
                Numbered(all, kind, i, parts.Count, cost);
            }
        }
        if (at > 0 && !char.IsLetterOrDigit(text.Value[at - 1]))
        {
            Signs(all, text.Value, at - 1, at - 1);
        }
        // Behind a sign and a space: "city, street".
        if (at > 1 && text.Value[at - 1] == ' ' && !char.IsLetterOrDigit(text.Value[at - 2]) && text.Value[at - 2] != ' ')
        {
            // The sign says where; the space goes with it because every piece loses the spaces around it only when it begins with a word.
            Signs(all, text.Value, at - 1, at - 1);
        }
        if (at > 0)
        {
            // Counting letters is what one does with codes and numbers, hardly in the middle of words.
            var isCode = !text.HasSpaces;
            all.Add((new Cut(CutKind.Count, at), isCode ? 1.2 : 2.6));
            all.Add((new Cut(CutKind.Count, at - text.Value.Length), isCode ? 1.3 : 2.7));
        }
        return all;
    }

    private static List<(Cut, double)> Ends(ExampleText text, int begin, int at)
    {
        var all = new List<(Cut, double)>();
        if (at == text.Value.Length)
        {
            all.Add((new Cut(CutKind.Edge), 0));
        }
        foreach (var (kind, cost) in Parts)
        {
            var parts = text.Parts(kind);
            var i = parts.FindIndex(p => p.End == at);
            if (i >= 0)
            {
                Numbered(all, kind, i, parts.Count, cost);
            }
        }
        if (at < text.Value.Length && !char.IsLetterOrDigit(text.Value[at]))
        {
            Signs(all, text.Value, at, at);
        }
        if (at < text.Value.Length || at - begin <= 4)
        {
            all.Add((new Cut(CutKind.Count, at - begin), at - begin == 1 ? 0.5 : !text.HasSpaces ? 1.1 : text.Value.AsSpan(begin, at - begin).ContainsAny(' ', (char)160) ? 4 : 2.5));
        }
        return all;
    }

    /// <summary>The first and the last one are what people mean most often.</summary>
    private static void Numbered(List<(Cut, double)> all, CutKind kind, int index, int count, double cost)
    {
        if (count == 1)
        {
            all.Add((new Cut(kind, 1), cost));
            all.Add((new Cut(kind, -1), cost + 0.05));
            return;
        }
        all.Add((new Cut(kind, index + 1), cost + (index == 0 ? 0 : index == count - 1 ? 0.2 : 0.15)));
        all.Add((new Cut(kind, index - count), cost + (index == count - 1 ? 0 : 0.5)));
    }

    private static void Signs(List<(Cut, double)> all, string value, int at, int place)
    {
        var sign = value[at];
        int before = value.AsSpan(0, place).Count(sign), after = value.AsSpan(place + 1).Count(sign);
        var cost = sign == ' ' ? 0.55 : 0.25;
        all.Add((new Cut(CutKind.Sign, before + 1, sign), cost + (before == 0 ? 0 : 0.15)));
        all.Add((new Cut(CutKind.Sign, -after - 1, sign), cost + (after == 0 ? 0.02 : 0.4)));
    }
}
