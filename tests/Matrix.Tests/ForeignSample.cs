// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Matrix.Tests;

/// <summary>Files of other programs, written the way those write them.</summary>
internal static class ForeignSample
{
    private const string Odf = "urn:oasis:names:tc:opendocument:xmlns:";

    private static readonly string Spaces = string.Concat(new[]
    {
        ("office", Odf + "office:1.0"), ("style", Odf + "style:1.0"), ("text", Odf + "text:1.0"), ("table", Odf + "table:1.0"), ("draw", Odf + "drawing:1.0"), ("fo", Odf + "xsl-fo-compatible:1.0"), ("xlink", "http://www.w3.org/1999/xlink"),
        ("dc", "http://purl.org/dc/elements/1.1/"), ("meta", Odf + "meta:1.0"), ("number", Odf + "datastyle:1.0"), ("svg", Odf + "svg-compatible:1.0"), ("config", Odf + "config:1.0"), ("of", Odf + "of:1.2"),
        ("calcext", "urn:org:documentfoundation:names:experimental:calc:xmlns:calcext:1.0"), ("loext", "urn:org:documentfoundation:names:experimental:office:xmlns:loext:1.0"),
    }.Select(n => $" xmlns:{n.Item1}=\"{n.Item2}\""));

    public static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    /// <summary>The part with the cells.</summary>
    /// <param name="sheets">What stands in "office:spreadsheet".</param>
    /// <param name="styles">What stands in "office:automatic-styles".</param>
    public static string Content(string sheets, string styles = "") =>
        $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content{Spaces} office:version=\"1.3\"><office:automatic-styles>{styles}</office:automatic-styles><office:body><office:spreadsheet>{sheets}</office:spreadsheet></office:body></office:document-content>";

    public static string Lap(string rows, string name = "Lap", string attributes = "") => $"<table:table table:name=\"{name}\"{attributes}>{rows}</table:table>";

    public static string Row(params string[] cells) => "<table:table-row>" + string.Concat(cells) + "</table:table-row>";

    public static string Number(string value, string attributes = "") => $"<table:table-cell office:value-type=\"float\" office:value=\"{value}\"{attributes}><text:p>{value}</text:p></table:table-cell>";

    public static string Text(string text, string attributes = "") => $"<table:table-cell office:value-type=\"string\"{attributes}><text:p>{text}</text:p></table:table-cell>";

    public static string Worked(string formula, string value) => Number(value, " table:formula=\"" + new XAttribute("x", formula).ToString()[3..^1] + "\"");

    /// <summary>A document (.ods).</summary>
    public static byte[] Ods(string content, params (string Name, object Data)[] more) => Zip([("mimetype", "application/vnd.oasis.opendocument.spreadsheet"), ("content.xml", content), .. more]);

    public static byte[] Zip(params (string Name, object Data)[] parts)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in parts)
            {
                using var s = zip.CreateEntry(name, name == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Fastest).Open();
                s.Write(data as byte[] ?? Encoding.UTF8.GetBytes((string)data));
            }
        }
        return ms.ToArray();
    }

    /// <summary>The settings or the styles of a document, as a part of its own.</summary>
    public static string Part(string kind, string inside) => $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-{kind}{Spaces}>{inside}</office:document-{kind}>";

    /// <summary>An XML workbook of Excel 2003.</summary>
    public static string Xml(string sheets, string rest = "") =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<?mso-application progid=\"Excel.Sheet\"?>\r\n<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\""
        + $" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\" xmlns:html=\"http://www.w3.org/TR/REC-html40\">{rest}{sheets}</Workbook>";

    public static string XmlSheet(string rows, string name = "Lap", string behind = "") => $"<Worksheet ss:Name=\"{name}\"><Table>{rows}</Table>{behind}</Worksheet>";

    /// <summary>A web archive.</summary>
    public static byte[] Archive(params (string Location, string Type, string Text)[] parts)
    {
        var sb = new StringBuilder("MIME-Version: 1.0\r\nX-Document-Type: Workbook\r\nContent-Type: multipart/related; boundary=\"----=_Next.01\"\r\n\r\nThis is a file with files in it.\r\n");
        foreach (var (location, type, text) in parts)
        {
            sb.Append("\r\n------=_Next.01\r\nContent-Location: ").Append(location).Append("\r\nContent-Transfer-Encoding: quoted-printable\r\nContent-Type: ").Append(type).Append("; charset=\"utf-8\"\r\n\r\n");
            var column = 0;
            foreach (var b in Encoding.UTF8.GetBytes(text))
            {
                var one = b is (byte)'=' or > 126 ? "=" + b.ToString("X2") : ((char)b).ToString();
                sb.Append(one);
                column = b == '\n' ? 0 : column + one.Length;
                if (column > 70)
                {
                    sb.Append("=\r\n");
                    column = 0;
                }
            }
        }
        return Encoding.Latin1.GetBytes(sb.Append("\r\n------=_Next.01--\r\n").ToString());
    }

    /// <summary>Changes something in a few places: values that nobody would write, elements missing, doubled, or somewhere else.</summary>
    public static XElement Damaged(XElement root, Random random)
    {
        var copy = new XElement(root);
        string[] odd = ["", "-1", "0", "1", "3", "99999999", "2147483648", "1e308", "-1e308", "NaN", "true", "false", "x", "&", "[.A1]", "of:=[.A1", "of:=SUM(", "A1:B2", ".A1:.", "9999-99-99", "0001-01-01", "PT99999999H", "#ff", "-5cm", "1e9pt", "R1C1:R9999999C1", "=R[-9]C", "'", new string('9', 400), new string('(', 300)];
        for (var n = random.Next(1, 7); n > 0; n--)
        {
            var all = copy.DescendantsAndSelf().ToList();
            var e = all[random.Next(all.Count)];
            var attributes = e.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList();
            switch (random.Next(8))
            {
                case 0 when e != copy:
                    e.Remove();
                    break;
                case 1 when e != copy:
                    e.AddAfterSelf(new XElement(e));
                    break;
                case 2 when e != copy:
                    e.Remove();
                    var others = copy.DescendantsAndSelf().ToList();
                    others[random.Next(others.Count)].AddFirst(e);
                    break;
                case 3 when e.Nodes().OfType<XText>().Any():
                    e.Nodes().OfType<XText>().First().Value = odd[random.Next(odd.Length)];
                    break;
                default:
                    if (attributes.Count > 0)
                    {
                        // Often the value of another attribute: it is of the right form, but means something else here.
                        var from = all[random.Next(all.Count)].Attributes().Where(a => !a.IsNamespaceDeclaration).ToList();
                        attributes[random.Next(attributes.Count)].Value = from.Count > 0 && random.Next(3) == 0 ? from[random.Next(from.Count)].Value : odd[random.Next(odd.Length)];
                    }
                    break;
            }
        }
        return copy;
    }
}
