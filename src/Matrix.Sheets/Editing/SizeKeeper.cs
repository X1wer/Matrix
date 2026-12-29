// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

public sealed partial class Editor
{
    /// <summary>What has to be known of the screen; null where there is none.</summary>
    public ILayout? Layout { get; set; }

    /// <summary>All places of the edit that is about to be begun, when there are several; the next one takes them.</summary>
    private IReadOnlyList<Area>? _places;

    /// <summary>
    /// Pictures, slicers and charts that are to go along with the cells, but not to be sized with them ("oneCell"), are noted in the file by two corners
    /// in cells. When rows between these are hidden or made higher in an edit, the lower corner is put where the size stays the same: a slicer beside
    /// the table it filters would shrink to nothing otherwise.
    /// </summary>
    private sealed class SizeKeeper : IDisposable
    {
        private readonly Editor _editor;
        private readonly Dictionary<Sheet, List<(Drawing Drawing, Shapes.ShapeBox Box)>> _before = [];
        private readonly Sheet _sheet;

        /// <summary>How high the rows of the edit were, as far as there are drawings: with larger letters in it a row grows by itself.</summary>
        private readonly List<int> _rows = [];
        private readonly IReadOnlyList<double> _heights = [];
        private readonly object? _part;

        /// <summary>More rows than this are not measured for it: that would be noticed at every edit.</summary>
        private const int MostRows = 1000;

        public SizeKeeper(Editor editor, Sheet sheet, IReadOnlyList<Area> places)
        {
            (_editor, _sheet) = (editor, sheet);
            editor.Book.SizesChanging = Note;
            if (editor.Layout is { } layout && LowestOf(sheet) is >= 0 and var lowest)
            {
                var rows = places.Where(a => a.Row1 <= lowest).Select(a => (From: a.Row1, To: Math.Min(a.Row2, lowest))).ToList();
                if (rows.Count > 0 && rows.Sum(r => (long)r.To - r.From + 1) <= MostRows)
                {
                    _part = PartOf(sheet);
                    _rows = [.. rows.SelectMany(r => Enumerable.Range(r.From, r.To - r.From + 1)).Distinct().Order()];
                    _heights = layout.HeightsOf(sheet, _rows);
                }
            }
        }

        private static object? PartOf(Sheet sheet) => sheet.Book.Package is { } package && DrawingPart(sheet, package) is { } part ? package.Identity(part) : null;

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> s_lowest = [];

        /// <summary>The last row something lies on; -1 when nothing does. Asked at every edit, so each description is looked through only once.</summary>
        private static int LowestOf(Sheet sheet) => PartOf(sheet) is { } part ? (int)s_lowest.GetValue(part, _ => Drawing.All(sheet).Select(d => (d.To ?? d.From).Row).DefaultIfEmpty(-1).Max()) : -1;

        /// <summary>Rows that have grown or shrunk with what stands in them: lines follow, and what is not to be sized with the cells keeps its height.</summary>
        private void KeepGrown()
        {
            if (_rows.Count == 0 || _before.ContainsKey(_sheet) || !_editor.Book.Sheets.Contains(_sheet) || !ReferenceEquals(PartOf(_sheet), _part) || _editor.Layout is not { } layout)
            {
                return;
            }
            var grown = _rows.Zip(_heights, layout.HeightsOf(_sheet, _rows)).Select(r => (Row: r.First, By: r.Third - r.Second)).Where(r => Math.Abs(r.By) > 1).ToList();
            if (grown.Count == 0)
            {
                return;
            }
            _editor._resized.Add(_sheet);
            var package = _editor.Book.Package!;
            var all = Steady(_sheet, package.Xml(DrawingPart(_sheet, package)!)!).Where(d => !IsAtHiddenEnd(_sheet, d)).ToList();
            var boxes = layout.BoxesOf(_sheet, all);
            // As they were: the rows between the two corners were as high as they were, and a corner in one of them was no further down than its end.
            var was = _rows.Zip(_heights).ToDictionary(r => r.First, r => r.Second);
            double Old(int row) => was[row];
            var here = _rows.Zip(layout.HeightsOf(_sheet, _rows)).ToDictionary(r => r.First, r => r.Second);
            double Slip(int row, double offset) => was.ContainsKey(row) ? Math.Min(offset, Old(row)) - Math.Min(offset, here[row]) : 0;
            _before[_sheet] = [.. all.Zip(boxes, (d, b) =>
            {
                double above = grown.Where(r => r.Row < d.From.Row).Sum(r => r.By), top = Slip(d.From.Row, d.FromOffset.Y), between = grown.Where(r => r.Row >= d.From.Row && r.Row < d.To!.Value.Row).Sum(r => r.By);
                return (d, b with { Y = b.Y - above + top, Height = Math.Max(0, b.Height - between - top + Slip(d.To!.Value.Row, d.ToOffset.Y)) });
            })];
        }

        public void Dispose() => _editor.Book.SizesChanging = null;

        private static IEnumerable<Drawing> Steady(Sheet sheet, XElement root)
        {
            var anchors = Drawing.Anchors(root).ToList();
            return Drawing.Of(sheet).Where(d => d.To is not null && d.Index < anchors.Count && (string?)anchors[d.Index].Attribute("editAs") is "oneCell" or "absolute");
        }

        /// <summary>Everything from its lower corner on is hidden, so there was no room to keep its size: it has it again as soon as that is shown, and what is seen of it now is not its size.</summary>
        private static bool IsAtHiddenEnd(Sheet sheet, Drawing d) => d.To is { } to && (sheet.ColumnAt(to.Col) is { Hidden: true } || sheet.Cells.Props(to.Row).Hidden);

        private void Note(Sheet sheet)
        {
            _editor._resized.Add(sheet);
            if (_editor.Layout is not { } layout || _before.ContainsKey(sheet))
            {
                return;
            }
            _before[sheet] = _editor.Book.Package is { } package && DrawingPart(sheet, package) is { } part && package.Xml(part) is { } root && Steady(sheet, root).Where(d => !IsAtHiddenEnd(sheet, d)).ToList() is { Count: > 0 } all ? [.. all.Zip(layout.BoxesOf(sheet, all))] : [];
        }

        public void Keep()
        {
            // What is done here is no reason to look again.
            _editor.Book.SizesChanging = null;
            KeepGrown();
            foreach (var (sheet, drawings) in _before.Where(b => b.Value.Count > 0 && _editor.Book.Sheets.Contains(b.Key)))
            {
                if (_editor.Book.Package is not { } package || DrawingPart(sheet, package) is not { } part || package.Xml(part) is not { } root)
                {
                    continue;
                }
                var anchors = Drawing.Anchors(root).ToList();
                var changed = false;
                var steady = Steady(sheet, root).ToList();
                var known = drawings.GroupBy(b => (b.Drawing.Index, b.Drawing.Name)).ToDictionary(g => g.Key, g => g.First());
                var wrong = new List<(Drawing Drawing, Shapes.ShapeBox Box)>();
                foreach (var (d, box) in steady.Zip(_editor.Layout!.BoxesOf(sheet, steady)))
                {
                    var was = known.GetValueOrDefault((d.Index, d.Name));
                    // Moved or sized in the same edit: it is as it was asked for.
                    if (was.Drawing is null || !_editor._shifted.Contains(sheet) && (was.Drawing.From != d.From || was.Drawing.To != d.To || was.Drawing.ToOffset != d.ToOffset))
                    {
                        continue;
                    }
                    // What does not even move with the cells stays where it is on the sheet.
                    var now = (string?)anchors[d.Index].Attribute("editAs") == "absolute" ? was.Box : box with { Width = was.Box.Width, Height = was.Box.Height };
                    if (new[] { now.X - box.X, now.Y - box.Y, now.Width - box.Width, now.Height - box.Height }.All(x => Math.Abs(x) < 9525))
                    {
                        continue;
                    }
                    wrong.Add((d, now));
                }
                foreach (var ((d, wanted), place) in wrong.Zip(wrong.Count > 0 ? _editor.Layout.PlacesOf(sheet, [.. wrong.Select(w => w.Box)]) : []))
                {
                    if (Math.Abs(place.Corner.X - wanted.X) >= 9525 || Math.Abs(place.Corner.Y - wanted.Y) >= 9525)
                    {
                        // All columns or rows up to the end of the sheet are hidden: there is no room for it. Left as it is, it comes back with them.
                        continue;
                    }
                    var n = anchors[d.Index].Name.Namespace;
                    if (anchors[d.Index].Element(n + "to") is { } to)
                    {
                        if ((string?)anchors[d.Index].Attribute("editAs") == "absolute" && anchors[d.Index].Element(n + "from") is { } from)
                        {
                            from.ReplaceNodes(new XElement(n + "col", place.From.Col), new XElement(n + "colOff", Whole(place.FromOffset.X)), new XElement(n + "row", place.From.Row), new XElement(n + "rowOff", Whole(place.FromOffset.Y)));
                        }
                        to.ReplaceNodes(new XElement(n + "col", place.To.Col), new XElement(n + "colOff", Emu(place.ToOffset.X)), new XElement(n + "row", place.To.Row.ToString(CultureInfo.InvariantCulture)), new XElement(n + "rowOff", Emu(place.ToOffset.Y)));
                        changed = true;
                    }
                }
                if (changed)
                {
                    var copy = package.Clone();
                    copy.Set(part, root);
                    _editor.Book.SetPackage(copy);
                }
            }
        }
    }
}
