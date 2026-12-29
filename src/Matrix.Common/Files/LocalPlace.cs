// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Matrix.Common.Files;

/// <summary>Why a file that is only named by another file is not read. The window has a sentence for each.</summary>
public enum PlaceProblem
{
    None,

    /// <summary>The address says it beginning at the folder of the document, and that has none yet; or it says nothing.</summary>
    Nowhere,

    /// <summary>On the internet, or something else that is no file.</summary>
    Web,

    /// <summary>On another computer: a network address, or a letter or a link that leads to one.</summary>
    Network,

    /// <summary>A letter nobody can be sure of that it is a disk of this computer.</summary>
    Drive,

    /// <summary>A name that hides something, a device, or a link of an unknown kind.</summary>
    Odd,

    /// <summary>The file is not on this computer as long as nobody fetches it: OneDrive only shows its name.</summary>
    OnlyInCloud,

    Missing,

    NoAccess,
}

/// <summary>Where an address leads.</summary>
/// <param name="Address">As a person reads it.</param>
/// <param name="Path">The file on this computer; null when it is none.</param>
/// <param name="Problem">Why it is not read.</param>
public sealed record LocalPlace(string Address, string? Path, PlaceProblem Problem)
{
    /// <summary>Links on the way lead somewhere else: this is the file that would be read. The same as <see cref="Path"/> when there are none.</summary>
    public string? Real { get; init; }

    public bool CanRead => Problem == PlaceProblem.None && Real is not null;
}

/// <summary>What stands at a place of a disk.</summary>
/// <param name="IsFolder">A folder.</param>
/// <param name="IsAway">Windows would have to fetch it from somewhere before it could be read.</param>
/// <param name="Tag">The kind of link or stand-in it is, by the number Windows has for it; 0 for an ordinary file.</param>
/// <param name="Target">Where a link leads, as it is written in it.</param>
/// <param name="IsRelative">That begins at the folder the link is in.</param>
public sealed record DiskEntry(bool IsFolder, bool IsAway = false, uint Tag = 0, string? Target = null, bool IsRelative = false);

/// <summary>The few questions about disks that are asked before a file is opened. Neither of them follows a link or reaches another computer.</summary>
public interface IDisk
{
    /// <summary>What Windows has a letter for ("\Device\HarddiskVolume3"), out of its own table: the drive itself is not asked. Null when there is no such letter.</summary>
    string? DeviceOf(char letter);

    /// <summary>What stands at a path; a link itself, and not what it leads to. Null when there is nothing.</summary>
    /// <exception cref="UnauthorizedAccessException">One is not allowed to look.</exception>
    DiskEntry? Look(string path);
}

/// <summary>
/// Finds out where an address written in a file leads, before anything is opened. A file somebody has sent can name any place, and even asking whether something is there tells another computer
/// who is asking: so what is not certainly on a disk of this one is not touched at all. The address is judged as a text first; then the way is gone folder by folder, and every link on it is
/// read, not followed.
/// </summary>
public static class LocalPlaces
{
    private const int MostLetters = 2000, MostLinks = 16;

    private const uint Junction = 0xA0000003, SymbolicLink = 0xA000000C, IsLinkBit = 0x20000000;

    /// <param name="address">As it stands in the file.</param>
    /// <param name="folder">The folder of the file it stands in; null when that has none.</param>
    /// <param name="disk">The disks.</param>
    public static LocalPlace Find(string address, string? folder, IDisk disk)
    {
        var shown = Unescaped(address).Trim();
        LocalPlace Not(PlaceProblem why, string? path = null) => new(shown, path, why);
        if (shown.Length is 0 or > MostLetters)
        {
            return Not(PlaceProblem.Nowhere);
        }
        if (IsHiding(shown))
        {
            return Not(PlaceProblem.Odd);
        }
        var (text, why) = OfFile(shown);
        if (text is null)
        {
            return Not(why);
        }
        if (text.StartsWith('\\') || !IsWithDrive(text))
        {
            // It begins at the folder of the document, or at the root of its disk.
            if (folder is null)
            {
                return Not(PlaceProblem.Nowhere);
            }
            var home = folder.Replace('/', '\\');
            if (home.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return Not(PlaceProblem.Network);
            }
            if (!IsWithDrive(home))
            {
                return Not(PlaceProblem.Nowhere);
            }
            text = text.StartsWith('\\') ? home[..2] + text : home.TrimEnd('\\') + "\\" + text;
        }
        if (Parts(text) is not { } parts)
        {
            return Not(PlaceProblem.Odd);
        }
        var path = text[..2].ToUpperInvariant() + "\\" + string.Join('\\', parts);
        try
        {
            var (real, problem) = Walk(path, disk);
            return new LocalPlace(shown, path, problem) { Real = problem == PlaceProblem.None ? real : null };
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return Not(PlaceProblem.NoAccess, path);
        }
    }

    /// <summary>A path as a file says it; the signs that mean something else in an address are written by their numbers.</summary>
    public static string AddressOf(string path) => "file:///" + Escaped(path);

    private static string Escaped(string path) => path.Replace("%", "%25", StringComparison.Ordinal).Replace(" ", "%20", StringComparison.Ordinal).Replace("#", "%23", StringComparison.Ordinal);

    /// <summary>
    /// An address that begins at the folder of the document, for a document that is going to lie in another folder: it has to lead to the same file as before. Null when it stays as it is.
    /// Only the texts are looked at.
    /// </summary>
    /// <param name="address">As the document says it.</param>
    /// <param name="from">The folder it has been said for.</param>
    /// <param name="to">The new one.</param>
    public static string? Moved(string address, string from, string to)
    {
        var (home, goal) = (from.Replace('/', '\\').TrimEnd('\\'), to.Replace('/', '\\').TrimEnd('\\'));
        if (string.Equals(home, goal, StringComparison.OrdinalIgnoreCase) || OfFile(Unescaped(address).Trim()).Path is not { Length: > 0 } text || IsWithDrive(text))
        {
            return null;
        }
        // The part no ".." leads out of: the drive, or the computer and what it shares.
        var isShared = home.StartsWith(@"\\", StringComparison.Ordinal);
        List<string> parts = [.. home.Split('\\').Skip(isShared ? 4 : 1)];
        var root = isShared ? string.Join('\\', home.Split('\\').Take(4)) : home.Split('\\')[0];
        if (!isShared && !IsWithDrive(root + "\\"))
        {
            return null;
        }
        if (text.StartsWith('\\'))
        {
            parts.Clear();
        }
        foreach (var part in text.Split('\\'))
        {
            if (part == "..")
            {
                parts.RemoveRange(Math.Max(0, parts.Count - 1), Math.Min(1, parts.Count));
            }
            else if (part is not ("" or "."))
            {
                parts.Add(part);
            }
        }
        if (parts.Count == 0)
        {
            return null;
        }
        var folder = string.Join('\\', [root, .. parts.SkipLast(1)]);
        return string.Equals(folder, goal, StringComparison.OrdinalIgnoreCase) ? Escaped(parts[^1]) : AddressOf(folder + "\\" + parts[^1]);
    }

    /// <summary>What stands for another letter ("%20") as that letter; only once, so that nothing can be hidden behind another one.</summary>
    private static string Unescaped(string s) => s.Contains('%') ? Uri.UnescapeDataString(s) : s;

    /// <summary>What nobody sees, or what makes the rest read the other way round.</summary>
    private static bool IsHiding(string s) => s.EnumerateRunes().Any(r => Rune.IsControl(r) || r == Rune.ReplacementChar || Rune.GetUnicodeCategory(r) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned || r.Value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0 or >= 0xFE00 and <= 0xFE0E or >= 0xE0100 and <= 0xE01EF);

    private static bool IsWithDrive(string s) => s.Length >= 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && s[2] == '\\';

    /// <summary>The path in an address, with its strokes the way of Windows; or why it is none.</summary>
    private static (string? Path, PlaceProblem Why) OfFile(string s)
    {
        var colon = s.IndexOf(':');
        if (colon > 1 && s[..colon].All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '.' or '-'))
        {
            if (!s.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                return (null, PlaceProblem.Web);
            }
            var rest = s[5..].Replace('/', '\\');
            // file:///C:/… has no computer between the second and the third stroke.
            rest = rest.StartsWith(@"\\\", StringComparison.Ordinal) ? rest[3..] : rest;
            return IsWithDrive(rest) ? (rest, PlaceProblem.None) : (null, PlaceProblem.Network);
        }
        s = s.Replace('/', '\\');
        return s.StartsWith(@"\\", StringComparison.Ordinal) ? (null, PlaceProblem.Network) : colon >= 0 && !IsWithDrive(s) ? (null, PlaceProblem.Odd) : (s, PlaceProblem.None);
    }

    /// <summary>The folders and the file of a path with a drive, "." and ".." taken out; null when one of the names cannot be a plain one.</summary>
    private static List<string>? Parts(string path)
    {
        var parts = new List<string>();
        foreach (var part in path[3..].Split('\\'))
        {
            if (part == "..")
            {
                parts.RemoveRange(Math.Max(0, parts.Count - 1), Math.Min(1, parts.Count));
            }
            else if (part is not ("" or "."))
            {
                if (!IsPlain(part))
                {
                    return null;
                }
                parts.Add(part);
            }
        }
        return parts.Count == 0 ? null : parts;
    }

    /// <summary>Windows would read it as it is written: no second stream of a file, no device, nothing it leaves out at the end.</summary>
    private static bool IsPlain(string name)
    {
        if (name.Any(c => c is '<' or '>' or ':' or '"' or '|' or '?' or '*') || IsHiding(name) || name[^1] is '.' or ' ')
        {
            return false;
        }
        var first = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        return first is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" or "CLOCK$") && !(first.Length == 4 && (first.StartsWith("COM", StringComparison.Ordinal) || first.StartsWith("LPT", StringComparison.Ordinal)) && (char.IsAsciiDigit(first[3]) || first[3] is '¹' or '²' or '³'));
    }

    /// <summary>Goes the way folder by folder.</summary>
    private static (string? Real, PlaceProblem Why) Walk(string path, IDisk disk)
    {
        for (var links = 0; links <= MostLinks; links++)
        {
            if (Parts(path) is not { } parts)
            {
                return (null, PlaceProblem.Odd);
            }
            var (root, why) = RootOf(path[0], disk);
            if (root is null)
            {
                return (null, why);
            }
            if (root.Length > 0)
            {
                // A letter that stands for a folder of another disk.
                path = root.TrimEnd('\\') + "\\" + string.Join('\\', parts);
                continue;
            }
            var (at, next) = (path[..2], (string?)null);
            for (var i = 0; i < parts.Count; i++)
            {
                var parent = at;
                at += "\\" + parts[i];
                if (disk.Look(at) is not { } entry)
                {
                    return (null, PlaceProblem.Missing);
                }
                if (entry.IsAway)
                {
                    return (null, PlaceProblem.OnlyInCloud);
                }
                if (entry.Tag is Junction or SymbolicLink)
                {
                    var rest = string.Concat(parts.Skip(i + 1).Select(p => "\\" + p));
                    var target = (entry.Target ?? "").Replace('/', '\\');
                    if (entry.IsRelative && target.Length > 0 && !target.StartsWith(@"\\", StringComparison.Ordinal))
                    {
                        next = (target.StartsWith('\\') ? path[..2] : parent + "\\") + target + rest;
                        break;
                    }
                    if (IsWholeDisk(target))
                    {
                        // Another disk of this computer that has a folder instead of a letter.
                        continue;
                    }
                    var plain = target.StartsWith(@"\??\", StringComparison.Ordinal) || target.StartsWith(@"\\?\", StringComparison.Ordinal) ? target[4..] : target;
                    if (!IsWithDrive(plain))
                    {
                        return (null, plain.StartsWith(@"\\", StringComparison.Ordinal) || plain.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase) ? PlaceProblem.Network : PlaceProblem.Odd);
                    }
                    next = plain.TrimEnd('\\') + rest;
                    break;
                }
                if ((entry.Tag & IsLinkBit) != 0)
                {
                    return (null, PlaceProblem.Odd);
                }
                if (entry.IsFolder != i < parts.Count - 1)
                {
                    return (null, PlaceProblem.Missing);
                }
            }
            if (next is null)
            {
                return (at, PlaceProblem.None);
            }
            path = next;
        }
        return (null, PlaceProblem.Odd);
    }

    /// <summary>A disk by its number, and no folder on it: what lies on the way there would not be seen.</summary>
    private static bool IsWholeDisk(string target) => target.TrimEnd('\\') is { Length: 48 } disk && disk.StartsWith(@"\??\Volume{", StringComparison.OrdinalIgnoreCase) && disk[^1] == '}' && Guid.TryParseExact(disk[11..^1], "D", out _);

    /// <summary>What a letter stands for: "" for a disk of this computer, a path when it is only another word for that, null when it is something else.</summary>
    private static (string? Root, PlaceProblem Why) RootOf(char letter, IDisk disk)
    {
        if (disk.DeviceOf(char.ToUpperInvariant(letter)) is not { } device)
        {
            return (null, PlaceProblem.Missing);
        }
        if (device.StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase) || device.StartsWith(@"\Device\CdRom", StringComparison.OrdinalIgnoreCase))
        {
            return ("", PlaceProblem.None);
        }
        if (device.StartsWith(@"\??\", StringComparison.Ordinal) && IsWithDrive(device[4..] + "\\"))
        {
            return (device[4..], PlaceProblem.None);
        }
        // The names Windows and others have for what is on another computer; whatever else it is, nobody can be sure.
        string[] network = [@"\??\UNC\", @"\Device\Mup", @"\Device\LanmanRedirector", @"\Device\WebDavRedirector", @"\Device\NetWareRedirector", "Redirector", "MiniRdr"];
        return (null, network.Any(n => device.Contains(n, StringComparison.OrdinalIgnoreCase)) ? PlaceProblem.Network : PlaceProblem.Drive);
    }
}
