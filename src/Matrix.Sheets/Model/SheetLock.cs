// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Matrix.Sheets.Model;

/// <summary>What may still be done on a protected sheet; the names are those of the file, in short.</summary>
[Flags]
public enum Permissions
{
    None = 0,

    /// <summary>To change looks; the lock of a cell itself stays.</summary>
    Cells = 1,
    Columns = 2,
    Rows = 4,
    InsertColumns = 8,
    InsertRows = 16,
    Links = 32,
    DeleteColumns = 64,
    DeleteRows = 128,
    Sort = 256,
    Filter = 512,
    Pivots = 1024,

    /// <summary>Pictures, charts, notes.</summary>
    Objects = 2048,
    Scenarios = 4096,
    All = 8191,
}

/// <summary>
/// The protection of a sheet, as the file says it. It keeps cells from being changed by mistake; it hides nothing, and whoever has the file can read
/// all of it.
/// </summary>
public sealed class SheetLock
{
    // In the file most of them are told by what is forbidden: "1", or nothing at all, means that it is.
    private static readonly (Permissions May, string Name, bool Missing)[] Names =
    [
        (Permissions.Objects, "objects", false), (Permissions.Scenarios, "scenarios", false), (Permissions.Cells, "formatCells", true), (Permissions.Columns, "formatColumns", true), (Permissions.Rows, "formatRows", true),
        (Permissions.InsertColumns, "insertColumns", true), (Permissions.InsertRows, "insertRows", true), (Permissions.Links, "insertHyperlinks", true), (Permissions.DeleteColumns, "deleteColumns", true),
        (Permissions.DeleteRows, "deleteRows", true), (Permissions.Sort, "sort", true), (Permissions.Filter, "autoFilter", true), (Permissions.Pivots, "pivotTables", true),
    ];

    private readonly IReadOnlyList<Area> _free;

    internal SheetLock(XElement? protection, XElement? ranges)
    {
        IsOn = Sheet.Flag(protection, "sheet", false);
        HasPassword = PasswordSum.IsIn(protection, "");
        foreach (var (may, name, missing) in Names)
        {
            May |= Sheet.Flag(protection, name, missing) ? Permissions.None : may;
        }
        // One with a password (or with a list of users) stays shut.
        _free = [.. (ranges?.Elements() ?? []).Where(r => !PasswordSum.IsIn(r, "") && r.Attribute("securityDescriptor") is null && !r.HasElements).SelectMany(r => A1.Ranges((string?)r.Attribute("sqref") ?? ""))];
    }

    public bool IsOn { get; }

    public bool HasPassword { get; }

    /// <summary>What it lets through, whether it is on or not.</summary>
    public Permissions May { get; }

    /// <summary>The cell is in a range everybody may change, although it is locked.</summary>
    public bool IsFree(int row, int col) => _free.Any(a => a.Contains(row, col));

    internal bool HasFree => _free.Count > 0;

    /// <summary>The words of the file for it.</summary>
    internal static XElement Write(Permissions may, string? password, XElement? old = null)
    {
        var e = new XElement(Sheet.Ns + "sheetProtection", PasswordSum.Make(password, ""), new XAttribute("sheet", 1));
        foreach (var (one, name, missing) in Names)
        {
            var forbidden = !may.HasFlag(one);
            if (forbidden != missing)
            {
                e.SetAttributeValue(name, forbidden ? 1 : 0);
            }
        }
        // What this program does not offer: whether cells can be selected at all.
        foreach (var name in new[] { "selectLockedCells", "selectUnlockedCells" })
        {
            e.SetAttributeValue(name, (string?)old?.Attribute(name));
        }
        return e;
    }
}

/// <summary>Whether a word is the password somebody has protected a sheet or a workbook with.</summary>
public enum PasswordAnswer { Right, Wrong, Unknown }

/// <summary>
/// The sums that stand in a file in place of the password of a sheet, of the workbook or of a range: a salted one of today, which Excel writes since 2013, and the
/// one of 16 bits from before. The password itself is written nowhere.
/// </summary>
public static class PasswordSum
{
    private const int Rounds = 100_000;

    /// <summary>More of them only a file made to keep somebody waiting asks for.</summary>
    private const int MostRounds = 10_000_000;

    public const int Longest = 255;

    private static string Named(string prefix, string name) => prefix.Length == 0 ? name : prefix + char.ToUpperInvariant(name[0]) + name[1..];

    /// <param name="e">The element.</param>
    /// <param name="prefix">What the names of its attributes begin with: "workbook", or nothing.</param>
    internal static bool IsIn(XElement? e, string prefix) => e is not null && ((string?)e.Attribute(Named(prefix, "password")) is { Length: > 0 } old && old.Trim('0').Length > 0 || (string?)e.Attribute(Named(prefix, "hashValue")) is { Length: > 0 });

    /// <summary>The attributes for a password; none for none.</summary>
    internal static XAttribute[] Make(string? password, string prefix)
    {
        if (string.IsNullOrEmpty(password))
        {
            return [];
        }
        var salt = RandomNumberGenerator.GetBytes(16);
        return [new(Named(prefix, "algorithmName"), "SHA-512"), new(Named(prefix, "hashValue"), Convert.ToBase64String(Sum(HashAlgorithmName.SHA512, password, salt, Rounds))), new(Named(prefix, "saltValue"), Convert.ToBase64String(salt)), new(Named(prefix, "spinCount"), Rounds)];
    }

    private static readonly string[] Parts = ["algorithmName", "hashValue", "saltValue", "spinCount", "password"];

    /// <summary>Gives an element the sum of another one in place of its own.</summary>
    internal static void Copy(XElement from, XElement to, string prefix)
    {
        foreach (var name in Parts.Select(p => Named(prefix, p)))
        {
            to.SetAttributeValue(name, (string?)from.Attribute(name));
        }
    }

    /// <summary>Both ask for the same password.</summary>
    internal static bool IsSame(XElement? a, XElement? b, string prefix) => Parts.Select(p => Named(prefix, p)).All(n => (string?)a?.Attribute(n) == (string?)b?.Attribute(n));

    /// <summary>Whether it is the one; "unknown" when the sum is of a kind that cannot be worked out here.</summary>
    internal static PasswordAnswer Check(XElement? e, string prefix, string password)
    {
        if (!IsIn(e, prefix))
        {
            return PasswordAnswer.Right;
        }
        if (password.Length > Longest)
        {
            return PasswordAnswer.Wrong;
        }
        if ((string?)e!.Attribute(Named(prefix, "hashValue")) is { Length: > 0 } hash)
        {
            HashAlgorithmName? kind = ((string?)e.Attribute(Named(prefix, "algorithmName")))?.ToUpperInvariant() switch
            {
                "SHA-512" => HashAlgorithmName.SHA512, "SHA-384" => HashAlgorithmName.SHA384, "SHA-256" => HashAlgorithmName.SHA256, "SHA-1" => HashAlgorithmName.SHA1, "MD5" => HashAlgorithmName.MD5, _ => null,
            };
            var spin = (string?)e.Attribute(Named(prefix, "spinCount")) ?? "0";
            if (kind is null || !int.TryParse(spin, NumberStyles.None, CultureInfo.InvariantCulture, out var rounds) || rounds > MostRounds || Bytes(hash) is not { Length: > 0 and <= 64 } wanted || Bytes((string?)e.Attribute(Named(prefix, "saltValue")) ?? "") is not { Length: <= 1024 } salt)
            {
                return PasswordAnswer.Unknown;
            }
            return CryptographicOperations.FixedTimeEquals(Sum(kind.Value, password, salt, rounds), wanted) ? PasswordAnswer.Right : PasswordAnswer.Wrong;
        }
        if (!ushort.TryParse((string?)e.Attribute(Named(prefix, "password")), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var old))
        {
            return PasswordAnswer.Unknown;
        }
        return password.Length > 0 && Encodings().Any(c => Old(c.GetBytes(password)) == old) ? PasswordAnswer.Right : PasswordAnswer.Wrong;
    }

    private static byte[]? Bytes(string text)
    {
        var bytes = new byte[Math.Min(text.Length, 4096)];
        return text.Length <= 4096 && Convert.TryFromBase64String(text, bytes, out var n) ? bytes[..n] : null;
    }

    private static byte[] Sum(HashAlgorithmName kind, string password, byte[] salt, int rounds)
    {
        using var hash = IncrementalHash.CreateHash(kind);
        hash.AppendData(salt);
        hash.AppendData(Encoding.Unicode.GetBytes(password));
        var sum = hash.GetHashAndReset();
        Span<byte> number = stackalloc byte[4];
        for (var i = 0; i < rounds; i++)
        {
            if (i % 256 == 255)
            {
                // A file may ask for ten million rounds, which takes seconds; a macro that asks for them can be stopped.
                Formulas.WorkGuard.Tick(4096);
            }
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(number, i);
            hash.AppendData(sum);
            hash.AppendData(number);
            hash.GetHashAndReset(sum);
        }
        return sum;
    }

    /// <summary>The letters of the Windows that had made the file: usually a Hungarian or a Western one. What such a set does not have is a question mark for Excel.</summary>
    private static IEnumerable<Encoding> Encodings()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return new[] { 1252, 1250, CultureInfo.CurrentCulture.TextInfo.ANSICodePage }.Where(p => p > 0).Distinct().Select(p => Encoding.GetEncoding(p, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback));
    }

    /// <summary>The sum of 16 bits.</summary>
    internal static ushort Old(ReadOnlySpan<byte> letters)
    {
        var sum = 0;
        for (var i = letters.Length - 1; i >= 0; i--)
        {
            sum = ((sum >> 14) & 1 | (sum << 1) & 0x7FFF) ^ letters[i];
        }
        return (ushort)((sum >> 14 & 1 | (sum << 1) & 0x7FFF) ^ letters.Length ^ 0xCE4B);
    }
}

/// <summary>A protection put on, taken off or changed. Whoever goes back or forth over one that has a password needs that password.</summary>
/// <param name="what">The sheet, or the workbook.</param>
/// <param name="before">How it was.</param>
/// <param name="after">How it is then.</param>
/// <param name="prefix">What the names of the password's attributes begin with.</param>
/// <param name="set">Puts one of the two in place.</param>
internal sealed class LockChange(object what, XElement? before, XElement? after, string prefix, Action<bool> set) : Common.Editing.IChange
{
    public object What => what;

    public string Prefix => prefix;

    /// <summary>The state that is left when it is done again (or, backwards, undone).</summary>
    public XElement? From(bool forward) => forward ? before : after;

    public XElement? To(bool forward) => forward ? after : before;

    public void Redo() => set(true);

    public void Undo() => set(false);
}
