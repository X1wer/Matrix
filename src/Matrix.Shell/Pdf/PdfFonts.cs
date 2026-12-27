// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace Matrix.Shell.Pdf;

/// <summary>
/// One font of a document. Only the letters that are used go into the file, under the numbers they have in the font; and what they
/// mean, so that the text can be searched and copied.
/// </summary>
internal sealed class PdfFont(GlyphTypeface face, int id, string name)
{
    private readonly SortedDictionary<ushort, string> _used = [];

    public string Name => name;

    public int Id => id;

    /// <summary>The width of a letter as the file tells it: in thousandths of the size.</summary>
    public int WidthOf(ushort glyph) => (int)Math.Round((face.AdvanceWidths.TryGetValue(glyph, out var w) ? w : 0) * 1000);

    public void Use(ushort glyph, string means)
    {
        if (!_used.TryGetValue(glyph, out var known) || known.Length == 0 && means.Length > 0)
        {
            _used[glyph] = means;
        }
    }

    /// <summary>
    /// Whether the letters may go into a file, and in a form that can be written. The others are drawn as shapes: they look the same, but
    /// cannot be searched.
    /// </summary>
    public static bool Fits(GlyphTypeface face)
    {
        try
        {
            // By this font's own word it is for this computer only.
            if (face.EmbeddingRights is FontEmbeddingRight.RestrictedLicense or FontEmbeddingRight.InstallableButNoSubsettingAndWithBitmapsOnly or FontEmbeddingRight.InstallableButWithBitmapsOnly
                or FontEmbeddingRight.EditableButNoSubsettingAndWithBitmapsOnly or FontEmbeddingRight.EditableButWithBitmapsOnly or FontEmbeddingRight.PreviewAndPrintButNoSubsettingAndWithBitmapsOnly or FontEmbeddingRight.PreviewAndPrintButWithBitmapsOnly
                or FontEmbeddingRight.InstallableButNoSubsetting or FontEmbeddingRight.EditableButNoSubsetting or FontEmbeddingRight.PreviewAndPrintButNoSubsetting)
            {
                return false;
            }
            // The other kind of letters ("CFF") cannot be cut down here.
            var one = face.ComputeSubset([0, face.CharacterToGlyphMap.TryGetValue('a', out var a) ? a : (ushort)Math.Min(1, face.GlyphCount - 1)]);
            return IsTrueType(one);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool IsTrueType(byte[] font)
    {
        // The file says how many tables it has; the letters are in the one called "glyf".
        if (font.Length < 12 || font[0] != 0 || font[1] != 1)
        {
            return false;
        }
        var tables = (font[4] << 8) | font[5];
        for (var i = 0; i < tables && 12 + (i * 16) + 16 <= font.Length; i++)
        {
            if (font.AsSpan(12 + (i * 16), 4).SequenceEqual("glyf"u8))
            {
                return true;
            }
        }
        return false;
    }

    public void Write(PdfFile file, int number)
    {
        var glyphs = _used.Keys.ToHashSet();
        glyphs.Add(0);
        if (glyphs.Count == 1)
        {
            glyphs.Add((ushort)Math.Min(1, face.GlyphCount - 1));
        }
        var data = face.ComputeSubset(glyphs);
        // Six letters before the name say that this is a part of the font.
        var tag = new char[6];
        for (int i = 0, n = number; i < 6; i++, n /= 26)
        {
            tag[i] = (char)('A' + (n % 26));
        }
        var english = CultureInfo.GetCultureInfo("en-US");
        string In(IDictionary<CultureInfo, string> names) => names.TryGetValue(english, out var n) ? n : names.Values.FirstOrDefault() ?? "";
        var called = PdfFile.Name($"{new string(tag)}+{In(face.Win32FamilyNames)}-{In(face.Win32FaceNames)}");
        var holds = file.AddData($"/Length1 {data.Length.ToString(CultureInfo.InvariantCulture)}", data);
        var up = Thousand(face.Baseline);
        var down = Thousand(face.Baseline - face.Height);
        var descriptor = file.Add($"<< /Type /FontDescriptor /FontName {called} /Flags 4 /FontBBox [-500 {down} 2000 {up}] /ItalicAngle {(face.Style == FontStyles.Normal ? "0" : "-12")} /Ascent {up} /Descent {down} /CapHeight {Thousand(face.CapsHeight)} /StemV {(face.Weight.ToOpenTypeWeight() >= 600 ? 140 : 80)} /FontFile2 {holds} 0 R >>");
        var widths = new StringBuilder();
        foreach (var g in _used.Keys)
        {
            widths.Append(CultureInfo.InvariantCulture, $"{g} [{WidthOf(g)}] ");
        }
        var inside = file.Add($"<< /Type /Font /Subtype /CIDFontType2 /BaseFont {called} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {descriptor} 0 R /CIDToGIDMap /Identity /DW 1000 /W [{widths}] >>");
        var meaning = file.AddData("", Encoding.Latin1.GetBytes(Meaning()));
        file.Write(id, $"<< /Type /Font /Subtype /Type0 /BaseFont {called} /Encoding /Identity-H /DescendantFonts [{inside} 0 R] /ToUnicode {meaning} 0 R >>");
    }

    private static string Thousand(double v) => Math.Round(v * 1000).ToString(CultureInfo.InvariantCulture);

    /// <summary>What each letter stands for.</summary>
    private string Meaning()
    {
        var b = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        // At most a hundred at a time.
        foreach (var some in _used.Where(u => u.Value.Length > 0).Chunk(100))
        {
            b.Append(CultureInfo.InvariantCulture, $"{some.Length} beginbfchar\n");
            foreach (var (glyph, means) in some)
            {
                b.Append(CultureInfo.InvariantCulture, $"<{glyph:X4}> <{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(means))}>\n");
            }
            b.Append("endbfchar\n");
        }
        return b.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n").ToString();
    }
}
