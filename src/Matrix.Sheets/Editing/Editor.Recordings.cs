// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;

namespace Matrix.Sheets.Editing;

/// <summary>Recordings kept in the workbook, and buttons on the sheets that play them.</summary>
public sealed partial class Editor
{
    /// <summary>The colour of a button; white letters are easy to read on it.</summary>
    public static readonly Rgb ButtonColor = new(0x1F5C99);

    /// <summary>Keeps a recording in the workbook, in the place of the one with the same number. Its buttons take over a new name.</summary>
    /// <param name="recording">The recording.</param>
    /// <param name="sheet">The sheet in front.</param>
    public void KeepRecording(Recording recording, Sheet sheet)
    {
        recording = recording with { Name = NameFor(recording.Id, recording.Name) };
        if (Recording.FromText(recording.ToText(), recording.Id, recording.Name) is null)
        {
            // What could not be read back must not be written.
            throw new EditRefusedException("refused.recordingEmpty");
        }
        Keep("undo.recording", sheet, recording.Id, recording.Name, package => RecordingStore.Put(package, recording));
    }

    /// <summary>Keeps a macro in the workbook, right or wrong, in the place of the one with the same number.</summary>
    /// <param name="macro">The macro.</param>
    /// <param name="sheet">The sheet in front.</param>
    public void KeepMacro(Macro macro, Sheet sheet)
    {
        macro = macro with { Name = NameFor(macro.Id, macro.Name), Text = Macro.Clean(macro.Text) };
        if (!Macro.IsSound(macro.Language, macro.Text))
        {
            throw new EditRefusedException("refused.macroTooLong");
        }
        Keep("undo.keepMacro", sheet, macro.Id, macro.Name, package => RecordingStore.Put(package, macro));
    }

    /// <summary>A name nothing else has in this workbook: both are called by it.</summary>
    private string NameFor(string id, string name)
    {
        name = RecordingStore.NameOf(name);
        if (name.Length == 0)
        {
            throw new EditRefusedException("refused.recordingName");
        }
        if (Book.Recordings.Any(r => r.Id != id && string.Equals(r.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new EditRefusedException("refused.recordingTaken", name);
        }
        return Book.Recordings.Count < RecordingStore.Most || Book.Recordings.Any(r => r.Id == id) ? name : throw new EditRefusedException("refused.tooMany");
    }

    private void Keep(string step, Sheet sheet, string id, string name, Action<OoxmlPackage> put)
    {
        var old = Book.Recordings.FirstOrDefault(r => r.Id == id);
        Do(step, sheet, Area.Of(0, 0), () =>
        {
            HomePart(sheet);
            var package = Book.Package!.Clone();
            put(package);
            if (old is not null && old.Name != name)
            {
                EachButton(package, id, (_, content, _) =>
                {
                    // One with words of its own keeps them.
                    var texts = content.Descendants().Where(e => e.Name.LocalName == "t").ToList();
                    if (texts.Count == 1 && texts[0].Value == old.Name)
                    {
                        texts[0].Value = name;
                    }
                });
            }
            Book.SetPackage(package);
        });
    }

    /// <summary>Takes a recording out of the workbook, with its buttons.</summary>
    public void DeleteRecording(string id, Sheet sheet) => Do("undo.deleteRecording", sheet, Area.Of(0, 0), () =>
    {
        foreach (var s in Book.Sheets.Where(s => s is { IsWorksheet: true, IsProtected: false }))
        {
            while (Drawing.Of(s).FirstOrDefault(d => d.Button?.Id == id) is { } button)
            {
                DeleteDrawing(s, button);
            }
        }
        var package = Book.Package!.Clone();
        RecordingStore.Remove(package, id);
        Book.SetPackage(package);
    });

    /// <summary>Lays a button on a sheet. To other programs it is a shape with a text.</summary>
    /// <returns>Which one it is among the drawings of the sheet.</returns>
    public int AddButton(Sheet sheet, StoredRecording recording, DrawingPlace place)
    {
        CheckObjects(sheet);
        return AddDrawing("undo.addButton", sheet, place, (package, part, number) => ButtonXml(Drawing.ButtonName + recording.Id + ":" + number, number, recording.Name, place), prints: false);
    }

    private XElement ButtonXml(string name, int number, string text, DrawingPlace place)
    {
        XElement Fill(string color) => new(Dml + "solidFill", new XElement(Dml + "srgbClr", new XAttribute("val", color)));
        return new XElement(Xdr + "sp", new XAttribute("macro", ""), new XAttribute("textlink", ""),
            new XElement(Xdr + "nvSpPr", new XElement(Xdr + "cNvPr", new XAttribute("id", number), new XAttribute("name", name), new XAttribute("descr", (Hungarian ? "Gomb: " : "Button: ") + text)), new XElement(Xdr + "cNvSpPr")),
            new XElement(Xdr + "spPr",
                new XElement(Dml + "xfrm", new XElement(Dml + "off", new XAttribute("x", Emu(place.Corner.X)), new XAttribute("y", Emu(place.Corner.Y))), new XElement(Dml + "ext", new XAttribute("cx", Emu(place.Size.X)), new XAttribute("cy", Emu(place.Size.Y)))),
                new XElement(Dml + "prstGeom", new XAttribute("prst", "roundRect"), new XElement(Dml + "avLst")), Fill(ButtonColor.Hex), new XElement(Dml + "ln", new XElement(Dml + "noFill"))),
            new XElement(Xdr + "txBody", new XElement(Dml + "bodyPr", new XAttribute("vertOverflow", "clip"), new XAttribute("horzOverflow", "clip"), new XAttribute("wrap", "square"), new XAttribute("anchor", "ctr")), new XElement(Dml + "lstStyle"),
                new XElement(Dml + "p", new XElement(Dml + "pPr", new XAttribute("algn", "ctr")), new XElement(Dml + "r", new XElement(Dml + "rPr", new XAttribute("lang", Hungarian ? "hu-HU" : "en-US"), new XAttribute("sz", 1200), new XAttribute("b", 1), Fill("FFFFFF")), new XElement(Dml + "t", text)))));
    }

    /// <summary>Changes the buttons of a recording on every sheet.</summary>
    private void EachButton(OoxmlPackage package, string id, Action<Sheet, XElement, Drawing> change)
    {
        foreach (var sheet in Book.Sheets.Where(s => s is { IsWorksheet: true, IsProtected: false }))
        {
            var buttons = Drawing.Of(sheet).Where(d => d.Button?.Id == id).ToList();
            if (buttons.Count > 0 && DrawingPart(sheet, package) is { } part && package.Xml(part) is { } root)
            {
                var anchors = Drawing.Anchors(root).ToList();
                foreach (var b in buttons.Where(b => b.Index < anchors.Count))
                {
                    if (Drawing.Content(anchors[b.Index]) is { } content)
                    {
                        change(sheet, content, b);
                    }
                }
                package.Set(part, root);
            }
        }
    }
}
