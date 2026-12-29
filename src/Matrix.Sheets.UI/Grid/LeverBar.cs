// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Pivots;

namespace Matrix.Sheets.UI.Grid;

/// <summary>A button on a chart of a pivot table.</summary>
/// <param name="Index">Which of the fields it is for; <see cref="LeverBar.All"/> when one button stands for all of them.</param>
/// <param name="Text">What stands on it.</param>
/// <param name="IsFiltered">Something is left out.</param>
public sealed record LeverBox(Rect Place, int Index, string Text, bool IsFiltered);

/// <summary>
/// The buttons with which one chooses what a chart of a pivot table shows. They have a strip of their own under the picture, so they never cover a number, and are as large as the other buttons of the sheet. Paper and
/// pictures for other programs go without them.
/// </summary>
internal static class LeverBar
{
    public const int All = -1;

    private const double Edge = 10, Gap = 8;

    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets"), Words = new("Segoe UI");
    private static readonly string Funnel = char.ConvertFromUtf32(0xE71C), Down = char.ConvertFromUtf32(0xE70D);

    private static double HeightFor(double zoom) => Math.Clamp(38 * zoom, 34, 64);

    /// <summary>What a button says of its field, for those who cannot see it: "Bolt: 3 of 5 are shown".</summary>
    public static string Say(PivotLever lever) => lever.Hidden > 0 ? Loc.F("Lever_Some", lever.Field, lever.Items - lever.Hidden, lever.Items) : lever.HasCondition ? Loc.F("Lever_Condition", lever.Field) : Loc.F("Lever_Everything", lever.Field);

    /// <summary>Divides the place of a chart: the picture above, the buttons below. Where there is no room for them the picture has all of it.</summary>
    public static (Rect Chart, IReadOnlyList<LeverBox> Boxes) Split(ChartInfo chart, Rect at, double zoom, double pixelsPerDip)
    {
        var h = HeightFor(zoom);
        if (chart.Levers is not { Count: > 0 } levers || at.Height < 4.4 * h || at.Width < 4.4 * h)
        {
            return (at, []);
        }
        var room = at.Width - (2 * Edge);
        double WidthOf(string text) => Write(text, Words, h * 0.44, Brushes.Black, pixelsPerDip).Width + (h * 1.75);
        var texts = levers.Select(l => l.Field.ReplaceLineEndings(" ").Trim()).ToList();
        var wide = texts.Select(WidthOf).ToList();
        var y = at.Bottom - h - (Edge * 0.6);
        var boxes = new List<LeverBox>();
        if (wide.Sum() + (Gap * (wide.Count - 1)) > room)
        {
            // Long names are cut; when hardly anything would be left of them, one button opens all.
            var share = (room - (Gap * (wide.Count - 1))) / wide.Count;
            if (share < h * 3.2)
            {
                var text = Loc.F("Lever_All", levers.Count);
                boxes.Add(new LeverBox(new Rect(at.X + Edge, y, Math.Min(room, WidthOf(text)), h), All, text, levers.Any(l => l.IsFiltered)));
                return (new Rect(at.X, at.Y, at.Width, y - at.Y - 2), boxes);
            }
            // What the short ones do not need goes to the long ones.
            var spare = wide.Sum(w => Math.Max(0, share - w));
            var longer = wide.Count(w => w > share);
            wide = [.. wide.Select(w => w <= share ? w : Math.Min(w, share + (spare / Math.Max(1, longer))))];
        }
        var x = at.X + Edge;
        for (var i = 0; i < levers.Count; i++)
        {
            boxes.Add(new LeverBox(new Rect(x, y, wide[i], h), i, texts[i], levers[i].IsFiltered));
            x += wide[i] + Gap;
        }
        return (new Rect(at.X, at.Y, at.Width, y - at.Y - 2), boxes);
    }

    private static FormattedText Write(string text, FontFamily font, double size, Brush brush, double pixelsPerDip) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, brush, pixelsPerDip);

    /// <summary>The ground under the buttons, so that picture and buttons are one thing.</summary>
    public static void DrawGround(DrawingContext dc, Rect at) => dc.DrawRectangle(Appearance.Brush("MxWindowBrush"), new Pen(Appearance.Brush("MxBorderBrush"), 1), new Rect(at.X + 0.5, at.Y + 0.5, Math.Max(0, at.Width - 1), Math.Max(0, at.Height - 1)));

    /// <param name="isPointed">The mouse is on it.</param>
    public static void Draw(DrawingContext dc, LeverBox box, bool isPointed, double pixelsPerDip)
    {
        var r = box.Place;
        // A filter that is at work is seen at once.
        var isStrong = box.IsFiltered || isPointed;
        var ink = Appearance.Brush(isStrong ? "MxOnAccentBrush" : "MxTextBrush");
        dc.DrawRoundedRectangle(Appearance.Brush(isPointed ? "MxAccentHoverBrush" : box.IsFiltered ? "MxAccentBrush" : "MxCardBrush"), new Pen(Appearance.Brush(isStrong ? "MxAccentBrush" : "MxBorderBrush"), isStrong ? 1 : 1.5), r, 7, 7);
        var sign = Write(box.IsFiltered ? Funnel : Down, Icons, r.Height * 0.4, ink, pixelsPerDip);
        dc.DrawText(sign, new Point(r.Right - (r.Height * 0.72), r.Top + ((r.Height - sign.Height) / 2)));
        var text = Write(box.Text, Words, r.Height * 0.44, ink, pixelsPerDip);
        text.MaxTextWidth = Math.Max(1, r.Width - (r.Height * 1.2));
        text.MaxLineCount = 1;
        text.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(text, new Point(r.Left + (r.Height * 0.36), r.Top + ((r.Height - text.Height) / 2)));
    }
}
