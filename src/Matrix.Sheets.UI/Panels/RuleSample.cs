// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Media;
using Matrix.Sheets.Model;
using Matrix.Sheets.UI.Grid;

namespace Matrix.Sheets.UI.Panels;

/// <summary>A message that comes into view when it appears, wherever its panel is scrolled to.</summary>
public sealed class ProblemText : System.Windows.Controls.TextBlock
{
    public ProblemText() => IsVisibleChanged += (_, e) =>
    {
        if (e.NewValue is true)
        {
            Dispatcher.BeginInvoke(new Action(BringIntoView), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    };
}

/// <summary>A small cell that shows what a rule does to the cells of the sheet.</summary>
public sealed class RuleSample : FrameworkElement
{
    public static readonly DependencyProperty SampleProperty = DependencyProperty.Register(nameof(Sample), typeof(SampleLook), typeof(RuleSample), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public RuleSample()
    {
        (Width, Height) = (104, 34);
        SnapsToDevicePixels = true;
        Loaded += (_, _) => Appearance.Changed += InvalidateVisual;
        Unloaded += (_, _) => Appearance.Changed -= InvalidateVisual;
    }

    public SampleLook? Sample { get => (SampleLook?)GetValue(SampleProperty); set => SetValue(SampleProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (Sample is not { } sample)
        {
            return;
        }
        var dpi = VisualTreeHelper.GetDpi(this);
        var pixel = 1 / dpi.DpiScaleX;
        var paper = Appearance.ColorOf("MxSheetBrush");
        var painter = new CellPainter(new TextMaker(dpi.PixelsPerDip, FontWeights.Normal), paper, Appearance.ColorOf("MxSheetTextBrush"), Appearance.IsDark);
        var all = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(painter.Brush(paper), null, all);
        var plain = new CellStyle { FontName = "Segoe UI", FontSize = 13, HAlign = HAlign.Center, VAlign = VAlign.Center };
        if (sample.Scale is { } colors)
        {
            // As in the sheet: a few cells beside each other.
            const int Cells = 5;
            for (var i = 0; i < Cells; i++)
            {
                var at = i * (colors.Count - 1.0) / (Cells - 1);
                var k = Math.Min((int)at, colors.Count - 2);
                Color a = CellPainter.ToColor(colors[k]), b = CellPainter.ToColor(colors[k + 1]);
                dc.DrawRectangle(painter.Brush(CellPainter.Mix(a, b, at - k)), null, new Rect(all.Width * i / Cells, 0, all.Width / Cells, all.Height));
            }
        }
        else if (sample.Bar is { } bar)
        {
            for (var i = 0; i < 3; i++)
            {
                painter.DrawBar(dc, new CellBar(0, 0.9 - (i * 0.3), false, null, bar), plain, new Rect(0, all.Height * i / 3, all.Width, all.Height / 3), pixel, 1);
            }
        }
        else if (sample.Icons is { } icons)
        {
            var size = Math.Min(19, (all.Width - 6) / Math.Max(1, icons.Count) - 2);
            var x = (all.Width - (icons.Count * (size + 2)) + 2) / 2;
            foreach (var icon in icons)
            {
                if (CellIcons.Of(icon.Set, icon.Index, Appearance.IsDark) is { } picture)
                {
                    dc.PushTransform(new MatrixTransform(size / CellIcons.Size, 0, 0, size / CellIcons.Size, x, (all.Height - size) / 2));
                    dc.DrawDrawing(picture);
                    dc.Pop();
                }
                x += size + 2;
            }
        }
        else if (sample.Look is { } look)
        {
            var s = plain.Under(look with { Format = null });
            if (painter.Fill(s) is { } fill)
            {
                dc.DrawRectangle(painter.Brush(fill), null, all);
            }
            var text = painter.Texts.Make("123", s, 1, painter.Brush(painter.Ink(s.Color, s)), System.Globalization.CultureInfo.InvariantCulture);
            dc.DrawText(text, new Point((all.Width - text.Width) / 2, (all.Height - text.Height) / 2));
            painter.Line(dc, s.Left, new Point(3, 0), new Point(3, all.Height), pixel, 1);
            painter.Line(dc, s.Right, new Point(all.Width - 2, 0), new Point(all.Width - 2, all.Height), pixel, 1);
            painter.Line(dc, s.Top, new Point(0, 3), new Point(all.Width, 3), pixel, 1);
            painter.Line(dc, s.Bottom, new Point(0, all.Height - 2), new Point(all.Width, all.Height - 2), pixel, 1);
        }
        dc.DrawRectangle(null, new Pen(Appearance.Brush("MxBorderBrush"), 1), new Rect(0.5, 0.5, Math.Max(0, all.Width - 1), Math.Max(0, all.Height - 1)));
    }
}
