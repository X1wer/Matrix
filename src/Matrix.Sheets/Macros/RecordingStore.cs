// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Xml.Linq;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;

namespace Matrix.Sheets.Macros;

/// <summary>A recording or a macro as it stands in the file; one this program does not understand has only its name.</summary>
/// <param name="Id">Buttons name it by this.</param>
/// <param name="Name">What the user calls it.</param>
/// <param name="Recording">Null when it cannot be read: it stays in the file as it is, but is never played.</param>
public sealed record StoredRecording(string Id, string Name, Recording? Recording)
{
    /// <summary>When it is a macro somebody has written.</summary>
    public Macro? Macro { get; init; }

    /// <summary>What it is known by once the user has agreed to it; null when it cannot be read.</summary>
    public string? Digest => Recording?.Digest ?? Macro?.Digest;
}

/// <summary>
/// The recordings and macros of a workbook in a part of the file made for the data of other programs ("custom XML"): Excel keeps
/// such parts and does nothing with them. What they say is only understood here.
/// </summary>
internal static class RecordingStore
{
    /// <summary>More of them can only be meant badly.</summary>
    public const int Most = 500;

    internal static readonly XNamespace Ns = "urn:matrix-spreadsheet:recordings:1";
    private static readonly XName Root = Ns + "recordings";

    /// <param name="package">The file.</param>
    /// <param name="part">The part they are in; null when there is none.</param>
    public static IReadOnlyList<StoredRecording> Read(OoxmlPackage package, out string? part)
    {
        part = null;
        if (OwnPart.Find(package, Root) is not { } found)
        {
            return [];
        }
        part = found.Part;
        var all = new List<StoredRecording>();
        foreach (var e in found.Root.Elements().Where(IsOne).Take(Most))
        {
            var id = (string?)e.Attribute("id") ?? "";
            var name = NameOf((string?)e.Attribute("name") ?? "");
            if (IsId(id) && !all.Exists(r => r.Id == id))
            {
                all.Add(e.Name.LocalName == "macro" ? new StoredRecording(id, name, null) { Macro = MacroOf(e, id, name) } : new StoredRecording(id, name, Recording.FromText(e.Value, id, name)));
            }
        }
        return all;
    }

    private static bool IsOne(XElement e) => e.Name == Ns + "recording" || e.Name == Ns + "macro";

    private static Macro? MacroOf(XElement e, string id, string name) => (string?)e.Attribute("language") is { } language && Macro.IsSound(language, e.Value) ? new Macro(id, name, language, e.Value) : null;

    /// <summary>A name in one line and not too long, wherever it comes from.</summary>
    public static string NameOf(string name)
    {
        name = string.Join(' ', name.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        name = string.Concat(name.Where(c => !char.IsControl(c) && !char.IsSurrogate(c) && c is not ((>= (char)0x202A and <= (char)0x202E) or (>= (char)0x2066 and <= (char)0x2069))));
        return name.Length > Recording.MaxName ? name[..Recording.MaxName].Trim() : name;
    }

    public static bool IsId(string id) => id.Length is > 0 and <= 64 && id.All(char.IsAsciiLetterOrDigit);

    /// <summary>Puts a recording in, in the place of the one with the same number.</summary>
    public static void Put(OoxmlPackage package, Recording recording) => Put(package, new XElement(Ns + "recording", new XAttribute("id", recording.Id), new XAttribute("name", recording.Name), recording.ToText()));

    /// <summary>The same for a macro.</summary>
    public static void Put(OoxmlPackage package, Macro macro) =>
        Put(package, new XElement(Ns + "macro", new XAttribute("id", macro.Id), new XAttribute("name", macro.Name), new XAttribute("language", macro.Language), new XAttribute(XNamespace.Xml + "space", "preserve"), macro.Text));

    private static void Put(OoxmlPackage package, XElement e)
    {
        var found = OwnPart.Find(package, Root);
        var (part, root) = (found?.Part, found?.Root ?? new XElement(Root));
        if (root.Elements().Where(IsOne).FirstOrDefault(x => (string?)x.Attribute("id") == (string?)e.Attribute("id")) is { } old)
        {
            old.ReplaceWith(e);
        }
        else
        {
            root.Add(e);
        }
        OwnPart.Put(package, part, root);
    }

    /// <summary>Takes a recording out; with the last one the part goes as well.</summary>
    public static void Remove(OoxmlPackage package, string id)
    {
        if (OwnPart.Find(package, Root) is not { } found)
        {
            return;
        }
        found.Root.Elements().Where(x => IsOne(x) && (string?)x.Attribute("id") == id).Remove();
        OwnPart.Put(package, found.Part, found.Root);
    }
}
