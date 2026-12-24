// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Xml.Linq;
using Matrix.Common.Files;
using Matrix.Common.Ooxml;
using XText = Matrix.Sheets.Files.XText;

namespace Matrix.Sheets.Model;

/// <summary>One contribution to a conversation about a cell.</summary>
public sealed record Remark(string Author, string Text, DateTime? Time);

/// <summary>A note on a cell. A conversation (Excel's newer kind) has its remarks in <see cref="Thread"/>, the first one being the question.</summary>
public sealed record Note(CellPos At, string Author, string Text, IReadOnlyList<Remark> Thread, bool IsResolved)
{
    public bool IsThread => Thread.Count > 0;

    /// <summary>Excel begins a note with the name of its author; the name with its colon and line end, or nothing.</summary>
    public string Prefix => Author.Length > 0 && Text.StartsWith(Author + ":", StringComparison.Ordinal) ? Text[..(Author.Length + 1 + (Text.AsSpan(Author.Length + 1).StartsWith("\n") ? 1 : 0))] : "";

    /// <summary>The text without the author's name.</summary>
    public string Body => Text[Prefix.Length..];

    /// <summary>Everything in one text, the way a plain note can hold it.</summary>
    public string AllText => IsThread ? string.Join("\n", Thread.Select(r => r.Author.Length > 0 ? r.Author + ": " + r.Text : r.Text)) : Text;
}

/// <summary>The notes of a sheet. They stay in their own parts of the file; this is what is read from there.</summary>
public sealed class SheetNotes
{
    private readonly SortedDictionary<long, Note> _notes = [];

    internal SheetNotes(OoxmlPackage? package, string? part)
    {
        (Package, Part) = (package, part);
        if (package is null || part is null)
        {
            return;
        }
        try
        {
            Read(package, part);
        }
        catch (FileOpenException)
        {
            // A damaged part is kept as it is; there is only nothing to show.
        }
    }

    internal OoxmlPackage? Package { get; }

    internal string? Part { get; }

    public bool IsEmpty => _notes.Count == 0;

    public int Count => _notes.Count;

    /// <summary>In the order of the rows.</summary>
    public IEnumerable<Note> All => _notes.Values;

    public Note? At(int row, int col) => _notes.GetValueOrDefault(Sheet.Key(row, col));

    private void Read(OoxmlPackage package, string part)
    {
        if (package.RelOfKind(part, "comments") is { } rel && package.Xml(rel.Target) is { } xml)
        {
            var authors = xml.Elements().FirstOrDefault(e => e.Name.LocalName == "authors")?.Elements().Select(e => XText.Decode(e.Value)).ToList() ?? [];
            foreach (var e in xml.Descendants().Where(x => x.Name.LocalName == "comment"))
            {
                if (!A1.TryCell((string?)e.Attribute("ref") ?? "", out var r, out var c) || r >= A1.MaxRows || c >= A1.MaxCols)
                {
                    continue;
                }
                var author = int.TryParse((string?)e.Attribute("authorId"), NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < authors.Count ? authors[i] : "";
                var text = e.Elements().FirstOrDefault(x => x.Name.LocalName == "text") is { } t ? XText.TextOf(t).ReplaceLineEndings("\n") : "";
                _notes[Sheet.Key(r, c)] = new Note(new CellPos(r, c), author, text, [], false);
            }
        }
        if (package.RelOfKind(part, "threadedComment") is not { } threads || package.Xml(threads.Target) is not { } root)
        {
            return;
        }
        var people = package.MainPart is { } main && package.RelOfKind(main, "person") is { } list && package.Xml(list.Target) is { } persons
            ? persons.Elements().Where(p => p.Attribute("id") is not null).GroupBy(p => (string)p.Attribute("id")!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => (string?)g.First().Attribute("displayName") ?? "", StringComparer.OrdinalIgnoreCase) : [];
        foreach (var cell in root.Elements().Where(e => e.Name.LocalName == "threadedComment").GroupBy(e => (string?)e.Attribute("ref") ?? ""))
        {
            if (!A1.TryCell(cell.Key, out var r, out var c) || r >= A1.MaxRows || c >= A1.MaxCols)
            {
                continue;
            }
            // The question has no parent; the answers follow in the order they were given.
            var remarks = cell.OrderBy(e => e.Attribute("parentId") is null ? 0 : 1).ThenBy(e => (string?)e.Attribute("dT"), StringComparer.Ordinal).Select(e => new Remark(
                people.GetValueOrDefault((string?)e.Attribute("personId") ?? "", ""),
                (e.Elements().FirstOrDefault(x => x.Name.LocalName == "text")?.Value ?? "").ReplaceLineEndings("\n"),
                DateTime.TryParse((string?)e.Attribute("dT"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null)).ToList();
            _notes[Sheet.Key(r, c)] = new Note(new CellPos(r, c), remarks[0].Author, remarks[0].Text, remarks, cell.Any(e => Sheet.Flag(e, "done", false)));
        }
    }
}
