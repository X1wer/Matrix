// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Text;

namespace Matrix.Common.Files;

/// <summary>
/// The form in which HTML goes over the Windows clipboard: UTF-8 with a header that tells, in bytes, where the page and
/// the copied part of it begin and end.
/// </summary>
public static class ClipboardHtml
{
    private const string Start = "<!--StartFragment-->";
    private const string End = "<!--EndFragment-->";

    /// <param name="fragment">What was copied, e.g. a table.</param>
    /// <param name="htmlAttributes">For the "html" element (names of namespaces).</param>
    public static byte[] Write(string fragment, string htmlAttributes = "")
    {
        static string Header(int html, int htmlEnd, int part, int partEnd) =>
            string.Create(CultureInfo.InvariantCulture, $"Version:1.0\r\nStartHTML:{html:D10}\r\nEndHTML:{htmlEnd:D10}\r\nStartFragment:{part:D10}\r\nEndFragment:{partEnd:D10}\r\n");
        var before = "<html" + (htmlAttributes.Length > 0 ? " " + htmlAttributes : "") + "><head><meta charset=\"utf-8\"></head><body>" + Start;
        var after = End + "</body></html>";
        static int Length(string s) => Encoding.UTF8.GetByteCount(s);
        var start = Header(0, 0, 0, 0).Length;
        var part = start + Length(before);
        var partEnd = part + Length(fragment);
        return Encoding.UTF8.GetBytes(Header(start, partEnd + Length(after), part, partEnd) + before + fragment + after + "\0");
    }

    /// <summary>The page from the clipboard's bytes; null when there is none.</summary>
    public static string? Read(byte[] data)
    {
        var length = Array.IndexOf(data, (byte)0) is >= 0 and var zero ? zero : data.Length;
        var head = Encoding.ASCII.GetString(data, 0, Math.Min(length, 1000));
        int? At(string name)
        {
            var i = head.IndexOf(name + ":", StringComparison.OrdinalIgnoreCase);
            if (i < 0)
            {
                return null;
            }
            var from = i + name.Length + 1;
            var to = from;
            while (to < head.Length && char.IsAsciiDigit(head[to]))
            {
                to++;
            }
            return int.TryParse(head.AsSpan(from, to - from), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= length ? n : null;
        }
        // The whole page is wanted: the formats may be described at its beginning, outside the copied part.
        var start = At("StartHTML") is > 0 and var html ? html : At("StartFragment") is > 0 and var fragment ? fragment : head.IndexOf('<');
        if (start < 0 || start >= length)
        {
            return null;
        }
        return Encoding.UTF8.GetString(data, start, length - start);
    }
}
