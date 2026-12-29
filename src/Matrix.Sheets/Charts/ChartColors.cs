// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Charts;

/// <summary>Colours, lines and fonts as drawings describe them, and the ones a chart gets when its file gives none.</summary>
/// <param name="palette">The colours of the theme.</param>
/// <param name="style">The ready-made style of the chart: every eighth is grey, colourful, or shades of one accent.</param>
internal sealed class ChartColors(Palette palette, int style = 2)
{
    /// <summary>What "the colour asked for" means in a ready-made look of the theme.</summary>
    public ChartColor Placeholder { get; init; }

    /// <summary>
    /// The six accents of the theme in their order, then the same ones darker and lighter, so that many series can still
    /// be told apart: the order Office uses.
    /// </summary>
    public Rgb Automatic(int number)
    {
        number = Math.Abs(number);
        var kind = (style - 1) % 8;
        if (kind != 1)
        {
            var (part, more) = (number % 6) switch { 0 => (1.0, 0.0), 1 => (0.6, 0.4), 2 => (0.7, 0), 3 => (0.8, 0.2), 4 => (0.5, 0), _ => (0.4, 0.6) };
            return (kind < 1 ? new Hsl(0, 0, 0.4) : Hsl.Of(palette.Theme(2 + kind))).Light(part, more).ToRgb();
        }
        var (mod, off) = (number / 6 % 9) switch { 0 => (1.0, 0.0), 1 => (0.6, 0), 2 => (0.8, 0.2), 3 => (0.8, 0), 4 => (0.6, 0.4), 5 => (0.5, 0), 6 => (0.7, 0.3), 7 => (0.7, 0), _ => (0.5, 0.5) };
        return Hsl.Of(palette.Theme(4 + (number % 6))).Light(mod, off).ToRgb();
    }

    // ---- Fills and lines ----

    public ChartLook LookOf(XElement? properties)
    {
        if (properties is null)
        {
            return ChartLook.Auto;
        }
        var line = Chart.Child(properties, "ln");
        return new ChartLook(FillOf(properties), line is null ? ChartLine.Auto : new ChartLine(
            FillOf(line), double.TryParse((string?)line.Attribute("w"), NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && w is > 0 and < 1e8 ? w / 12700 : null, Chart.Word(line, "prstDash") is { } dash and not "solid" ? dash : ""));
    }

    private static double Pale(ChartColor c) => Hsl.Of(c.Value ?? Rgb.White).L;

    private ChartColor FillOf(XElement e)
    {
        foreach (var x in e.Elements())
        {
            switch (x.Name.LocalName)
            {
                case "noFill": return ChartColor.None;
                case "solidFill": return ColorIn(x);
                case "gradFill":
                    // One colour stands for the whole passage: the one in its middle; when that is so pale that nothing would be seen of the mark, the darkest one.
                    var stops = Chart.Child(x, "gsLst")?.Elements().Select(ColorIn).Where(c => !c.IsAuto).ToList() ?? [];
                    return stops.Count == 0 ? default : Pale(stops[stops.Count / 2]) > 0.85 ? stops.MinBy(Pale) : stops[stops.Count / 2];
                case "pattFill": return Chart.Child(x, "fgClr") is { } fg ? ColorIn(fg) : default;
            }
        }
        return default;
    }

    public ChartFont FontOf(XElement? run)
    {
        if (run is null)
        {
            return ChartFont.Auto;
        }
        static bool? Flag(string? s) => s is null ? null : s is "1" or "true";
        var name = (string?)Chart.Child(run, "latin")?.Attribute("typeface");
        return new ChartFont(
            double.TryParse((string?)run.Attribute("sz"), NumberStyles.Float, CultureInfo.InvariantCulture, out var size) && size is >= 100 and <= 40000 ? size / 100 : null,
            Flag((string?)run.Attribute("b")), Flag((string?)run.Attribute("i")), Chart.Child(run, "solidFill") is { } fill ? ColorIn(fill).Value : null,
            // "+mn-lt" means the font of the theme.
            name is { Length: > 0 } && name[0] != '+' ? name : null);
    }

    internal ChartColor ColorIn(XElement e) => e.Elements().Select(Color).FirstOrDefault(c => c is not null) ?? default;

    private ChartColor? Color(XElement e)
    {
        var value = (string?)e.Attribute("val") ?? "";
        static double Part(XElement x, string name) => double.TryParse(((string?)x.Attribute(name))?.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v / (((string?)x.Attribute(name))!.EndsWith('%') ? 100 : 100_000) : 0;
        if (e.Name.LocalName == "schemeClr" && value == "phClr" && Placeholder.IsNone)
        {
            return ChartColor.None;
        }
        Rgb? found = e.Name.LocalName switch
        {
            "srgbClr" => Rgb.Parse(value),
            "sysClr" => Rgb.Parse((string?)e.Attribute("lastClr")) ?? (value.Contains("indow", StringComparison.Ordinal) && !value.Contains("Text", StringComparison.Ordinal) ? Rgb.White : Rgb.Black),
            "schemeClr" => value switch
            {
                "bg1" or "lt1" => palette.Theme(0), "tx1" or "dk1" => palette.Theme(1), "bg2" or "lt2" => palette.Theme(2), "tx2" or "dk2" => palette.Theme(3), "hlink" => palette.Theme(10), "folHlink" => palette.Theme(11), "phClr" => Placeholder.Value,
                _ when value.StartsWith("accent", StringComparison.Ordinal) && int.TryParse(value[6..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 6 => palette.Theme(3 + n),
                _ => null,
            },
            "scrgbClr" => Hsl.Pack(FromLinear(Part(e, "r")), FromLinear(Part(e, "g")), FromLinear(Part(e, "b"))),
            "hslClr" => new Hsl(Part(e, "hue") * 100_000 / 21_600_000, Part(e, "sat"), Part(e, "lum")).ToRgb(),
            "prstClr" => Named(value),
            _ => null,
        };
        if (found is not { } c)
        {
            return null;
        }
        var alpha = value == "phClr" ? Placeholder.Alpha : 1.0;
        foreach (var x in e.Elements())
        {
            var v = Part(x, "val");
            var h = Hsl.Of(c);
            switch (x.Name.LocalName)
            {
                case "alpha": alpha = Math.Clamp(v, 0, 1); break;
                case "alphaMod": alpha = Math.Clamp(alpha * v, 0, 1); break;
                case "alphaOff": alpha = Math.Clamp(alpha + v, 0, 1); break;
                case "lumMod": c = h.Light(v, 0).ToRgb(); break;
                case "lumOff": c = h.Light(1, v).ToRgb(); break;
                case "satMod": c = (h with { S = Math.Clamp(h.S * v, 0, 1) }).ToRgb(); break;
                case "satOff": c = (h with { S = Math.Clamp(h.S + v, 0, 1) }).ToRgb(); break;
                case "lum": c = (h with { L = Math.Clamp(v, 0, 1) }).ToRgb(); break;
                case "tint": c = Light(c, x => (x * Math.Clamp(v, 0, 1)) + 1 - Math.Clamp(v, 0, 1)); break;
                case "shade": c = Light(c, x => x * Math.Clamp(v, 0, 1)); break;
                case "gray": c = Light(c, _ => (0.2126 * ToLinear(c.R / 255.0)) + (0.7152 * ToLinear(c.G / 255.0)) + (0.0722 * ToLinear(c.B / 255.0))); break;
            }
        }
        return new ChartColor(c, alpha);
    }

    /// <summary>Lighter or darker as light is, not as the numbers of a colour are: that is how Office does it (measured: 15% of #156082 is #042433).</summary>
    private static Rgb Light(Rgb c, Func<double, double> change) => Hsl.Pack(FromLinear(change(ToLinear(c.R / 255.0))), FromLinear(change(ToLinear(c.G / 255.0))), FromLinear(change(ToLinear(c.B / 255.0))));

    /// <summary>A part of the way from one colour to another, as light is mixed.</summary>
    internal static Rgb MixLight(Rgb a, Rgb z, double part)
    {
        double Of(int x, int y) => FromLinear((ToLinear(x / 255.0) * (1 - part)) + (ToLinear(y / 255.0) * part));
        return Hsl.Pack(Of(a.R, z.R), Of(a.G, z.G), Of(a.B, z.B));
    }

    private static double ToLinear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);

    private static double FromLinear(double v) => v <= 0.0031308 ? v * 12.92 : (1.055 * Math.Pow(v, 1 / 2.4)) - 0.055;

    private static Rgb? Named(string name) => name switch
    {
        "black" => new(0), "white" => new(0xFFFFFF), "red" => new(0xFF0000), "green" => new(0x008000), "blue" => new(0x0000FF), "yellow" => new(0xFFFF00), "orange" => new(0xFFA500), "gray" or "grey" => new(0x808080),
        "purple" => new(0x800080), "navy" => new(0x000080), "teal" => new(0x008080), "maroon" => new(0x800000), "lime" => new(0x00FF00), "cyan" or "aqua" => new(0x00FFFF), "magenta" or "fuchsia" => new(0xFF00FF),
        "silver" => new(0xC0C0C0), "ltGray" => new(0xD3D3D3), "dkGray" => new(0xA9A9A9), "brown" => new(0xA52A2A), "gold" => new(0xFFD700), _ => null,
    };
}

/// <summary>Hue, saturation and lightness, from 0 to 1.</summary>
internal readonly record struct Hsl(double H, double S, double L)
{
    public static Hsl Of(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min, l = (max + min) / 2;
        if (d <= 0)
        {
            return new Hsl(0, 0, l);
        }
        var h = max == r ? ((g - b) / d) + (g < b ? 6 : 0) : max == g ? ((b - r) / d) + 2 : ((r - g) / d) + 4;
        return new Hsl(h / 6, l > 0.5 ? d / (2 - max - min) : d / (max + min), l);
    }

    public Hsl Light(double mod, double off) => this with { L = Math.Clamp((L * mod) + off, 0, 1) };

    public Rgb ToRgb()
    {
        if (S <= 0)
        {
            return Pack(L, L, L);
        }
        var q = L < 0.5 ? L * (1 + S) : L + S - (L * S);
        var p = (2 * L) - q;
        double Channel(double t)
        {
            t -= Math.Floor(t);
            return t < 1.0 / 6 ? p + ((q - p) * 6 * t) : t < 0.5 ? q : t < 2.0 / 3 ? p + ((q - p) * ((2.0 / 3) - t) * 6) : p;
        }
        return Pack(Channel(H + (1.0 / 3)), Channel(H), Channel(H - (1.0 / 3)));
    }

    public static Rgb Pack(double r, double g, double b)
    {
        static int To(double x) => (int)Math.Clamp(Math.Round(x * 255), 0, 255);
        return new Rgb((To(r) << 16) | (To(g) << 8) | To(b));
    }
}
