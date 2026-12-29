// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Matrix.Common.Ooxml;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Vba;

namespace Matrix.Tests;

/// <summary>
/// Makes projects of macros for the tests, after Microsoft's descriptions of the format (MS-OVBA, MS-CFB). The program itself never
/// writes one. The macros in them are made up here, do nothing harmful, and are never run.
/// </summary>
public sealed class VbaSample
{
    public sealed record Module(string Name, VbaModuleKind Kind, string Text)
    {
        /// <summary>What lies before the text: the translated form.</summary>
        public byte[] Cache { get; init; } = [0x01, 0x16, 0x03, 0x00, 0x00, .. new byte[200]];

        public bool IsListed { get; init; } = true;

        /// <summary>For a window: how it looks.</summary>
        public FormSample? Look { get; init; }

        /// <summary>The same as it was written by somebody else.</summary>
        public List<(string Path, byte[] Bytes)>? Streams { get; init; }

        /// <summary>For a class: its name stands for a thing of it.</summary>
        public bool IsPredeclared { get; init; }
    }

    public List<Module> Modules { get; init; } = [];

    public int CodePage { get; init; } = 1250;

    /// <summary>Files the project uses macros of.</summary>
    public List<string> Others { get; init; } = [];

    public bool IsLocked { get; init; }

    public byte[] Cache { get; init; } = [0xCC, 0x61, 0xB2, 0x00, 0x00, 0x01, 0x00, 0xFF];

    /// <summary>The list of the modules is changed before it is packed.</summary>
    public Func<byte[], byte[]>? Spoil { get; init; }

    public const string Budget = """
        Option Explicit
        Const Lap As String = "Költségek"

        ' Összeadja a hónap költségeit, és kiírja az összeget.
        Public Sub HaviÖsszesítő()
            Dim sor As Long, összeg As Double
            For sor = 2 To Worksheets(Lap).Cells(Rows.Count, 1).End(xlUp).Row
                összeg = összeg + Worksheets(Lap).Cells(sor, 3).Value
            Next sor
            Range("F1").Value = "Összesen: " & Format(összeg, "#,##0") & " Ft"
            Range("F1").Font.Bold = True
            MsgBox "Kész, az árvíztűrő tükörfúrógép is megvan.", vbInformation, "Havi összesítő"
        End Sub

        Sub Színez()
            Dim c As Range
            For Each c In Selection
                If c.Value > Határ(c.Row) Then c.Interior.Color = vbYellow
            Next
        End Sub

        Private Function Határ(ByVal sor As Long) As Double
            Határ = 1000 * sor
        End Function
        """;

    private const string Hidden = "Attribute VB_GlobalNameSpace = False\nAttribute VB_Creatable = False\nAttribute VB_PredeclaredId = True\nAttribute VB_Exposed = True\nAttribute VB_TemplateDerived = False\nAttribute VB_Customizable = True\n";

    /// <summary>The text of a module as the file has it, with the lines the editor of Excel does not show.</summary>
    private static string Whole(Module m) => $"Attribute VB_Name = \"{m.Name}\"\n" + m.Kind switch
    {
        VbaModuleKind.Standard => "",
        VbaModuleKind.Document => $"Attribute VB_Base = \"0{{000208{(m.Name.StartsWith("This", StringComparison.Ordinal) || m.Name.StartsWith("Ez", StringComparison.Ordinal) ? "19" : "20")}-0000-0000-C000-000000000046}}\"\n" + Hidden,
        VbaModuleKind.Class => "Attribute VB_Base = \"0{FCFB3D2A-A0FA-1068-A738-08002B3371B5}\"\n" + (m.IsPredeclared ? Hidden : Hidden.Replace("PredeclaredId = True", "PredeclaredId = False", StringComparison.Ordinal)),
        _ => "Attribute VB_Base = \"0{6D92B4D1-4F1A-4B4C-9C70-0000000000A1}{6D92B4D1-4F1A-4B4C-9C70-0000000000A2}\"\n" + Hidden,
    } + m.Text;

    /// <summary>The part "vbaProject.bin".</summary>
    public byte[] Build() => Compound([.. Streams()]);

    public List<(string Path, byte[] Bytes)> Streams()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var letters = Encoding.GetEncoding(CodePage);
        var all = new List<(string, byte[])>();
        var settings = new StringBuilder("ID=\"{5B2D1C3A-0000-0000-0000-000000000001}\"\r\n");
        foreach (var m in Modules)
        {
            settings.Append(m.Kind switch { VbaModuleKind.Standard => "Module=" + m.Name, VbaModuleKind.Document => $"Document={m.Name}/&H00000000", VbaModuleKind.Class => "Class=" + m.Name, _ => "BaseClass=" + m.Name }).Append("\r\n");
            all.Add(("VBA/" + m.Name, [.. m.Cache, .. Pack(letters.GetBytes(Whole(m).Replace("\r\n", "\n").Replace("\n", "\r\n")))]));
            if (m.Look is { } look)
            {
                all.AddRange(look.Streams(m.Name).Select(s => ($"{m.Name}/{s.Path}", s.Bytes)));
            }
            else if (m.Streams is { } written)
            {
                all.AddRange(written.Select(s => ($"{m.Name}/{s.Path}", s.Bytes)));
            }
            else if (m.Kind == VbaModuleKind.Form)
            {
                all.Add(($"{m.Name}/f", new byte[300]));
                all.Add(($"{m.Name}/o", new byte[40]));
            }
        }
        settings.Append($"Name=\"VBAProject\"\r\nHelpContextID=\"0\"\r\nVersionCompatible32=\"393222000\"\r\nCMG=\"{Hide(IsLocked ? [1, 0, 0, 0] : [0, 0, 0, 0], 0xCA)}\"\r\nDPB=\"{Hide([0], 0x94)}\"\r\nGC=\"{Hide([0xFF], 0x5E)}\"\r\n\r\n[Host Extender Info]\r\n&H00000001={{3832D640-CF90-11CF-8E43-00A0C911005A}};VBE;&H00000000\r\n");
        var list = List(letters);
        all.Add(("VBA/dir", Pack(Spoil is null ? list : Spoil(list))));
        all.Add(("VBA/_VBA_PROJECT", Cache));
        all.Add(("PROJECT", letters.GetBytes(settings.ToString())));
        all.Add(("PROJECTwm", [.. Modules.SelectMany(m => (byte[])[.. letters.GetBytes(m.Name), 0, .. Encoding.Unicode.GetBytes(m.Name), 0, 0]), 0, 0]));
        return all;
    }

    private byte[] List(Encoding letters)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Record(int id, byte[] data, int? size = null)
        {
            w.Write((ushort)id);
            w.Write(size ?? data.Length);
            w.Write(data);
        }
        void Both(int id, int wide, string text)
        {
            Record(id, letters.GetBytes(text));
            Record(wide, Encoding.Unicode.GetBytes(text));
        }
        Record(0x0001, BitConverter.GetBytes(3));
        Record(0x0002, BitConverter.GetBytes(0x040E));
        Record(0x0014, BitConverter.GetBytes(0x040E));
        Record(0x0003, BitConverter.GetBytes((ushort)CodePage));
        Record(0x0004, "VBAProject"u8.ToArray());
        Both(0x0005, 0x0040, "");
        Record(0x0006, []);
        Record(0x003D, []);
        Record(0x0007, new byte[4]);
        Record(0x0008, new byte[4]);
        Record(0x0009, [1, 2, 3, 4, 5, 0], 4);
        Both(0x000C, 0x003C, "");
        Both(0x0016, 0x003E, "stdole");
        var library = Encoding.ASCII.GetBytes(@"*\G{00020430-0000-0000-C000-000000000046}#2.0#0#C:\Windows\System32\stdole2.tlb#OLE Automation");
        Record(0x000D, [.. BitConverter.GetBytes(library.Length), .. library, .. new byte[6]]);
        foreach (var other in Others)
        {
            Both(0x0016, 0x003E, "Masik");
            var path = letters.GetBytes(@"*\C" + other);
            Record(0x000E, [.. BitConverter.GetBytes(path.Length), .. path, .. BitConverter.GetBytes(path.Length), .. path, 1, 0, 0, 0, 2, 0]);
        }
        var listed = Modules.Where(m => m.IsListed).ToList();
        Record(0x000F, BitConverter.GetBytes((ushort)listed.Count));
        Record(0x0013, [0xFF, 0xFF]);
        foreach (var m in listed)
        {
            Both(0x0019, 0x0047, m.Name);
            Both(0x001A, 0x0032, m.Name);
            Both(0x001C, 0x0048, "");
            Record(0x0031, BitConverter.GetBytes(m.Cache.Length));
            Record(0x001E, new byte[4]);
            Record(0x002C, [0xFF, 0xFF]);
            Record(m.Kind == VbaModuleKind.Standard ? 0x0021 : 0x0022, []);
            Record(0x002B, []);
        }
        Record(0x0010, []);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>The way back of what the program undoes (MS-OVBA 2.4.3.2).</summary>
    internal static string Hide(byte[] data, byte seed)
    {
        // The letters of the ID of the project, added up; with another one Excel takes it for locked.
        var key = (byte)"{5B2D1C3A-0000-0000-0000-000000000001}".Sum(c => c);
        var made = new List<byte> { seed, (byte)(seed ^ 2), (byte)(seed ^ key) };
        var (plain, last, before) = (key, made[2], made[1]);
        foreach (var b in (byte[])[.. Enumerable.Repeat((byte)7, (seed & 6) / 2), .. BitConverter.GetBytes(data.Length), .. data])
        {
            var hidden = (byte)(b ^ (byte)(before + plain));
            made.Add(hidden);
            (before, last, plain) = (last, hidden, b);
        }
        return Convert.ToHexString([.. made]);
    }

    /// <summary>Packs bytes as Excel does (MS-OVBA 2.4.1.3), with the first best repetition it finds.</summary>
    public static byte[] Pack(byte[] data)
    {
        var made = new List<byte> { 1 };
        for (var from = 0; from < data.Length; from += 4096)
        {
            var end = Math.Min(from + 4096, data.Length);
            var chunk = new List<byte>();
            for (var at = from; at < end;)
            {
                var flagsAt = chunk.Count;
                chunk.Add(0);
                for (var bit = 0; bit < 8 && at < end; bit++)
                {
                    var bits = 4;
                    while (1 << bits < at - from)
                    {
                        bits++;
                    }
                    var (best, offset) = (0, 0);
                    var most = Math.Min((0xFFFF >> bits) + 3, end - at);
                    for (var back = 1; back <= Math.Min(at - from, 400) && best < most; back++)
                    {
                        var n = 0;
                        while (n < most && data[at + n] == data[at + n - back])
                        {
                            n++;
                        }
                        (best, offset) = n > best ? (n, back) : (best, offset);
                    }
                    if (best >= 3)
                    {
                        chunk[flagsAt] |= (byte)(1 << bit);
                        var token = (offset - 1) << (16 - bits) | best - 3;
                        chunk.AddRange([(byte)token, (byte)(token >> 8)]);
                        at += best;
                    }
                    else
                    {
                        chunk.Add(data[at++]);
                    }
                }
            }
            var plain = chunk.Count >= 4096;
            if (plain)
            {
                // What does not get smaller is left as it is.
                chunk = [.. data[from..end], .. new byte[4096 - (end - from)]];
            }
            var header = (plain ? 0x3000 : 0xB000) | (chunk.Count + 2 - 3);
            made.AddRange([(byte)header, (byte)(header >> 8), .. chunk]);
        }
        return [.. made];
    }

    // ---- The compound file (MS-CFB) ----

    private sealed class Node
    {
        public string Name = "";
        public byte Type = 1;
        public byte[] Bytes = [];
        public List<Node> Children = [];
        public int Id, Left = -1, Right = -1, Child = -1, First = -2;
    }

    public static byte[] Compound((string Path, byte[] Bytes)[] streams, int shift = 9)
    {
        var root = new Node { Name = "Root Entry", Type = 5 };
        foreach (var (path, bytes) in streams)
        {
            var at = root;
            var parts = path.Split('/');
            foreach (var part in parts[..^1])
            {
                var folder = at.Children.Find(c => c.Name == part);
                if (folder is null)
                {
                    at.Children.Add(folder = new Node { Name = part });
                }
                at = folder;
            }
            at.Children.Add(new Node { Name = parts[^1], Type = 2, Bytes = bytes });
        }
        var nodes = new List<Node>();
        void Number(Node n)
        {
            n.Id = nodes.Count;
            nodes.Add(n);
            n.Children.ForEach(Number);
        }
        Number(root);
        // Shorter names come first, then the letters count, capital ones.
        static int Tree(List<Node> sorted)
        {
            if (sorted.Count == 0)
            {
                return -1;
            }
            var middle = sorted.Count / 2;
            (sorted[middle].Left, sorted[middle].Right) = (Tree(sorted[..middle]), Tree(sorted[(middle + 1)..]));
            return sorted[middle].Id;
        }
        nodes.ForEach(n => n.Child = Tree([.. n.Children.OrderBy(c => c.Name.Length).ThenBy(c => c.Name.ToUpperInvariant(), StringComparer.Ordinal)]));

        var size = 1 << shift;
        var sectors = new List<byte[]>();
        var next = new List<uint>();
        int Lay(byte[] bytes)
        {
            if (bytes.Length == 0)
            {
                return -2;
            }
            var first = sectors.Count;
            for (var i = 0; i < bytes.Length; i += size)
            {
                var sector = new byte[size];
                bytes.AsSpan(i, Math.Min(size, bytes.Length - i)).CopyTo(sector);
                sectors.Add(sector);
                next.Add(i + size < bytes.Length ? (uint)sectors.Count : 0xFFFFFFFE);
            }
            return first;
        }
        var (small, nextSmall) = (new List<byte>(), new List<uint>());
        foreach (var n in nodes.Where(n => n.Type == 2 && n.Bytes.Length > 0))
        {
            if (n.Bytes.Length >= 4096)
            {
                n.First = Lay(n.Bytes);
                continue;
            }
            n.First = nextSmall.Count;
            for (var i = 0; i < n.Bytes.Length; i += 64)
            {
                small.AddRange(n.Bytes.AsSpan(i, Math.Min(64, n.Bytes.Length - i)).ToArray().Concat(new byte[64]).Take(64));
                nextSmall.Add(i + 64 < n.Bytes.Length ? (uint)nextSmall.Count + 1 : 0xFFFFFFFE);
            }
        }
        root.Bytes = [.. small];
        root.First = Lay(root.Bytes);
        var smallTable = Lay([.. nextSmall.SelectMany(BitConverter.GetBytes), .. Enumerable.Repeat((byte)0xFF, (size - (nextSmall.Count * 4 % size)) % size)]);
        var directory = new byte[(nodes.Count + (size / 128) - 1) / (size / 128) * size];
        for (var i = 0; i < directory.Length / 128; i++)
        {
            var e = directory.AsSpan(i * 128, 128);
            MemoryMarshal.Write(e[68..], -1);
            MemoryMarshal.Write(e[72..], -1);
            MemoryMarshal.Write(e[76..], -1);
            if (i < nodes.Count)
            {
                var n = nodes[i];
                Encoding.Unicode.GetBytes(n.Name, e);
                MemoryMarshal.Write(e[64..], (ushort)((n.Name.Length + 1) * 2));
                (e[66], e[67]) = (n.Type, 1);
                MemoryMarshal.Write(e[68..], n.Left);
                MemoryMarshal.Write(e[72..], n.Right);
                MemoryMarshal.Write(e[76..], n.Child);
                MemoryMarshal.Write(e[116..], n.First == -2 && n.Type == 1 ? 0 : n.First);
                MemoryMarshal.Write(e[120..], n.Bytes.Length);
            }
        }
        var directoryAt = Lay(directory);
        // The table counts the sectors it is in itself.
        var tables = 1;
        while (tables * (size / 4) < sectors.Count + tables)
        {
            tables++;
        }
        var tableAt = sectors.Count;
        next.AddRange(Enumerable.Repeat(0xFFFFFFFD, tables));
        next.AddRange(Enumerable.Repeat(0xFFFFFFFF, (tables * (size / 4)) - next.Count));
        var header = new byte[size];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(header, 0);
        void Put(int at, int value) => MemoryMarshal.Write(header.AsSpan(at), value);
        Put(24, 0x003E | (shift == 9 ? 3 : 4) << 16);
        Put(28, 0xFFFE | shift << 16);
        Put(32, 6);
        Put(40, shift == 9 ? 0 : directory.Length / size);
        Put(44, tables);
        Put(48, directoryAt);
        Put(56, 4096);
        Put(60, smallTable);
        Put(64, nextSmall.Count == 0 ? 0 : (((nextSmall.Count * 4) - 1) / size) + 1);
        Put(68, -2);
        for (var i = 0; i < 109; i++)
        {
            Put(76 + (i * 4), i < tables ? tableAt + i : -1);
        }
        return [.. header, .. sectors.SelectMany(s => s), .. next.SelectMany(BitConverter.GetBytes)];
    }

    // ---- The same with Windows itself, as an independent judge ----

    [ComImport, Guid("0000000B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        IStream CreateStream([MarshalAs(UnmanagedType.LPWStr)] string name, uint mode, uint reserved1, uint reserved2);

        IStream OpenStream([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr reserved1, uint mode, uint reserved2);

        IStorage CreateStorage([MarshalAs(UnmanagedType.LPWStr)] string name, uint mode, uint reserved1, uint reserved2);

        IStorage OpenStorage([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr priority, uint mode, IntPtr exclude, uint reserved);

        void CopyTo(uint count, IntPtr exclude, IntPtr names, IStorage target);

        void MoveElementTo(IntPtr name, IStorage target, IntPtr newName, uint flags);

        void Commit(uint flags);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Options
    {
        public ushort Version, Reserved;
        public int SectorSize;
        public IntPtr Template;
    }

    [DllImport("ole32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void StgCreateStorageEx(string name, uint mode, uint format, uint attributes, ref Options options, IntPtr reserved, in Guid id, out IStorage storage);

    [DllImport("ole32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void StgOpenStorage(string name, IntPtr priority, uint mode, IntPtr exclude, uint reserved, out IStorage storage);

    private const uint New = 0x1012;
    private const uint Reading = 0x10;

    /// <summary>A compound file written by Windows.</summary>
    public static byte[] ByWindows((string Path, byte[] Bytes)[] streams, int sectorSize)
    {
        var path = Path.Combine(Path.GetTempPath(), $"matrix-test-{Guid.NewGuid():N}.bin");
        try
        {
            var options = new Options { Version = 1, SectorSize = sectorSize };
            StgCreateStorageEx(path, New, 5, 0, ref options, IntPtr.Zero, new Guid("0000000B-0000-0000-C000-000000000046"), out var root);
            var folders = new Dictionary<string, IStorage> { [""] = root };
            foreach (var (name, bytes) in streams)
            {
                var parts = name.Split('/');
                for (var i = 1; i < parts.Length; i++)
                {
                    var folder = string.Join('/', parts[..i]);
                    if (!folders.ContainsKey(folder))
                    {
                        folders[folder] = folders[string.Join('/', parts[..(i - 1)])].CreateStorage(parts[i - 1], New, 0, 0);
                    }
                }
                var stream = folders[string.Join('/', parts[..^1])].CreateStream(parts[^1], New, 0, 0);
                stream.Write(bytes, bytes.Length, IntPtr.Zero);
                Marshal.ReleaseComObject(stream);
            }
            foreach (var folder in folders.OrderByDescending(f => f.Key.Length))
            {
                folder.Value.Commit(0);
                Marshal.ReleaseComObject(folder.Value);
            }
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>What Windows reads from a stream of a compound file.</summary>
    public static byte[] ReadByWindows(byte[] file, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"matrix-test-{Guid.NewGuid():N}.bin");
        File.WriteAllBytes(path, file);
        try
        {
            StgOpenStorage(path, IntPtr.Zero, Reading, IntPtr.Zero, 0, out var at);
            var open = new List<object> { at };
            var parts = name.Split('/');
            foreach (var part in parts[..^1])
            {
                at = at.OpenStorage(part, IntPtr.Zero, Reading, IntPtr.Zero, 0);
                open.Add(at);
            }
            var stream = at.OpenStream(parts[^1], IntPtr.Zero, Reading, 0);
            open.Add(stream);
            stream.Stat(out var about, 1);
            var bytes = new byte[about.cbSize];
            stream.Read(bytes, bytes.Length, IntPtr.Zero);
            open.Reverse();
            open.ForEach(o => Marshal.ReleaseComObject(o));
            return bytes;
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- The files for the window test ----

    private static void Costs(Workbook book)
    {
        var ed = new Matrix.Sheets.Editing.Editor(book);
        string[][] rows = [["Hónap", "Bolt", "Összeg"], ["január", "Piac", "4000"], ["február", "Vízmű", "6000"], ["március", "Piac", "3500"]];
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                ed.SetInput(book.Sheets[0], r, c, rows[r][c]);
            }
        }
    }

    /// <summary>Honest macros: they stay in the workbook.</summary>
    public static byte[] Calm() => Workbook(
        new VbaSample
        {
            Modules =
            [
                new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n    HaviÖsszesítő\nEnd Sub"), new Module("Munka1", VbaModuleKind.Document, ""),
                new Module("Összesítés", VbaModuleKind.Standard, Budget.ReplaceLineEndings("\n").Replace("Sub Színez()\n", "Sub Színez()\nAttribute Színez.VB_ProcData.VB_Invoke_Func = \"S\\n14\"\n")),
            ],
        }.Build(), [("Összesítés", "[0]!HaviÖsszesítő")], fill: Costs);

    /// <summary>Suspicious ones, though nothing in them could do any harm.</summary>
    public static byte[] Alarm() => Workbook(
        new VbaSample
        {
            IsLocked = true, Others = [@"C:\Kozos\eszkozok.xlam"],
            Modules =
            [
                new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n    Indul\nEnd Sub"),
                new Module("Modul1", VbaModuleKind.Standard, """
                    ' Ártalmatlan minta: a Mátrix próbájához készült.
                    Sub Indul()
                        Dim cím As String
                        cím = "htt" & "ps://exa" & "mple.invalid/lista.txt"
                        Range("A1").Value = cím
                        Shell "notepad.exe", vbNormalFocus
                    End Sub

                    Sub Takarít()
                        Kill "C:\Temp\proba.txt"
                        Frobnicate 5
                        ActiveWorkbook.Save
                    End Sub
                    """),
            ],
        }.Build(), fill: Costs);

    /// <summary>What can be run here, what cannot, and what would start by itself in Excel.</summary>
    public static byte[] Running() => Workbook(
        new VbaSample
        {
            Modules =
            [
                new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\n    Range(\"G1\").Value = \"magától\"\nEnd Sub"),
                new Module("Munka1", VbaModuleKind.Document, "Private Sub Worksheet_Change(ByVal Target As Range)\n    Range(\"G2\").Value = \"magától\"\nEnd Sub"),
                new Module("Feladatok", VbaModuleKind.Standard, """
                    Option Explicit

                    ' Összeadja a hónapokat, és a végükre odaírja az eredményt.
                    Sub Összesít()
                        Dim sor As Long, összeg As Double
                        sor = 2
                        Do While Cells(sor, 3).Value <> ""
                            összeg = összeg + Cells(sor, 3).Value
                            sor = sor + 1
                        Loop
                        Cells(sor, 1).Value = "Összesen"
                        With Cells(sor, 3)
                            .Formula = "=SUM(C2:C" & sor - 1 & ")"
                            .Font.Bold = True
                            .Interior.Color = RGB(255, 242, 204)
                        End With
                        MsgBox "Összesen: " & összeg & " Ft", vbInformation, "Kész"
                    End Sub

                    Sub Áremelés()
                        Dim százalék As Variant, c As Range
                        százalék = Application.InputBox("Hány százalékkal emeljem az összegeket?", "Áremelés", 10, Type:=1)
                        If VarType(százalék) = vbBoolean Then Exit Sub
                        If MsgBox("Biztosan emeljem " & százalék & "%-kal?", vbYesNo + vbQuestion + vbDefaultButton2) = vbNo Then Exit Sub
                        For Each c In Range("C2", Cells(Rows.Count, 3).End(xlUp))
                            c.Value = Round(c.Value * (1 + százalék / 100), 0)
                        Next c
                        Worksheets.Add(After:=ActiveSheet).Name = "Emelés"
                        Range("A1").Value = "Kész"
                        Range("B2:C3").Select
                    End Sub

                    Sub Elromlik()
                        Range("A1").Value = "átírva"
                        Worksheets("Nincs ilyen").Range("A1").Value = 1
                    End Sub

                    Sub Végtelen()
                        Do
                            Range("E1").Value = Range("E1").Value + 1
                            Application.StatusBar = "Számolok, türelem…"
                        Loop
                    End Sub

                    Sub Levél()
                        Range("A1").Value = "Levél"
                        CreateObject("Outlook.Application").CreateItem(0).Display
                    End Sub

                    Function Duplája(x)
                        Duplája = 2 * x
                    End Function
                    """.ReplaceLineEndings("\n")),
            ],
        }.Build(), [("Összesítés", "[0]!Összesít"), ("Levél küldése", "[0]!Levél"), ("Régi gomb", "[0]!NincsIlyen")], fill: Costs, old: ("Áremelés", "[0]!Áremelés"));

    /// <summary>What starts by itself in Excel: some of it does here, too, once it is agreed to, some never does. And macros that want another workbook.</summary>
    public static byte[] Starting() => Workbook(
        new VbaSample
        {
            Modules =
            [
                new Module("ThisWorkbook", VbaModuleKind.Document, """
                    Private Sub Workbook_Open()
                        Range("J1").Value = "megnyílt"
                    End Sub
                    Private Sub Workbook_SheetChange(ByVal Sh As Object, ByVal Target As Range)
                        If Target.Column = 5 Then Range("J3").Value = Range("J3").Value + 1
                    End Sub
                    Private Sub Workbook_BeforeClose(Cancel As Boolean)
                        Cancel = True
                        Range("J4").Value = "nem engedem"
                    End Sub
                    Private Sub Workbook_BeforeSave(ByVal SaveAsUI As Boolean, Cancel As Boolean)
                        Cancel = True
                        Range("J5").Value = "nem engedem"
                    End Sub
                    Private Sub Workbook_BeforePrint(Cancel As Boolean)
                        Shell "notepad.exe"
                    End Sub
                    """.ReplaceLineEndings("\n")),
                new Module("Munka1", VbaModuleKind.Document, """
                    Private Sub Worksheet_Change(ByVal Target As Range)
                        If Target.Column <> 5 Then Exit Sub
                        Select Case Target.Cells(1, 1).Value
                            Case "hiba": Range("F9").Value = "félbemaradt": Worksheets("Nincs ilyen").Activate
                            Case "kör": Target.Value = "kör"
                            Case "végtelen": Do: Range("F9").Value = Range("F9").Value + 1: Loop
                            Case "ki": Application.EnableEvents = False
                            Case "kérdez": Target.Offset(0, 1).Value = InputBox("Mennyi legyen?")
                            Case "másik": Target.Offset(0, 1).Value = Workbooks("Másik.xlsx").Worksheets(1).Range("A1").Value
                            Case Else: Target.Offset(0, 1).Value = "írta: " & Target.Cells(1, 1).Value & " " & ActiveCell.Address(False, False)
                        End Select
                    End Sub
                    Private Sub Worksheet_SelectionChange(ByVal Target As Range)
                        Range("J6").Value = "kijelölve"
                    End Sub
                    """.ReplaceLineEndings("\n")),
                new Module("Feladatok", VbaModuleKind.Standard, """
                    Sub Auto_Open()
                        Range("J2").Value = Range("J1").Value & " utána"
                    End Sub
                    Sub Ír()
                        Range("E8").Value = "makró"
                    End Sub
                    Sub Olvas()
                        Range("B9").Value = Workbooks("Másik.xlsx").Worksheets(1).Range("A1").Value
                    End Sub
                    Sub Átír()
                        Dim w As Workbook
                        Set w = Workbooks("Másik.xlsx")
                        w.Worksheets(1).Range("A1").Value = "átírta"
                        Range("B8").Value = w.Name
                        If Range("B7").Value = "áll" Then MsgBox "Itt tartok"
                        w.Worksheets(1).Range("A2").Value = 12345678901#
                    End Sub
                    Sub Nincs()
                        Range("B9").Value = Workbooks("Nincs meg.xlsx").Worksheets(1).Range("A1").Value
                    End Sub
                    """.ReplaceLineEndings("\n")),
            ],
        }.Build(), [("Ír", "[0]!Ír"), ("Olvas", "[0]!Olvas"), ("Átír", "[0]!Átír"), ("Nincs", "[0]!Nincs")], fill: book =>
        {
            Costs(book);
            Named(book);
        });

    /// <summary>Without this name nobody can tell which sheet a module belongs to.</summary>
    private static void Named(Workbook book) => book.History.Run("undo.format", () => book.SetXml(book.Sheets[0], "sheetPr", new System.Xml.Linq.XElement(Sheet.Ns + "sheetPr", new System.Xml.Linq.XAttribute("codeName", "Munka1"))));

    /// <summary>Macros that start by themselves and take their time, ask, or move what they were started for; and some that want another workbook in the middle of their work. With a table for the form.</summary>
    public static byte[] Corners() => Workbook(
        new VbaSample
        {
            Modules =
            [
                new Module("ThisWorkbook", VbaModuleKind.Document, ""),
                new Module("Munka1", VbaModuleKind.Document, """
                    Private Sub Worksheet_Change(ByVal Target As Range)
                        If Target.Column <> 5 Then Exit Sub
                        Select Case Target.Cells(1, 1).Value
                            Case "lassú": Vár 0.4: Target.Offset(0, 1).Value = "kész"
                            Case "húsz": Vár 0.02: Target.Offset(0, 1).Value = "kész"
                            Case "végtelen": Do: Target.Offset(0, 1).Value = Rnd: Loop
                            Case "töröl": Target.EntireRow.Delete
                            Case "végére": Application.EnableEvents = False: Target.EntireRow.Range("A1:F1").Copy Range("A60"): Range("A" & Target.Row & ":F" & Target.Row).Value = Range("A44:F44").Value: Range("A60:F60").Copy Range("A44"): Range("A60:F60").Clear: Application.EnableEvents = True
                            Case "lap": ActiveSheet.Range("G30").Value = "ide"
                            Case "kérdez": Target.Offset(0, 1).Value = InputBox("Mennyi legyen?")
                            Case "másik": Target.Offset(0, 1).Value = Workbooks("Másik.xlsx").Worksheets(1).Range("A1").Value
                            Case "húszas", ""
                            Case Else: Target.Offset(0, 1).Value = "írta: " & Target.Cells(1, 1).Value
                        End Select
                    End Sub
                    Private Sub Vár(ByVal n As Double)
                        Dim t
                        t = Timer
                        Do While Timer < t + n
                        Loop
                    End Sub
                    """.ReplaceLineEndings("\n")),
                new Module("Feladatok", VbaModuleKind.Standard, """
                    Sub Olvas()
                        Range("B9").Value = Workbooks("Másik.xlsx").Worksheets(1).Range("A1").Value
                    End Sub
                    Sub Később()
                        Dim t
                        t = Timer
                        Do While Timer < t + 1
                        Loop
                        Range("B9").Value = Workbooks("Másik.xlsx").Worksheets(1).Range("A1").Value
                        t = Timer
                        Do While Timer < t + 1.5
                        Loop
                        Range("B10").Value = "vége"
                    End Sub
                    Sub Átír()
                        Dim w As Workbook
                        Set w = Workbooks("Másik.xlsx")
                        w.Worksheets(1).Range("A1").Value = "félig"
                        MsgBox "Itt tartok"
                        w.Worksheets(1).Range("A2").Value = "egészen"
                    End Sub
                    """.ReplaceLineEndings("\n")),
            ],
        }.Build(), [("Olvas", "[0]!Olvas"), ("Később", "[0]!Később"), ("Átír", "[0]!Átír")], fill: book =>
        {
            var ed = new Matrix.Sheets.Editing.Editor(book);
            string[][] rows = [["Név", "Város", "Kor", "Ár", "Állapot", "Megjegyzés"], ["Anna", "Pécs", "1", "10", "él", "a"], ["Béla", "Győr", "2", "20", "él", "b"], ["Csaba", "Vác", "3", "30", "él", "c"], ["Dóra", "Eger", "4", "40", "él", "d"]];
            for (var r = 0; r < rows.Length; r++)
            {
                for (var c = 0; c < 6; c++)
                {
                    ed.SetInput(book.Sheets[0], r + 39, c, rows[r][c]);
                }
            }
            ed.MakeTable(book.Sheets[0], new Area(39, 0, 43, 5), true);
            Named(book);
        });

    /// <summary>A window that opens when the file does, and whose button keeps what it has done.</summary>
    public static byte[] CornersWithWindow() => Workbook(new VbaSample
    {
        Modules =
        [
            new Module("ThisWorkbook", VbaModuleKind.Document, "Private Sub Workbook_Open()\nAblak.Show\nEnd Sub"),
            new Module("Munka1", VbaModuleKind.Document, "Private Sub Worksheet_Change(ByVal Target As Range)\nEnd Sub"),
            new Module("Ablak", VbaModuleKind.Form, "Private Sub ok_Click()\nRange(\"A1\").Value = \"rögzítve\"\nEnd Sub") { Look = new FormSample { Caption = "Ablak", Width = 6000, Height = 2500 }.Put("CommandButton", "ok", caption: "Rögzít") },
        ],
    }.Build(), fill: Named);

    /// <summary>As long as the editor of Excel allows, and with a line that is much too long.</summary>
    public static byte[] Large() => Workbook(new VbaSample
    {
        Modules = [new Module("Hosszú", VbaModuleKind.Standard, string.Concat(Enumerable.Range(0, 13_000).Select(i => $"Sub Makró{i}()\n    ' A {i}. a sok közül\n    Range(\"A{i + 1}\").Value = {i} + 1\nEnd Sub\n\n"))), new Module("Széles", VbaModuleKind.Standard, "Sub Széles()\n    x = \"" + new string('a', 900_000) + "\"\nEnd Sub")],
    }.Build());

    public static byte[] Broken() => Workbook([.. Enumerable.Repeat((byte)0x5A, 5000)]);

    /// <summary>What Excel leaves when all macros have been deleted.</summary>
    public static byte[] Hollow() => Workbook(new VbaSample { Modules = [new Module("ThisWorkbook", VbaModuleKind.Document, ""), new Module("Munka1", VbaModuleKind.Document, "Option Explicit")] }.Build());

    // ---- A workbook around it ----

    private static string OldButton(string text, int row) =>
        "<mc:AlternateContent xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"><mc:Choice xmlns:a14=\"http://schemas.microsoft.com/office/drawing/2010/main\" Requires=\"a14\">"
        + $"<xdr:twoCellAnchor><xdr:from><xdr:col>7</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{row + 1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>9</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{row + 3}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>"
        + "<xdr:sp macro=\"\" textlink=\"\"><xdr:nvSpPr><xdr:cNvPr id=\"1025\" name=\"Button 1\" hidden=\"1\"><a:extLst><a:ext uri=\"{63B3BB69-23CF-44E3-9099-C40C66FF867C}\"><a14:compatExt spid=\"_x0000_s1025\"/></a:ext></a:extLst></xdr:cNvPr><xdr:cNvSpPr/></xdr:nvSpPr>"
        + "<xdr:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></xdr:spPr>"
        + $"<xdr:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"hu-HU\"/><a:t>{text}</a:t></a:r></a:p></xdr:txBody></xdr:sp><xdr:clientData fPrintsWithSheet=\"0\"/></xdr:twoCellAnchor></mc:Choice><mc:Fallback/></mc:AlternateContent>";

    private const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private const string Shapes = "http://schemas.openxmlformats.org/drawingml/2006/main";

    /// <summary>A workbook with these macros.</summary>
    /// <param name="project">The part.</param>
    /// <param name="buttons">Buttons on the first sheet: the text, and the macro as the file names it.</param>
    /// <param name="ribbon">The buttons it puts into the window of Excel.</param>
    /// <param name="fill">What else is in it.</param>
    /// <param name="old">A button as the "Developer" tab of Excel makes it, below the others.</param>
    public static byte[] Workbook(byte[] project, (string Text, string Macro)[]? buttons = null, string? ribbon = null, Action<Workbook>? fill = null, (string Text, string Macro)? old = null)
    {
        var book = Matrix.Sheets.Model.Workbook.Create(CultureInfo.GetCultureInfo("hu-HU"), "Költségek");
        fill?.Invoke(book);
        var p = OoxmlPackage.Read(XlsxWriter.Write(book, XlsxKind.MacroWorkbook));
        p.Set("xl/vbaProject.bin", project, "application/vnd.ms-office.vbaProject");
        p.AddRel(p.MainPart!, "http://schemas.microsoft.com/office/2006/relationships/vbaProject", "xl/vbaProject.bin");
        if (buttons is not null)
        {
            var sheet = p.RelOfKind(p.MainPart!, "worksheet")!.Target;
            p.Set("xl/drawings/drawing9.xml", Encoding.UTF8.GetBytes($"<xdr:wsDr xmlns:xdr=\"{Drawing}\" xmlns:a=\"{Shapes}\">" + string.Concat(buttons.Select((b, i) =>
                $"<xdr:twoCellAnchor><xdr:from><xdr:col>7</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{(i * 3) + 1}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from><xdr:to><xdr:col>9</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{(i * 3) + 3}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>"
                + $"<xdr:sp macro=\"{b.Macro}\" textlink=\"\"><xdr:nvSpPr><xdr:cNvPr id=\"{i + 2}\" name=\"Gomb {i + 1}\"/><xdr:cNvSpPr/></xdr:nvSpPr><xdr:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"1200000\" cy=\"380000\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></xdr:spPr>"
                + $"<xdr:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"hu-HU\"/><a:t>{b.Text}</a:t></a:r></a:p></xdr:txBody></xdr:sp><xdr:clientData/></xdr:twoCellAnchor>")) + (old is null ? "" : OldButton(old.Value.Text, buttons.Length * 3)) + "</xdr:wsDr>"), "application/vnd.openxmlformats-officedocument.drawing+xml");
            var id = p.AddRel(sheet, OoxmlPackage.OfficeRel + "/drawing", "xl/drawings/drawing9.xml");
            var xml = p.Xml(sheet)!;
            xml.Element(Sheet.Ns + "pageMargins")!.AddAfterSelf(new System.Xml.Linq.XElement(Sheet.Ns + "drawing", new System.Xml.Linq.XAttribute(Sheet.RelNs + "id", id)));
            if (old is var (_, called))
            {
                p.Set("xl/ctrlProps/ctrlProp1.xml", Encoding.UTF8.GetBytes("<formControlPr xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\" objectType=\"Button\" lockText=\"1\"/>"), "application/vnd.ms-excel.controlproperties+xml");
                var control = p.AddRel(sheet, OoxmlPackage.OfficeRel + "/ctrlProp", "xl/ctrlProps/ctrlProp1.xml");
                xml.Element(Sheet.Ns + "drawing")!.AddAfterSelf(System.Xml.Linq.XElement.Parse(
                    $"<mc:AlternateContent xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"><mc:Choice xmlns:x14=\"http://schemas.microsoft.com/office/spreadsheetml/2009/9/main\" Requires=\"x14\"><controls xmlns=\"{Sheet.Ns}\" xmlns:r=\"{Sheet.RelNs}\"><control shapeId=\"1025\" r:id=\"{control}\" name=\"Button 1\">"
                    + $"<controlPr defaultSize=\"0\" print=\"0\" autoFill=\"0\" autoPict=\"0\" macro=\"{called}\"><anchor moveWithCells=\"1\" sizeWithCells=\"1\"><from><xdr:col xmlns:xdr=\"{Drawing}\">7</xdr:col></from></anchor></controlPr></control></controls></mc:Choice></mc:AlternateContent>"));
            }
            p.Set(sheet, xml);
        }
        if (ribbon is not null)
        {
            p.Set("customUI/customUI.xml", Encoding.UTF8.GetBytes(ribbon), "application/xml");
            p.AddRel("", "http://schemas.microsoft.com/office/2006/relationships/ui/extensibility", "customUI/customUI.xml");
        }
        return p.ToBytes();
    }
}
