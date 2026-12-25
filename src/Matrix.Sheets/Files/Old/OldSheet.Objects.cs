// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Files.Old;

/// <summary>Links, notes, and what lies on the sheet.</summary>
internal sealed partial class OldSheet
{
    private static readonly XNamespace Draw = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing", Main = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    /// <summary>An object of the sheet, in the order of the file: the shapes of the drawing go with them one by one.</summary>
    private sealed record OldObject(int Kind, int Id, bool IsOfProgram, bool IsEmbedded);

    private readonly List<OldObject> _objects = [];
    private readonly MemoryStream _drawing = new();
    private readonly Dictionary<int, OldText> _words = [];
    private readonly List<(int Row, int Col, bool IsShown, int Id, string Author)> _notes = [];
    private readonly List<XElement> _links = [];

    /// <summary>Where the boxes of the notes are, as the old drawings of a new file tell it: column, points, row, points, twice.</summary>
    private readonly Dictionary<int, string> _boxes = [];

    private void TakeObject(RecordReader r)
    {
        switch (r.Kind)
        {
            case 0xEC: // MSODRAWING
                _drawing.Write(r.Rest());
                break;
            case 0x5D: // OBJ
                TakeThing(r);
                break;
            case 0x1B6: // TXO
                TakeWords(r);
                break;
            case 0x1C: // NOTE
                {
                    int row = r.Short(), col = r.Short(), flags = r.Short(), id = r.Short();
                    _notes.Add((row, col, (flags & 2) != 0, id, r.Text()));
                    break;
                }
            case 0x1B8: // HLINK
                TakeLink(r);
                break;
            case 0x800: // HLINKTOOLTIP
                if (_links.Count > 0)
                {
                    r.Skip(10);
                    var tip = Encoding.Unicode.GetString(r.Rest()).Split('\0')[0];
                    if (tip.Length > 0)
                    {
                        _links[^1].SetAttributeValue("tooltip", XText.Encode(tip));
                    }
                }
                break;
        }
    }

    private void TakeThing(RecordReader r)
    {
        int kind = -1, id = 0;
        bool isOfProgram = false, isEmbedded = false;
        // Parts with a number and a length; only the first is needed, and whether something else lies behind a picture.
        while (r.LeftOfPiece >= 4)
        {
            int part = r.Short(), size = r.Short();
            if (part == 0x15 && size >= 6)
            {
                (kind, id) = (r.Short(), r.Short());
                // The arrows of filters and lists are objects of the file, too.
                isOfProgram = (r.Short() & 0x100) != 0;
                size -= 6;
            }
            else if (part == 0x09)
            {
                isEmbedded = size > 2;
            }
            else if (part == 0 || size > r.LeftOfPiece)
            {
                break;
            }
            r.Skip(Math.Min(size, r.LeftOfPiece));
            if (part == 0x13)
            {
                // The length of the part with a list is not to be trusted.
                break;
            }
        }
        _objects.Add(new OldObject(kind, id, isOfProgram, isEmbedded));
        if (!r.IsFull)
        {
            MoreOfDrawing(r);
        }
        if (kind == 5)
        {
            Lose("charts");
        }
    }

    /// <summary>A large drawing goes on behind the objects and texts that stand between its parts, in records that look as if they belonged to those.</summary>
    private void MoreOfDrawing(RecordReader r)
    {
        if (r.NextPiece())
        {
            _drawing.Write(r.Rest());
        }
    }

    private void TakeWords(RecordReader r)
    {
        r.Skip(10);
        int length = r.Short(), size = r.Short();
        r.Skip(r.Left > 0 && r.Pieces > 1 ? 4 : 0);
        if (length == 0)
        {
            MoreOfDrawing(r);
            return;
        }
        if (!r.NextPiece() || _objects.Count == 0)
        {
            return;
        }
        var letters = r.Text(length);
        // The fonts stand in a record of their own; the last entry only marks the end.
        var runs = r.NextPiece() && size >= 16 ? new (int, int)[(size / 8) - 1] : [];
        for (var i = 0; i < runs.Length; i++)
        {
            runs[i] = (r.Short(), r.Short());
            r.Skip(4);
        }
        _words[_objects[^1].Id] = new OldText(letters, runs.Length > 0 ? runs : null);
        MoreOfDrawing(r);
    }

    // ---- Links ----

    private static readonly byte[] WebAddress = new Guid("79EAC9E0-BAF9-11CE-8C82-00AA004BA90B").ToByteArray(), FilePath = new Guid("00000303-0000-0000-C000-000000000046").ToByteArray();

    private void TakeLink(RecordReader r)
    {
        var area = Address(r.Short(), r.Short(), r.Short(), r.Short());
        r.Skip(20);
        var flags = r.Int();
        string Words()
        {
            var letters = (int)Math.Min(r.Int(), int.MaxValue / 2);
            return Encoding.Unicode.GetString(r.Bytes(letters * 2)).Split('\0')[0];
        }
        if ((flags & 0x14) != 0)
        {
            // What stands in the cell says the same.
            Words();
        }
        if ((flags & 0x80) != 0)
        {
            Words();
        }
        string? address = null;
        if ((flags & 0x101) == 0x101)
        {
            address = Words();
        }
        else if ((flags & 1) != 0)
        {
            address = Target(r);
            if (address is null)
            {
                Lose("links");
                return;
            }
        }
        var place = (flags & 8) != 0 ? Words() : "";
        if (address is null && place.Length == 0)
        {
            return;
        }
        var link = new XElement(N + "hyperlink", new XAttribute("ref", area), place.Length > 0 ? new XAttribute("location", XText.Encode(place)) : null);
        if (address is { Length: > 0 })
        {
            link.Add(new XAttribute(Sheet.RelNs + "id", package.AddRel(part, Office + "hyperlink", Uri(address), external: true)));
        }
        _links.Add(link);
    }

    /// <summary>An address as it may stand in a list of relationships: a path becomes one of a file.</summary>
    internal static string Uri(string address)
    {
        var text = new string([.. address.Where(c => c >= ' ')]);
        if (text.StartsWith(@"\\", StringComparison.Ordinal) || text.Length > 2 && char.IsAsciiLetter(text[0]) && text[1] == ':' && text[2] == '\\')
        {
            text = "file:///" + text;
        }
        else if (!text.Contains(':'))
        {
            text = text.Replace('\\', '/');
        }
        // Blanks and letters with accents are fine for Excel in a path, but signs that end an address are not.
        return text.Replace(" ", "%20", StringComparison.Ordinal).Replace("\"", "%22", StringComparison.Ordinal).Replace("<", "%3C", StringComparison.Ordinal).Replace(">", "%3E", StringComparison.Ordinal);
    }

    private static string? Target(RecordReader r)
    {
        var kind = r.Bytes(16);
        if (kind.AsSpan().SequenceEqual(WebAddress))
        {
            return Encoding.Unicode.GetString(r.Bytes((int)Math.Min(r.Int(), int.MaxValue))).Split('\0')[0];
        }
        if (!kind.AsSpan().SequenceEqual(FilePath))
        {
            return null;
        }
        int up = r.Short();
        var plain = Encoding.Latin1.GetString(r.Bytes((int)Math.Min(r.Int(), int.MaxValue))).Split('\0')[0];
        r.Skip(24);
        // Letters outside of the old code page stand in a second path.
        if (r.Int() > 6)
        {
            var size = (int)Math.Min(r.Int(), int.MaxValue);
            r.Short();
            plain = Encoding.Unicode.GetString(r.Bytes(size));
        }
        return string.Concat(Enumerable.Repeat(@"..\", Math.Min(up, 50))) + plain;
    }

    private XElement? Links() => _links.Count == 0 ? null : new XElement(N + "hyperlinks", _links);

    // ---- Notes and pictures ----

    private IEnumerable<XElement> Objects()
    {
        var drawing = Pictures();
        if (drawing is not null)
        {
            yield return drawing;
        }
        var seen = new HashSet<(int, int)>();
        var notes = _notes.Where(n => n.Row < OldFormula.Rows && n.Col < OldFormula.Cols && seen.Add((n.Row, n.Col))).OrderBy(n => n.Row).ThenBy(n => n.Col).ToList();
        if (notes.Count == 0)
        {
            yield break;
        }
        var authors = notes.Select(n => n.Author).Distinct(StringComparer.Ordinal).Select((name, i) => (name, i)).ToDictionary(a => a.name, a => a.i, StringComparer.Ordinal);
        var comments = new XElement(N + "comments", new XElement(N + "authors", authors.OrderBy(a => a.Value).Select(a => new XElement(N + "author", XText.Encode(a.Key)))),
            new XElement(N + "commentList", notes.Select(n => new XElement(N + "comment", new XAttribute("ref", A1.Cell(n.Row, n.Col)), new XAttribute("authorId", authors[n.Author]), looks.Text("text", _words.GetValueOrDefault(n.Id, new OldText("", null)))))));
        var file = package.FreeName("xl/comments{0}.xml");
        package.Set(file, comments, "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml");
        package.AddRel(part, Office + "comments", file);

        List<(CellPos, string, string?)> Of(bool isShown) => [.. notes.Where(n => n.IsShown == isShown).Select(n => (new CellPos(n.Row, n.Col), _words.GetValueOrDefault(n.Id).Letters ?? "", (string?)null))];
        // The boxes are made hidden; those that were always to be seen come first and are opened.
        var vml = Vml.WithNotes(Vml.New(number + 1), Of(true)).Replace(";visibility:hidden", "", StringComparison.Ordinal).Replace("<x:Row>", "<x:Visible/><x:Row>", StringComparison.Ordinal);
        vml = Vml.WithNotes(vml, Of(false));
        var inOrder = new Queue<int>(notes.Where(n => n.IsShown).Concat(notes.Where(n => !n.IsShown)).Select(n => n.Id));
        vml = AnchorOfNote().Replace(vml, m => _boxes.GetValueOrDefault(inOrder.Dequeue()) is { } place ? "<x:Anchor>" + place + "</x:Anchor>" : m.Value);
        var old = package.FreeName("xl/drawings/vmlDrawing{0}.vml");
        package.SetDefaultType("vml", Vml.ContentType);
        package.Set(old, Encoding.UTF8.GetBytes(vml));
        yield return new XElement(N + "legacyDrawing", new XAttribute(Sheet.RelNs + "id", package.AddRel(part, Office + "vmlDrawing", old)));
    }

    [GeneratedRegex("<x:Anchor>[^<]*</x:Anchor>")]
    private static partial Regex AnchorOfNote();

    /// <summary>What a shape says about itself, by number; a text stands behind the list.</summary>
    private static Dictionary<int, (uint Value, byte[]? More)> Properties(byte[] data, DrawingRecord list)
    {
        var all = new Dictionary<int, (uint, byte[]?)>();
        var more = list.From + ((long)list.Instance * 6);
        for (var i = 0; i < list.Instance && list.From + ((i + 1) * 6) <= list.To; i++)
        {
            int id = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(list.From + (i * 6)));
            var value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(list.From + (i * 6) + 2));
            byte[]? text = null;
            if ((id & 0x8000) != 0)
            {
                if (more + value > list.To)
                {
                    break;
                }
                text = data[(int)more..(int)(more + value)];
                more += value;
            }
            all[id & 0x3FFF] = (value, text);
        }
        return all;
    }

    /// <summary>Puts the pictures into a drawing; whatever else lies on the sheet is counted as lost.</summary>
    private XElement? Pictures()
    {
        var data = _drawing.ToArray();
        var root = new XElement(Draw + "wsDr", new XAttribute(XNamespace.Xmlns + "xdr", Draw), new XAttribute(XNamespace.Xmlns + "a", Main));
        string? file = null;
        var nth = 0;
        var shown = 0;
        // Those marked as the program's own are known; so many others may be arrows as well.
        var arrows = _arrows - _objects.Count(o => o is { Kind: 0x14, IsOfProgram: true });
        foreach (var (shape, isInGroup) in DrawingRecord.In(data, 0, data.Length).Where(d => d.Kind == 0xF002).SelectMany(d => d.Inside(data)).Where(d => d.Kind == 0xF003).SelectMany(d => Shapes(data, d, 0)))
        {
            var parts = shape.Inside(data).ToList();
            if (!parts.Exists(p => p.Kind == 0xF011))
            {
                continue;
            }
            var thing = _objects.ElementAtOrDefault(nth++);
            if (thing is { Kind: 0x19 } && parts.Find(p => p.Kind == 0xF010) is { Kind: not 0, Length: >= 18 } box)
            {
                _boxes[thing.Id] = Box(data, box);
            }
            if (thing is { IsOfProgram: true } or { Kind: 5 or 0x19 } || thing is { Kind: 0x14 } && arrows-- > 0)
            {
                continue;
            }
            if (thing is { IsEmbedded: true })
            {
                Lose("objects");
            }
            var about = parts.Find(p => p.Kind == 0xF00B) is { Kind: not 0 } list ? Properties(data, list) : [];
            // The number of the picture; it may stand there twice, for a program that cannot show the first.
            if (isInGroup || about.GetValueOrDefault(0x104).Value is not (> 0 and var which) || which > book.PictureList.Count || book.PictureList[(int)which - 1] is not { } picture
                || parts.Find(p => p.Kind == 0xF010) is not { Kind: not 0, Length: >= 18 } anchor)
            {
                Lose(thing?.Kind is 7 or (>= 0x0B and <= 0x14) ? "controls" : "shapes");
                continue;
            }
            if (file is null)
            {
                file = package.FreeName("xl/drawings/drawing{0}.xml");
                package.Set(file, [], "application/vnd.openxmlformats-officedocument.drawing+xml");
            }
            var target = book.PictureFiles.TryGetValue((int)which, out var known) ? known : null;
            if (target is null)
            {
                book.PictureFiles[(int)which] = target = "xl/media/image" + which.ToString(System.Globalization.CultureInfo.InvariantCulture) + "." + picture.Extension;
                package.SetDefaultType(picture.Extension, picture.Type);
                package.Set(target, picture.Bytes);
            }
            var id = ++shown + 1;
            string Words(int property) => about.GetValueOrDefault(property).More is { } text ? XText.Encode(Encoding.Unicode.GetString(text).Split('\0')[0]) : "";
            var name = Words(0x380) is { Length: > 0 } own ? own : "Picture " + (id - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            root.Add(Anchor(data, anchor, new XElement(Draw + "pic",
                new XElement(Draw + "nvPicPr", new XElement(Draw + "cNvPr", new XAttribute("id", id), new XAttribute("name", name), Words(0x381) is { Length: > 0 } words ? new XAttribute("descr", words) : null), new XElement(Draw + "cNvPicPr", new XElement(Main + "picLocks", new XAttribute("noChangeAspect", 1)))),
                new XElement(Draw + "blipFill", new XElement(Main + "blip", new XAttribute(XNamespace.Xmlns + "r", Sheet.RelNs), new XAttribute(Sheet.RelNs + "embed", package.AddRel(file, Office + "image", target))), Cut(about), new XElement(Main + "stretch", new XElement(Main + "fillRect"))),
                new XElement(Draw + "spPr", new XElement(Main + "xfrm", Turned(about, parts.Find(p => p.Kind == 0xF00A) is { Length: >= 8 } head ? BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(head.From + 4)) : 0), new XElement(Main + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(Main + "ext", new XAttribute("cx", 0), new XAttribute("cy", 0))), new XElement(Main + "prstGeom", new XAttribute("prst", "rect"), new XElement(Main + "avLst"))))));
        }
        if (file is null)
        {
            return null;
        }
        package.Set(file, root);
        return new XElement(N + "drawing", new XAttribute(Sheet.RelNs + "id", package.AddRel(part, Office + "drawing", file)));
    }

    /// <summary>The shapes of a group and of those inside it; the first of each group is the group itself.</summary>
    private static IEnumerable<(DrawingRecord Shape, bool IsInGroup)> Shapes(byte[] data, DrawingRecord group, int depth)
    {
        var isFirst = true;
        foreach (var one in group.Inside(data))
        {
            if (one.Kind == 0xF004)
            {
                if (depth > 0 || !isFirst)
                {
                    yield return (one, depth > 0);
                }
                isFirst = false;
            }
            else if (one.Kind == 0xF003 && depth < 50)
            {
                foreach (var inside in Shapes(data, one, depth + 1))
                {
                    yield return inside;
                }
            }
        }
    }

    /// <summary>What is cut off at the edges, as parts of 100 000.</summary>
    private static XElement? Cut(Dictionary<int, (uint Value, byte[]? More)> about)
    {
        XAttribute? Edge(string name, int property) => (int)about.GetValueOrDefault(property).Value is var v && v != 0 && Math.Abs((long)v) < 65_536 * 100L ? new XAttribute(name, (long)Math.Round(v / 65_536.0 * 100_000)) : null;
        XAttribute?[] all = [Edge("l", 0x102), Edge("t", 0x100), Edge("r", 0x103), Edge("b", 0x101)];
        return all.Any(a => a is not null) ? new XElement(Main + "srcRect", all) : null;
    }

    private static IEnumerable<XAttribute> Turned(Dictionary<int, (uint Value, byte[]? More)> about, int flags)
    {
        var turn = (int)about.GetValueOrDefault(4).Value / 65_536.0 % 360;
        if (turn != 0)
        {
            yield return new XAttribute("rot", (long)Math.Round((turn < 0 ? turn + 360 : turn) * 60_000));
        }
        if ((flags & 0x40) != 0)
        {
            yield return new XAttribute("flipH", 1);
        }
        if ((flags & 0x80) != 0)
        {
            yield return new XAttribute("flipV", 1);
        }
    }

    // ---- Places ----

    /// <summary>A place on the old sheet is told in parts of the width of its column (1024) and of the height of its row (256).</summary>
    private XElement Anchor(byte[] data, DrawingRecord a, XElement content)
    {
        int At(int i) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(a.From + (i * 2)));
        XElement Corner(string name, int col, int colPart, int row, int rowPart) => new(Draw + name, new XElement(Draw + "col", Math.Min(col, 255)), new XElement(Draw + "colOff", (long)Math.Round(Math.Min(colPart, 1024) / 1024.0 * WidthOf(col) * 9525)),
            new XElement(Draw + "row", row), new XElement(Draw + "rowOff", (long)Math.Round(Math.Min(rowPart, 256) / 256.0 * HeightOf(row) * 12_700)));
        return new XElement(Draw + "twoCellAnchor", (At(0) & 3) switch { 2 => new XAttribute("editAs", "oneCell"), 3 => new XAttribute("editAs", "absolute"), _ => null },
            Corner("from", At(1), At(2), At(3), At(4)), Corner("to", At(5), At(6), At(7), At(8)), content, new XElement(Draw + "clientData"));
    }

    private string Box(byte[] data, DrawingRecord a)
    {
        int At(int i) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(a.From + (i * 2)));
        int Across(int i) => (int)Math.Round(Math.Min(At(i + 1), 1024) / 1024.0 * WidthOf(At(i)));
        int Down(int i) => (int)Math.Round(Math.Min(At(i + 1), 256) / 256.0 * HeightOf(At(i)) * 96 / 72);
        return string.Join(", ", new[] { At(1) & 0xFF, Across(1), At(3), Down(3), At(5) & 0xFF, Across(5), At(7), Down(7) }.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>In points of the screen.</summary>
    private double WidthOf(int col)
    {
        var column = _cols.Find(c => (int)c.Attribute("min")! <= col + 1 && (int)c.Attribute("max")! >= col + 1);
        if (column?.Attribute("hidden") is not null)
        {
            return 0;
        }
        var letters = column is not null ? (double)column.Attribute("width")! : _colWidth;
        return letters is { } w ? Math.Truncate(((256 * w) + Math.Truncate(128 / 7.0)) / 256 * 7) : Math.Ceiling((((_colLetters ?? 8) * 7) + 5) / 8.0) * 8;
    }

    private double HeightOf(int row)
    {
        var at = _rows.GetValueOrDefault(row)?.Attributes ?? [];
        if (at.Any(x => x.Name == "hidden"))
        {
            return 0;
        }
        return at.FirstOrDefault(x => x.Name == "ht") is { } height ? (double)height : _rowHeight.Height is > 0 and <= 8190 ? _rowHeight.Height / 20.0 : 12.75;
    }
}
