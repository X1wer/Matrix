// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text;
using Matrix.Common.Ooxml;
using static Matrix.Tests.OldSample;

namespace Matrix.Tests;

/// <summary>
/// Makes binary workbooks (.xlsb) for the tests, record by record, after Microsoft's description of the format (MS-XLSB) and what Excel writes. The
/// program itself never writes one.
/// </summary>
internal sealed class BinarySample
{
    private const string Ms = "application/vnd.ms-excel.", Office = OoxmlPackage.OfficeRel + "/";

    /// <param name="Name">What it is called.</param>
    /// <param name="Cells">The rows and cells, or everything for another kind of sheet.</param>
    public sealed record Page(string Name, List<Rec> Cells)
    {
        public List<Rec> Before { get; } = [];

        public List<Rec> After { get; } = [];

        public int State { get; init; }

        public string Kind { get; init; } = "worksheet";

        /// <summary>Parts that belong to it: the id, the kind of the relationship, the name of the part (or an address), its type and its content.</summary>
        public List<(string Id, string Kind, string Target, string? Type, byte[]? Bytes)> Parts { get; } = [];
    }

    public List<Page> Pages { get; } = [];

    /// <summary>What stands in the workbook before the list of the sheets.</summary>
    public List<Rec> Head { get; } = [];

    /// <summary>What stands behind it: other workbooks, names, settings.</summary>
    public List<Rec> Tail { get; } = [];

    /// <summary>Styles beside the plain ones, by the list they belong to.</summary>
    public List<Rec> Fonts { get; } = [];

    public List<Rec> Fills { get; } = [];

    public List<Rec> Borders { get; } = [];

    public List<Rec> Formats { get; } = [];

    public List<Rec> Looks { get; } = [];

    public List<Rec> Rules { get; } = [];

    public List<Rec> MoreStyles { get; } = [];

    public List<Rec> Texts { get; } = [];

    public List<(string Id, string Kind, string Target, string? Type, byte[]? Bytes)> Parts { get; } = [];

    // ---- Records ----

    /// <summary>A text with its length in four bytes; null has a length of its own.</summary>
    public static byte[] Wide(string? s) => s is null ? Raw(-1) : Raw(s.Length, Encoding.Unicode.GetBytes(s));

    public static byte[] Area(int row1, int col1, int row2, int col2) => Raw(row1, row2, col1, col2);

    public static byte[] Areas(params byte[][] all) => Raw(all.Length, all.SelectMany(a => a).ToArray());

    /// <summary>A formula: the tokens, and what belongs to them.</summary>
    public static byte[] Formula(byte[] tokens, byte[]? more = null) => Raw(tokens.Length, tokens, more?.Length ?? 0, more ?? []);

    /// <summary>What records of Excel 2010 and later begin with.</summary>
    public static byte[] Head14(byte[]? areas = null, params byte[][] formulas) =>
        Raw((areas is null ? 0 : 2) | (formulas.Length > 0 ? 4 : 0), areas is null ? [] : Raw(1, 2, areas), formulas.Length > 0 ? Raw(formulas.Length, formulas.SelectMany(f => Raw(2, f.Length, 0, f)).ToArray()) : []);

    public static Rec Row(int row, int height = 300, int flags = 0, int look = 0, int thick = 0) => Of(0, row, look, S(height), B(thick), B(flags), B(0), 0);

    private static byte[] At(int col, int look) => Raw(col, look);

    public static Rec Number(int col, double v, int look = 0) => Of(5, At(col, look), v);

    public static Rec Shared(int col, int text, int look = 0) => Of(7, At(col, look), text);

    public static Rec Label(int col, string s, int look = 0) => Of(6, At(col, look), Wide(s));

    /// <param name="col">The column.</param>
    /// <param name="tokens">The formula.</param>
    /// <param name="result">A number, a text, a bool, or an error by its number (byte).</param>
    /// <param name="more">What belongs to the tokens.</param>
    /// <param name="look">How the cell looks.</param>
    /// <param name="flags">2 for one that is worked out every time.</param>
    public static Rec Calc(int col, byte[] tokens, object result, byte[]? more = null, int look = 0, int flags = 0) => result switch
    {
        string s => Of(8, At(col, look), Wide(s), S(flags), Formula(tokens, more)),
        bool b => Of(10, At(col, look), B(b ? 1 : 0), S(flags), Formula(tokens, more)),
        byte e => Of(11, At(col, look), e, S(flags), Formula(tokens, more)),
        _ => Of(9, At(col, look), Convert.ToDouble(result, System.Globalization.CultureInfo.InvariantCulture), S(flags), Formula(tokens, more)),
    };

    /// <summary>Row and column of a reference; "a" and "b" tell whether they are relative.</summary>
    public static byte[] Place(int row, int col, bool a = true, bool b = true) => Raw(row, S((col & 0x3FFF) | (a ? 0x8000 : 0) | (b ? 0x4000 : 0)));

    public static byte[] Ref(int row, int col, bool a = true, bool b = true) => Raw(B(0x44), Place(row, col, a, b));

    public static byte[] Range(int row1, int col1, int row2, int col2, bool a = true, bool b = true) => Raw(B(0x25), Spots(row1, col1, row2, col2, a, b));

    public static byte[] Spots(int row1, int col1, int row2, int col2, bool a = false, bool b = false) => Raw(row1, row2, S(col1 | (a ? 0x8000 : 0) | (b ? 0x4000 : 0)), S(col2 | (a ? 0x8000 : 0) | (b ? 0x4000 : 0)));

    public static byte[] Int(int v) => Raw(B(0x1E), S(v));

    public static byte[] Str(string s) => Raw(B(0x17), S(s.Length), Encoding.Unicode.GetBytes(s));

    public static byte[] Call(int function, int count) => Raw(B(0x42), B(count), S(function));

    /// <summary>A colour: 1 is a number of the list, 2 is red, green and blue, 3 one of the theme.</summary>
    public static byte[] Color(int kind, int index = 0, int rgb = 0, double tint = 0) => Raw(B((kind << 1) | 1), B(index), S((int)Math.Round(tint * 32767)), B(rgb >> 16), B(rgb >> 8), B(rgb), B(255));

    public static Rec Font(string name, double size = 11, int flags = 0, int weight = 400, int raised = 0, int underline = 0, byte[]? color = null, int scheme = 0) =>
        Of(43, S((int)(size * 20)), S(flags), S(weight), S(raised), B(underline), B(2), B(0), B(0), color ?? Color(3, 1), B(scheme), Wide(name));

    public static Rec Fill(int pattern, byte[] fore, byte[]? back = null) => Of(45, pattern, fore, back ?? Color(1, 64), 0, new byte[40], 0);

    public static Rec Look(int font = 0, int format = 0, int fill = 0, int border = 0, int flags = 0x1010, int turn = 0, int indent = 0, int own = 0x3F, int parent = 0) => Of(47, S(parent), S(format), S(font), S(fill), S(border), B(turn), B(indent), S(flags), S(own));

    public static Rec Name(string name, byte[] tokens, int sheet = -1, int flags = 0, byte[]? more = null, string? comment = null) => Of(39, flags, B(0), sheet, Wide(name), Formula(tokens, more), Wide(comment));

    public BinarySample Add(string name, params Rec[] cells)
    {
        Pages.Add(new Page(name, [.. cells]));
        return this;
    }

    public static byte[] Stream(IEnumerable<Rec> records)
    {
        using var ms = new MemoryStream();
        foreach (var r in records)
        {
            if (r.Kind < 128)
            {
                ms.WriteByte((byte)r.Kind);
            }
            else
            {
                ms.Write([(byte)((r.Kind & 0x7F) | 0x80), (byte)(r.Kind >> 7)]);
            }
            var size = r.Data.Length;
            do
            {
                ms.WriteByte((byte)((size & 0x7F) | (size > 0x7F ? 0x80 : 0)));
                size >>= 7;
            }
            while (size > 0);
            ms.Write(r.Data);
        }
        return ms.ToArray();
    }

    // ---- The file ----

    private static IEnumerable<Rec> List(int begin, int end, IReadOnlyCollection<Rec> all) => [Of(begin, all.Count), .. all, Of(end)];

    public OoxmlPackage Package()
    {
        var p = OoxmlPackage.Create();
        const string main = "xl/workbook.bin";
        var rels = new List<PartRel>();
        void Take(string home, List<PartRel> to, IEnumerable<(string Id, string Kind, string Target, string? Type, byte[]? Bytes)> parts)
        {
            foreach (var (id, kind, target, type, bytes) in parts)
            {
                to.Add(new PartRel(id, kind.Contains('/') ? kind : Office + kind, target, bytes is null && target.Contains(':')));
                if (bytes is not null)
                {
                    p.Set(target, bytes, type);
                }
            }
            p.SetRels(home, to);
        }

        List<Rec> sheets = [];
        for (var i = 0; i < Pages.Count; i++)
        {
            var page = Pages[i];
            var part = $"xl/{page.Kind}s/sheet{i + 1}.bin";
            var id = "sheet" + (i + 1);
            sheets.Add(Of(156, page.State, i + 1, Wide(id), Wide(page.Name)));
            rels.Add(new PartRel(id, page.Kind == "macrosheet" ? "http://schemas.microsoft.com/office/2006/relationships/xlMacrosheet" : Office + page.Kind, part, false));
            var content = page.Kind == "worksheet" ? [Of(129), .. page.Before, Of(145), .. page.Cells, Of(146), .. page.After, Of(130)] : (IEnumerable<Rec>)[Of(129), .. page.Cells, Of(130)];
            p.Set(part, Stream(content), Ms + page.Kind);
            Take(part, [], page.Parts);
        }
        p.Set("xl/styles.bin", Stream([Of(278), .. Formats.Count > 0 ? List(615, 616, Formats) : [], .. List(611, 612, [Font("Calibri"), .. Fonts]), .. List(603, 604, [Fill(0, Color(1, 64), Color(1, 65)), Fill(17, Color(1, 64), Color(1, 65)), .. Fills]),
            .. List(613, 614, [Of(46, B(0), new byte[50]), .. Borders]), .. List(626, 627, [Look(parent: 0xFFFF, own: 0)]), .. List(617, 618, [Look(own: 0), .. Looks]), .. List(619, 620, [Of(48, 0, S(1), B(0), B(0), Wide("Normal"))]), .. List(505, 506, Rules), .. MoreStyles, Of(279)]), Ms + "styles");
        rels.Add(new PartRel("styles", Office + "styles", "xl/styles.bin", false));
        if (Texts.Count > 0)
        {
            p.Set("xl/sharedStrings.bin", Stream([Of(159, Texts.Count, Texts.Count), .. Texts, Of(160)]), Ms + "sharedStrings");
            rels.Add(new PartRel("texts", Office + "sharedStrings", "xl/sharedStrings.bin", false));
        }
        p.Set(main, Stream([Of(131), .. Head, Of(143), .. sheets, Of(144), .. Tail, Of(132)]), Ms + "sheet.binary.macroEnabled.main");
        Take(main, rels, Parts);
        p.SetRels("", [new PartRel("rId1", Office + "officeDocument", main, false)]);
        return p;
    }

    public byte[] File() => Package().ToBytes();

    /// <summary>A common text; a rich one brings its fonts.</summary>
    public static Rec Text(string s, params (int At, int Font)[] runs) => Of(19, B(runs.Length > 0 ? 1 : 0), Wide(s), runs.Length > 0 ? Raw(runs.Length, runs.SelectMany(r => Raw(S(r.At), S(r.Font))).ToArray()) : []);

    /// <summary>Makes references to the sheets of the workbook possible: number i leads to sheet i, the one after them to all together.</summary>
    public BinarySample WithReferences(params Rec[] others)
    {
        Tail.InsertRange(0, [Of(353), Of(357), .. others, Of(362, Pages.Count + 1 + (others.Length * 2), Pages.SelectMany((_, i) => Raw(0, i, i)).ToArray(), 0, 0, Pages.Count - 1, Enumerable.Range(1, others.Length).SelectMany(n => Raw(n, 0, 0, n, -2, -2)).ToArray()), Of(354)]);
        return this;
    }

    // ---- For the window test ----

    /// <summary>A small workbook as somebody may have it: a list with a sum and a table, a note, and something that does not come along.</summary>
    public static BinarySample Costs()
    {
        var sample = new BinarySample();
        sample.Fonts.Add(Font("Calibri", 12, weight: 700, color: Color(3, 0)));
        sample.Fills.Add(Fill(1, Color(3, 4)));
        sample.Looks.AddRange([Look(font: 1, fill: 2, flags: 0x1012), Look(format: 14), Look(format: 3)]);
        (string What, int Day, int Much)[] rows = [("Élelmiszer", 46030, 24500), ("Rezsi", 46042, 31000), ("Utazás", 46050, 8900), ("Ruha", 46058, 15600)];
        sample.Texts.AddRange([Text("Mire"), Text("Mikor"), Text("Mennyi"), .. rows.Select(r => Text(r.What)), Text("Összesen")]);
        var sum = Raw(B(0x18), B(0x19), S(0), S(1), 1, S(2), S(2), Call(4, 1));
        var page = new Page("Kiadások", [Row(0), Shared(0, 0, 1), Shared(1, 1, 1), Shared(2, 2, 1), .. rows.SelectMany((r, i) => (Rec[])[Row(i + 1), Shared(0, i + 3), Number(1, r.Day, 2), Number(2, r.Much, 3)]), Row(6), Shared(0, 7), Calc(2, sum, 80_000, look: 3)]);
        page.Before.AddRange([Of(133), Of(137, S(0x3DC), 0, 0, 0, B(64), new byte[3], S(100), S(0), S(0), S(0), 0), Of(151, 0.0, 1.0, 1, 0, 2, B(3)), Of(138), Of(134), Of(485, -1, S(8), S(300), S(0), S(0)), Of(390), Of(60, 0, 2, 18 * 256, 0, S(2)), Of(391)]);
        page.After.AddRange([Of(422), Of(423, new byte[48]), Of(424), Of(425), Of(551, Wide("vml")), Of(660, 1), Of(661, Wide("list")), Of(662)]);
        page.Parts.Add(("list", "table", "xl/tables/table1.bin", Ms + "table", Stream([Of(343, Area(0, 0, 4, 2), 0, 1, 1, 0, 0, -1, -1, -1, -1, -1, -1, 0, Wide("Kiadás"), Wide("Kiadás"), Wide(""), Wide(null), Wide(null), Wide(null)), Of(161, Area(0, 0, 4, 2)), Of(162),
            Of(345, 3), .. ((string[])["Mire", "Mikor", "Mennyi"]).SelectMany((c, i) => (Rec[])[Of(347, i + 1, 0, -1, -1, -1, 0, Wide(null), Wide(c), Wide(null), Wide(null), Wide(null), Wide(null)), Of(348)]), Of(346), Of(513, S(4), Wide("TableStyleMedium2")), Of(344)])));
        page.Parts.Add(("note", "comments", "xl/comments1.bin", Ms + "comments", Stream([Of(628), Of(630), Of(632, Wide("Kis Éva")), Of(631), Of(633), Of(635, 0, Area(1, 0, 1, 0), new byte[16]), Of(637, B(1), Wide("Ez egy jegyzet."), 1, S(0), S(0)), Of(636), Of(634), Of(629)])));
        page.Parts.Add(("vml", "vmlDrawing", "xl/drawings/vmlDrawing1.vml", "application/vnd.openxmlformats-officedocument.vmlDrawing", Encoding.UTF8.GetBytes(
            "<xml xmlns:v=\"urn:schemas-microsoft-com:vml\" xmlns:o=\"urn:schemas-microsoft-com:office:office\" xmlns:x=\"urn:schemas-microsoft-com:office:excel\"><v:shapetype id=\"_x0000_t202\" coordsize=\"21600,21600\" o:spt=\"202\" path=\"m,l,21600r21600,l21600,xe\"/><v:shape id=\"_x0000_s1025\" type=\"#_x0000_t202\" style=\"position:absolute;visibility:hidden\"><x:ClientData ObjectType=\"Note\"><x:Anchor>1, 15, 0, 2, 3, 15, 4, 4</x:Anchor><x:Row>1</x:Row><x:Column>0</x:Column></x:ClientData></v:shape></xml>")));
        sample.Pages.Add(page);
        sample.Add("Üres lap");
        return sample.WithReferences();
    }

    /// <summary>The same with a macro in it.</summary>
    public static BinarySample CostsWithMacro()
    {
        var sample = Costs();
        sample.Parts.Add(("macros", "http://schemas.microsoft.com/office/2006/relationships/vbaProject", "xl/vbaProject.bin", "application/vnd.ms-office.vbaProject", new VbaSample { Modules = [new("Module1", Sheets.Vba.VbaModuleKind.Standard, VbaSample.Budget)] }.Build()));
        return sample;
    }
}
