// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Editing;

/// <summary>The places on a sheet as far as the file alone tells them: used where there is no screen that could be asked.</summary>
public sealed class PlainLayout : ILayout
{
    private const double Emu = 9525;

    internal static readonly PlainLayout Only = new();

    private static double High(Sheet sheet, int row) => sheet.Cells.Props(row) is { Hidden: true } ? 0 : Math.Round((sheet.Cells.Props(row).Height ?? sheet.DefaultRowHeight) * 96 / 72);

    private static double Wide(Sheet sheet, int col) => sheet.ColumnAt(col) is { Hidden: true } ? 0 : Math.Truncate((256 * (sheet.ColumnAt(col)?.Width ?? sheet.DefaultColWidth) + Math.Truncate(128 / 7.0)) / 256 * 7);

    /// <summary>
    /// Where drawings lie, in EMU. The rows and columns are gone through once for all of them: a file may have thousands of drawings at the end of a sheet.
    /// </summary>
    /// <param name="drawings">The drawings.</param>
    /// <param name="wide">The width of a column at normal size.</param>
    /// <param name="high">The height of a row.</param>
    public static IReadOnlyList<ShapeBox> BoxesOf(IReadOnlyList<Drawing> drawings, Func<int, double> wide, Func<int, double> high)
    {
        static Dictionary<int, double> Edges(IEnumerable<int> wanted, Func<int, double> size)
        {
            var found = new Dictionary<int, double>();
            double sum = 0;
            var at = 0;
            foreach (var i in wanted.Distinct().Order())
            {
                for (; at < i; at++)
                {
                    if (at % 1000 == 0)
                    {
                        Formulas.WorkGuard.Tick(10);
                    }
                    sum += size(at);
                }
                found[i] = sum;
            }
            return found;
        }
        var cells = drawings.Where(d => !d.IsAbsolute).ToList();
        var cols = Edges(cells.Select(d => d.From.Col).Concat(drawings.Where(d => d.To is not null).Select(d => d.To!.Value.Col)), wide);
        var rows = Edges(cells.Select(d => d.From.Row).Concat(drawings.Where(d => d.To is not null).Select(d => d.To!.Value.Row)), high);
        (double X, double Y) Corner(CellPos at, (double X, double Y) offset) => ((cols[at.Col] + Math.Min(offset.X / Emu, wide(at.Col))) * Emu, (rows[at.Row] + Math.Min(offset.Y / Emu, high(at.Row))) * Emu);
        return
        [
            .. drawings.Select(d =>
            {
                var (x, y) = d.IsAbsolute ? d.FromOffset : Corner(d.From, d.FromOffset);
                if (d.To is not { } to)
                {
                    return new ShapeBox(x, y, d.Size.X, d.Size.Y);
                }
                var (right, bottom) = Corner(to, d.ToOffset);
                return new ShapeBox(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
            }),
        ];
    }

    public IReadOnlyList<ShapeBox> BoxesOf(Sheet sheet, IReadOnlyList<Drawing> drawings) => BoxesOf(drawings, c => Wide(sheet, c), r => High(sheet, r));

    public double? BestWidth(Sheet sheet, int col) => null;

    public IReadOnlyList<double> HeightsOf(Sheet sheet, IReadOnlyList<int> rows) => [.. rows.Select(r => High(sheet, r) * Emu)];

    public (double X, double Y) SizeOf(Sheet sheet, Drawing drawing) => BoxesOf(sheet, [drawing])[0] is var b ? (b.Width, b.Height) : default;

    public (double X, double Y) CornerOf(Sheet sheet, int row, int col)
    {
        double x = 0, y = 0;
        for (var c = 0; c < col; c++)
        {
            x += Wide(sheet, c);
        }
        for (var r = 0; r < row; r++)
        {
            y += High(sheet, r);
        }
        return (x * Emu, y * Emu);
    }

    public DrawingPlace Place(Sheet sheet, DrawingPlace place)
    {
        var (x, y) = CornerOf(sheet, place.From.Row, place.From.Col);
        return PlaceOf(sheet, (x + place.FromOffset.X, y + place.FromOffset.Y), place.Size);
    }

    public DrawingPlace PlaceOf(Sheet sheet, (double X, double Y) corner, (double X, double Y) size) => PlacesOf(sheet, [new ShapeBox(corner.X, corner.Y, size.X, size.Y)])[0];

    public IReadOnlyList<DrawingPlace> PlacesOf(Sheet sheet, IReadOnlyList<ShapeBox> boxes) => PlacesOf(boxes, c => Wide(sheet, c), r => High(sheet, r));

    /// <summary>The cells boxes lie on; the rows and columns are gone through once for all of them.</summary>
    public static IReadOnlyList<DrawingPlace> PlacesOf(IReadOnlyList<ShapeBox> boxes, Func<int, double> wide, Func<int, double> high)
    {
        // Where the sheet ends, when anything was looked for behind that.
        double? endX = null, endY = null;
        static Dictionary<double, (int Index, double Within)> Find(IEnumerable<double> wanted, int count, Func<int, double> size, ref double? end)
        {
            var found = new Dictionary<double, (int, double)>();
            var (at, sum, now) = (0, 0.0, size(0));
            foreach (var place in wanted.Distinct().Order())
            {
                var here = place / Emu;
                while (here - sum >= now && at < count - 1)
                {
                    sum += now;
                    now = size(++at);
                    if (at % 1000 == 0)
                    {
                        Formulas.WorkGuard.Tick(10);
                    }
                }
                found[place] = (at, Math.Min(here - sum, now) * Emu);
                end = here - sum > now + 0.001 ? (sum + now) * Emu : end;
            }
            return found;
        }
        // Before the first row or column a distance is negative, as Excel writes it for a turned shape that looks out of the sheet.
        var cols = Find(boxes.SelectMany(b => new[] { b.X, b.X + b.Width }), A1.MaxCols, wide, ref endX);
        var rows = Find(boxes.SelectMany(b => new[] { b.Y, b.Y + b.Height }), A1.MaxRows, high, ref endY);
        if (endX is not null || endY is not null)
        {
            // At the end of the sheet it keeps its size, and comes back so far that it is all there.
            ShapeBox Back(ShapeBox b) => b with { X = endX is { } right ? Math.Min(b.X, Math.Max(0, right - b.Width)) : b.X, Y = endY is { } bottom ? Math.Min(b.Y, Math.Max(0, bottom - b.Height)) : b.Y };
            var moved = boxes.Select(Back).ToList();
            if (!moved.SequenceEqual(boxes))
            {
                return PlacesOf(moved, wide, high);
            }
        }
        return
        [
            .. boxes.Select(b =>
            {
                var ((col, x), (toCol, toX), (row, y), (toRow, toY)) = (cols[b.X], cols[b.X + b.Width], rows[b.Y], rows[b.Y + b.Height]);
                return new DrawingPlace(new CellPos(row, col), (x, y), new CellPos(toRow, toCol), (toX, toY), (b.X, b.Y), (b.Width, b.Height));
            }),
        ];
    }
}
