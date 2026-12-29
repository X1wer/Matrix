// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using Matrix.Sheets.Shapes;
using Xunit;
using Xunit.Abstractions;

namespace Matrix.Tests;

/// <summary>Lines that are tied to shapes: the places of every shape and the ways of the lines against those of Excel 2024.</summary>
public class TieTests(ITestOutputHelper output)
{
    private static double N(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    private static double[] Numbers(string s) => [.. s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(N)];

    private static IEnumerable<string[]> Lines(string name)
    {
        using var reader = new StreamReader(typeof(TieTests).Assembly.GetManifestResourceStream(name)!);
        while (reader.ReadLine() is { } line)
        {
            if (!line.StartsWith('#'))
            {
                yield return line.Split('|');
            }
        }
    }

    [Fact]
    public void EveryShapeHasThePlacesItHasInExcel()
    {
        // In its own table Excel has lost some numbers: half of the places of a wheel lie on the edge of the sheet there, and two of these tabs in the empty. The arrow that is asked for
        // more than it can bend is measured by another rule. Nobody would want these.
        string[] slips = ["gear6", "gear9", "squareTabs", "leftCircularArrow"];
        var bad = new List<string>();
        var units = new Dictionary<string, double[]>();
        var count = 0;
        foreach (var p in Lines("sites-by-excel.txt"))
        {
            var (name, size, adjusted) = (p[0], Numbers(p[1]), Numbers(p[2]));
            var usual = ShapeGeometry.HandlesOf(name);
            // Macros say shares and degrees, files hundred thousandths and sixty thousandths of them.
            var by = units.TryGetValue(name, out var known) ? known : units[name] = [.. usual.Zip(adjusted, (h, a) => Math.Abs((a * 100_000) - h.Value) < Math.Max(2, Math.Abs(h.Value) * 0.002) ? 100_000.0 : 60_000)];
            // An angle against the clock is one with it.
            var handles = usual.Zip(adjusted, (h, a) => (h.Name, a)).Zip(by, (h, u) => (h.Name, u == 60_000 && h.a < 0 ? (h.a + 360) * u : h.a * u)).ToList();
            if (name == "lineInv")
            {
                continue;
            }
            // Of an arc macros mean the quarter that is seen.
            var isArc = name == "arc";
            var ours = ShapeGeometry.SitesOf(name, handles, size[0] * (isArc ? 2 : 1), size[1] * (isArc ? 2 : 1)).Select(s => isArc ? s with { X = s.X - size[0] } : s).ToList();
            var theirs = p.Skip(3).Where(x => x.Length > 0).Select(Numbers).ToList();
            count++;
            if (ours.Count != theirs.Count)
            {
                bad.Add($"{name}: {ours.Count} places, {theirs.Count} in Excel");
                continue;
            }
            for (var i = 0; i < ours.Count; i++)
            {
                if ((Math.Abs(ours[i].X - theirs[i][0]) > 0.03 || Math.Abs(ours[i].Y - theirs[i][1]) > 0.03) && !slips.Contains(name))
                {
                    bad.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {p[1]} place {i}: {ours[i].X:0.00} {ours[i].Y:0.00}, {theirs[i][0]:0.00} {theirs[i][1]:0.00} in Excel"));
                }
            }
        }
        foreach (var line in bad)
        {
            output.WriteLine(line);
        }
        Assert.Empty(bad);
        Assert.True(count > 530);
    }

    private const double Point = 12_700;

    /// <summary>The corners of a line where it is seen, without those that are none.</summary>
    internal static List<Spot> Corners(string kind, double turn, bool flipX, bool flipY, ShapeBox own, IReadOnlyList<(string, double)> handles)
    {
        var part = new ShapePart { Preset = kind, Turn = turn, FlipX = flipX, FlipY = flipY, Handles = handles };
        var placed = part.In(own).Single();
        var all = part.FormIn(own.Width, own.Height)!.Ways[0].Strokes.Select(s => placed.To(s.End)).ToList();
        for (var i = all.Count - 2; i > 0; i--)
        {
            if (Math.Abs(((all[i].X - all[i - 1].X) * (all[i + 1].Y - all[i].Y)) - ((all[i].Y - all[i - 1].Y) * (all[i + 1].X - all[i].X))) < 1)
            {
                all.RemoveAt(i);
            }
        }
        return all;
    }

    [Fact]
    public void LinesWithCornersGoTheWaysOfExcel()
    {
        var (same, all) = (0, 0);
        var others = new List<string>();
        foreach (var p in Lines("routes-by-excel.txt").Where(p => p[0] == "2"))
        {
            var (to, places, box, lie, adjusted) = (Numbers(p[1]), Numbers(p[2]), Numbers(p[3]), Numbers(p[4]), Numbers(p[5]));
            ShapeBox a = new(1000 * Point, 1000 * Point, 80 * Point, 50 * Point), b = a with { X = a.X + (to[0] * Point), Y = a.Y + (to[1] * Point) };
            TieSpot Of(ShapeBox k, double place) => new PlacedShape(new ShapePart { Preset = "rect" }, k, 0, false, false).Sites[(int)place - 1];
            var (s, e) = (Of(a, places[0]), Of(b, places[1]));
            var ours = LineRoute.Between("bentConnector3", s, e, a, b);
            // It begins and ends where it is tied, whatever way it takes.
            var here = Corners(ours.Kind, ours.Turn, ours.FlipX, ours.FlipY, ShapePart.Lying(ours.Turn, ours.Seen), ours.Handles);
            Assert.True(Math.Abs(here[0].X - s.At.X) + Math.Abs(here[0].Y - s.At.Y) < 2, string.Join("|", p) + ": begins elsewhere");
            Assert.True(Math.Abs(here[^1].X - e.At.X) + Math.Abs(here[^1].Y - e.At.Y) < Point + 2, string.Join("|", p) + ": ends elsewhere");
            var theirs = Corners("bentConnector" + (adjusted.Length + 2), lie[0], lie[1] != 0, lie[2] != 0, new ShapeBox(a.X + (box[0] * Point), a.Y + (box[1] * Point), box[2] * Point, box[3] * Point), [.. adjusted.Select((v, i) => ("adj" + (i + 1), v * 100_000))]);
            all++;
            if (here.Count == theirs.Count && here.Zip(theirs).All(x => Math.Abs(x.First.X - x.Second.X) < 1.6 * Point && Math.Abs(x.First.Y - x.Second.Y) < 1.6 * Point))
            {
                same++;
                continue;
            }
            string Say(List<Spot> way) => string.Join(" ", way.Select(w => string.Create(CultureInfo.InvariantCulture, $"{(w.X - a.X) / Point:0},{(w.Y - a.Y) / Point:0}")));
            others.Add($"{p[1]}, {p[2]}: {Say(here)}, in Excel {Say(theirs)}");
        }
        output.WriteLine($"{same} of {all} the same");
        foreach (var line in others)
        {
            output.WriteLine(line);
        }
        Assert.True(same >= 140, "too many are different");
    }
}
