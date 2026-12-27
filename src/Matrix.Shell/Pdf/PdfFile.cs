// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Matrix.Shell.Pdf;

/// <summary>
/// The objects a PDF file is made of, written one after the other: a long document never has to lie in memory. What an object says is
/// given as text in the language of the format (ISO 32000).
/// </summary>
internal sealed class PdfFile
{
    private readonly Stream _to;
    private readonly List<long> _places = [0];
    private long _length;

    public PdfFile(Stream to)
    {
        _to = to;
        Raw("%PDF-1.7\n");
        // Four bytes above 127 tell other programs that this is not a text.
        Raw([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);
    }

    /// <summary>A number for an object that others speak of before it is written.</summary>
    public int Reserve()
    {
        _places.Add(-1);
        return _places.Count - 1;
    }

    public int Add(string body)
    {
        var id = Reserve();
        Write(id, body);
        return id;
    }

    public void Write(int id, string body)
    {
        Begin(id);
        Raw(body);
        Raw("\nendobj\n");
    }

    /// <summary>An object with data. "says" is what stands in its dictionary besides the length.</summary>
    /// <param name="id">Its number.</param>
    /// <param name="says">The entries of its dictionary.</param>
    /// <param name="data">The data.</param>
    /// <param name="pack">False when it is packed already.</param>
    public void WriteData(int id, string says, ReadOnlySpan<byte> data, bool pack = true)
    {
        byte[]? packed = null;
        if (pack)
        {
            using var into = new MemoryStream();
            using (var z = new ZLibStream(into, CompressionLevel.Optimal, leaveOpen: true))
            {
                z.Write(data);
            }
            packed = into.ToArray();
        }
        Begin(id);
        Raw($"<< {says}{(pack ? " /Filter /FlateDecode" : "")} /Length {(packed?.Length ?? data.Length).ToString(CultureInfo.InvariantCulture)} >>\nstream\n");
        Raw(packed ?? data);
        Raw("\nendstream\nendobj\n");
    }

    public int AddData(string says, ReadOnlySpan<byte> data, bool pack = true)
    {
        var id = Reserve();
        WriteData(id, says, data, pack);
        return id;
    }

    /// <summary>The list of all objects, by which the file is read.</summary>
    public void End(int root, int info)
    {
        var start = _length;
        var list = new StringBuilder($"xref\n0 {_places.Count}\n0000000000 65535 f \n");
        foreach (var at in _places.Skip(1))
        {
            // One that was reserved and never needed is free.
            list.Append(at < 0 ? "0000000000 00000 f \n" : at.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
        }
        Raw(list.ToString());
        var id = Convert.ToHexString(Guid.NewGuid().ToByteArray());
        Raw($"trailer\n<< /Size {_places.Count} /Root {root} 0 R /Info {info} 0 R /ID [<{id}> <{id}>] >>\nstartxref\n{start.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n");
    }

    private void Begin(int id)
    {
        _places[id] = _length;
        Raw($"{id.ToString(CultureInfo.InvariantCulture)} 0 obj\n");
    }

    private void Raw(string text) => Raw(Encoding.Latin1.GetBytes(text));

    private void Raw(ReadOnlySpan<byte> bytes)
    {
        _to.Write(bytes);
        _length += bytes.Length;
    }

    // ---- How things are written ----

    /// <summary>Never "1E-05": the format does not know that.</summary>
    public static string N(double v) => !double.IsFinite(v) || Math.Abs(v) < 0.00005 ? "0" : Math.Clamp(v, -1e9, 1e9).ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>A text for people, in any language.</summary>
    public static string Text(string s) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(s)) + ">";

    /// <summary>A text for programs, such as an address: plain letters only.</summary>
    public static string Plain(string s)
    {
        var b = new StringBuilder("(");
        foreach (var c in s)
        {
            b.Append(c is '(' or ')' or '\\' ? "\\" + c : c is >= ' ' and <= '~' ? c.ToString() : "?");
        }
        return b.Append(')').ToString();
    }

    /// <summary>A name without anything that would need to be written in another way.</summary>
    public static string Name(string s) => "/" + string.Concat(s.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '+'));
}
