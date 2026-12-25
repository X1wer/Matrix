// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Vba.Forms;

/// <summary>Colours as windows of macros keep them: three parts, or one of those Windows itself is drawn with.</summary>
public static class VbaColors
{
    // Those of Windows, by their numbers: bars, the desktop, titles, menus, windows and so on. A picture of a window is always light, as its author has seen it.
    private static readonly uint[] OfWindows =
    [
        0xC8C8C8, 0x000000, 0x99B4D1, 0xBFCDDB, 0xF0F0F0, 0xFFFFFF, 0x646464, 0x000000, 0x000000, 0x000000, 0xB4B4B4, 0xF4F7FC, 0xABABAB, 0x0078D7, 0xFFFFFF, 0xF0F0F0,
        0xA0A0A0, 0x6D6D6D, 0x000000, 0x000000, 0xFFFFFF, 0x696969, 0xE3E3E3, 0x000000, 0xFFFFE1, 0x000000, 0x0066CC, 0xB9D1EA, 0xD7E4F2, 0x0078D7, 0xF0F0F0,
    ];

    public static (byte Red, byte Green, byte Blue) Of(uint color)
    {
        if ((color & 0x80000000) == 0)
        {
            // Red is the lowest part here.
            return ((byte)color, (byte)(color >> 8), (byte)(color >> 16));
        }
        var known = (color & 0xFFFF) is var n && n < OfWindows.Length ? OfWindows[n] : 0xF0F0F0;
        return ((byte)(known >> 16), (byte)(known >> 8), (byte)known);
    }
}
