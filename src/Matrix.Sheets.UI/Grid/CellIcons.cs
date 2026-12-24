// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;

namespace Matrix.Sheets.UI.Grid;

/// <summary>The little pictures of the colouring rules, drawn on a square of sixteen units.</summary>
public static class CellIcons
{
    public const double Size = 16;

    private static readonly Color Red = Color.FromRgb(0xD8, 0x3B, 0x3B), Yellow = Color.FromRgb(0xF2, 0xB2, 0x00), Green = Color.FromRgb(0x2E, 0x9E, 0x4F), Gray = Color.FromRgb(0x8A, 0x8F, 0x94), Pink = Color.FromRgb(0xF0, 0x9A, 0x9A), Coal = Color.FromRgb(0x30, 0x32, 0x35);
    private static readonly Color Blue = Color.FromRgb(0x2F, 0x6F, 0xC4), Pale = Color.FromRgb(0xD5, 0xD8, 0xDB);

    private static readonly Dictionary<(string, int, bool), Drawing?> Known = [];

    /// <summary>The picture; null for a set this program does not know. "dark" is for a dark background.</summary>
    public static Drawing? Of(string set, int index, bool dark)
    {
        if (!Known.TryGetValue((set, index, dark), out var d))
        {
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                // The empty square keeps every picture the same size.
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Size, Size));
                d = new Artist(dc, dark).Draw(set, index) ? group : null;
            }
            group.Freeze();
            Known[(set, index, dark)] = d;
        }
        return d;
    }

    private sealed class Artist(DrawingContext dc, bool dark)
    {
        private static readonly Geometry UpArrow = Shape("M8,1.2 L14.2,8 H10.4 V14.8 H5.6 V8 H1.8 Z");
        private static readonly Geometry Up = Shape("M8,2.5 L14.8,13.5 H1.2 Z");
        private static readonly Geometry Down = Shape("M8,13.5 L14.8,2.5 H1.2 Z");
        private static readonly Geometry Star = Shape("M8,1 L10.1,5.7 L15.2,6.2 L11.4,9.6 L12.5,14.7 L8,12 L3.5,14.7 L4.6,9.6 L0.8,6.2 L5.9,5.7 Z");
        private static readonly Geometry Diamond = Shape("M8,0.8 L15.2,8 L8,15.2 L0.8,8 Z");
        private static readonly Geometry Flag = Shape("M4,1.6 L14.2,5.2 L4,9.2 Z");
        private static readonly Geometry Cross = Shape("M4.6,4.6 L11.4,11.4 M11.4,4.6 L4.6,11.4");
        private static readonly Geometry Tick = Shape("M3.8,8.4 L6.9,11.5 L12.2,4.9");

        private static Geometry Shape(string data)
        {
            var g = Geometry.Parse(data);
            g.Freeze();
            return g;
        }

        private static Brush Fill(Color c) => new SolidColorBrush(c);

        /// <summary>The outline: a darker shade, or on a dark background a lighter one.</summary>
        private Pen Line(Color c, double width = 0.8)
        {
            var (to, part) = dark ? (Colors.White, 0.35) : (Colors.Black, 0.35);
            return new Pen(Fill(Color.FromRgb((byte)(c.R + ((to.R - c.R) * part)), (byte)(c.G + ((to.G - c.G) * part)), (byte)(c.B + ((to.B - c.B) * part)))), width);
        }

        private static Pen Stroke(Color c, double width) => new(Fill(c), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

        private static Color Traffic(int index, int count) => index == 0 ? Red : index == count - 1 ? Green : Yellow;

        private void Circle(Color c, double radius = 6.8) => dc.DrawEllipse(Fill(c), Line(c), new Point(8, 8), radius, radius);

        private void Arrow(Color c, double angle)
        {
            dc.PushTransform(new RotateTransform(angle, 8, 8));
            dc.DrawGeometry(Fill(c), Line(c), UpArrow);
            dc.Pop();
        }

        private bool Sign(int index, Color ink, double shift = 0)
        {
            if (index == 1)
            {
                dc.DrawLine(Stroke(ink, 2.2), new Point(8, 3.8 + shift), new Point(8, 8.4 + shift));
                dc.DrawEllipse(Fill(ink), null, new Point(8, 11.8 + (shift / 2)), 1.3, 1.3);
            }
            else
            {
                dc.DrawGeometry(null, Stroke(ink, 2.2), index == 0 ? Cross : Tick);
            }
            return index is >= 0 and < 3;
        }

        public bool Draw(string set, int index)
        {
            var count = set.Length > 0 && char.IsAsciiDigit(set[0]) ? set[0] - '0' : 0;
            if (index < 0 || index >= count)
            {
                return false;
            }
            switch (set)
            {
                case "3Arrows" or "4Arrows" or "5Arrows" or "3ArrowsGray" or "4ArrowsGray" or "5ArrowsGray":
                    // From straight down to straight up.
                    Arrow(set.EndsWith("Gray", StringComparison.Ordinal) ? Gray : Traffic(index, count), 180 - (180.0 * index / (count - 1)));
                    return true;
                case "3TrafficLights1":
                    Circle(Traffic(index, 3));
                    return true;
                case "3TrafficLights2":
                    dc.DrawRoundedRectangle(Fill(Coal), Line(Coal), new Rect(0.6, 0.6, 14.8, 14.8), 2.5, 2.5);
                    dc.DrawEllipse(Fill(Traffic(index, 3)), null, new Point(8, 8), 5.4, 5.4);
                    return true;
                case "4TrafficLights":
                    Circle(index == 0 ? Coal : Traffic(index - 1, 3));
                    return true;
                case "4RedToBlack":
                    Circle(index switch { 0 => Coal, 1 => Gray, 2 => Pink, _ => Red });
                    return true;
                case "3Signs":
                    if (index == 2)
                    {
                        Circle(Green);
                    }
                    else
                    {
                        dc.DrawGeometry(Fill(Traffic(index, 3)), Line(Traffic(index, 3)), index == 0 ? Diamond : Up);
                    }
                    return true;
                case "3Symbols":
                    Circle(Traffic(index, 3), 7.2);
                    return Sign(index, index == 1 ? Coal : Colors.White);
                case "3Symbols2":
                    return Sign(index, Traffic(index, 3));
                case "3Flags":
                    dc.DrawLine(Stroke(dark ? Pale : Coal, 1.4), new Point(3.4, 1.6), new Point(3.4, 14.6));
                    dc.DrawGeometry(Fill(Traffic(index, 3)), Line(Traffic(index, 3)), Flag);
                    return true;
                case "3Stars":
                    dc.DrawGeometry(index == 2 ? Fill(Yellow) : Brushes.Transparent, null, Star);
                    if (index == 1)
                    {
                        dc.PushClip(new RectangleGeometry(new Rect(0, 0, 8, 16)));
                        dc.DrawGeometry(Fill(Yellow), null, Star);
                        dc.Pop();
                    }
                    dc.DrawGeometry(null, Line(Yellow, 1), Star);
                    return true;
                case "3Triangles":
                    if (index == 1)
                    {
                        dc.DrawRectangle(Fill(Yellow), Line(Yellow), new Rect(1.6, 6, 12.8, 4));
                    }
                    else
                    {
                        dc.DrawGeometry(Fill(Traffic(index, 3)), Line(Traffic(index, 3)), index == 0 ? Down : Up);
                    }
                    return true;
                case "4Rating" or "5Rating":
                    // Four columns; the lowest of five has none of them filled.
                    var full = index + 5 - count;
                    for (var i = 0; i < 4; i++)
                    {
                        dc.DrawRectangle(Fill(i < full ? Blue : dark ? Gray : Pale), Line(i < full ? Blue : Gray, 0.6), new Rect(1 + (i * 3.7), 11 - (i * 3), 2.9, 4 + (i * 3)));
                    }
                    return true;
                case "5Quarters":
                    dc.DrawEllipse(Brushes.White, null, new Point(8, 8), 6.8, 6.8);
                    if (index == 4)
                    {
                        dc.DrawEllipse(Fill(Coal), null, new Point(8, 8), 6.8, 6.8);
                    }
                    else if (index > 0)
                    {
                        var angle = index * Math.PI / 2;
                        var part = new StreamGeometry();
                        using (var g = part.Open())
                        {
                            g.BeginFigure(new Point(8, 8), true, true);
                            g.LineTo(new Point(8, 1.2), false, false);
                            g.ArcTo(new Point(8 + (6.8 * Math.Sin(angle)), 8 - (6.8 * Math.Cos(angle))), new Size(6.8, 6.8), 0, index > 2, SweepDirection.Clockwise, false, false);
                        }
                        dc.DrawGeometry(Fill(Coal), null, part);
                    }
                    dc.DrawEllipse(null, new Pen(Fill(dark ? Gray : Coal), 1), new Point(8, 8), 6.8, 6.8);
                    return true;
                case "5Boxes":
                    for (var i = 0; i < 4; i++)
                    {
                        // Bottom left, bottom right, top left, top right.
                        dc.DrawRectangle(Fill(i < index ? Blue : dark ? Gray : Pale), Line(i < index ? Blue : Gray, 0.6), new Rect(i % 2 == 0 ? 1.2 : 8.4, i < 2 ? 8.4 : 1.2, 6.4, 6.4));
                    }
                    return true;
                default:
                    return false;
            }
        }
    }
}
