// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Matrix.Sheets.Formulas;

public enum FunctionCategory { Math, Statistics, Logic, Text, Date, Lookup, Finance, Information, Array, Database, Engineering }

public delegate Val FunctionBody(Eval e, Val[] args);

/// <summary>
/// A function the program can calculate. <see cref="Signature"/> tells what each argument is: n a number, s a text,
/// b true or false, v any single value, r a reference or array as it is, a the same but worked out as an array even in an
/// ordinary formula; p a number and q true or false for the functions that were an add-in once: one cell at most, no truth value
/// for a number, and #N/A when something is missing that has to be there (o: a number that may be missing all the same; c: a complex number). What follows a '|' repeats. "!" at the start: the
/// function wants to see errors itself.
/// </summary>
public sealed record FunctionInfo(string Name, string Hungarian, int Min, int Max, string Signature, FunctionCategory Category, FunctionBody? Body)
{
    /// <summary>Must be worked out again at every calculation (TODAY, RAND…).</summary>
    public bool Volatile { get; init; }

    public bool ReturnsReference { get; init; }

    /// <summary>Gives more than one value by its nature (SORT, SEQUENCE…).</summary>
    public bool ReturnsArray { get; init; }

    /// <summary>The name in files: newer functions have a mark in front.</summary>
    public string FileName { get; init; } = Name;

    /// <summary>Only the Excel of Microsoft 365 has it; Excel 2024 shows its last result, and #NAME? once it works the cell out.</summary>
    public bool IsNewest { get; } = Name is "GROUPBY" or "PIVOTBY" or "PERCENTOF" or "TRIMRANGE" or "REGEXTEST" or "REGEXEXTRACT" or "REGEXREPLACE";

    public bool SeesErrors => Signature.StartsWith('!');

    /// <summary>Of several cells only the first one counts, wherever the formula stands.</summary>
    public bool TakesFirst => Name is "N" or "T";

    private readonly string _fixed = Signature.TrimStart('!').Split('|')[0];
    private readonly string _repeat = Signature.Contains('|') ? Signature.Split('|')[1] : "";

    public char Kind(int argument)
    {
        if (argument < _fixed.Length)
        {
            return _fixed[argument];
        }
        return _repeat.Length > 0 ? _repeat[(argument - _fixed.Length) % _repeat.Length] : _fixed.Length > 0 ? _fixed[^1] : 'v';
    }
}

/// <summary>All functions, found by their English or Hungarian name.</summary>
public static partial class FunctionTable
{
    private static readonly Dictionary<string, FunctionInfo> ByName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, FunctionInfo> ByHungarian = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, FunctionInfo> ByPlainHungarian = new(StringComparer.OrdinalIgnoreCase);

    // Functions that came after Excel 2007 carry "_xlfn." in files (from the list Microsoft publishes for that mark).
    private static readonly HashSet<string> Newer = new(StringComparer.OrdinalIgnoreCase)
    {
        "ACOT", "ACOTH", "AGGREGATE", "ARABIC", "ARRAYTOTEXT", "BASE", "BETA.DIST", "BETA.INV", "BINOM.DIST", "BINOM.DIST.RANGE", "BINOM.INV", "BITAND", "BITLSHIFT", "BITOR",
        "BITRSHIFT", "BITXOR", "BYCOL", "BYROW", "CEILING.MATH", "CEILING.PRECISE", "CHISQ.DIST", "CHISQ.DIST.RT", "CHISQ.INV", "CHISQ.INV.RT", "CHISQ.TEST", "CHOOSECOLS",
        "CHOOSEROWS", "COMBINA", "CONCAT", "CONFIDENCE.NORM", "CONFIDENCE.T", "COT", "COTH", "COVARIANCE.P", "COVARIANCE.S", "CSC", "CSCH", "DAYS", "DECIMAL", "DROP",
        "ENCODEURL", "ERF.PRECISE", "ERFC.PRECISE", "EXPAND", "EXPON.DIST", "F.DIST", "F.DIST.RT", "F.INV", "F.INV.RT", "F.TEST", "FILTERXML", "FLOOR.MATH", "FLOOR.PRECISE",
        "FIELDVALUE", "FORECAST.ETS", "FORECAST.ETS.CONFINT", "FORECAST.ETS.SEASONALITY", "FORECAST.ETS.STAT", "FORECAST.LINEAR", "FORMULATEXT", "GAMMA", "GAMMA.DIST", "GAMMA.INV", "GAMMALN.PRECISE", "GAUSS", "GROUPBY", "HSTACK", "HYPGEOM.DIST", "IFNA", "IFS",
        "IMAGE", "IMCOSH", "IMCOT", "IMCSC", "IMCSCH", "IMSEC", "IMSECH", "IMSINH", "IMTAN", "ISFORMULA", "ISOMITTED", "ISOWEEKNUM", "LAMBDA", "LET", "LOGNORM.DIST", "LOGNORM.INV", "MAKEARRAY", "MAP", "MAXIFS", "MINIFS", "MODE.MULT", "MODE.SNGL",
        "MUNIT", "NEGBINOM.DIST", "NORM.DIST", "NORM.INV", "NORM.S.DIST", "NORM.S.INV", "NUMBERVALUE", "PDURATION", "PERCENTILE.EXC", "PERCENTILE.INC", "PERCENTOF",
        "PERCENTRANK.EXC", "PERCENTRANK.INC", "PERMUTATIONA", "PHI", "PIVOTBY", "POISSON.DIST", "QUARTILE.EXC", "QUARTILE.INC", "QUERYSTRING", "RANDARRAY", "RANK.AVG", "RANK.EQ", "REDUCE",
        "REGEXEXTRACT", "REGEXREPLACE", "REGEXTEST", "RRI", "SCAN", "SEC", "SECH", "SEQUENCE", "SHEET", "SHEETS", "SKEW.P", "SORTBY", "STDEV.P", "STDEV.S", "STOCKHISTORY", "SWITCH", "T.DIST",
        "T.DIST.2T", "T.DIST.RT", "T.INV", "T.INV.2T", "T.TEST", "TAKE", "TEXTAFTER", "TEXTBEFORE", "TEXTJOIN", "TEXTSPLIT", "TOCOL", "TOROW", "TRIMRANGE", "UNICHAR",
        "UNICODE", "UNIQUE", "VALUETOTEXT", "VAR.P", "VAR.S", "VSTACK", "WEBSERVICE", "WEIBULL.DIST", "WRAPCOLS", "WRAPROWS", "XLOOKUP", "XMATCH", "XOR", "Z.TEST",
    };

    static FunctionTable()
    {
        AddLogic();
        AddMath();
        AddStatistics();
        AddForecasts();
        AddText();
        AddDates();
        AddLookup();
        AddInformation();
        AddFinance();
        AddBonds();
        AddArrays();
        AddDatabase();
        AddComplex();
        AddBessel();
        AddEastern();
        AddGrouping();
    }

    public static IReadOnlyCollection<FunctionInfo> All => ByName.Values;

    /// <summary>Adds a function; the Hungarian names after the first are other spellings it is also understood by.</summary>
    private static void Add(string name, string hungarian, int min, int max, string signature, FunctionCategory category, FunctionBody? body,
        bool isVolatile = false, bool reference = false, bool array = false)
    {
        var names = hungarian.Split('/');
        var mark = name is "FILTER" or "SORT" ? "_xlfn._xlws." : Newer.Contains(name) ? "_xlfn." : "";
        var info = new FunctionInfo(name, names[0], min, max, signature, category, body)
        {
            Volatile = isVolatile,
            ReturnsReference = reference,
            ReturnsArray = array,
            FileName = mark + name,
        };
        ByName.Add(name, info);
        foreach (var n in names)
        {
            ByHungarian.TryAdd(n, info);
            ByPlainHungarian.TryAdd(Plain(n), info);
        }
    }

    /// <summary>What stands in files in front of the name of a function that is given on by its name alone.</summary>
    internal const string GivenOn = "_xleta.";

    public static string WithoutPrefix(string name)
    {
        foreach (var prefix in (ReadOnlySpan<string>)["_xlfn._xlws.", "_xlfn.", "_xlws."])
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return name[prefix.Length..];
            }
        }
        return name;
    }

    /// <summary>A newer function this program does not know keeps its mark, so Excel recognises it again.</summary>
    public static string FileNameOfUnknown(string name) => name is "FILTER" or "SORT" ? "_xlfn._xlws." + name : Newer.Contains(name) ? "_xlfn." + name : name;

    /// <summary>In Hungarian the Hungarian name comes first, then the English one, then the Hungarian one typed without accents.</summary>
    public static FunctionInfo? Find(string name, bool hungarian)
    {
        name = WithoutPrefix(name);
        if (hungarian && ByHungarian.TryGetValue(name, out var hu))
        {
            return hu;
        }
        if (ByName.TryGetValue(name, out var en))
        {
            return en;
        }
        return hungarian ? ByPlainHungarian.GetValueOrDefault(Plain(name)) : null;
    }

    private static string Plain(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    // ---- Small helpers for the bodies ----

    private static bool Has(Val[] a, int i) => i < a.Length && !(a[i].IsSingle && a[i].Single.IsEmpty);

    private static double N(Val[] a, int i, double missing = 0) => Has(a, i) ? a[i].Single.Number : missing;

    private static int I(Val[] a, int i, int missing = 0) => (int)Math.Clamp(Math.Truncate(N(a, i, missing)), int.MinValue, int.MaxValue);

    private static string S(Val[] a, int i, string missing = "") => Has(a, i) ? a[i].Single.Text : missing;

    private static bool B(Val[] a, int i, bool missing) => Has(a, i) ? a[i].Single.Bool : missing;
}
