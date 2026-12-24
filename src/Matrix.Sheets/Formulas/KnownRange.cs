// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Formulas;

/// <summary>
/// The values of an area several formulas ask for in turn: thousands of VLOOKUPs look into the same list, a dozen SUMIFS add up
/// the same column. They are taken out of the cells once, and from the third question on the rows are found with an index
/// instead of being gone through. The <see cref="Calculator"/> keeps these and drops one as soon as a cell in it changes.
/// </summary>
internal sealed class KnownRange(Sheet sheet, Area area, CellValue[] data)
{
    /// <summary>Areas smaller than this are gone through faster than they are kept.</summary>
    public const int Worthwhile = 64;

    /// <summary>So many questions are answered by going through the list: an index has its price, too.</summary>
    private const int Patience = 2;

    private int _asked;
    private Dictionary<long, int>? _numbers;
    private int[] _next = [];
    private Dictionary<string, int>? _texts;
    private Dictionary<string, int>? _spoken;
    private int _tested;
    private int[]? _kinds;
    private CellValue[] _distinct = [];

    public Sheet Sheet { get; } = sheet;

    public Area Area { get; } = area;

    public CellValue[] Data { get; } = data;

    /// <summary>Whether the next exact search is to use the index.</summary>
    public bool IsIndexed => ++_asked > Patience;

    // ---- The first row with a number or a text ----

    /// <summary>Numbers that count as equal (<see cref="Eval.CompareNumbers"/>) lie at most five steps apart, so in the same drawer or in one beside it.</summary>
    private static long Drawer(double number) => number == 0 ? 0 : BitConverter.DoubleToInt64Bits(number) >> 3; // zero has two forms

    public int FirstNumber(double number)
    {
        if (_numbers is null)
        {
            WorkGuard.Tick(Data.Length);
            WorkGuard.Need(Data.Length * 40L);
            var numbers = new Dictionary<long, int>();
            _next = new int[Data.Length];
            // From the end, so that the first of several stands in front.
            for (var i = Data.Length - 1; i >= 0; i--)
            {
                if (Data[i].IsNumber)
                {
                    ref var first = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(numbers, Drawer(Data[i].Number), out var known);
                    _next[i] = known ? first : -1;
                    first = i;
                }
            }
            _numbers = numbers;
        }
        WorkGuard.Tick(16);
        var best = -1;
        var drawer = Drawer(number);
        for (var d = drawer - 1; d <= drawer + 1; d++)
        {
            for (var i = _numbers.GetValueOrDefault(d, -1); i >= 0; i = _next[i])
            {
                if (Eval.CompareNumbers(Data[i].Number, number) == 0)
                {
                    best = best < 0 ? i : Math.Min(best, i);
                    break;
                }
            }
        }
        return best;
    }

    /// <summary>Texts are the same (<see cref="Eval.CompareText"/>) letter for letter, or as the language of the workbook sees it.</summary>
    public int FirstText(string text, CultureInfo culture)
    {
        if (_texts is null)
        {
            WorkGuard.Tick(Data.Length);
            WorkGuard.Need(Data.Length * 80L);
            var texts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var spoken = new Dictionary<string, int>(culture.CompareInfo.GetStringComparer(CompareOptions.IgnoreCase));
            for (var i = 0; i < Data.Length; i++)
            {
                if (Data[i].IsText && texts.TryAdd(Data[i].Text, i))
                {
                    WorkGuard.Tick(8);
                    spoken.TryAdd(Data[i].Text, i);
                }
            }
            (_texts, _spoken) = (texts, spoken);
        }
        WorkGuard.Tick(16);
        int a = _texts.GetValueOrDefault(text, -1), b = _spoken!.GetValueOrDefault(text, -1);
        return a < 0 ? b : b < 0 ? a : Math.Min(a, b);
    }

    // ---- What meets a condition ----

    /// <summary>Takes out of "met" what does not meet the condition. A column of the same few words is asked about each word once.</summary>
    public void Keep(Criterion criterion, bool[] met)
    {
        WorkGuard.Tick(met.Length);
        if (++_tested > 1 && Kinds() is { } kinds)
        {
            var fits = Array.ConvertAll(_distinct, criterion.Matches);
            for (var i = 0; i < met.Length; i++)
            {
                met[i] &= fits[kinds[i]];
            }
            return;
        }
        for (var i = 0; i < met.Length; i++)
        {
            met[i] = met[i] && criterion.Matches(Data[i]);
        }
    }

    /// <summary>The number of each item among the different ones; null when hardly any two are the same.</summary>
    private int[]? Kinds()
    {
        if (_kinds is null)
        {
            WorkGuard.Need(Data.Length * 4L);
            var numbers = new Dictionary<CellValue, int>();
            var kinds = new int[Data.Length];
            var most = Data.Length / 4;
            for (var i = 0; i < Data.Length; i++)
            {
                ref var number = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(numbers, Data[i], out var known);
                if (!known)
                {
                    number = numbers.Count - 1;
                    if (number > most)
                    {
                        _kinds = [];
                        return null;
                    }
                }
                kinds[i] = number;
            }
            _distinct = new CellValue[numbers.Count];
            foreach (var (value, number) in numbers)
            {
                _distinct[number] = value;
            }
            _kinds = kinds;
        }
        return _kinds.Length == Data.Length ? _kinds : null;
    }
}
