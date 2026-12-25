// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Matrix.Common.Localization;
using Matrix.Sheets.Editing;
using Matrix.Sheets.Model;
using Matrix.Sheets.Slicers;

namespace Matrix.Sheets.UI.Grid;

/// <summary>A slicer or a timeline ready to be shown: what it offers, and where the user is in it.</summary>
/// <param name="Items">The items that are shown.</param>
/// <param name="Filters">Something is left out.</param>
public sealed record SlicerInfo(Slicer Slicer, IReadOnlyList<SliceItem> Items, IReadOnlyList<TimePart> Time, bool Filters)
{
    /// <summary>The item that stands first.</summary>
    public int First { get; init; }

    /// <summary>Items are pressed to add them to those chosen, or to take them away.</summary>
    public bool Several { get; init; }

    /// <summary>The items between which the mouse is drawn at the moment.</summary>
    public (int From, int To)? Drawn { get; init; }

    public bool IsTimeline => Slicer.IsTimeline;

    public int Count => IsTimeline ? Time.Count : Items.Count;

    public static string NameOf(SliceItem item) => item.IsBlank ? Loc.Get("Slicer_Blank") : item.Name;

    /// <summary>What is chosen, in words.</summary>
    public string Said(CultureInfo culture)
    {
        if (!Filters)
        {
            return Loc.Get(IsTimeline ? "Slicer_AllDays" : "Slicer_AllItems");
        }
        if (IsTimeline)
        {
            return SlicerPicture.Say(Slicer.Cache.Chosen!.Value, culture);
        }
        var on = Items.Where(i => i.IsOn).Select(NameOf).ToList();
        return on.Count > 6 ? Loc.F("Slicer_Many", on.Count, Items.Count) : string.Join(", ", on);
    }

    /// <param name="size">The size of its window at normal size.</param>
    public SlicerPicture PictureFor(Size size) => IsTimeline ? SlicerPicture.OfTime(Slicer, Time.Count, First, size.Width, size.Height) : SlicerPicture.OfItems(Slicer, Items.Count, First, size.Width, size.Height);
}

/// <summary>How a slicer is used at the moment; none of it is in the file.</summary>
public sealed class SlicerState
{
    /// <summary>The item that stands first; null as long as nobody has moved on.</summary>
    public int? First { get; set; }

    public bool Several { get; set; }

    public (int From, int To)? Drawn { get; set; }
}

/// <summary>A slicer on the sheet. What it offers is worked out when it is looked at, and again when the cells or the tables have changed.</summary>
public sealed class SlicerView(Editor editor, Slicer slicer, SlicerState state)
{
    private (object? Tables, int Version, CultureInfo? Culture) _known = (null, -1, null);
    private IReadOnlyList<SliceItem> _all = [], _shown = [];
    private IReadOnlyList<TimePart> _time = [];

    public Slicer Slicer => slicer;

    public SlicerState State => state;

    /// <summary>All items, those as well that are not shown because nothing is left of them.</summary>
    public IReadOnlyList<SliceItem> All
    {
        get
        {
            Read();
            return _all;
        }
    }

    public SlicerInfo Info
    {
        get
        {
            Read();
            var first = state.First ?? (slicer.IsTimeline && slicer.Cache.Chosen is not null ? Math.Max(0, _time.ToList().FindIndex(t => t.IsOn) - 1) : 0);
            return new SlicerInfo(slicer, _shown, _time, slicer.IsTimeline ? slicer.Cache.Chosen is not null : _all.Any(i => !i.IsOn && !i.IsGone)) { First = first, Several = state.Several, Drawn = state.Drawn };
        }
    }

    private void Read()
    {
        var book = slicer.Sheet.Book;
        var now = (book.Tables, book.Calculator.Version, book.Culture);
        if (_known.Tables == now.Tables && _known.Culture == now.Culture && (_known.Version == now.Version || !slicer.Cache.IsOfTable))
        {
            return;
        }
        _known = now;
        if (slicer.IsTimeline)
        {
            _time = SlicerPicture.Time(slicer.Cache, slicer.Level, book.Culture);
            return;
        }
        _all = editor.SliceItems(slicer.Cache);
        _shown = [.. _all.Where(i => (i.HasData || !slicer.Cache.HidesEmpties) && (!i.IsGone || slicer.Cache.ShowsGone))];
    }
}

/// <summary>Draws slicers and timelines: on the screen and on paper alike.</summary>
internal sealed class SlicerPainter(TextMaker texts, Color paper, Color ink, bool adapt)
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly string Tick = Sign(0xE73E), SeveralSign = Sign(0xE762), Funnel = Sign(0xE71C), LeftSign = Sign(0xE76B), UpSign = Sign(0xE70E), RightSign = Sign(0xE76C), DownSign = Sign(0xE70D), Cross = Sign(0xE711);
    private readonly Dictionary<Color, SolidColorBrush> _brushes = [];

    private static string Sign(int code) => char.ConvertFromUtf32(code);

    private SolidColorBrush Brush(Color c)
    {
        if (!_brushes.TryGetValue(c, out var b))
        {
            _brushes[c] = b = new SolidColorBrush(c);
            b.Freeze();
        }
        return b;
    }

    private static Color Mix(Color a, Color b, double part) => Color.FromRgb((byte)(a.R + ((b.R - a.R) * part)), (byte)(a.G + ((b.G - a.G) * part)), (byte)(a.B + ((b.B - a.B) * part)));

    /// <summary>The colour of a style of Excel ("SlicerStyleLight3": the third accent of the theme); others get the first one.</summary>
    private Color ColorOf(SlicerInfo info)
    {
        var name = info.Slicer.Style ?? "";
        var number = name.Contains("Light", StringComparison.OrdinalIgnoreCase) || name.Contains("Dark", StringComparison.OrdinalIgnoreCase) ? name[^1] - '0' : name.Contains("Other", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
        var c = CellPainter.ToColor(number is 0 ? new Rgb(0x595959) : info.Slicer.Sheet.Book.Styles.Colors.Theme(number is >= 1 and <= 6 ? number + 3 : 4));
        // It has to stand out from the paper, and white has to be read on it.
        var white = CellPainter.Contrast(c, Colors.White) >= 4.5 ? c : CellPainter.Readable(c, Colors.White);
        return adapt && CellPainter.Contrast(white, paper) < 2 ? Mix(white, Colors.White, 0.35) : white;
    }

    public void Draw(DrawingContext dc, SlicerInfo info, Rect r, double zoom, double pixel, bool onPaper)
    {
        var main = ColorOf(info);
        var size = new Size(r.Width / zoom, r.Height / zoom);
        var picture = info.PictureFor(size);
        var edge = Mix(paper, ink, 0.45);
        dc.DrawRoundedRectangle(Brush(paper), new Pen(Brush(edge), Math.Max(pixel, 1.2 * zoom)), r, 5 * zoom, 5 * zoom);
        dc.PushClip(new RectangleGeometry(r, 5 * zoom, 5 * zoom));
        Rect At(SliceBox b) => new(r.X + (b.X * zoom), r.Y + (b.Y * zoom), b.Width * zoom, b.Height * zoom);
        if (picture.Caption is { } caption)
        {
            var band = new Rect(r.X, r.Y, r.Width, SlicerPicture.Header * zoom);
            dc.DrawRectangle(Brush(Mix(paper, main, adapt ? 0.3 : 0.16)), null, band);
            dc.DrawRectangle(Brush(main), null, new Rect(band.X, band.Bottom - (2 * zoom), band.Width, 2 * zoom));
            Text(dc, info.Slicer.Caption, At(caption), 14.5 * zoom, ink, bold: true);
        }
        if (info.IsTimeline)
        {
            DrawTime(dc, info, picture, main, At, zoom);
        }
        else
        {
            DrawItems(dc, info, picture, main, At, zoom);
        }
        foreach (var b in picture.Boxes.Where(b => b.Part is not SlicePart.Item))
        {
            DrawTool(dc, info, picture, b, At(b), main, zoom, onPaper);
        }
        dc.Pop();
    }

    private void DrawItems(DrawingContext dc, SlicerInfo info, SlicerPicture picture, Color main, Func<SliceBox, Rect> at, double zoom)
    {
        var filters = info.Filters;
        foreach (var b in picture.Boxes.Where(b => b.Part == SlicePart.Item))
        {
            var item = info.Items[b.Index];
            var drawn = info.Drawn is var (from, to) && b.Index >= Math.Min(from, to) && b.Index <= Math.Max(from, to);
            var on = info.Drawn is null ? item.IsOn : drawn || info.Several && item.IsOn;
            var box = at(b);
            // What has nothing to show under the other filters is paler, chosen or not.
            var fill = on ? item.HasData ? main : Mix(paper, main, 0.45) : paper;
            var letters = on ? item.HasData ? Colors.White : ink : item.HasData ? ink : Mix(ink, paper, 0.4);
            letters = CellPainter.Contrast(letters, fill) >= 4.5 ? letters : CellPainter.Readable(letters, fill);
            dc.DrawRoundedRectangle(Brush(fill), new Pen(Brush(on ? Mix(main, ink, 0.25) : Mix(paper, ink, item.HasData ? 0.4 : 0.22)), zoom), Rect.Inflate(box, -0.5 * zoom, -0.5 * zoom), 3 * zoom, 3 * zoom);
            var inside = Rect.Inflate(box, -7 * zoom, 0);
            var letter = Math.Clamp(b.Height * 0.52, 11, 20) * zoom;
            if (on && filters && inside.Width > 72 * zoom)
            {
                // Not by the colour alone: a tick says it as well.
                Text(dc, Tick, new Rect(inside.Right - letter, inside.Y, letter * 1.2, inside.Height), letter * 0.85, letters, font: Icons);
                inside.Width -= letter * 1.25;
            }
            Text(dc, SlicerInfo.NameOf(item), inside, letter, letters, italic: item.IsBlank);
        }
    }

    private void DrawTime(DrawingContext dc, SlicerInfo info, SlicerPicture picture, Color main, Func<SliceBox, Rect> at, double zoom)
    {
        if (picture.Choice is { } choice)
        {
            Text(dc, info.Said(info.Slicer.Sheet.Book.Culture), at(choice), 14 * zoom, CellPainter.Contrast(main, paper) >= 4.5 ? main : CellPainter.Readable(main, paper), bold: true);
        }
        var parts = picture.Boxes.Where(b => b.Part == SlicePart.Item).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            var b = parts[i];
            var part = info.Time[b.Index];
            if (part.Above.Length > 0 && (i == 0 || info.Time[b.Index - 1].Above != part.Above))
            {
                var last = parts.FindLastIndex(x => info.Time[x.Index].Above == part.Above);
                Text(dc, part.Above, at(b with { Y = picture.AboveTop, Height = picture.NamesTop - picture.AboveTop, Width = (last - i + 1) * b.Width }), 13 * zoom, ink, bold: true);
            }
            Text(dc, part.Name, at(b with { Height = SlicerPicture.BarTop(b) - b.Y }), 13 * zoom, ink, centered: true);
            var on = info.Drawn is var (from, to) ? b.Index >= Math.Min(from, to) && b.Index <= Math.Max(from, to) : part.IsOn;
            var bar = at(b with { Y = SlicerPicture.BarTop(b), Height = b.Y + b.Height - SlicerPicture.BarTop(b) });
            dc.DrawRectangle(Brush(on ? main : Mix(paper, ink, 0.13)), new Pen(Brush(paper), 1.5 * zoom), bar);
        }
        if (parts.Count == 0)
        {
            Text(dc, Loc.Get("Slicer_NoDays"), at(new SliceBox(SlicePart.None, 0, SlicerPicture.Pad, picture.AboveTop, picture.Width - (2 * SlicerPicture.Pad), 26)), 13 * zoom, ink);
        }
    }

    private void DrawTool(DrawingContext dc, SlicerInfo info, SlicerPicture picture, SliceBox b, Rect r, Color main, double zoom, bool onPaper)
    {
        var (sign, isOn, works) = b.Part switch
        {
            SlicePart.Several => (SeveralSign, info.Several, true),
            SlicePart.Clear => (Funnel, false, info.Filters),
            SlicePart.Back => (info.IsTimeline ? LeftSign : UpSign, false, picture.First > 0),
            SlicePart.On => (info.IsTimeline ? RightSign : DownSign, false, picture.First + picture.Seen < picture.Count),
            _ => (DownSign, false, true),
        };
        if (onPaper && b.Part is not SlicePart.Level)
        {
            // Nothing can be pressed on paper.
            return;
        }
        var fill = isOn ? main : Mix(paper, ink, works ? 0.1 : 0.04);
        var letters = isOn ? Colors.White : Mix(ink, paper, works ? 0 : 0.6);
        if (!(onPaper && b.Part == SlicePart.Level))
        {
            dc.DrawRoundedRectangle(Brush(fill), new Pen(Brush(Mix(paper, ink, works ? 0.45 : 0.15)), zoom), r, 3 * zoom, 3 * zoom);
        }
        if (b.Part == SlicePart.Level)
        {
            Text(dc, Loc.Get("Slicer_" + info.Slicer.Level), new Rect(r.X + (7 * zoom), r.Y, Math.Max(1, r.Width - (27 * zoom)), r.Height), 13 * zoom, letters);
            if (!onPaper)
            {
                Text(dc, sign, new Rect(r.Right - (19 * zoom), r.Y, 16 * zoom, r.Height), 10 * zoom, letters, font: Icons);
            }
            return;
        }
        Text(dc, sign, r, Math.Min(15, Math.Min(b.Width, b.Height) * 0.6) * zoom, letters, centered: true, font: Icons);
        if (b.Part == SlicePart.Clear)
        {
            // A funnel with a small cross: the filter goes.
            Text(dc, Cross, new Rect(r.X + (r.Width * 0.5), r.Y + (r.Height * 0.45), r.Width * 0.5, r.Height * 0.5), 8.5 * zoom, works ? CellPainter.Readable(Colors.Firebrick, fill) : letters, centered: true, font: Icons);
        }
    }

    private void Text(DrawingContext dc, string text, Rect r, double size, Color color, bool bold = false, bool italic = false, bool centered = false, FontFamily? font = null)
    {
        if (r.Width < 4 || r.Height < 4 || text.Length == 0 || size < 1)
        {
            return;
        }
        var made = new FormattedText(text.Length > 300 ? text[..300] : text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(font ?? new FontFamily("Segoe UI"), italic ? FontStyles.Italic : FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, Brush(color), texts.PixelsPerDip)
        {
            MaxTextWidth = r.Width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left,
        };
        dc.DrawText(made, new Point(r.X, r.Y + ((r.Height - made.Height) / 2)));
    }
}
