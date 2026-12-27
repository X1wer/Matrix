// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using Matrix.Common.Files;

namespace Matrix.Sheets.Files.Foreign;

/// <summary>A file inside of a web archive.</summary>
internal sealed record MimePart(string Location, string Type, string? Charset, byte[] Bytes);

/// <summary>Takes a web archive apart (.mht; a letter as mail programs send it, with files in it).</summary>
internal static class Mime
{
    private const int MostParts = 5000;

    /// <summary>It begins with the lines of a letter that has parts.</summary>
    public static bool IsOne(byte[] file)
    {
        var head = Encoding.Latin1.GetString(file, 0, Math.Min(file.Length, 4000)).TrimStart('\r', '\n', ' ', (char)0xEF, (char)0xBB, (char)0xBF);
        return (head.StartsWith("MIME-Version:", StringComparison.OrdinalIgnoreCase) || head.StartsWith("From:", StringComparison.OrdinalIgnoreCase) || head.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase) || head.StartsWith("X-", StringComparison.OrdinalIgnoreCase))
            && head.Contains("Content-Type:", StringComparison.OrdinalIgnoreCase) && head.Contains("multipart/", StringComparison.OrdinalIgnoreCase);
    }

    public static List<MimePart> Read(byte[] file)
    {
        var all = new List<MimePart>();
        // One byte is one letter here; what a part means by them is said in it.
        Take(Encoding.Latin1.GetString(file), all, 0);
        return all;
    }

    private static void Take(string text, List<MimePart> all, int depth)
    {
        var (head, body) = Head(text);
        var type = head.GetValueOrDefault("content-type", "");
        if (type.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase))
        {
            if (depth > 10 || Parameter(type, "boundary") is not { Length: > 0 } boundary)
            {
                return;
            }
            // Each part stands between two lines with the mark, and the last line has two dashes more.
            var mark = "--" + boundary;
            var from = -1;
            for (var at = NextMark(text, body, mark); at >= 0; at = NextMark(text, at + mark.Length, mark))
            {
                if (from >= 0)
                {
                    if (all.Count >= MostParts)
                    {
                        throw new FileOpenException(OpenProblem.TooLarge, "too many parts");
                    }
                    var end = at;
                    end -= end > from && text[end - 1] == '\n' ? 1 : 0;
                    end -= end > from && text[end - 1] == '\r' ? 1 : 0;
                    Take(text[from..Math.Max(from, end)], all, depth + 1);
                }
                if (string.CompareOrdinal(text, at + mark.Length, "--", 0, 2) == 0)
                {
                    return;
                }
                var line = text.IndexOf('\n', at);
                from = line < 0 ? text.Length : line + 1;
            }
            if (from >= 0 && from < text.Length && all.Count < MostParts)
            {
                // Cut off: the last part has no end.
                Take(text[from..], all, depth + 1);
            }
            return;
        }
        var content = text[body..];
        var bytes = head.GetValueOrDefault("content-transfer-encoding", "").Trim().ToLowerInvariant() switch { "base64" => Base64(content), "quoted-printable" => Quoted(content), _ => Encoding.Latin1.GetBytes(content) };
        all.Add(new MimePart(head.GetValueOrDefault("content-location", ""), type.Split(';')[0].Trim().ToLowerInvariant(), Parameter(type, "charset"), bytes));
    }

    /// <summary>The next line that begins with the mark.</summary>
    private static int NextMark(string text, int from, string mark)
    {
        for (var at = from; at < text.Length;)
        {
            at = text.IndexOf(mark, at, StringComparison.Ordinal);
            if (at < 0)
            {
                return -1;
            }
            if (at == 0 || text[at - 1] == '\n')
            {
                return at;
            }
            at += mark.Length;
        }
        return -1;
    }

    /// <summary>The lines in front of the first empty one; a line that begins with a blank goes on with the one before.</summary>
    private static (Dictionary<string, string> Head, int Body) Head(string text)
    {
        var head = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? name = null;
        var at = 0;
        // Some begin with blank lines.
        while (at < text.Length && text[at] is '\r' or '\n')
        {
            at++;
        }
        for (var lines = 0; at < text.Length && lines < 1000; lines++)
        {
            var end = text.IndexOf('\n', at);
            end = end < 0 ? text.Length : end;
            var line = text[at..Math.Min(end, at + 4000)].TrimEnd('\r');
            at = Math.Min(text.Length, end + 1);
            if (line.Length == 0)
            {
                return (head, at);
            }
            if (line[0] is ' ' or '\t' && name is not null)
            {
                head[name] += " " + line.Trim();
            }
            else if (line.IndexOf(':') is > 0 and var colon)
            {
                name = line[..colon].Trim();
                head[name] = line[(colon + 1)..].Trim();
            }
        }
        return (head, at);
    }

    private static string? Parameter(string value, string name)
    {
        foreach (var one in value.Split(';').Skip(1))
        {
            var equals = one.IndexOf('=');
            if (equals > 0 && one[..equals].Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return one[(equals + 1)..].Trim().Trim('"');
            }
        }
        return null;
    }

    private static byte[] Base64(string text)
    {
        var plain = string.Concat(text.Where(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/'));
        plain = plain[..(plain.Length / 4 * 4 + (plain.Length % 4 == 1 ? 0 : plain.Length % 4))];
        return Convert.FromBase64String(plain.PadRight((plain.Length + 3) / 4 * 4, '='));
    }

    /// <summary>"=E1" is a byte, and "=" at the end of a line means that it goes on.</summary>
    private static byte[] Quoted(string text)
    {
        using var ms = new MemoryStream(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c != '=')
            {
                ms.WriteByte((byte)c);
                continue;
            }
            if (i + 2 < text.Length && char.IsAsciiHexDigit(text[i + 1]) && char.IsAsciiHexDigit(text[i + 2]))
            {
                ms.WriteByte((byte)((Convert.ToInt32(text[i + 1].ToString(), 16) << 4) | Convert.ToInt32(text[i + 2].ToString(), 16)));
                i += 2;
                continue;
            }
            var end = i + 1;
            while (end < text.Length && text[end] is ' ' or '\t' or '\r')
            {
                end++;
            }
            if (end >= text.Length || text[end] == '\n')
            {
                i = end;
                continue;
            }
            ms.WriteByte((byte)c);
        }
        return ms.ToArray();
    }
}
