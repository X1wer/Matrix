// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Formulas;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using XText = Matrix.Sheets.Files.XText;

namespace Matrix.Sheets.Editing;

/// <summary>A note as the file has it, to be put on another cell: its XML, the name of its author, its conversation and its box.</summary>
internal sealed record CellNote(XElement Comment, string Author, IReadOnlyList<XElement> Thread, string? Shape);

public sealed partial class Editor
{
    public const int MaxNoteLength = 32_000;

    /// <summary>Every note has a drawing of its own in the file; more than this would only come from pasting one all over a sheet.</summary>
    private const int MaxNotes = 10_000;

    /// <summary>The cell whose note or link counts for a cell: in a merged area it is the first one.</summary>
    public static CellPos Owner(Sheet sheet, CellPos at) => sheet.MergeAt(at.Row, at.Col)?.TopLeft ?? at;

    private void CheckObjects(Sheet sheet) => CheckMay(sheet, Permissions.Objects);

    /// <summary>Why notes, pictures and the like cannot be changed on a sheet; null when they can.</summary>
    public EditRefusedException? ObjectRefusal(Sheet sheet)
    {
        try
        {
            CheckObjects(sheet);
            return null;
        }
        catch (EditRefusedException e)
        {
            return e;
        }
    }

    /// <summary>
    /// Writes the note of a cell; an empty text takes it away. The name of an author at its beginning stays. New notes
    /// carry no name: what is in a file goes wherever the file goes.
    /// </summary>
    public void SetNote(Sheet sheet, CellPos at, string text)
    {
        CheckObjects(sheet);
        at = Owner(sheet, at);
        text = text.ReplaceLineEndings("\n").TrimEnd();
        using var note = Note(sheet, Area.Of(at.Row, at.Col), () => new NoteStep(text));
        var old = sheet.Notes.At(at.Row, at.Col);
        if (old is { IsThread: true })
        {
            throw new EditRefusedException("refused.noteThread");
        }
        if (text.Trim().Length == 0)
        {
            if (old is not null)
            {
                DeleteNotes(sheet, [Area.Of(at.Row, at.Col)]);
            }
            note?.Keep();
            return;
        }
        if (text.Length > MaxNoteLength)
        {
            throw new EditRefusedException("refused.noteLong", MaxNoteLength);
        }
        if (old is not null && old.Body == text)
        {
            note?.Keep();
            return;
        }
        Do(old is null ? "undo.addNote" : "undo.note", sheet, Area.Of(at.Row, at.Col), () =>
        {
            if (old is null)
            {
                PutNotes(sheet, [(at, new CellNote(new XElement(Sheet.Ns + "comment", TextOf(Sheet.Ns, text)), "", [], null))]);
                return;
            }
            var home = sheet.Part!;
            var package = Book.Package!.Clone();
            var part = package.RelOfKind(home, "comments")!.Target;
            var xml = package.Xml(part)!;
            Rewrite(xml.Descendants().First(e => e.Name.LocalName == "comment" && IsAt(e, at)), old.Prefix + text);
            package.Set(part, xml);
            Book.SetPackage(package);
        });
    }

    /// <summary>Gives several notes another text in one go. Each by itself would read and write all notes of the sheet again, and there may be thousands.</summary>
    internal void SetNotes(Sheet sheet, IReadOnlyList<(CellPos At, string Text)> notes)
    {
        if (notes.Count < 2 || Recorder is not null || notes.Any(n => n.Text.Trim().Length == 0 || n.Text.Length > MaxNoteLength))
        {
            // One by one, as a recording has them, and as they are deleted or refused.
            foreach (var (at, text) in notes)
            {
                SetNote(sheet, at, text);
            }
            return;
        }
        CheckObjects(sheet);
        Do("undo.note", sheet, Area.Of(notes[0].At.Row, notes[0].At.Col), () =>
        {
            var package = Book.Package!.Clone();
            var part = package.RelOfKind(sheet.Part!, "comments")!.Target;
            var xml = package.Xml(part)!;
            var texts = notes.ToDictionary(n => n.At, n => n.Text.ReplaceLineEndings("\n").TrimEnd());
            foreach (var comment in xml.Descendants().Where(e => e.Name.LocalName == "comment").ToList())
            {
                WorkGuard.Tick();
                if (A1.TryCell((string?)comment.Attribute("ref") ?? "", out var r, out var c) && texts.TryGetValue(new CellPos(r, c), out var text) && sheet.Notes.At(r, c) is { IsThread: false } old && old.Body != text)
                {
                    Rewrite(comment, old.Prefix + text);
                }
            }
            package.Set(part, xml);
            Book.SetPackage(package);
        });
    }

    private static bool IsAt(XElement comment, CellPos at) => A1.TryCell((string?)comment.Attribute("ref") ?? "", out var r, out var c) && r == at.Row && c == at.Col;

    private static XElement TextOf(XNamespace n, string text) => new(n + "text", Letters(n, text));

    private static XElement Letters(XNamespace n, string text) => new(n + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), XText.Encode(text));

    /// <summary>Gives a note another text; the pieces at its beginning that have not changed (such as the bold name of its author) keep their look.</summary>
    private static void Rewrite(XElement comment, string text)
    {
        var n = comment.Name.Namespace;
        if (comment.Element(n + "text") is not { } holder)
        {
            comment.AddFirst(TextOf(n, text));
            return;
        }
        var pieces = holder.Elements().Where(e => e.Name == n + "t" || e.Name == n + "r").ToList();
        static string Of(XElement piece) => XText.Decode(piece.Name.LocalName == "t" ? piece.Value : piece.Element(piece.Name.Namespace + "t")?.Value ?? "").ReplaceLineEndings("\n");
        var (kept, done) = (0, 0);
        while (kept < pieces.Count - 1 && Of(pieces[kept]) is var same && text.AsSpan(done).StartsWith(same))
        {
            done += same.Length;
            kept++;
        }
        var look = pieces.ElementAtOrDefault(kept)?.Element(n + "rPr");
        holder.ReplaceNodes(pieces.Take(kept));
        if (done < text.Length)
        {
            holder.Add(kept == 0 && look is null ? Letters(n, text) : new XElement(n + "r", look, Letters(n, text[done..])));
        }
    }

    /// <summary>Takes the notes off some cells, with their conversations.</summary>
    public void DeleteNotes(Sheet sheet, IReadOnlyList<Area> areas)
    {
        CheckObjects(sheet);
        using var note = Note(sheet, areas, () => new DeleteNotesStep());
        if (!sheet.Notes.All.Any(n => areas.Any(a => a.Contains(n.At))))
        {
            note?.Keep();
            return;
        }
        Do("undo.deleteNote", sheet, areas[0], () => DropNotes(sheet, p => areas.Any(a => a.Contains(p))));
    }

    private void DropNotes(Sheet sheet, Func<CellPos, bool> which)
    {
        if (Book.Package is null || sheet.Part is not { } home || sheet.Notes.IsEmpty || !sheet.Notes.All.Any(n => which(n.At)))
        {
            return;
        }
        var package = Book.Package.Clone();
        bool Goes(XElement e) => A1.TryCell((string?)e.Attribute("ref") ?? "", out var r, out var c) && which(new CellPos(r, c));
        foreach (var rel in package.Rels(home).Where(r => !r.External && r.Kind is "comments" or "threadedComment").ToList())
        {
            if (package.Xml(rel.Target) is not { } xml)
            {
                continue;
            }
            xml.Descendants().Where(e => e.Name.LocalName is "comment" or "threadedComment" && Goes(e)).ToList().ForEach(e => e.Remove());
            if (xml.Descendants().Any(e => e.Name.LocalName is "comment" or "threadedComment"))
            {
                package.Set(rel.Target, xml);
            }
            else
            {
                Unlink(package, home, rel.Id);
            }
        }
        if (NoteBoxes(sheet, package) is { } boxes)
        {
            var now = Vml.WithoutNotes(Encoding.UTF8.GetString(package.Bytes(boxes.Target)!), which);
            if (Vml.HasShapes(now))
            {
                package.Set(boxes.Target, Encoding.UTF8.GetBytes(now));
            }
            else
            {
                Unlink(package, home, boxes.Id);
                Book.SetXml(sheet, "legacyDrawing", null);
            }
        }
        Book.SetPackage(package);
    }

    /// <summary>The old drawing with the boxes of the sheet's notes (another one of the same kind may hold pictures of the header).</summary>
    private static PartRel? NoteBoxes(Sheet sheet, OoxmlPackage package) =>
        sheet.Part is { } home && package.Rel(home, (string?)sheet.Element("legacyDrawing")?.Attribute(Sheet.RelNs + "id")) is { External: false } rel && package.Has(rel.Target) ? rel : null;

    /// <summary>The notes on some cells as they are in the file, for putting them elsewhere.</summary>
    internal static List<(CellPos At, CellNote Note)> TakeNotes(Sheet sheet, Area area)
    {
        var notes = sheet.Notes;
        if (notes.IsEmpty || sheet.Book.Package is not { } package || sheet.Part is not { } home || !notes.All.Any(n => area.Contains(n.At)))
        {
            return [];
        }
        var xml = package.RelOfKind(home, "comments") is { } rel ? package.Xml(rel.Target) : null;
        var authors = xml?.Elements().FirstOrDefault(e => e.Name.LocalName == "authors")?.Elements().Select(e => e.Value).ToList() ?? [];
        var threads = package.RelOfKind(home, "threadedComment") is { } t ? package.Xml(t.Target) : null;
        var boxes = NoteBoxes(sheet, package) is { } b ? Encoding.UTF8.GetString(package.Bytes(b.Target)!) : "";
        static CellPos? At(XElement e) => A1.TryCell((string?)e.Attribute("ref") ?? "", out var r, out var c) ? new(r, c) : null;
        // Looked through once: there may be thousands of notes.
        var comments = new Dictionary<CellPos, XElement>();
        foreach (var e in xml?.Descendants().Where(e => e.Name.LocalName == "comment") ?? [])
        {
            if (At(e) is { } at)
            {
                comments[at] = e;
            }
        }
        var talks = threads?.Elements().Where(e => e.Name.LocalName == "threadedComment").ToLookup(At);
        var shapes = Vml.NoteShapes(boxes);
        var found = new List<(CellPos, CellNote)>();
        foreach (var note in notes.All.Where(n => area.Contains(n.At)))
        {
            var comment = comments.GetValueOrDefault(note.At);
            var author = comment is not null && int.TryParse((string?)comment.Attribute("authorId"), out var i) ? authors.ElementAtOrDefault(i) ?? "" : "";
            found.Add((note.At, new CellNote(comment ?? new XElement(Sheet.Ns + "comment", TextOf(Sheet.Ns, note.AllText)), author,
                talks?[note.At].ToList() ?? [], shapes.GetValueOrDefault(note.At))));
        }
        return found;
    }

    /// <summary>A note that means the same in every workbook: a conversation, whose people are listed elsewhere, becomes plain text.</summary>
    internal static CellNote Plain(CellNote note, Note read) => note.Thread.Count == 0 ? note : new CellNote(new XElement(Sheet.Ns + "comment", TextOf(Sheet.Ns, read.AllText)), "", [], null);

    /// <summary>Puts notes on cells that have none. A conversation gets new identifiers: they must stay unique in the file.</summary>
    private void PutNotes(Sheet sheet, IReadOnlyList<(CellPos At, CellNote Note)> notes)
    {
        if (notes.Count == 0)
        {
            return;
        }
        if (notes.Count + sheet.Notes.Count > MaxNotes)
        {
            throw new EditRefusedException("refused.tooMany");
        }
        var home = HomePart(sheet);
        var package = Book.Package!.Clone();
        var part = package.RelOfKind(home, "comments")?.Target;
        var xml = part is null ? null : package.Xml(part);
        if (xml is null)
        {
            part = package.FreeName("xl/comments{0}.xml");
            xml = new XElement(Sheet.Ns + "comments", new XElement(Sheet.Ns + "authors"), new XElement(Sheet.Ns + "commentList"));
            package.Set(part, [], "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml");
            package.AddRel(home, Office + "comments", part);
        }
        var n = xml.Name.Namespace;
        if (xml.Element(n + "authors") is not { } authors)
        {
            xml.AddFirst(authors = new XElement(n + "authors"));
        }
        if (xml.Element(n + "commentList") is not { } list)
        {
            authors.AddAfterSelf(list = new XElement(n + "commentList"));
        }
        var threadPart = package.RelOfKind(home, "threadedComment")?.Target;
        var threads = threadPart is null ? null : package.Xml(threadPart);

        var boxes = NoteBoxes(sheet, package);
        var vml = boxes is null ? null : Encoding.UTF8.GetString(package.Bytes(boxes.Target)!);
        vml ??= Vml.New(package.PartNames.Where(p => p.EndsWith(".vml", StringComparison.OrdinalIgnoreCase)).Select(p => Vml.Group(Encoding.UTF8.GetString(package.Bytes(p)!))).DefaultIfEmpty(0).Max() + 1);
        var names = authors.Elements().Select(e => e.Value).ToList();
        var shapes = new List<(CellPos At, string Text, string? Like)>();
        foreach (var (at, note) in notes)
        {
            var author = note.Author;
            if (note.Thread.Count > 0)
            {
                XNamespace t = note.Thread[0].Name.Namespace;
                threads ??= new XElement(t + "ThreadedComments");
                var ids = note.Thread.Select(e => (string?)e.Attribute("id") ?? "").Distinct().ToDictionary(id => id, _ => Guid.NewGuid().ToString("B").ToUpperInvariant());
                foreach (var e in note.Thread.Select(e => new XElement(e)))
                {
                    e.SetAttributeValue("ref", at.ToString());
                    e.SetAttributeValue("id", ids[(string?)e.Attribute("id") ?? ""]);
                    if ((string?)e.Attribute("parentId") is { } parent)
                    {
                        e.SetAttributeValue("parentId", ids.GetValueOrDefault(parent, parent));
                    }
                    threads.Add(e);
                }
                // The note that stands for it in older programs is tied to it by the name of its author.
                var first = note.Thread.FirstOrDefault(e => e.Attribute("parentId") is null) ?? note.Thread[0];
                author = "tc=" + ids[(string?)first.Attribute("id") ?? ""];
            }
            var number = names.IndexOf(author);
            if (number < 0)
            {
                number = names.Count;
                names.Add(author);
                authors.Add(new XElement(n + "author", author));
            }
            var comment = new XElement(note.Comment);
            foreach (var e in comment.DescendantsAndSelf().Where(e => e.Name.Namespace == note.Comment.Name.Namespace).ToList())
            {
                e.Name = n + e.Name.LocalName;
            }
            comment.Attributes().Where(a => a.Name.LocalName == "uid").Remove();
            comment.SetAttributeValue("ref", at.ToString());
            comment.SetAttributeValue("authorId", number);
            comment.SetAttributeValue("shapeId", 0);
            list.Add(comment);
            shapes.Add((at, XText.TextOf(comment.Element(n + "text") ?? comment), note.Shape));
        }
        vml = Vml.WithNotes(vml, shapes);
        // Excel keeps the list in the order of the cells.
        list.ReplaceNodes(list.Elements().OrderBy(e => A1.TryCell((string?)e.Attribute("ref") ?? "", out var r, out var c) ? Sheet.Key(r, c) : 0).ToList());
        package.Set(part!, xml);
        if (threads is not null)
        {
            if (threadPart is null)
            {
                threadPart = package.FreeName("xl/threadedComments/threadedComment{0}.xml");
                package.AddRel(home, "http://schemas.microsoft.com/office/2017/10/relationships/threadedComment", threadPart);
            }
            package.Set(threadPart, threads, "application/vnd.ms-excel.threadedcomments+xml");
        }
        var drawing = boxes?.Target;
        if (drawing is null)
        {
            drawing = package.FreeName("xl/drawings/vmlDrawing{0}.vml");
            package.SetDefaultType("vml", Vml.ContentType);
            var id = package.AddRel(home, Office + "vmlDrawing", drawing);
            Book.SetXml(sheet, "legacyDrawing", new XElement(sheet.N + "legacyDrawing", new XAttribute(Sheet.RelNs + "id", id)));
        }
        package.Set(drawing, Encoding.UTF8.GetBytes(vml), package.TypeOf(drawing) == Vml.ContentType ? null : Vml.ContentType);
        Book.SetPackage(package);
    }

    /// <summary>
    /// Links and notes go with the cells they belong to; those that were on the cells they come to make place.
    /// <paramref name="to"/> gives for every cell of the sheet where it is now.
    /// </summary>
    private void MoveNotes(Sheet sheet, Func<CellPos, CellPos> to)
    {
        var mapper = new NoteMover(to);
        if (sheet.Element("hyperlinks") is { } links && mapper.Links(links) is { } moved)
        {
            Book.SetXml(sheet, "hyperlinks", moved);
        }
        if (Book.Package is { } package && sheet.Part is not null && mapper.Comments(package, sheet.Part) is { } changed)
        {
            Book.SetPackage(changed);
        }
    }
}
