// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Vba.Run;

/// <summary>
/// The formats of cells and the texts in them as macros write them: always in the American way, whatever language Excel speaks. A "$" in a format is
/// the money of the user, "m/d/yyyy" the short date of the user, and "2024.03.15" no day but a text. All of it is measured in Excel.
/// </summary>
internal sealed partial class VbaCellFormats(CultureInfo culture)
{
    private static readonly CultureInfo s_english = CultureInfo.GetCultureInfo("en-US");

    /// <summary>The two that show a sum of money: as a macro names them, and how many digits they have behind the decimal sign.</summary>
    private static readonly (string Macro, int Digits, bool Red)[] s_sums =
    [
        ("$#,##0_);($#,##0)", 0, false), ("$#,##0_);[Red]($#,##0)", 0, true), ("$#,##0.00_);($#,##0.00)", 2, false), ("$#,##0.00_);[Red]($#,##0.00)", 2, true),
    ];

    /// <summary>The four for accounts: Excel gives a macro those of the United States, whatever the workbook shows.</summary>
    private static readonly (string Macro, int Digits, bool Money)[] s_accounts =
    [
        ("_(* #,##0_);_(* (#,##0);_(* \"-\"_);_(@_)", 0, false), ("_(* #,##0.00_);_(* (#,##0.00);_(* \"-\"??_);_(@_)", 2, false),
        ("_($* #,##0_);_($* (#,##0);_($* \"-\"_);_(@_)", 0, true), ("_($* #,##0.00_);_($* (#,##0.00);_($* \"-\"??_);_(@_)", 2, true),
    ];

    private string Account(int digits, bool money) => money ? FormatEdit.Build(new FormatChoice(FormatKind.Accounting) { Symbol = FormatEdit.Currency(culture).Symbol, Decimals = digits }) : BuiltInFormats.Code(digits == 0 ? 41 : 43);

    private readonly string _money = "\"" + culture.NumberFormat.CurrencySymbol.Replace("\"", "", StringComparison.Ordinal) + "\"";

    /// <summary>A sum of money in the way of the language, as Excel itself keeps it.</summary>
    private string Sum(int digits, bool red)
    {
        var number = digits > 0 ? "#,##0." + new string('0', digits) : "#,##0";
        number = culture.NumberFormat.CurrencyPositivePattern switch { 0 => _money + number, 1 => number + _money, 2 => _money + "\\ " + number, _ => number + "\\ " + _money };
        return number + ";" + (red ? "[Red]" : "") + "\\-" + number;
    }

    /// <summary>The format of a cell a macro has put a value of the type Currency into.</summary>
    public string Money => Sum(2, false);

    /// <summary>What a macro has written, as it is kept here.</summary>
    public string FromMacro(string format)
    {
        switch (format)
        {
            case "m/d/yyyy":
                return BuiltInFormats.ShortDate;
            case "m/d/yyyy h:mm":
                return BuiltInFormats.ShortDateTime;
            case BuiltInFormats.ShortDate:
                return "mm\\-dd\\-yy";
            case BuiltInFormats.ShortDateTime:
                return "m/d/yy\\ h:mm";
        }
        foreach (var (macro, digits, red) in s_sums)
        {
            if (format == macro)
            {
                return Sum(digits, red);
            }
        }
        foreach (var (macro, digits, money) in s_accounts)
        {
            if (format == macro)
            {
                return Account(digits, money);
            }
        }
        return Changed(format.Replace("\"$\"", "$", StringComparison.Ordinal), '$', _money);
    }

    /// <summary>What is kept here, as a macro reads it.</summary>
    public string ToMacro(string format)
    {
        if (format == BuiltInFormats.ShortDate)
        {
            return "m/d/yyyy";
        }
        if (format == BuiltInFormats.ShortDateTime)
        {
            return "m/d/yyyy h:mm";
        }
        foreach (var (macro, digits, red) in s_sums)
        {
            if (format == Sum(digits, red))
            {
                return macro;
            }
        }
        foreach (var (macro, digits, money) in s_accounts)
        {
            if (Plain(format) == Plain(Account(digits, money)))
            {
                return macro;
            }
        }
        return Plain(format);
    }

    private string Plain(string format)
    {
        var isDate = NumberFormat.For(format).IsDate;
        // What stands for itself anyway is read without the stroke before it.
        return Regex.Replace(format.Replace(_money, "$", StringComparison.Ordinal), isDate ? "\\\\([ .\\-])" : "\\\\([ \\-])", "$1");
    }

    /// <summary>Whether such a cell gives a macro a value of the type Currency.</summary>
    public bool IsMoney(string format) => format.Contains(_money, StringComparison.Ordinal);

    private static string Changed(string format, char what, string into)
    {
        if (!format.Contains(what, StringComparison.Ordinal))
        {
            return format;
        }
        var sb = new StringBuilder();
        var (isQuoted, isLocal) = (false, false);
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            if (c == '\\' && !isQuoted && i + 1 < format.Length)
            {
                sb.Append(c).Append(format[++i]);
                continue;
            }
            isQuoted ^= c == '"';
            isLocal = !isQuoted && (c == '[' || isLocal && c != ']');
            sb.Append(c == what && !isQuoted && !isLocal ? into : c.ToString());
        }
        return sb.ToString();
    }

    /// <summary>What a text becomes in a cell a macro puts it into.</summary>
    public Parsed Parse(string text, bool date1904, DateTime today)
    {
        if (text.Any(char.IsControl))
        {
            return new Parsed(text);
        }
        if (MonthInText().Match(text) is { Success: true } month && DateTime.TryParseExact("1 " + (month.Groups[1].Success ? month.Groups[1].Value : month.Groups[3].Value) + " " + (month.Groups[2].Success ? month.Groups[2].Value : month.Groups[4].Value),
            ["d M yyyy", "d MMM yyyy", "d MMMM yyyy"], s_english, DateTimeStyles.None, out var first) && first.Year >= 1900)
        {
            return new Parsed(Serial.From(first) - (date1904 ? Serial.Offset1904 : 0), "mmm-yy");
        }
        var parsed = InputParser.Parse(HourInText().IsMatch(text) ? text.Insert(text.IndexOf(' ', StringComparison.Ordinal), ":00") : text, s_english, date1904, today);
        if (parsed.Format is not { } format || !parsed.Value.IsNumber)
        {
            return parsed;
        }
        if (NumberFormat.For(format).IsDate)
        {
            if (NoDay().IsMatch(text))
            {
                return new Parsed(text);
            }
            return format != BuiltInFormats.ShortDate || !text.Any(char.IsLetter) ? text == "24:00" ? new Parsed(parsed.Value, "[h]:mm:ss") : format == "h:mm:ss" && text.Contains('.', StringComparison.Ordinal) ? new Parsed(parsed.Value, "mm:ss.0") : parsed : text.Contains(',', StringComparison.Ordinal) ? new Parsed(parsed.Value, "d-mmm-yy") : new Parsed(text);
        }
        if (!format.Contains('"', StringComparison.Ordinal))
        {
            return parsed;
        }
        // Money: only "$" is known, and it means that of the user.
        return text.TrimStart(' ', '-', '(', '+').StartsWith('$') ? new Parsed(parsed.Value, Sum(format.Contains("0.0", StringComparison.Ordinal) ? 2 : 0, true)) : text.TrimStart()[0] is '€' or '£' ? new Parsed(parsed.Value) : new Parsed(text);
    }

    /// <summary>"03/2024", "Mar 2024".</summary>
    [GeneratedRegex("^(?:([0-9]{1,2})/([0-9]{4})|([A-Za-z]{3,9}) ([0-9]{4}))$")]
    private static partial Regex MonthInText();

    [GeneratedRegex("^[0-9]{1,2} [AaPp][Mm]$")]
    private static partial Regex HourInText();

    /// <summary>What the program takes for a day or a time elsewhere, and Excel does not from a macro: points between the numbers, "1:30pm", "1:30 du."</summary>
    [GeneratedRegex(@"^(?![0-9:]+\.[0-9]+$)(?:.*(?:[0-9]\s*\.|\p{L}\.|[0-9][AaPp][Mm]))", RegexOptions.CultureInvariant)]
    private static partial Regex NoDay();
}
