// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Matrix.Common.Files;

/// <summary>
/// An Office file with a password to open it (MS-OFFCRYPTO): the whole package is encrypted and lies in a compound file. Read are the
/// kind Office has written since 2010 ("agile") and that of Office 2007 ("standard"); written is what Office itself writes today: AES with
/// 256 bits, SHA-512, 100 000 rounds. The cryptography is that of Windows. Old workbooks (<see cref="OldLock"/>) can be read as well.
/// The password is never part of a message, a log or anything on the disk.
/// </summary>
public sealed class ProtectedFile
{
    /// <summary>Office takes no longer ones.</summary>
    public const int LongestPassword = 255;

    /// <summary>The most rounds the format allows. They make guessing slow; this many take several seconds.</summary>
    public const int MostRounds = 10_000_000;

    private const int Rounds = 100_000, Block = 16, Segment = 4096;
    private const string InfoStream = "EncryptionInfo", DataStream = "EncryptedPackage";

    /// <summary>
    /// Office encrypts some files with this password, known to everybody, when nobody has chosen one, and opens them without a question.
    /// </summary>
    private const string NoPassword = "VelvetSweatshop";

    private static readonly byte[] ForCheck = [0xFE, 0xA7, 0xD2, 0x76, 0x3B, 0x4B, 0x9E, 0x79];
    private static readonly byte[] ForCheckHash = [0xD7, 0xAA, 0x0F, 0x6D, 0x30, 0x61, 0x34, 0x4E];
    private static readonly byte[] ForKey = [0x14, 0x6E, 0x0B, 0xE7, 0xAB, 0xAC, 0xD0, 0xD6];
    private static readonly byte[] ForSealKey = [0x5F, 0xB2, 0xAD, 0x01, 0x0C, 0xB9, 0xE1, 0xF6];
    private static readonly byte[] ForSeal = [0xA0, 0x67, 0x7F, 0x02, 0xB2, 0x2C, 0x84, 0x33];

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/office/2006/encryption";
    private static readonly XNamespace ByPassword = "http://schemas.microsoft.com/office/2006/keyEncryptor/password";

    private readonly byte[] _data;
    private readonly IScheme? _scheme;

    /// <summary>For an old workbook, which is encrypted in another way: where that is, and what is said about it.</summary>
    private readonly (string Stream, byte[] About)? _old;

    private ProtectedFile(byte[] data, IScheme scheme) => (_data, _scheme) = (data, scheme);

    private ProtectedFile(byte[] file, string stream, byte[] about) => (_data, _old) = (file, (stream, about));

    /// <summary>Checking a password takes seconds, because the file asks for very many rounds.</summary>
    public bool IsSlow => _scheme?.Rounds > 1_000_000;

    // ---- Reading ----

    /// <summary>True for a compound file with an encrypted package in it, and for an old workbook with encrypted records.</summary>
    public static bool IsOne(byte[] file)
    {
        if (file.Length < 512 || !file.AsSpan(0, 4).SequenceEqual((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0]))
        {
            return false;
        }
        try
        {
            return CompoundFile.Read(file).Find(DataStream) is not null || OldLock.Find(file) is not null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <exception cref="FileOpenException">It is damaged, or protected in a way that is not known here (by a company's rights management, for example).</exception>
    public static ProtectedFile Read(byte[] file)
    {
        try
        {
            var box = CompoundFile.Read(file);
            if (box.Find(DataStream) is null && OldLock.Find(file) is { } old)
            {
                return new ProtectedFile(file, old.Stream, old.About);
            }
            if (box.Find(InfoStream) is not { } about || box.Find(DataStream) is not { } package)
            {
                throw Unknown("no " + InfoStream);
            }
            var info = box.Bytes(about, 1 << 20, out var isWhole);
            if (!isWhole || info.Length < 8)
            {
                throw Damaged(InfoStream);
            }
            var (major, minor) = (Short(info, 0), Short(info, 2));
            IScheme scheme = (major, minor) switch
            {
                (4, 4) => new Agile(info.AsSpan(8).ToArray()),
                (2 or 3 or 4, 2) => new Standard(info),
                _ => throw Unknown($"version {major}.{minor}"),
            };
            var data = box.Bytes(package, int.MaxValue, out isWhole);
            if (!isWhole || data.Length < 8 || BinaryPrimitives.ReadInt64LittleEndian(data) is var size && (size < 0 || size > data.Length - 8))
            {
                throw Damaged(DataStream);
            }
            return new ProtectedFile(data, scheme);
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or FormatException or OverflowException or ArgumentException)
        {
            throw new FileOpenException(OpenProblem.Damaged, "the description of the encryption", e);
        }
    }

    /// <summary>What is inside when nobody has chosen a password for it; otherwise null.</summary>
    public byte[]? OpenWithout(CancellationToken stop = default) => _scheme?.Rounds > Rounds ? null : Open(NoPassword, stop);

    /// <summary>What is inside; null when the password is another one.</summary>
    /// <exception cref="FileOpenException">The password is right, but the content is damaged.</exception>
    public byte[]? Open(string password, CancellationToken stop = default)
    {
        try
        {
            if (_old is var (stream, about))
            {
                return OldLock.KeyFrom(about, password) is { } old ? OldLock.Open(_data, stream, old, stop) : null;
            }
            return _scheme!.KeyFrom(password, stop) is { } key ? _scheme.Decrypt(_data, key, stop) : null;
        }
        catch (Exception e) when (e is CryptographicException or InvalidDataException)
        {
            throw new FileOpenException(OpenProblem.Damaged, "encrypted data", e);
        }
    }

    private static FileOpenException Damaged(string what, Exception? inner = null) => new(OpenProblem.Damaged, what, inner);

    private static FileOpenException Unknown(string what) => new(OpenProblem.Encrypted, "encryption: " + what);

    private static int Short(byte[] b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at));

    private static int Int(byte[] b, int at) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at));

    private interface IScheme
    {
        int Rounds { get; }

        /// <summary>The key of the content, when the password is right.</summary>
        byte[]? KeyFrom(string password, CancellationToken stop);

        /// <param name="data">How long the content is (eight bytes), and the encrypted content.</param>
        /// <param name="key">From <see cref="KeyFrom"/>.</param>
        /// <param name="stop">Ends it.</param>
        byte[] Decrypt(byte[] data, byte[] key, CancellationToken stop);
    }

    private static Aes AesWith(byte[] key)
    {
        var aes = Aes.Create();
        aes.Key = key;
        return aes;
    }

    /// <summary>The password with the salt, sent through the hash again and again.</summary>
    private static byte[] Spin(HashAlgorithmName hash, byte[] salt, string password, int rounds, CancellationToken stop)
    {
        var last = CryptographicOperations.HashData(hash, [.. salt, .. Encoding.Unicode.GetBytes(password)]);
        var next = new byte[4 + last.Length];
        for (var i = 0; i < rounds; i++)
        {
            if ((i & 0xFFF) == 0)
            {
                stop.ThrowIfCancellationRequested();
            }
            BinaryPrimitives.WriteInt32LittleEndian(next, i);
            last.CopyTo(next, 4);
            CryptographicOperations.HashData(hash, next, last);
        }
        return last;
    }

    /// <summary>As long as it has to be: cut off, or filled up with 0x36.</summary>
    private static byte[] Fit(byte[] bytes, int length)
    {
        var fit = new byte[length];
        fit.AsSpan().Fill(0x36);
        bytes.AsSpan(0, Math.Min(length, bytes.Length)).CopyTo(fit);
        return fit;
    }

    // ---- Office 2010 and later ----

    /// <summary>One set of settings in the description: for the content, or for the key that the password opens.</summary>
    private sealed class Settings
    {
        public Settings(XElement e)
        {
            Salt = Base64(e, "saltValue");
            KeyBytes = Number(e, "keyBits", 512) / 8;
            HashSize = Number(e, "hashSize", 64);
            var name = (string?)e.Attribute("hashAlgorithm");
            Hash = name switch { "SHA1" or "SHA-1" => HashAlgorithmName.SHA1, "SHA256" => HashAlgorithmName.SHA256, "SHA384" => HashAlgorithmName.SHA384, "SHA512" => HashAlgorithmName.SHA512, _ => throw Unknown("hash " + name) };
            if ((string?)e.Attribute("cipherAlgorithm") != "AES" || (string?)e.Attribute("cipherChaining") != "ChainingModeCBC" || KeyBytes is not (16 or 24 or 32) || Number(e, "blockSize", 4096) != Block)
            {
                throw Unknown($"{(string?)e.Attribute("cipherAlgorithm")} {(string?)e.Attribute("cipherChaining")} {KeyBytes}");
            }
            if (Salt.Length is 0 or > 1024 || HashSize != CryptographicOperations.HashData(Hash, []).Length)
            {
                throw Damaged("salt or hash");
            }
        }

        public byte[] Salt { get; }

        public int KeyBytes { get; }

        public HashAlgorithmName Hash { get; }

        public int HashSize { get; }

        /// <summary>The beginning for the cipher that belongs to a part of the content, or to one of its seals.</summary>
        public byte[] Start(ReadOnlySpan<byte> of) => Fit(CryptographicOperations.HashData(Hash, [.. Salt, .. of]), Block);

        public static byte[] Base64(XElement e, string name) => Convert.FromBase64String((string?)e.Attribute(name) ?? throw Damaged(name));

        public static int Number(XElement e, string name, int most) =>
            int.TryParse((string?)e.Attribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= most ? n : throw Damaged(name);
    }

    private sealed class Agile : IScheme
    {
        private readonly Settings _content, _lock;
        private readonly byte[] _check, _checkHash, _key;
        private readonly byte[]? _sealKey, _seal;

        public Agile(byte[] xml)
        {
            using var reader = XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XElement.Load(reader);
            _content = new Settings(root.Element(Ns + "keyData") ?? throw Damaged("keyData"));
            // There may be others for certificates; one with a password is needed here.
            var key = root.Element(Ns + "keyEncryptors")?.Elements().Elements(ByPassword + "encryptedKey").FirstOrDefault() ?? throw Unknown("no password");
            _lock = new Settings(key);
            Rounds = Settings.Number(key, "spinCount", MostRounds);
            (_check, _checkHash, _key) = (Settings.Base64(key, "encryptedVerifierHashInput"), Settings.Base64(key, "encryptedVerifierHashValue"), Settings.Base64(key, "encryptedKeyValue"));
            if (root.Element(Ns + "dataIntegrity") is { } integrity)
            {
                (_sealKey, _seal) = (Settings.Base64(integrity, "encryptedHmacKey"), Settings.Base64(integrity, "encryptedHmacValue"));
            }
        }

        public int Rounds { get; }

        public byte[]? KeyFrom(string password, CancellationToken stop)
        {
            var spun = Spin(_lock.Hash, _lock.Salt, password, Rounds, stop);
            var start = Fit(_lock.Salt, Block);
            byte[] Unlock(byte[] what, byte[] purpose)
            {
                using var aes = AesWith(Fit(CryptographicOperations.HashData(_lock.Hash, [.. spun, .. purpose]), _lock.KeyBytes));
                return aes.DecryptCbc(what, start, PaddingMode.None);
            }
            var hash = CryptographicOperations.HashData(_lock.Hash, Unlock(_check, ForCheck).AsSpan(0, Math.Min(_lock.Salt.Length, _check.Length)));
            var expected = Unlock(_checkHash, ForCheckHash);
            if (expected.Length < hash.Length || !CryptographicOperations.FixedTimeEquals(hash, expected.AsSpan(0, hash.Length)))
            {
                return null;
            }
            var key = Unlock(_key, ForKey);
            return key.Length >= _content.KeyBytes ? key[.._content.KeyBytes] : throw Damaged("key");
        }

        public byte[] Decrypt(byte[] data, byte[] key, CancellationToken stop)
        {
            using var aes = AesWith(key);
            if (_seal is not null && _sealKey is not null)
            {
                // Nothing has been changed since it was encrypted.
                var sealKey = aes.DecryptCbc(_sealKey, _content.Start(ForSealKey), PaddingMode.None);
                var seal = aes.DecryptCbc(_seal, _content.Start(ForSeal), PaddingMode.None);
                if (sealKey.Length < _content.HashSize || seal.Length < _content.HashSize
                    || !CryptographicOperations.FixedTimeEquals(CryptographicOperations.HmacData(_content.Hash, sealKey.AsSpan(0, _content.HashSize), data), seal.AsSpan(0, _content.HashSize)))
                {
                    throw Damaged("the seal does not fit");
                }
            }
            var content = new byte[BinaryPrimitives.ReadInt64LittleEndian(data)];
            var number = new byte[4];
            var last = new byte[Segment];
            for (int at = 0, i = 0; at < content.Length; at += Segment, i++)
            {
                if ((i & 0xFF) == 0)
                {
                    stop.ThrowIfCancellationRequested();
                }
                BinaryPrimitives.WriteInt32LittleEndian(number, i);
                var size = Math.Min(Segment, content.Length - at);
                var whole = Math.Min(Segment, (data.Length - 8 - at) / Block * Block);
                if (whole < size)
                {
                    throw Damaged("the last block");
                }
                var into = whole == size ? content.AsSpan(at, size) : last.AsSpan(0, whole);
                aes.DecryptCbc(data.AsSpan(8 + at, whole), _content.Start(number), into, PaddingMode.None);
                if (whole != size)
                {
                    into[..size].CopyTo(content.AsSpan(at));
                }
            }
            return content;
        }
    }

    // ---- Office 2007 ----

    private sealed class Standard : IScheme
    {
        private readonly byte[] _salt, _check, _checkHash;
        private readonly int _keyBytes;

        public Standard(byte[] info)
        {
            const int UsesAes = 0x20, IsForeign = 0x10;
            var flags = Int(info, 4);
            var header = Int(info, 8);
            var at = 12 + (long)header;
            if (header < 32 || at + 4 + 16 + 16 + 4 + 32 > info.Length)
            {
                throw Damaged("header");
            }
            var (cipher, hash, bits) = (Int(info, 20), Int(info, 24), Int(info, 28));
            if ((flags & UsesAes) == 0 || (flags & IsForeign) != 0 || cipher is not (0x660E or 0x660F or 0x6610) || hash is not (0 or 0x8004))
            {
                throw Unknown($"cipher {cipher:x}, hash {hash:x}");
            }
            _keyBytes = cipher switch { 0x660E => 16, 0x660F => 24, _ => 32 };
            if (bits != _keyBytes * 8 && bits != 0 || Int(info, (int)at) != 16)
            {
                throw Damaged("key or salt");
            }
            _salt = info[((int)at + 4)..((int)at + 20)];
            _check = info[((int)at + 20)..((int)at + 36)];
            _checkHash = info[((int)at + 40)..((int)at + 72)];
        }

        public int Rounds => 50_000;

        public byte[]? KeyFrom(string password, CancellationToken stop)
        {
            var spun = SHA1.HashData([.. Spin(HashAlgorithmName.SHA1, _salt, password, Rounds, stop), 0, 0, 0, 0]);
            byte[] Half(byte with)
            {
                var block = new byte[64];
                block.AsSpan().Fill(with);
                for (var i = 0; i < spun.Length; i++)
                {
                    block[i] ^= spun[i];
                }
                return SHA1.HashData(block);
            }
            byte[] key = [.. ((byte[])[.. Half(0x36), .. Half(0x5C)]).AsSpan(0, _keyBytes)];
            using var aes = AesWith(key);
            var hash = SHA1.HashData(aes.DecryptEcb(_check, PaddingMode.None));
            return CryptographicOperations.FixedTimeEquals(hash, aes.DecryptEcb(_checkHash, PaddingMode.None).AsSpan(0, hash.Length)) ? key : null;
        }

        public byte[] Decrypt(byte[] data, byte[] key, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            using var aes = AesWith(key);
            var size = (int)BinaryPrimitives.ReadInt64LittleEndian(data);
            var needed = (size + (long)Block - 1) / Block * Block;
            if (needed > data.Length - 8)
            {
                throw Damaged("the last block");
            }
            var content = aes.DecryptEcb(data.AsSpan(8, (int)needed), PaddingMode.None);
            return content.Length == size ? content : content[..size];
        }
    }

    // ---- Writing ----

    /// <summary>Puts a file behind a password. Salts and keys are new each time.</summary>
    public static byte[] Make(byte[] content, string password) => Make(content, password, Rounds);

    /// <summary>With another number of rounds: tests need files that open quickly.</summary>
    internal static byte[] Make(byte[] content, string password, int rounds)
    {
        if (password.Length is 0 or > LongestPassword)
        {
            // Without the password in the message.
            throw new ArgumentException("the password is empty or too long", nameof(password));
        }
        var hash = HashAlgorithmName.SHA512;
        byte[] salt = RandomNumberGenerator.GetBytes(Block), lockSalt = RandomNumberGenerator.GetBytes(Block), key = RandomNumberGenerator.GetBytes(32);
        byte[] Start(ReadOnlySpan<byte> of) => Fit(SHA512.HashData([.. salt, .. of]), Block);

        using var aes = AesWith(key);
        var data = new byte[8 + ((content.LongLength + Block - 1) / Block * Block)];
        BinaryPrimitives.WriteInt64LittleEndian(data, content.LongLength);
        var number = new byte[4];
        var last = new byte[Segment];
        for (int at = 0, i = 0; at < content.Length; at += Segment, i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(number, i);
            var size = Math.Min(Segment, content.Length - at);
            ReadOnlySpan<byte> from = content.AsSpan(at, size);
            if (size % Block != 0)
            {
                from.CopyTo(last);
                size = (size + Block - 1) / Block * Block;
                from = last.AsSpan(0, size);
            }
            aes.EncryptCbc(from, Start(number), data.AsSpan(8 + at, size), PaddingMode.None);
        }
        var sealKey = RandomNumberGenerator.GetBytes(SHA512.HashSizeInBytes);
        var seal = HMACSHA512.HashData(sealKey, data);

        var spun = Spin(hash, lockSalt, password, rounds, CancellationToken.None);
        string Lock(byte[] what, byte[] purpose)
        {
            using var own = AesWith(Fit(SHA512.HashData([.. spun, .. purpose]), 32));
            return Convert.ToBase64String(own.EncryptCbc(what, lockSalt, PaddingMode.None));
        }
        var check = RandomNumberGenerator.GetBytes(Block);
        XAttribute[] Common(byte[] withSalt) =>
        [
            new("saltSize", Block), new("blockSize", Block), new("keyBits", 256), new("hashSize", SHA512.HashSizeInBytes), new("cipherAlgorithm", "AES"),
            new("cipherChaining", "ChainingModeCBC"), new("hashAlgorithm", "SHA512"), new("saltValue", Convert.ToBase64String(withSalt)),
        ];
        var xml = new XElement(Ns + "encryption", new XAttribute("xmlns", Ns.NamespaceName), new XAttribute(XNamespace.Xmlns + "p", ByPassword.NamespaceName),
            new XElement(Ns + "keyData", Common(salt)),
            new XElement(Ns + "dataIntegrity",
                new XAttribute("encryptedHmacKey", Convert.ToBase64String(aes.EncryptCbc(sealKey, Start(ForSealKey), PaddingMode.None))),
                new XAttribute("encryptedHmacValue", Convert.ToBase64String(aes.EncryptCbc(seal, Start(ForSeal), PaddingMode.None)))),
            new XElement(Ns + "keyEncryptors", new XElement(Ns + "keyEncryptor", new XAttribute("uri", ByPassword.NamespaceName),
                new XElement(ByPassword + "encryptedKey", new XAttribute("spinCount", rounds), Common(lockSalt),
                    new XAttribute("encryptedVerifierHashInput", Lock(check, ForCheck)),
                    new XAttribute("encryptedVerifierHashValue", Lock(SHA512.HashData(check), ForCheckHash)),
                    new XAttribute("encryptedKeyValue", Lock(key, ForKey))))));
        CryptographicOperations.ZeroMemory(key);
        CryptographicOperations.ZeroMemory(spun);
        byte[] info = [4, 0, 4, 0, 0x40, 0, 0, 0, .. Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n" + xml.ToString(SaveOptions.DisableFormatting))];
        return CompoundWriter.Write([.. Spaces(), (InfoStream, info), (DataStream, data)]);
    }

    /// <summary>What stands beside the encrypted package in every such file, and says that it is one (MS-OFFCRYPTO 2.1 and 2.2). It is always the same.</summary>
    private static IEnumerable<(string, byte[])> Spaces()
    {
        const string Space = "StrongEncryptionDataSpace", Transform = "StrongEncryptionTransform", Folder = "\x0006DataSpaces/";
        static byte[] Number(int n) => BitConverter.GetBytes(n);
        static byte[] Words(string text)
        {
            var bytes = Encoding.Unicode.GetBytes(text);
            return [.. Number(bytes.Length), .. bytes, .. new byte[(4 - (bytes.Length % 4)) % 4]];
        }
        byte[] versions = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0];
        yield return (Folder + "Version", [.. Words("Microsoft.Container.DataSpaces"), .. versions]);
        byte[] entry = [.. Number(1), .. Number(0), .. Words(DataStream), .. Words(Space)];
        yield return (Folder + "DataSpaceMap", [.. Number(8), .. Number(1), .. Number(entry.Length + 4), .. entry]);
        yield return (Folder + "DataSpaceInfo/" + Space, [.. Number(8), .. Number(1), .. Words(Transform)]);
        byte[] id = [.. Number(1), .. Words("{FF9A3F03-56EF-4613-BDD5-5A41C1D07246}")];
        yield return (Folder + "TransformInfo/" + Transform + "/\x0006Primary", [.. Number(id.Length + 4), .. id, .. Words("Microsoft.Container.EncryptionTransform"), .. versions, .. Number(0), .. Number(0), .. Number(0), .. Number(4)]);
    }
}
