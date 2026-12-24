// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Formats;

/// <summary>The number formats that files name only by a number.</summary>
public static class BuiltInFormats
{
    /// <summary>Format 14: the short date of whoever looks at it (see <see cref="NumberFormat"/>).</summary>
    public const string ShortDate = "mm-dd-yy";

    /// <summary>Format 22: short date and time.</summary>
    public const string ShortDateTime = "m/d/yy h:mm";

    private static readonly Dictionary<int, string> Codes = new()
    {
        [0] = "General", [1] = "0", [2] = "0.00", [3] = "#,##0", [4] = "#,##0.00",
        [5] = "#,##0\\ \"Ft\";\\-#,##0\\ \"Ft\"", [6] = "#,##0\\ \"Ft\";[Red]\\-#,##0\\ \"Ft\"", [7] = "#,##0.00\\ \"Ft\";\\-#,##0.00\\ \"Ft\"", [8] = "#,##0.00\\ \"Ft\";[Red]\\-#,##0.00\\ \"Ft\"",
        [9] = "0%", [10] = "0.00%", [11] = "0.00E+00", [12] = "# ?/?", [13] = "# ??/??", [14] = ShortDate, [15] = "d-mmm-yy", [16] = "d-mmm", [17] = "mmm-yy",
        [18] = "h:mm AM/PM", [19] = "h:mm:ss AM/PM", [20] = "h:mm", [21] = "h:mm:ss", [22] = ShortDateTime,
        [37] = "#,##0;-#,##0", [38] = "#,##0;[Red]-#,##0", [39] = "#,##0.00;-#,##0.00", [40] = "#,##0.00;[Red]-#,##0.00",
        [41] = "_-* #,##0_-;-* #,##0_-;_-* \"-\"_-;_-@_-", [42] = "_-* #,##0\\ \"Ft\"_-;-* #,##0\\ \"Ft\"_-;_-* \"-\"\\ \"Ft\"_-;_-@_-",
        [43] = "_-* #,##0.00_-;-* #,##0.00_-;_-* \"-\"??_-;_-@_-", [44] = "_-* #,##0.00\\ \"Ft\"_-;-* #,##0.00\\ \"Ft\"_-;_-* \"-\"??\\ \"Ft\"_-;_-@_-",
        [45] = "mm:ss", [46] = "[h]:mm:ss", [47] = "mm:ss.0", [48] = "##0.0E+0", [49] = "@",
    };

    // 5-8 and 37-44 look different in every country's Excel, so new formats of that kind are written out in full.
    private static readonly Dictionary<string, int> Numbers = Codes.Where(c => c.Key is not (>= 5 and <= 8 or >= 37 and <= 44)).ToDictionary(c => c.Value, c => c.Key);

    public static string Code(int number) => Codes.GetValueOrDefault(number, "General");

    public static int? Number(string code) => Numbers.TryGetValue(code, out var n) ? n : null;
}
