// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.UI.Printing;

/// <summary>
/// Excel gives rows and columns other sizes on paper than on the screen: their sizes follow the font of the workbook, measured in the dots
/// of the printer instead of the pixels of the screen. A page of Calibri 11 therefore holds 50 rows of "15 points", not 48. A list that
/// fits on one page there has to fit on one page here, so the same is done. The rules were found by measuring (27 fonts and sizes): a
/// column is as many digits wide as the file says, and the usual row is 8 dots higher than a line of the font.
/// </summary>
public static class PaperRatio
{
    private const int Dots = 600;

    /// <summary>The dots of the printer in one of the units everything is drawn in.</summary>
    public const double Fine = Dots / 96.0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TextMetric
    {
        public int Height, Ascent, Descent, InternalLeading, ExternalLeading, AverageWidth, MaxWidth, Weight, Overhang, AspectX, AspectY;
        public char First, Last, Default, Break;
        public byte Italic, Underlined, StruckOut, Pitch, Letters;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint precision, uint clip, uint quality, uint pitch, string face);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr what);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr what);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTextMetrics(IntPtr dc, out TextMetric metric);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetTextFace(IntPtr dc, int count, [Out] char[] face);

    /// <summary>How much higher the rows of a sheet are on paper than its file says, and how high (in points) those are of which it says nothing.</summary>
    public static (double Ratio, double Usual) OfRows(Sheet sheet)
    {
        var normal = sheet.Book.Styles[0];
        var (font, size, said) = (normal.FontName, normal.FontSize, sheet.DefaultRowHeight);
        if (HeightOf(font, size, Dots) is not { } printed || HeightOf(font, size, 96) is not { } shown)
        {
            return (1, said);
        }
        // The height of the usual row on the screen goes by the font, too, whatever number stands in the file; unless somebody has set it.
        var more = (font, size) switch { ("Arial" or "Tahoma" or "Verdana", <= 10) => 1, ("Times New Roman", 11) => 3, _ when IsOfOffice(font) => 0, _ => 2 };
        var ratio = Math.Clamp((printed + 8) * 72.0 / Dots / ((shown + more) * 0.75), 0.85, 1.1);
        return (ratio, Sheet.Flag(sheet.Element("sheetFormatPr"), "customHeight", false) ? said * ratio : (printed + 8) * 72.0 / Dots);
    }

    /// <summary>The font of new workbooks belongs to Office, and Windows does not know it.</summary>
    private static bool IsOfOffice(string font) => font.StartsWith("Aptos", StringComparison.OrdinalIgnoreCase);

    /// <summary>The height of a line in dots; null when Windows does not say.</summary>
    private static int? HeightOf(string font, double points, int dots)
    {
        if (!FontNames.IsPlain(font))
        {
            return null;
        }
        var size = (int)Math.Round(Math.Clamp(points, 1, 409) * dots / 72, MidpointRounding.AwayFromZero);
        return IsOfOffice(font) ? dots == Dots ? (int)Math.Round(size * 1.294) : (int)((size * 1.294) + 1.2) : LineOf(font, size, dots) ?? LineOf("Calibri", size, dots);
    }

    /// <summary>Null when that font is not there: Windows would measure another one.</summary>
    private static int? LineOf(string font, int size, int dots)
    {
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
        {
            return null;
        }
        var made = CreateFont(-size, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, font.Length > 31 ? font[..31] : font);
        var before = SelectObject(dc, made);
        var face = new char[64];
        var length = GetTextFace(dc, face.Length, face);
        var known = GetTextMetrics(dc, out var m) && new string(face, 0, Math.Max(0, length)).TrimEnd('\0').StartsWith(font.Length > 31 ? font[..31] : font, StringComparison.OrdinalIgnoreCase);
        SelectObject(dc, before);
        DeleteObject(made);
        DeleteDC(dc);
        // The room some fonts ask for between lines counts on paper only.
        return known ? m.Height + (dots == Dots ? m.ExternalLeading : 0) : null;
    }
}
