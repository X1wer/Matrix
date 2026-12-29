// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Matrix.Common.Files;
using Xunit;

namespace Matrix.Tests;

/// <summary>Files with a password: the container, the encryption, and files that are damaged or mean harm.</summary>
public class ProtectionTests
{
    /// <summary>Few rounds, so that many files can be tried.</summary>
    private const int Few = 10;

    private static byte[] Bytes(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static byte[]? Open(byte[] file, string password) => ProtectedFile.Read(file).Open(password);

    private static OpenProblem Problem(Action action) => Assert.Throws<FileOpenException>(action).Problem;

    // ---- The container ----

    /// <summary>Windows itself has the last word on what a compound file is.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(9_000_000)]
    public void WhatIsWrittenIsAProperCompoundFile(int large)
    {
        var streams = new[] { 0, 1, 63, 64, 65, 4095, 4096, 4097, 70_000 }.Select((n, i) => (Path: (i % 3 == 0 ? "" : i % 3 == 1 ? "\x0006Hely/" : "\x0006Hely/Mélyebb/") + "Név" + i, Bytes: Bytes(n, i)))
            .Concat(Enumerable.Range(0, 20).Select(i => (Path: "Sok/" + new string('x', i % 5) + i, Bytes: Bytes(i * 7, i)))).ToList();
        if (large > 0)
        {
            // From seven megabytes on the table of the sectors needs a table itself.
            streams.Insert(3, ("Nagy", Bytes(large)));
        }
        var file = CompoundWriter.Write(streams);
        var read = CompoundFile.Read(file);
        foreach (var (path, bytes) in streams)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(read.Bytes(read.Find(path)!, int.MaxValue, out var isWhole)), path);
            Assert.True(isWhole);
            Assert.True(bytes.AsSpan().SequenceEqual(VbaSample.ReadByWindows(file, path)), "read by Windows: " + path);
        }
        Assert.Equal(streams.Count + 3, read.Entries.Count);
    }

    [Fact]
    public void AnEmptyContainerIsOne() => Assert.Empty(CompoundFile.Read(CompoundWriter.Write([])).Entries);

    // ---- There and back ----

    [Fact]
    public void WhatIsProtectedComesBack()
    {
        foreach (var length in new[] { 0, 1, 15, 16, 17, 4095, 4096, 4097, 8192, 100_001 })
        {
            var content = Bytes(length);
            var file = ProtectedFile.Make(content, "Jó jelszó", Few);
            Assert.True(ProtectedFile.IsOne(file));
            Assert.Equal(content, Open(file, "Jó jelszó"));
            Assert.Null(Open(file, "jó jelszó"));
        }
    }

    [Theory]
    [InlineData("a")]
    [InlineData(" szóköz elöl és hátul ")]
    [InlineData("Árvíztűrő tükörfúrógép")]
    [InlineData("Unlock 🔑 1234")]
    public void EveryLetterOfThePasswordCounts(string password)
    {
        var file = ProtectedFile.Make([1, 2, 3], password, Few);
        Assert.Equal([1, 2, 3], Open(file, password)!);
        Assert.All(new[] { "", password + " ", password.ToUpperInvariant() + "x", password[1..] }, other => Assert.Null(Open(file, other)));
    }

    [Fact]
    public void ThePasswordHasALength()
    {
        var longest = new string('ű', ProtectedFile.LongestPassword);
        Assert.Equal([7], Open(ProtectedFile.Make([7], longest, Few), longest)!);
        foreach (var bad in new[] { "", longest + "x" })
        {
            // The message must not hold it.
            var e = Assert.Throws<ArgumentException>(() => ProtectedFile.Make([7], bad, Few));
            Assert.True(bad.Length == 0 || !e.ToString().Contains(bad, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void NothingOfTheContentOrThePasswordCanBeSeen()
    {
        var content = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Titkos bankszámlaszám 1234. ", 2000)));
        byte[] a = ProtectedFile.Make(content, "Szőlőskert9", Few), b = ProtectedFile.Make(content, "Szőlőskert9", Few);
        foreach (var secret in new[] { "Titkos", "Szőlőskert9" })
        {
            Assert.All(new[] { Encoding.UTF8, Encoding.Unicode }, e => Assert.True(a.AsSpan().IndexOf(e.GetBytes(secret)) < 0));
        }
        // Salts and keys are new every time, and equal parts of the content do not look equal.
        static byte[] Data(byte[] file) => CompoundFile.Read(file) is var c ? c.Bytes(c.Find("EncryptedPackage")!, int.MaxValue, out _) : [];
        Assert.NotEqual(Data(a), Data(b));
        Assert.NotEqual(Data(a)[8..4104], Data(a)[4104..8200]);
    }

    /// <summary>What Excel writes itself today, and what it asks for.</summary>
    [Fact]
    public void ItIsDescribedAsOfficeDescribesIt()
    {
        var box = CompoundFile.Read(ProtectedFile.Make(Bytes(5000), "x"));
        var info = Encoding.UTF8.GetString(box.Bytes(box.Find("EncryptionInfo")!, 100_000, out _)[8..]);
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n<encryption xmlns=\"http://schemas.microsoft.com/office/2006/encryption\"", info, StringComparison.Ordinal);
        Assert.Contains("<keyData saltSize=\"16\" blockSize=\"16\" keyBits=\"256\" hashSize=\"64\" cipherAlgorithm=\"AES\" cipherChaining=\"ChainingModeCBC\" hashAlgorithm=\"SHA512\" saltValue=", info);
        Assert.Contains("spinCount=\"100000\"", info);
        Assert.Equal(["EncryptedPackage", "EncryptionInfo", "\x0006DataSpaces/DataSpaceInfo/StrongEncryptionDataSpace", "\x0006DataSpaces/DataSpaceMap", "\x0006DataSpaces/TransformInfo/StrongEncryptionTransform/\x0006Primary", "\x0006DataSpaces/Version"],
            box.Entries.Where(e => !e.IsStorage).Select(e => e.Path).OrderBy(p => p[0] == 6).ThenBy(p => p, StringComparer.Ordinal));
        Assert.Equal(76, box.Bytes(box.Find("\x0006DataSpaces/Version")!, 1000, out _).Length);
        Assert.Equal(112, box.Bytes(box.Find("\x0006DataSpaces/DataSpaceMap")!, 1000, out _).Length);
    }

    // ---- Office 2007 ----

    /// <summary>The older kind, written here by the words of the specification.</summary>
    internal static byte[] Older(byte[] content, string password, int bits = 128)
    {
        byte[] salt = Bytes(16, 9), check = Bytes(16, 10);
        var hash = SHA1.HashData([.. salt, .. Encoding.Unicode.GetBytes(password)]);
        for (var i = 0; i < 50_000; i++)
        {
            hash = SHA1.HashData([.. BitConverter.GetBytes(i), .. hash]);
        }
        hash = SHA1.HashData([.. hash, 0, 0, 0, 0]);
        byte[] Derived(byte with) => SHA1.HashData([.. Enumerable.Range(0, 64).Select(i => (byte)(i < 20 ? hash[i] ^ with : with))]);
        using var aes = Aes.Create();
        aes.Key = [.. Derived(0x36).Concat(Derived(0x5C)).Take(bits / 8)];
        byte[] name = [.. Encoding.Unicode.GetBytes("Microsoft Enhanced RSA and AES Cryptographic Provider"), 0, 0];
        byte[] N(int n) => BitConverter.GetBytes(n);
        byte[] header = [.. N(0x24), .. N(0), .. N(bits switch { 128 => 0x660E, 192 => 0x660F, _ => 0x6610 }), .. N(0x8004), .. N(bits), .. N(0x18), .. N(0), .. N(0), .. name];
        byte[] info = [3, 0, 2, 0, .. N(0x24), .. N(header.Length), .. header, .. N(16), .. salt, .. aes.EncryptEcb(check, PaddingMode.None), .. N(20), .. aes.EncryptEcb([.. SHA1.HashData(check), .. new byte[12]], PaddingMode.None)];
        byte[] data = [.. BitConverter.GetBytes(content.LongLength), .. aes.EncryptEcb([.. content, .. new byte[(16 - (content.Length % 16)) % 16]], PaddingMode.None)];
        return CompoundWriter.Write([("EncryptionInfo", info), ("EncryptedPackage", data)]);
    }

    [Theory]
    [InlineData(128)]
    [InlineData(192)]
    [InlineData(256)]
    public void FilesOfOffice2007AreRead(int bits)
    {
        var content = Bytes(10_001);
        var file = Older(content, "régi Jelszó", bits);
        Assert.Equal(content, Open(file, "régi Jelszó"));
        Assert.Null(Open(file, "régi jelszó"));
    }

    // ---- Files nobody has chosen a password for ----

    [Fact]
    public void TheWellKnownPasswordNeedsNoQuestion()
    {
        Assert.Equal([5, 6], ProtectedFile.Read(ProtectedFile.Make([5, 6], "VelvetSweatshop", Few)).OpenWithout()!);
        Assert.Null(ProtectedFile.Read(ProtectedFile.Make([5, 6], "más", Few)).OpenWithout());
    }

    // ---- What it is not, damage, bad intentions ----

    [Fact]
    public void OtherFilesAreNotTakenForProtectedOnes()
    {
        Assert.False(ProtectedFile.IsOne([]));
        Assert.False(ProtectedFile.IsOne(Bytes(5000)));
        Assert.False(ProtectedFile.IsOne(FullSample.Build()));
        // An old Excel file.
        Assert.False(ProtectedFile.IsOne(CompoundWriter.Write([("Workbook", Bytes(9000))])));
        // The beginning alone.
        Assert.False(ProtectedFile.IsOne([.. ProtectedFile.Make([1], "a", Few).AsSpan(0, 512)]));
    }

    private static byte[] With(byte[] file, Func<string, string> xml)
    {
        var box = CompoundFile.Read(file);
        var info = box.Bytes(box.Find("EncryptionInfo")!, 1 << 20, out _);
        return CompoundWriter.Write([("EncryptionInfo", [.. info.AsSpan(0, 8), .. Encoding.UTF8.GetBytes(xml(Encoding.UTF8.GetString(info.AsSpan(8))))]), ("EncryptedPackage", box.Bytes(box.Find("EncryptedPackage")!, int.MaxValue, out _))]);
    }

    [Fact]
    public void AProtectionThatIsNotKnownIsSaid()
    {
        var file = ProtectedFile.Make([1, 2, 3], "a", Few);
        Assert.Equal(OpenProblem.Encrypted, Problem(() => ProtectedFile.Read(With(file, x => x.Replace("\"AES\"", "\"RC2\"")))));
        Assert.Equal(OpenProblem.Encrypted, Problem(() => ProtectedFile.Read(With(file, x => x.Replace("ChainingModeCBC", "ChainingModeCFB")))));
        Assert.Equal(OpenProblem.Encrypted, Problem(() => ProtectedFile.Read(With(file, x => x.Replace("keyEncryptor/password", "keyEncryptor/certificate")))));
        // A company's rights management has the package, but no description of this kind.
        Assert.Equal(OpenProblem.Encrypted, Problem(() => ProtectedFile.Read(CompoundWriter.Write([("EncryptedPackage", Bytes(5000))]))));
        Assert.Equal(OpenProblem.Encrypted, Problem(() => ProtectedFile.Read(CompoundWriter.Write([("EncryptedPackage", Bytes(5000)), ("EncryptionInfo", [4, 0, 3, 0, 0, 0, 0, 0, 1, 2, 3])]))));
    }

    [Fact]
    public void TooManyRoundsAreNotEvenBegun()
    {
        var file = ProtectedFile.Make([1, 2, 3], "a", Few);
        foreach (var rounds in new[] { "10000001", "2000000000", "99999999999999", "-1", "sok", "" })
        {
            Assert.Equal(OpenProblem.Damaged, Problem(() => ProtectedFile.Read(With(file, x => x.Replace("spinCount=\"10\"", $"spinCount=\"{rounds}\"")))));
        }
    }

    [Fact]
    [Trait("Category", "Speed")]
    public void ManyRoundsCanBeStopped()
    {
        var file = ProtectedFile.Read(With(ProtectedFile.Make([1, 2, 3], "a", Few), x => x.Replace("spinCount=\"10\"", $"spinCount=\"{ProtectedFile.MostRounds}\"")));
        Assert.True(file.IsSlow);
        // It is not even tried without a password.
        Assert.Null(file.OpenWithout());
        using var stop = new CancellationTokenSource(50);
        var clock = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => file.Open("a", stop.Token));
        // All of them take many seconds.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), clock.Elapsed.ToString());
    }

    [Fact]
    public void AChangedContentIsNoticed()
    {
        var box = CompoundFile.Read(ProtectedFile.Make(Bytes(9000), "a", Few));
        byte[] info = box.Bytes(box.Find("EncryptionInfo")!, 1 << 20, out _), data = box.Bytes(box.Find("EncryptedPackage")!, int.MaxValue, out _);
        byte[] Again(byte[] d) => CompoundWriter.Write([("EncryptionInfo", info), ("EncryptedPackage", d)]);
        Assert.Equal(Bytes(9000), Open(Again(data), "a"));
        foreach (var at in new[] { 0, 8, 5000, data.Length - 1 })
        {
            var changed = (byte[])data.Clone();
            changed[at] ^= 1;
            Assert.Equal(OpenProblem.Damaged, Problem(() => Open(Again(changed), "a")));
        }
        Assert.Equal(OpenProblem.Damaged, Problem(() => Open(Again(data[..^16]), "a")));
        Assert.Equal(OpenProblem.Damaged, Problem(() => Open(Again(data[..5]), "a")));
        // A length that is not true, also in a file without a seal, which some programs write.
        var longer = (byte[])data.Clone();
        BinaryPrimitives.WriteInt64LittleEndian(longer, long.MaxValue);
        Assert.Equal(OpenProblem.Damaged, Problem(() => Open(Again(longer), "a")));
        var bare = With(Again(data), x => x[..x.IndexOf("<dataIntegrity", StringComparison.Ordinal)] + x[x.IndexOf("<keyEncryptors", StringComparison.Ordinal)..]);
        Assert.Equal(Bytes(9000), Open(bare, "a"));
    }

    /// <summary>Whatever is wrong with a file, it is told as a reason, or as a wrong password, and soon.</summary>
    [Fact]
    public void DamageNeverDoesHarm()
    {
        var random = new Random(4);
        var files = new[] { ProtectedFile.Make(Bytes(6000), "a", Few), With(ProtectedFile.Make(Bytes(300), "a", Few), x => x) };
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < 3000; i++)
        {
            var file = (byte[])files[i % 2].Clone();
            for (var n = random.Next(1, 4); n > 0; n--)
            {
                // Most of it where the container and the description are.
                file[random.Next(3) == 0 ? random.Next(512) : random.Next(file.Length)] = (byte)random.Next(256);
            }
            if (random.Next(6) == 0)
            {
                file = file[..random.Next(file.Length)];
            }
            try
            {
                if (ProtectedFile.IsOne(file))
                {
                    using var stop = new CancellationTokenSource(500);
                    ProtectedFile.Read(file).Open("a", stop.Token);
                }
            }
            catch (Exception e) when (e is FileOpenException { Problem: OpenProblem.Damaged or OpenProblem.Encrypted } or OperationCanceledException)
            {
            }
        }
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), clock.Elapsed.ToString());
    }
}
