// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Matrix.Common.Files;
using Matrix.Sheets.Files;
using Matrix.Sheets.Macros;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba.Forms;

namespace Matrix.Sheets.Vba;

public enum VbaModuleKind
{
    /// <summary>Macros that belong to nothing.</summary>
    Standard,

    /// <summary>Belongs to the workbook or to a sheet, and hears what happens there.</summary>
    Document,
    Class,

    /// <summary>A window made by the author of the workbook.</summary>
    Form,
}

public enum VbaProcedureKind { Sub, Function, Property }

/// <summary>What a "Property" does: gives its value, takes one, or takes a thing.</summary>
public enum VbaAccess { None, Get, Let, Set }

/// <summary>A procedure in a module: what is called a macro when it can be started by itself.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Kind">Which kind.</param>
/// <param name="IsPrivate">Only its own module can call it.</param>
/// <param name="NeedsValues">It cannot be started without being given something.</param>
/// <param name="Line">Where it begins in the text, from 0.</param>
/// <param name="Lines">How many lines it has.</param>
public sealed record VbaProcedure(string Name, VbaProcedureKind Kind, bool IsPrivate, bool NeedsValues, int Line, int Lines)
{
    /// <summary>For a property: which part of it.</summary>
    public VbaAccess Access { get; init; }

    /// <summary>What its author has written about it in Excel.</summary>
    public string? About { get; init; }

    /// <summary>The letter that starts it in Excel together with Ctrl; a capital one with Shift as well.</summary>
    public char? Shortcut { get; init; }
}

/// <summary>A module: one text with any number of procedures.</summary>
public sealed class VbaModule
{
    public required string Name { get; init; }

    public required VbaModuleKind Kind { get; init; }

    /// <summary>It is the one of the workbook itself, not of a sheet.</summary>
    public bool IsOfBook { get; init; }

    /// <summary>The text as the editor of Excel shows it, with "\n" at the end of the lines.</summary>
    public required string Text { get; init; }

    /// <summary>False when a part of it could not be read, or when the list of the project does not know of it.</summary>
    public required bool IsWhole { get; init; }

    public IReadOnlyList<VbaProcedure> Procedures { get; init; } = [];

    /// <summary>For a window: how it looks; null when that cannot be told.</summary>
    public VbaForm? Form { get; init; }

    /// <summary>For a class: its name stands for a thing of it that is there without having been made.</summary>
    public bool IsPredeclared { get; init; }

    /// <summary>For a class: the member that is meant when only the thing itself is named.</summary>
    public string? DefaultMember { get; init; }

    /// <summary>For a class: the member "For Each" asks.</summary>
    public string? EachMember { get; init; }

    /// <summary>There is something in it besides "Option Explicit" and comments.</summary>
    public required bool HasCode { get; init; }
}

/// <summary>
/// The macros of Excel in a workbook (the part "vbaProject.bin"): their texts are read and nothing else. The part itself is never
/// written, so it goes back into the file byte for byte. A damaged one gives as much as can be read of it, and there are limits
/// for everything, so the largest or most hostile file takes neither for ever nor all of the memory.
/// </summary>
public sealed partial class VbaProject
{
    public const int MaxModules = 2_000;

    /// <summary>Of one module. The editor of Excel allows 65,534 lines.</summary>
    public const int MaxModuleBytes = 6_000_000;

    /// <summary>Of all of them together.</summary>
    public const int MaxBytes = 10_000_000;

    /// <summary>Of the whole project; the texts of more are still shown, but not listed.</summary>
    public const int MaxProcedures = 20_000;

    /// <summary>What may be read from the part altogether: the entries of a hostile one can all lead to the same bytes.</summary>
    private const int MaxRead = 200_000_000;

    private static readonly ConditionalWeakTable<byte[], VbaProject> Known = [];

    private int _procedures;

    private VbaProject()
    {
    }

    /// <summary>One of which nothing can be told.</summary>
    internal static VbaProject Unreadable { get; } = new() { IsWhole = false };

    public string Name { get; private set; } = "";

    public IReadOnlyList<VbaModule> Modules { get; private set; } = [];

    /// <summary>Everything the file says is there has been read.</summary>
    public bool IsWhole { get; private set; } = true;

    /// <summary>Not even one module could be read.</summary>
    public bool IsUnreadable => Modules.Count == 0 && !IsWhole;

    /// <summary>Its author has locked it with a password against looking at it in Excel.</summary>
    public bool IsLocked { get; private set; }

    /// <summary>Workbooks and libraries that have macros or parts this project uses, as the file names them.</summary>
    public IReadOnlyList<string> OtherProjects { get; private set; } = [];

    /// <summary>Names in the translated form of the macros, which Excel may run instead of the texts, that stand nowhere in the texts.</summary>
    public IReadOnlyList<string> OnlyTranslated { get; private set; } = [];

    /// <summary>The macros of a workbook; null when it has none.</summary>
    public static VbaProject? Of(Workbook book) => PartOf(book) is { } bytes ? Known.GetValue(bytes, Read) : null;

    internal static byte[]? PartOf(Workbook book) => book.Package is { MainPart: { } main } p && p.RelOfKind(main, "vbaProject") is { } rel ? p.Bytes(rel.Target) : null;

    /// <summary>Reads the part. Never throws, whatever is in it.</summary>
    public static VbaProject Read(byte[] part)
    {
        var project = new VbaProject();
        try
        {
            project.Read(CompoundFile.Read(part));
        }
        catch (InvalidDataException)
        {
            project.IsWhole = false;
        }
        return project;
    }

    /// <summary>What the list of the project says about a module.</summary>
    private sealed class Listed
    {
        public string Name = "";
        public string Stream = "";
        public long Offset = -1;
        public bool IsStandard;
    }

    private void Read(CompoundFile file)
    {
        // Usually right at the top; in the files of other programs one storage deeper.
        var dir = file.Entries.FirstOrDefault(e => !e.IsStorage && e.Path.EndsWith("VBA/dir", StringComparison.OrdinalIgnoreCase));
        var storage = dir is not null ? dir.Path[..^3] : file.Entries.FirstOrDefault(e => e.IsStorage && string.Equals(e.Name, "VBA", StringComparison.OrdinalIgnoreCase))?.Path + "/";
        if (storage == "/")
        {
            IsWhole = false;
            return;
        }
        var top = storage[..^4];
        var left = MaxRead;
        byte[] Take(CompoundEntry entry, out bool isWhole)
        {
            var bytes = file.Bytes(entry, left, out isWhole);
            left -= bytes.Length;
            return bytes;
        }

        var listed = new List<Listed>();
        var encoding = EncodingOf(1252);
        if (dir is not null)
        {
            var list = VbaStreams.Unpack(Take(dir, out var isRead), MaxModuleBytes, out var isUnpacked);
            encoding = ReadList(list, listed, out var isEnded);
            IsWhole &= isRead && isUnpacked && isEnded;
        }
        else
        {
            IsWhole = false;
        }
        // Modules that are there without being in the list: it is damaged, or somebody hides them.
        var inside = file.Entries.Where(e => !e.IsStorage && e.Path.StartsWith(storage, StringComparison.OrdinalIgnoreCase) && !e.Path.AsSpan(storage.Length).Contains('/')).ToList();
        var names = listed.Select(m => m.Stream).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var e in inside.Where(e => !names.Contains(e.Name) && !IsService(e.Name)))
        {
            listed.Add(new Listed { Name = e.Name, Stream = e.Name, Offset = -2 });
        }

        var kinds = new Dictionary<string, VbaModuleKind>(StringComparer.OrdinalIgnoreCase);
        if (file.Find(top + "PROJECT") is { } settings)
        {
            ReadSettings(encoding.GetString(Take(settings, out _)), kinds);
        }

        var streams = inside.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var modules = new List<VbaModule>();
        var (translated, written) = (new HashSet<string>(), new HashSet<string>());
        var room = MaxBytes;
        foreach (var m in listed)
        {
            if (modules.Count == MaxModules || room <= 0 || left <= 0)
            {
                IsWhole = false;
                break;
            }
            if (!streams.TryGetValue(m.Stream, out var stream))
            {
                IsWhole = false;
                modules.Add(new VbaModule { Name = m.Name, Kind = kinds.GetValueOrDefault(m.Name), Text = "", IsWhole = false, HasCode = false });
                continue;
            }
            var bytes = Take(stream, out var isRead);
            var at = m.Offset >= 0 && m.Offset < bytes.Length && bytes[m.Offset] == 1 ? (int)m.Offset : VbaStreams.FindText(bytes);
            if (at < 0 && m.Offset == -2)
            {
                // Something else that lies there.
                continue;
            }
            var isUnpacked = false;
            var text = at < 0 ? [] : VbaStreams.Unpack(bytes.AsSpan(at), Math.Min(MaxModuleBytes, room), out isUnpacked);
            room -= text.Length;
            if (at > 0)
            {
                Find(bytes.AsSpan(0, at), translated);
            }
            var raw = Clean(encoding.GetString(text));
            written.UnionWith(Telling.Where(name => raw.Contains(name, StringComparison.OrdinalIgnoreCase)));
            var module = MakeModule(m, kinds, raw, isRead && isUnpacked && at == m.Offset, name =>
            {
                // The look of a window lies in a storage with its name. It is not needed for the texts: what is missing there does not make these less whole.
                if (left <= 0 || file.Find(top + m.Name + "/" + name) is not { IsStorage: false } entry)
                {
                    return null;
                }
                return Take(entry, out _);
            }, encoding);
            IsWhole &= module.IsWhole;
            modules.Add(module);
        }
        if (inside.Find(e => string.Equals(e.Name, "_VBA_PROJECT", StringComparison.OrdinalIgnoreCase)) is { } cache && left > 0)
        {
            Find(Take(cache, out _), translated);
        }
        Modules = modules;
        translated.ExceptWith(written);
        OnlyTranslated = [.. translated.Order(StringComparer.Ordinal)];
    }

    private static bool IsService(string name) => name.Equals("dir", StringComparison.OrdinalIgnoreCase) || name.Equals("_VBA_PROJECT", StringComparison.OrdinalIgnoreCase) || name.StartsWith("__SRP_", StringComparison.OrdinalIgnoreCase);

    internal static Encoding EncodingOf(int page)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            return Encoding.GetEncoding(page);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return Encoding.GetEncoding(1252);
        }
    }

    // ---- The list of modules (MS-OVBA 2.3.4.2) ----

    private Encoding ReadList(byte[] dir, List<Listed> modules, out bool isEnded)
    {
        var encoding = EncodingOf(1252);
        var others = new List<string>();
        Listed? now = null;
        string? library = null;
        isEnded = false;
        string Text(VbaStreams.Record r) => encoding.GetString(dir, r.At, Math.Min(r.Length, 1000)).TrimEnd('\0');
        string Wide(VbaStreams.Record r) => Encoding.Unicode.GetString(dir, r.At, Math.Min(r.Length, 2000) & ~1).TrimEnd('\0');
        foreach (var r in VbaStreams.Records(dir))
        {
            switch (r.Id)
            {
                case 0x0003 when r.Length >= 2:
                    encoding = EncodingOf(BinaryPrimitives.ReadUInt16LittleEndian(dir.AsSpan(r.At)));
                    break;
                case 0x0004:
                    Name = Clean(Text(r));
                    break;
                case 0x0016:
                    library = Clean(Text(r));
                    break;
                case 0x000E when others.Count < 100:
                    // The macros of another workbook, with the place it was at.
                    var place = r.Length > 4 ? encoding.GetString(dir, r.At + 4, (int)Math.Min(Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(r.At)), r.Length - 4), 500)) : "";
                    others.Add(Clean(place.StartsWith("*\\", StringComparison.Ordinal) && place.Length > 3 ? place[3..] : place.Length > 0 ? place : library ?? ""));
                    break;
                case 0x0019:
                    now = new Listed { Name = Clean(Text(r)) };
                    now.Stream = now.Name;
                    if (modules.Count < MaxModules)
                    {
                        modules.Add(now);
                    }
                    break;
                case 0x0047 when now is not null && r.Length > 0:
                    now.Name = Clean(Wide(r));
                    break;
                case 0x001A when now is not null:
                    now.Stream = Text(r);
                    break;
                case 0x0032 when now is not null && r.Length > 0:
                    now.Stream = Wide(r);
                    break;
                case 0x0031 when now is not null && r.Length >= 4:
                    now.Offset = BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(r.At));
                    break;
                case 0x0021 when now is not null:
                    now.IsStandard = true;
                    break;
                case 0x0010:
                    isEnded = true;
                    break;
            }
        }
        OtherProjects = others;
        return encoding;
    }

    /// <summary>The stream "PROJECT": lines like "Document=ThisWorkbook/&amp;H00000000".</summary>
    private void ReadSettings(string text, Dictionary<string, VbaModuleKind> kinds)
    {
        foreach (var line in text.Split('\n').Take(MaxModules * 4))
        {
            if (line.IndexOf('=') is not (> 0 and var at))
            {
                continue;
            }
            var value = line[(at + 1)..].Trim().Trim('"');
            VbaModuleKind? kind = line[..at].Trim().ToUpperInvariant() switch { "MODULE" => VbaModuleKind.Standard, "DOCUMENT" => VbaModuleKind.Document, "CLASS" => VbaModuleKind.Class, "BASECLASS" => VbaModuleKind.Form, _ => null };
            if (kind is { } k)
            {
                kinds[k == VbaModuleKind.Document ? value.Split('/')[0] : value] = k;
            }
            else if (line[..at].Trim().Equals("CMG", StringComparison.OrdinalIgnoreCase))
            {
                IsLocked = VbaStreams.IsLocked(value);
            }
        }
    }

    // ---- The texts ----

    private static string Clean(string text) => Macro.Clean(text);

    [GeneratedRegex("""^Attribute (?:(?<of>\w+)\.)?(?<what>VB_\w+(?:\.\w+)?) = (?<value>"(?:[^"]|"")*"|[-\w]+)(?:, *(?:"(?:[^"]|"")*"|[-\w]+))*\s*$""", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex Hidden();

    /// <summary>The text without the lines the editor of Excel keeps to itself; those say how a macro is started, and what a module belongs to.</summary>
    private VbaModule MakeModule(Listed m, Dictionary<string, VbaModuleKind> kinds, string raw, bool isWhole, Func<string, byte[]?> look, Encoding letters)
    {
        string? parent = null, standing = null, each = null;
        var isPredeclared = false;
        var about = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var keys = new Dictionary<string, char>(StringComparer.OrdinalIgnoreCase);
        var shown = new StringBuilder(raw.Length);
        for (var at = 0; at < raw.Length;)
        {
            var end = raw.IndexOf('\n', at);
            end = end < 0 ? raw.Length : end;
            // Anything that only looks like such a line is shown.
            if (end - at < 2000 && string.CompareOrdinal(raw, at, "Attribute ", 0, 10) == 0 && Hidden().Match(raw[at..end]) is { Success: true } line)
            {
                var (of, value) = (line.Groups["of"].Value, line.Groups["value"].Value.Trim('"').Replace("\"\"", "\"", StringComparison.Ordinal));
                switch (line.Groups["what"].Value)
                {
                    case "VB_Base":
                        parent = value;
                        break;
                    case "VB_PredeclaredId" when of.Length == 0:
                        isPredeclared = value.Equals("True", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "VB_UserMemId" or "VB_VarUserMemId" when of.Length > 0 && value is "0" or "-4":
                        (standing, each) = value == "0" ? (of, each) : (standing, of);
                        break;
                    case "VB_Description" when of.Length > 0 && value.Length > 0:
                        about[of] = value.Length > 300 ? value[..300] + "…" : value;
                        break;
                    case "VB_ProcData.VB_Invoke_Func" when value.Length > 0 && char.IsLetter(value[0]):
                        keys[of] = value[0];
                        break;
                }
            }
            else
            {
                shown.Append(raw, at, Math.Min(end + 1, raw.Length) - at);
            }
            at = end + 1;
        }
        var text = shown.ToString().TrimEnd('\n', ' ');
        // The two places that say it can contradict each other in a file that was tampered with: then it is the one that starts by itself.
        var byText = parent is null ? (VbaModuleKind?)null : parent.StartsWith("0{0002082", StringComparison.OrdinalIgnoreCase) || parent.StartsWith("0{0002081", StringComparison.OrdinalIgnoreCase) ? VbaModuleKind.Document
            : parent.StartsWith("0{FCFB3D2A", StringComparison.OrdinalIgnoreCase) ? VbaModuleKind.Class : VbaModuleKind.Form;
        var kind = byText == VbaModuleKind.Document ? VbaModuleKind.Document : kinds.TryGetValue(m.Name, out var said) ? said : byText ?? (m.IsStandard || m.Offset < 0 ? VbaModuleKind.Standard : VbaModuleKind.Class);
        var procedures = ProceduresOf(text, MaxProcedures - _procedures, out var hasCode);
        _procedures += procedures.Count;
        return new VbaModule
        {
            Name = m.Name, Kind = kind, Form = kind == VbaModuleKind.Form ? VbaFormReader.Read(m.Name, look, letters) : null, IsPredeclared = isPredeclared, DefaultMember = standing, EachMember = each, IsOfBook = parent?.StartsWith("0{00020819", StringComparison.Ordinal) == true, Text = text, IsWhole = isWhole, HasCode = hasCode,
            Procedures = [.. procedures.Select(p => p with { About = about.GetValueOrDefault(p.Name), Shortcut = keys.TryGetValue(p.Name, out var key) ? key : null })],
        };
    }

    /// <summary>What a statement begins, when it begins a procedure: the place of its name, its kind, and whether it is private.</summary>
    internal static (int Name, VbaProcedureKind Kind, bool IsPrivate, VbaAccess Access)? Begins(List<VbaToken> t)
    {
        var (i, isPrivate) = (0, false);
        while (i < t.Count && i < 3 && (t[i].Is("public") || t[i].Is("private") || t[i].Is("friend") || t[i].Is("static")))
        {
            isPrivate |= t[i].Is("private");
            i++;
        }
        if (i >= t.Count)
        {
            return null;
        }
        VbaProcedureKind? kind = t[i].Is("sub") ? VbaProcedureKind.Sub : t[i].Is("function") ? VbaProcedureKind.Function
            : t[i].Is("property") && i + 1 < t.Count && (t[i + 1].Is("get") || t[i + 1].Is("let") || t[i + 1].Is("set")) ? VbaProcedureKind.Property : null;
        var access = kind != VbaProcedureKind.Property ? VbaAccess.None : t[i + 1].Is("get") ? VbaAccess.Get : t[i + 1].Is("let") ? VbaAccess.Let : VbaAccess.Set;
        i += kind == VbaProcedureKind.Property ? 2 : 1;
        return kind is { } k && i < t.Count && t[i].Kind is VbaTokenKind.Word or VbaTokenKind.Bracket ? (i, k, isPrivate, access) : null;
    }

    private static List<VbaProcedure> ProceduresOf(string text, int most, out bool hasCode)
    {
        var all = new List<VbaProcedure>();
        var lexer = new VbaLexer(text);
        VbaProcedure? now = null;
        var last = 0;
        hasCode = false;
        void End(int line)
        {
            if (now is not null && all.Count < most)
            {
                all.Add(now with { Lines = line - now.Line + 1 });
            }
            now = null;
        }
        while (lexer.Next())
        {
            var t = lexer.Tokens;
            hasCode |= !t[0].Is("option");
            if (Begins(t) is { } begins)
            {
                End(last);
                now = new VbaProcedure(t[begins.Name].Text, begins.Kind, begins.IsPrivate, begins.Name + 2 < t.Count && t[begins.Name + 1].IsSign('(') && !t[begins.Name + 2].IsSign(')') && !t[begins.Name + 2].Is("optional") && !t[begins.Name + 2].Is("paramarray"), t[0].Line, 1) { Access = begins.Access };
            }
            else if (now is not null && t.Count == 2 && t[0].Is("end") && (t[1].Is("sub") || t[1].Is("function") || t[1].Is("property")))
            {
                End(t[0].Line);
            }
            last = t[^1].Line;
        }
        End(last);
        return all;
    }

    // ---- The translated form ----

    /// <summary>
    /// Excel keeps the macros translated as well, and the same version of Excel runs those without looking at the texts. A file can
    /// be made so that the two say different things. The translation is not understood here, but the names in it are plain.
    /// </summary>
    private static readonly string[] Telling = ["Shell", "ShellExecute", "ShellExecuteA", "ExecuteExcel4Macro", "URLDownloadToFile", "URLDownloadToFileA", "VirtualAlloc", "CreateThread", "RtlMoveMemory", "WScript.Shell", "powershell", "CreateObject", "GetObject", "CallByName"];

    private static void Find(ReadOnlySpan<byte> bytes, HashSet<string> found)
    {
        static bool IsLetter(byte b) => char.IsAsciiLetterOrDigit((char)b) || b == '_';
        Span<byte> word = stackalloc byte[32];
        foreach (var name in Telling)
        {
            if (found.Contains(name))
            {
                continue;
            }
            // Both ways of writing are looked for; names are written as in the lists of Excel, or all small.
            for (var turn = 0; turn < 2; turn++)
            {
                var length = Encoding.ASCII.GetBytes(turn == 0 ? name : name.ToLowerInvariant(), word);
                for (var from = 0; from < bytes.Length;)
                {
                    var at = bytes[from..].IndexOf(word[..length]);
                    if (at < 0)
                    {
                        break;
                    }
                    at += from;
                    if ((at == 0 || !IsLetter(bytes[at - 1])) && (at + length >= bytes.Length || !IsLetter(bytes[at + length])))
                    {
                        found.Add(name);
                        break;
                    }
                    from = at + 1;
                }
            }
        }
    }
}
