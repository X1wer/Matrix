// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Formats;

namespace Matrix.Sheets.Model;

/// <summary>Where a named style stands among the others.</summary>
public enum StyleGroup { Good, Data, Titles, Colors, Numbers, Own }

/// <summary>A named style of cells: one word for a whole look.</summary>
/// <param name="Name">What it is called in the language of the workbook.</param>
/// <param name="BuiltIn">Excel's number for its own ones; null for others.</param>
/// <param name="Group">Where it stands.</param>
/// <param name="Look">What a cell looks like that has it and nothing else.</param>
public sealed record NamedStyle(string Name, int? BuiltIn, StyleGroup Group, CellStyle Look)
{
    /// <summary>Its place among the styles of the file; -1 when it is not there yet.</summary>
    internal int Xf { get; init; } = -1;

    /// <summary>The user (or somebody else who had the file) has made it.</summary>
    public bool IsOwn => BuiltIn is null;

    public override string ToString() => Name;
}

/// <summary>Excel's own styles of cells, taken from what Excel 2024 writes into a file for them.</summary>
internal static class BuiltInCellStyles
{
    /// <summary>A colour as the file says it: of the theme with a shade, or its own.</summary>
    internal readonly record struct Tone(int Theme, double Tint = 0, string? Rgb = null)
    {
        public XElement Xml(string name) => Rgb is null ? new XElement(Sheet.Ns + name, new XAttribute("theme", Theme), Tint == 0 ? null : new XAttribute("tint", Tint)) : new XElement(Sheet.Ns + name, new XAttribute("rgb", "FF" + Rgb));
    }

    internal sealed record One(int Id, string English, string Hungarian, StyleGroup Group)
    {
        /// <summary>It says something about the letters.</summary>
        public bool HasFont { get; init; } = true;

        public bool Bold { get; init; }

        public bool Italic { get; init; }

        public double? Size { get; init; }

        /// <summary>The font of headings.</summary>
        public bool Major { get; init; }

        public Tone Ink { get; init; } = new(1);

        public Tone? Fill { get; init; }

        public (string Side, LineStyle Line, Tone Color)[] Lines { get; init; } = [];

        /// <summary>The number of a number format, for the styles that are about nothing else.</summary>
        public int? Format { get; init; }
    }

    private static Tone Own(string rgb) => new(0, 0, rgb);

    private static (string, LineStyle, Tone)[] Box(LineStyle line, string rgb) => [("left", line, Own(rgb)), ("right", line, Own(rgb)), ("top", line, Own(rgb)), ("bottom", line, Own(rgb))];

    private static readonly double[] Tints = [0.79998168889431442, 0.59999389629810485, 0.39997558519241921];

    public static readonly IReadOnlyList<One> All =
    [
        new(26, "Good", "Jó", StyleGroup.Good) { Ink = Own("006100"), Fill = Own("C6EFCE") },
        new(27, "Bad", "Rossz", StyleGroup.Good) { Ink = Own("9C0006"), Fill = Own("FFC7CE") },
        new(28, "Neutral", "Semleges", StyleGroup.Good) { Ink = Own("9C5700"), Fill = Own("FFEB9C") },
        new(20, "Input", "Bevitel", StyleGroup.Data) { Ink = Own("3F3F76"), Fill = Own("FFCC99"), Lines = Box(LineStyle.Thin, "7F7F7F") },
        new(21, "Output", "Kimenet", StyleGroup.Data) { Bold = true, Ink = Own("3F3F3F"), Fill = Own("F2F2F2"), Lines = Box(LineStyle.Thin, "3F3F3F") },
        new(22, "Calculation", "Számítás", StyleGroup.Data) { Bold = true, Ink = Own("FA7D00"), Fill = Own("F2F2F2"), Lines = Box(LineStyle.Thin, "7F7F7F") },
        new(23, "Check Cell", "Ellenőrzőcella", StyleGroup.Data) { Bold = true, Ink = new(0), Fill = Own("A5A5A5"), Lines = Box(LineStyle.Double, "3F3F3F") },
        new(24, "Linked Cell", "Hivatkozott cella", StyleGroup.Data) { Ink = Own("FA7D00"), Lines = [("bottom", LineStyle.Double, Own("FF8001"))] },
        new(10, "Note", "Jegyzet", StyleGroup.Data) { HasFont = false, Fill = Own("FFFFCC"), Lines = Box(LineStyle.Thin, "B2B2B2") },
        new(11, "Warning Text", "Figyelmeztetés", StyleGroup.Data) { Ink = Own("FF0000") },
        new(53, "Explanatory Text", "Magyarázó szöveg", StyleGroup.Data) { Italic = true, Ink = Own("7F7F7F") },
        new(15, "Title", "Cím", StyleGroup.Titles) { Size = 18, Major = true, Ink = new(3) },
        new(16, "Heading 1", "Címsor 1", StyleGroup.Titles) { Bold = true, Size = 15, Ink = new(3), Lines = [("bottom", LineStyle.Thick, new(4))] },
        new(17, "Heading 2", "Címsor 2", StyleGroup.Titles) { Bold = true, Size = 13, Ink = new(3), Lines = [("bottom", LineStyle.Thick, new(4, 0.499984740745262))] },
        new(18, "Heading 3", "Címsor 3", StyleGroup.Titles) { Bold = true, Size = 11, Ink = new(3), Lines = [("bottom", LineStyle.Medium, new(4, 0.39997558519241921))] },
        new(19, "Heading 4", "Címsor 4", StyleGroup.Titles) { Bold = true, Size = 11, Ink = new(3) },
        new(25, "Total", "Összesen", StyleGroup.Titles) { Bold = true, Lines = [("top", LineStyle.Thin, new(4)), ("bottom", LineStyle.Double, new(4))] },
        .. Enumerable.Range(0, 3).SelectMany(t => Enumerable.Range(0, 6).Select(a => new One(30 + t + (4 * a), $"{20 * (t + 1)}% - Accent{a + 1}", $"{20 * (t + 1)}% - {a + 1}. jelölőszín", StyleGroup.Colors) { Fill = new(4 + a, Tints[t]) })),
        .. Enumerable.Range(0, 6).Select(a => new One(29 + (4 * a), $"Accent{a + 1}", $"Jelölőszín {a + 1}", StyleGroup.Colors) { Ink = new(0), Fill = new(4 + a) }),
        new(3, "Comma", "Ezres", StyleGroup.Numbers) { HasFont = false, Format = 43 },
        new(6, "Comma [0]", "Ezres [0]", StyleGroup.Numbers) { HasFont = false, Format = 41 },
        new(4, "Currency", "Pénznem", StyleGroup.Numbers) { HasFont = false, Format = 44 },
        new(7, "Currency [0]", "Pénznem [0]", StyleGroup.Numbers) { HasFont = false, Format = 42 },
        new(5, "Percent", "Százalék", StyleGroup.Numbers) { HasFont = false, Format = 9 },
    ];

    public static readonly One Normal = new(0, "Normal", "Normál", StyleGroup.Good);

    /// <summary>"RowLevel_1" and the like: they are given by groups of rows, not by hand.</summary>
    public static bool IsHidden(int id) => id is 1 or 2;

    /// <summary>A style of the file by what Excel calls it, whatever the language.</summary>
    public static One? Find(int id) => id == 0 ? Normal : All.FirstOrDefault(s => s.Id == id);

    /// <summary>The same by its name in one of the two languages.</summary>
    public static One? Find(string name) => All.Append(Normal).FirstOrDefault(s => string.Equals(s.English, name, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Hungarian, name, StringComparison.OrdinalIgnoreCase));
}
