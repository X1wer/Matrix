// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using System.Text;
using Matrix.Common.Files;
using Matrix.Shell;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace Matrix.Tests;

/// <summary>Where an address in a file may lead: nowhere but to the disks of this computer, and nothing else is even asked for.</summary>
public class LocalPlaceTests
{
    /// <summary>A computer that notes every question, and knows what would lead out of it.</summary>
    private sealed class FakeDisk : IDisk
    {
        public Dictionary<char, string> Letters { get; } = new() { ['C'] = @"\Device\HarddiskVolume3", ['D'] = @"\Device\HarddiskVolume7", ['E'] = @"\Device\CdRom0", ['Z'] = @"\Device\LanmanRedirector\;Z:000000000001a2b3\server\share", ['Y'] = @"\Device\Mup\;LanmanRedirector\;Y:0\server\share",
            ['W'] = @"\Device\WebDavRedirector\;W:0\example.org@SSL\DavWWWRoot", ['S'] = @"\??\C:\Data\Money", ['T'] = @"\??\UNC\server\share", ['V'] = @"\Device\Volume{0b6d7f6a-1111-2222-3333-444455556666}", ['X'] = @"\Device\VBoxMiniRdr\;X:\vboxsvr\x", ['L'] = @"\??\L:\again" };

        public Dictionary<string, DiskEntry> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Asked { get; } = [];

        public FakeDisk With(params string[] files)
        {
            foreach (var f in files)
            {
                var parts = f.Split('\\');
                for (var i = 2; i <= parts.Length; i++)
                {
                    Entries.TryAdd(string.Join('\\', parts.Take(i)), new DiskEntry(i < parts.Length));
                }
            }
            return this;
        }

        public string? DeviceOf(char letter) => Letters.GetValueOrDefault(letter);

        public DiskEntry? Look(string path)
        {
            Asked.Add(path);
            // The one thing that must never happen: a question that Windows would pass on to another computer, or that follows a link.
            Assert.Matches(@"^[A-Z]:\\[^\\]", path);
            Assert.DoesNotContain(Letters.GetValueOrDefault(path[0]) ?? "", new[] { "Redirector", "Mup", "UNC", "MiniRdr" }.Where(n => (Letters.GetValueOrDefault(path[0]) ?? "").Contains(n)).Select(_ => Letters[path[0]]));
            for (var up = path[..path.LastIndexOf('\\')]; up.Length > 2; up = up[..up.LastIndexOf('\\')])
            {
                Assert.True(((Entries.GetValueOrDefault(up)?.Tag ?? 0) & 0x20000000) == 0 || Entries[up].Target?.StartsWith(@"\??\Volume{") == true, path + " goes through the link " + up);
            }
            return Entries.GetValueOrDefault(path);
        }
    }

    private const string Home = @"C:\Users\Nagyi\Documents";

    /// <summary>Whatever it is written like: it is another computer, and nobody is asked anything.</summary>
    [Theory]
    [InlineData(@"\\server\share\a.xlsx", PlaceProblem.Network)]
    [InlineData("//server/share/a.xlsx", PlaceProblem.Network)]
    [InlineData(@"\/server\share\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"  \\server\share\a.xlsx  ", PlaceProblem.Network)]
    [InlineData("%5C%5Cserver%5Cshare%5Ca.xlsx", PlaceProblem.Network)]
    [InlineData(@"\\?\UNC\server\share\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"\\?\C:\Data\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"\\.\C:\Data\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"\\.\pipe\a", PlaceProblem.Network)]
    [InlineData(@"\\127.0.0.1\c$\Data\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"\\localhost\c$\Data\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"\\server@SSL\DavWWWRoot\a.xlsx", PlaceProblem.Network)]
    [InlineData("file://server/share/a.xlsx", PlaceProblem.Network)]
    [InlineData("file:////server/share/a.xlsx", PlaceProblem.Network)]
    [InlineData("file://///server/share/a.xlsx", PlaceProblem.Network)]
    [InlineData(@"file:///\\server\share\a.xlsx", PlaceProblem.Network)]
    [InlineData("file://localhost/C:/Data/a.xlsx", PlaceProblem.Network)]
    [InlineData(@"file:\\server\share\a.xlsx", PlaceProblem.Network)]
    [InlineData("FILE:///%5C%5Cserver/share/a.xlsx", PlaceProblem.Network)]
    [InlineData("http://example.org/a.xlsx", PlaceProblem.Web)]
    [InlineData("https://example.org/a.xlsx", PlaceProblem.Web)]
    [InlineData("HTTPS://example.org/a.xlsx", PlaceProblem.Web)]
    [InlineData("ftp://example.org/a.xlsx", PlaceProblem.Web)]
    [InlineData("ms-excel:ofe|u|https://example.org/a.xlsx", PlaceProblem.Web)]
    [InlineData("search-ms:query=a", PlaceProblem.Web)]
    [InlineData("https:a.xlsx", PlaceProblem.Web)]
    [InlineData(@"Z:\a.xlsx", PlaceProblem.Network)]
    [InlineData("file:///Z:/a.xlsx", PlaceProblem.Network)]
    [InlineData(@"y:\Data\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"W:\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"T:\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"X:\a.xlsx", PlaceProblem.Network)]
    [InlineData(@"V:\a.xlsx", PlaceProblem.Drive)]
    [InlineData(@"L:\a.xlsx", PlaceProblem.Odd)]
    [InlineData(@"Q:\a.xlsx", PlaceProblem.Missing)]
    [InlineData(@"C:a.xlsx", PlaceProblem.Odd)]
    [InlineData(@"C:\Data\a.xlsx:other", PlaceProblem.Odd)]
    [InlineData(@"C:\Data\NUL", PlaceProblem.Odd)]
    [InlineData(@"C:\Data\con.xlsx", PlaceProblem.Odd)]
    [InlineData(@"COM1", PlaceProblem.Odd)]
    [InlineData(@"C:\Data\lpt¹.xlsx", PlaceProblem.Odd)]
    [InlineData(@"C:\Data.\a.xlsx", PlaceProblem.Odd)]
    [InlineData(@"C:\Data \a.xlsx", PlaceProblem.Odd)]
    [InlineData(@"C:\??\UNC\server\share\a.xlsx", PlaceProblem.Odd)]
    [InlineData(@"\??\UNC\server\share\a.xlsx", PlaceProblem.Odd)]
    [InlineData("C:\\Data\\a\u0007.xlsx", PlaceProblem.Odd)]
    [InlineData("C:\\Data\\a.xlsx%00.txt", PlaceProblem.Odd)]
    [InlineData("C:\\Data\\xslx.%E2%80%AEexe", PlaceProblem.Odd)]
    [InlineData("%0A%5C%5Cserver%5Cshare", PlaceProblem.Network)]
    [InlineData("", PlaceProblem.Nowhere)]
    [InlineData("   ", PlaceProblem.Nowhere)]
    [InlineData(@"C:\", PlaceProblem.Odd)]
    [InlineData("..", PlaceProblem.Odd)]
    public void NothingIsAskedAboutOtherPlaces(string address, PlaceProblem why)
    {
        var disk = new FakeDisk().With(@"C:\Data\a.xlsx", Home + @"\a.xlsx");
        // The folder of the document is the root of a disk in the last case: then ".." has nowhere to go.
        var place = LocalPlaces.Find(address, address == ".." ? @"C:\" : Home, disk);
        Assert.Equal((why, false), (place.Problem, place.CanRead));
        Assert.Empty(disk.Asked);
    }

    [Theory]
    [InlineData("a.xlsx", Home + @"\a.xlsx")]
    [InlineData("./a.xlsx", Home + @"\a.xlsx")]
    [InlineData("../../a.xlsx", @"C:\Users\a.xlsx")]
    [InlineData("../../../../../../a.xlsx", @"C:\a.xlsx")]
    [InlineData("Csal%C3%A1di%20p%C3%A9nz/a%201.xlsx", Home + @"\Családi pénz\a 1.xlsx")]
    [InlineData("/Data/a.xlsx", @"C:\Data\a.xlsx")]
    [InlineData(@"file:///C:\Data\a.xlsx", @"C:\Data\a.xlsx")]
    [InlineData("file:///c:/Data/a.xlsx", @"C:\Data\a.xlsx")]
    [InlineData(@"C:\Data\\server\share\a.xlsx", @"C:\Data\server\share\a.xlsx")]
    [InlineData(@"C:\Data\..\..\\\server\a.xlsx", @"C:\server\a.xlsx")]
    [InlineData("100%25.xlsx", Home + @"\100%.xlsx")]
    [InlineData("%255C%255Cserver.xlsx", Home + @"\%5C%5Cserver.xlsx")]
    [InlineData(@"D:\a.xlsx", @"D:\a.xlsx")]
    [InlineData(@"E:\a.xlsx", @"E:\a.xlsx")]
    public void PlacesOnTheDisksAreFound(string address, string path)
    {
        var disk = new FakeDisk().With(path);
        var place = LocalPlaces.Find(address, Home, disk);
        Assert.Equal((path, path, PlaceProblem.None, true), (place.Path, place.Real, place.Problem, place.CanRead));
        // And when it is not there, that is all that is said.
        Assert.Equal((path, PlaceProblem.Missing), LocalPlaces.Find(address, Home, new FakeDisk()) is var gone ? (gone.Path, gone.Problem) : default);
    }

    [Theory]
    [InlineData(@"\\nas\papers")]
    [InlineData("//nas/papers")]
    [InlineData(@"Z:\papers")]
    public void AFileBesideOneOnTheNetworkIsOnTheNetwork(string folder)
    {
        var disk = new FakeDisk();
        Assert.Equal(PlaceProblem.Network, LocalPlaces.Find("a.xlsx", folder, disk).Problem);
        Assert.Equal(PlaceProblem.Network, LocalPlaces.Find("/a.xlsx", folder, disk).Problem);
        Assert.Empty(disk.Asked);
        Assert.Equal(PlaceProblem.Nowhere, LocalPlaces.Find("a.xlsx", null, disk).Problem);
        Assert.Equal(PlaceProblem.Nowhere, LocalPlaces.Find("a.xlsx", "Documents", disk).Problem);
    }

    [Theory]
    [InlineData(0xA0000003, @"\??\UNC\server\share", false, PlaceProblem.Network)]
    [InlineData(0xA000000C, @"\??\UNC\server\share", false, PlaceProblem.Network)]
    [InlineData(0xA000000C, @"\\server\share", false, PlaceProblem.Network)]
    [InlineData(0xA000000C, @"\\server\share", true, PlaceProblem.Network)]
    [InlineData(0xA000000C, @"//server/share", true, PlaceProblem.Network)]
    [InlineData(0xA000000C, @"\??\Z:\share", false, PlaceProblem.Network)]
    [InlineData(0xA0000003, @"\??\GLOBALROOT\Device\Mup\server\share", false, PlaceProblem.Odd)]
    [InlineData(0xA000001D, null, false, PlaceProblem.Odd)]
    [InlineData(0xA0000003, null, false, PlaceProblem.Odd)]
    public void LinksAreReadAndNotFollowed(uint tag, string? target, bool isRelative, PlaceProblem why)
    {
        var disk = new FakeDisk().With(@"C:\Data\a.xlsx");
        disk.Entries[@"C:\Data\There"] = new DiskEntry(true, false, tag, target, isRelative);
        disk.Entries[@"C:\Data\b.xlsx"] = new DiskEntry(false, false, tag, target, isRelative);
        Assert.Equal(why, LocalPlaces.Find(@"C:\Data\There\a.xlsx", null, disk).Problem);
        Assert.Equal(why, LocalPlaces.Find(@"C:\Data\b.xlsx", null, disk).Problem);
        Assert.DoesNotContain(@"C:\Data\There\a.xlsx", disk.Asked);
    }

    [Fact]
    public void LinksOnTheDisksLeadOn()
    {
        var disk = new FakeDisk().With(@"D:\Papers\2026\a.xlsx", @"C:\Data\Money\b.xlsx");
        disk.Entries[@"C:\Data\Old"] = new DiskEntry(true, false, 0xA0000003, @"\??\D:\Papers");
        disk.Entries[@"C:\Data\Now"] = new DiskEntry(true, false, 0xA000000C, @"Old\2026", true);
        disk.Entries[@"C:\Data\c.xlsx"] = new DiskEntry(false, false, 0xA000000C, @"Money\b.xlsx", true);
        disk.Entries[@"C:\Data\Disk"] = new DiskEntry(true, false, 0xA0000003, @"\??\Volume{0b6d7f6a-1111-2222-3333-444455556666}\");
        disk.With(@"C:\Data\Disk\d.xlsx");
        foreach (var (at, real) in new[] { (@"C:\Data\Old\2026\a.xlsx", @"D:\Papers\2026\a.xlsx"), (@"C:\Data\Now\a.xlsx", @"D:\Papers\2026\a.xlsx"), (@"C:\Data\c.xlsx", @"C:\Data\Money\b.xlsx"), (@"S:\b.xlsx", @"C:\Data\Money\b.xlsx"), (@"C:\Data\Disk\d.xlsx", @"C:\Data\Disk\d.xlsx") })
        {
            // The user is shown both: what the file says, and what would be read.
            Assert.Equal((at, real, PlaceProblem.None), LocalPlaces.Find(at, null, disk) is var p ? (p.Path, p.Real, p.Problem) : default);
        }
        // Only a disk as a whole: of a folder on it nobody would see what lies on the way.
        foreach (var target in new[] { @"\??\Volume{0b6d7f6a-1111-2222-3333-444455556666}\Folder", @"\??\Volume{0b6d7f6a-1111-2222-3333-444455556666}\..\x\", @"\??\Volume{x}\", @"\??\Volume{", @"\??\Volume{\\server\share\34-1234-123456789012}\" })
        {
            disk.Entries[@"C:\Data\Far"] = new DiskEntry(true, false, 0xA0000003, target);
            Assert.Equal(PlaceProblem.Odd, LocalPlaces.Find(@"C:\Data\Far\a.xlsx", null, disk).Problem);
            Assert.DoesNotContain(@"C:\Data\Far\a.xlsx", disk.Asked);
        }
        disk.Entries[@"C:\Data\Round"] = new DiskEntry(true, false, 0xA000000C, "Round", true);
        Assert.Equal(PlaceProblem.Odd, LocalPlaces.Find(@"C:\Data\Round\a.xlsx", null, disk).Problem);
    }

    /// <summary>OneDrive and its like show files that are elsewhere: opening one would fetch it.</summary>
    [Fact]
    public void WhatIsOnlyInACloudIsNotFetched()
    {
        var disk = new FakeDisk().With(@"C:\OneDrive\Papers\a.xlsx", @"C:\OneDrive\Papers\here.xlsx");
        disk.Entries[@"C:\OneDrive"] = new DiskEntry(true, false, 0x9000601A);
        disk.Entries[@"C:\OneDrive\Papers\a.xlsx"] = new DiskEntry(false, true, 0x9000601A);
        disk.Entries[@"C:\OneDrive\Papers\here.xlsx"] = new DiskEntry(false, false, 0x9000701A);
        Assert.Equal(PlaceProblem.OnlyInCloud, LocalPlaces.Find(@"C:\OneDrive\Papers\a.xlsx", null, disk).Problem);
        Assert.True(LocalPlaces.Find(@"C:\OneDrive\Papers\here.xlsx", null, disk).CanRead);
        disk.Entries[@"C:\OneDrive\Papers"] = new DiskEntry(true, true, 0x9000601A);
        disk.Asked.Clear();
        Assert.Equal(PlaceProblem.OnlyInCloud, LocalPlaces.Find(@"C:\OneDrive\Papers\here.xlsx", null, disk).Problem);
        Assert.DoesNotContain(@"C:\OneDrive\Papers\here.xlsx", disk.Asked);
    }

    /// <summary>However an address is put together, only disks are asked, and never through a link.</summary>
    [Fact]
    public void AddressesMadeOfPiecesLeadNowhereElse()
    {
        string[] pieces = [@"\", "/", @"\\", "C:", "Z:", "file:", "file:///", "http://", "..", ".", "a.xlsx", "Data", "server", "UNC", "?", "??", "%5C", "%2F", "%3A", "%25", " ", ".", ":", "There", "Now", "NUL", "\t", "é", "$", "@SSL", "|", ((char)0x202E).ToString(), "S:", "T:"];
        var random = new Random(40);
        var read = 0;
        for (var i = 0; i < 60_000; i++)
        {
            var disk = new FakeDisk().With(@"C:\Data\a.xlsx", Home + @"\a.xlsx", @"C:\a.xlsx", @"C:\Data\Money\a.xlsx");
            disk.Entries[@"C:\Data\There"] = new DiskEntry(true, false, 0xA0000003, @"\??\UNC\server\share");
            disk.Entries[@"C:\There"] = new DiskEntry(true, false, 0xA000000C, @"\\server\share");
            disk.Entries[@"C:\Now"] = new DiskEntry(true, false, 0xA000000C, "Data", true);
            var address = string.Concat(Enumerable.Range(0, random.Next(1, 9)).Select(_ => pieces[random.Next(pieces.Length)]));
            var place = LocalPlaces.Find(address, random.Next(4) switch { 0 => null, 1 => @"\\server\x", 2 => @"C:\", _ => Home }, disk);
            if (place.CanRead)
            {
                read++;
                Assert.Contains(place.Real, new[] { @"C:\Data\a.xlsx", Home + @"\a.xlsx", @"C:\a.xlsx", @"C:\Data\Money\a.xlsx" });
            }
        }
        Assert.True(read > 100, $"{read} found");
    }

    // ---- The real disk ----

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] give, uint giveSize, IntPtr take, uint takeSize, out uint taken, IntPtr overlapped);

    /// <summary>A folder that leads to another one: anybody can make such a thing, without any special right.</summary>
    internal static void MakeJunction(string at, string target)
    {
        Directory.CreateDirectory(at);
        using var folder = CreateFileW(at, 0x40000000, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        var name = Encoding.Unicode.GetBytes(target);
        using var data = new MemoryStream();
        using (var w = new BinaryWriter(data))
        {
            w.Write(0xA0000003u);
            w.Write((ushort)(name.Length + 12));
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)name.Length);
            w.Write((ushort)(name.Length + 2));
            w.Write((ushort)0);
            w.Write(name);
            w.Write(0);
        }
        Assert.True(DeviceIoControl(folder, 0x000900A4, data.ToArray(), (uint)data.ToArray().Length, IntPtr.Zero, 0, out _, IntPtr.Zero), "no junction: " + Marshal.GetLastWin32Error());
    }

    [Fact]
    public void TheDisksOfThisComputerAnswer()
    {
        var disk = new LocalDisk();
        var root = Path.Combine(Path.GetTempPath(), "matrix-places-" + Guid.NewGuid().ToString("N")[..8]);
        var folder = Path.Combine(root, "Családi pénz");
        Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder, "árak 1.xlsx");
            File.WriteAllBytes(file, [1, 2, 3, 4, 5]);
            Assert.StartsWith(@"\Device\", disk.DeviceOf(root[0]));
            Assert.Null(disk.DeviceOf('*'));
            var place = LocalPlaces.Find("../Csal%C3%A1di%20p%C3%A9nz/%C3%A1rak%201.xlsx", folder, disk);
            Assert.Equal((file, PlaceProblem.None), (place.Path, place.Problem));
            Assert.Equal([1, 2, 3, 4, 5], LocalDisk.Read(place.Real!));
            // Another program has it open for writing: that is Excel's usual way.
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                Assert.Equal(5, LocalDisk.Read(place.Real!).Length);
            }
            Assert.Equal(PlaceProblem.Missing, LocalPlaces.Find("nincs.xlsx", folder, disk).Problem);
            Assert.Equal(PlaceProblem.Missing, LocalPlaces.Find("nincs/a.xlsx", folder, disk).Problem);
            Assert.Equal(PlaceProblem.Missing, LocalPlaces.Find("../Csal%C3%A1di%20p%C3%A9nz", folder, disk).Problem);
            Assert.Throws<UnauthorizedAccessException>(() => LocalDisk.Read(folder));
            MakeJunction(Path.Combine(root, "ide"), @"\??\" + folder);
            place = LocalPlaces.Find("ide/%C3%A1rak%201.xlsx", root, disk);
            Assert.Equal((Path.Combine(root, @"ide\árak 1.xlsx"), file, PlaceProblem.None), (place.Path, place.Real, place.Problem));
            // To another computer: 192.0.2.0/24 belongs to nobody, and waiting for it would take many seconds.
            MakeJunction(Path.Combine(root, "oda"), @"\??\UNC\192.0.2.1\share");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(PlaceProblem.Network, LocalPlaces.Find("oda/a.xlsx", root, disk).Problem);
            Assert.Equal(PlaceProblem.Network, LocalPlaces.Find(@"\\192.0.2.1\share\a.xlsx", root, disk).Problem);
            Assert.True(clock.ElapsedMilliseconds < 1000, $"{clock.ElapsedMilliseconds} ms");
            // A shortcut is a file like any other: what it leads to is nobody's business.
            File.WriteAllBytes(Path.Combine(root, "a.xlsx.lnk"), [0x4C, 0, 0, 0]);
            Assert.Equal(Path.Combine(root, "a.xlsx.lnk"), LocalPlaces.Find("a.xlsx.lnk", root, disk).Real);
        }
        finally
        {
            foreach (var link in new[] { "ide", "oda" }.Select(n => Path.Combine(root, n)).Where(p => new DirectoryInfo(p).Attributes is not (FileAttributes)(-1)))
            {
                // Only the link goes, not what it leads to.
                Directory.Delete(link, false);
            }
            Directory.Delete(root, true);
        }
    }

    /// <summary>Signs nobody sees make a name look like another one.</summary>
    [Theory]
    [InlineData(0x202E)]
    [InlineData(0x200B)]
    [InlineData(0x3164)]
    [InlineData(0x2800)]
    [InlineData(0x034F)]
    [InlineData(0xE0041)]
    [InlineData(0xE0101)]
    [InlineData(0xD800)]
    public void HiddenSignsAreOdd(int sign)
    {
        var disk = new FakeDisk();
        Assert.Equal(PlaceProblem.Odd, LocalPlaces.Find(@"C:\Data\a" + (sign == 0xD800 ? ((char)sign).ToString() : char.ConvertFromUtf32(sign)) + ".xlsx", null, disk).Problem);
        Assert.Empty(disk.Asked);
        // Letters of others and small pictures are none of them.
        disk.With(@"C:\Data\Sázka " + char.ConvertFromUtf32(0x1F600) + char.ConvertFromUtf32(0x2600) + char.ConvertFromUtf32(0xFE0F) + " 東京.xlsx");
        Assert.All(disk.Entries.Keys.Where(k => k.EndsWith(".xlsx", StringComparison.Ordinal)).ToList(), k => Assert.Equal(PlaceProblem.None, LocalPlaces.Find(k, null, disk).Problem));
    }

    /// <summary>A document moves to another folder; what it reads does not.</summary>
    [Theory]
    [InlineData("a.xlsx", @"C:\Data", @"C:\Data\", null)]
    [InlineData("a.xlsx", @"C:\Data", @"D:\New", @"file:///C:\Data\a.xlsx")]
    [InlineData("My%20prices%25.xlsx", @"C:\My data", @"D:\New", @"file:///C:\My%20data\My%20prices%25.xlsx")]
    [InlineData("../Other/a.xlsx", @"C:\Data\Deep", @"D:\New", @"file:///C:\Data\Other\a.xlsx")]
    [InlineData("../Other/a.xlsx", @"C:\Data\Deep", @"C:\Data\Other", "a.xlsx")]
    [InlineData(@"..\..\..\a.xlsx", @"C:\Data", @"D:\New", @"file:///C:\a.xlsx")]
    [InlineData(@"\Top\a.xlsx", @"C:\Data", @"D:\New", @"file:///C:\Top\a.xlsx")]
    [InlineData(@"file:///C:\Data\a.xlsx", @"C:\Data", @"D:\New", null)]
    [InlineData("https://example.org/a.xlsx", @"C:\Data", @"D:\New", null)]
    [InlineData(@"\\server\share\a.xlsx", @"C:\Data", @"D:\New", null)]
    [InlineData("a.xlsx", @"\\server\share\Data", @"D:\New", @"file:///\\server\share\Data\a.xlsx")]
    [InlineData(@"..\..\..\a.xlsx", @"\\server\share\Data", @"D:\New", @"file:///\\server\share\a.xlsx")]
    [InlineData("a.xlsx", "", @"D:\New", null)]
    [InlineData("", @"C:\Data", @"D:\New", null)]
    [InlineData("..", @"C:\Data", @"D:\New", null)]
    public void AMovedDocumentReadsTheSameFile(string address, string from, string to, string? expected)
    {
        Assert.Equal(expected, LocalPlaces.Moved(address, from, to));
        if (expected is not null && !from.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var disk = new FakeDisk();
            Assert.Equal(LocalPlaces.Find(address, from, disk).Path, LocalPlaces.Find(expected, to, disk).Path, ignoreCase: true);
        }
    }
}
