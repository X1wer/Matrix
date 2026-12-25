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

    /// <summary>
    /// Pictures, slicers and charts that are to go along with the cells, but not to be sized with them ("oneCell"), are noted in the file by two corners
    /// in cells. When rows between these are hidden or made higher in an edit, the lower corner is put where the size stays the same: a slicer beside
    /// the table it filters would shrink to nothing otherwise.
    /// </summary>
    private sealed class SizeKeeper : IDisposable
    {
        private readonly Editor _editor;
        private readonly Dictionary<Sheet, List<(Drawing Drawing, (double X, double Y) Size)>> _before = [];

        public SizeKeeper(Editor editor)
        {
            _editor = editor;
            editor.Book.SizesChanging = Note;
        }

        public void Dispose() => _editor.Book.SizesChanging = null;

        private static IEnumerable<Drawing> Steady(Sheet sheet, XElement root)
        {
            var anchors = Drawing.Anchors(root).ToList();
            return Drawing.Of(sheet).Where(d => d.To is not null && d.Index < anchors.Count && (string?)anchors[d.Index].Attribute("editAs") is "oneCell" or "absolute");
        }

        private void Note(Sheet sheet)
        {
            if (_editor.Layout is not { } layout || _before.ContainsKey(sheet))
            {
                return;
            }
            _before[sheet] = _editor.Book.Package is { } package && DrawingPart(sheet, package) is { } part && package.Xml(part) is { } root ? [.. Steady(sheet, root).Select(d => (d, layout.SizeOf(sheet, d)))] : [];
        }

        public void Keep()
        {
            // What is done here is no reason to look again.
            _editor.Book.SizesChanging = null;
            foreach (var (sheet, drawings) in _before.Where(b => b.Value.Count > 0 && _editor.Book.Sheets.Contains(b.Key)))
            {
                if (_editor.Book.Package is not { } package || DrawingPart(sheet, package) is not { } part || package.Xml(part) is not { } root)
                {
                    continue;
                }
                var anchors = Drawing.Anchors(root).ToList();
                var changed = false;
                foreach (var d in Steady(sheet, root))
                {
                    var was = drawings.Find(b => b.Drawing.Index == d.Index && b.Drawing.Name == d.Name);
                    // Moved or sized in the same edit: it is as it was asked for.
                    if (was.Drawing is null || was.Drawing.From != d.From || was.Drawing.To != d.To || was.Drawing.ToOffset != d.ToOffset || _editor.Layout!.SizeOf(sheet, d) is var now && Math.Abs(now.X - was.Size.X) < 9525 && Math.Abs(now.Y - was.Size.Y) < 9525)
                    {
                        continue;
                    }
                    var place = _editor.Layout!.Place(sheet, new DrawingPlace(d.From, d.FromOffset, d.To!.Value, d.ToOffset, default, was.Size));
                    var n = anchors[d.Index].Name.Namespace;
                    if (anchors[d.Index].Element(n + "to") is { } to)
                    {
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
