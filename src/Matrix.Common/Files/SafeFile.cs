// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Security.Cryptography;

namespace Matrix.Common.Files;

/// <summary>What a file on the disk looked like at a moment: used to notice that another program has changed it since.</summary>
public sealed record FileStamp(long Length, DateTime WrittenUtc, string Hash)
{
    public static FileStamp Of(string path, byte[] content) =>
        new(content.LongLength, File.GetLastWriteTimeUtc(path), Convert.ToHexString(SHA256.HashData(content)));

    /// <summary>True when the file still holds the same content (a changed date alone does not count).</summary>
    public bool StillMatches(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != Length)
            {
                return false;
            }
            if (info.LastWriteTimeUtc == WrittenUtc)
            {
                return true;
            }
            return Convert.ToHexString(SHA256.HashData(SafeFile.ReadAll(path))) == Hash;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>What was about to be written does not say the same as the document; the file was left as it was.</summary>
public sealed class SaveCheckException(string message) : Exception(message);

/// <summary>
/// Saving that survives being cut off at any moment: the new content goes into a temporary file in the same folder, is
/// written through to the disk, is checked, and only then takes the place of the old file in one step. Until that step the
/// old file is untouched.
/// </summary>
public static class SafeFile
{
    public const string TempMark = ".matrix-tmp";

    /// <summary>Reads a file even while another program (Excel) has it open.</summary>
    public static byte[] ReadAll(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    /// <param name="path">The file to write.</param>
    /// <param name="content">The new content.</param>
    /// <param name="verify">Reads the written bytes back; throws when they are not what they should be.</param>
    public static FileStamp Write(string path, byte[] content, Action<byte[]>? verify = null)
    {
        path = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
        {
            throw new UnauthorizedAccessException("read-only: " + path);
        }
        var temp = Path.Combine(folder, $"{Path.GetFileName(path)}.{Environment.ProcessId:x}{Random.Shared.Next():x}{TempMark}");
        var isReplacing = false;
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(content);
                file.Flush(flushToDisk: true);
            }
            var written = File.ReadAllBytes(temp);
            if (!written.AsSpan().SequenceEqual(content))
            {
                throw new IOException("the disk returned something else than what was written");
            }
            verify?.Invoke(written);
            if (File.Exists(path))
            {
                isReplacing = true;
                try
                {
                    // Keeps the permissions and the creation date of the old file.
                    File.Replace(temp, path, null, ignoreMetadataErrors: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && !File.Exists(path) && File.Exists(temp))
                {
                    // Windows says of itself that the old file may be gone by then. The new one is whole.
                    File.Move(temp, path);
                }
            }
            else
            {
                File.Move(temp, path);
            }
        }
        finally
        {
            try
            {
                // While one takes the place of the other the old one may be gone: then this is the only one there is.
                if (!isReplacing || File.Exists(path))
                {
                    File.Delete(temp);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return FileStamp.Of(path, content);
    }

    /// <summary>
    /// Keeps a copy of a file as it is now, before the program writes over it for the first time. Only the newest copies
    /// stay (at most <paramref name="most"/>).
    /// </summary>
    /// <param name="path">The file that is about to be written over.</param>
    /// <param name="backupDir">Where the copies are.</param>
    /// <param name="most">How many of them stay.</param>
    /// <param name="password">The new file has this one; a copy without a password would give away what it is to protect, so it gets the same.</param>
    public static string? KeepOriginal(string path, string backupDir, int most = 40, string? password = null)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }
            Directory.CreateDirectory(backupDir);
            var name = $"{DateTime.Now:yyyy-MM-dd HH-mm-ss} {Path.GetFileName(path)}";
            var copy = Path.Combine(backupDir, name);
            for (var i = 2; File.Exists(copy); i++)
            {
                copy = Path.Combine(backupDir, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss} ({i}) {Path.GetFileName(path)}");
            }
            var old = ReadAll(path);
            File.WriteAllBytes(copy, password is null || ProtectedFile.IsOne(old) ? old : ProtectedFile.Make(old, password));
            foreach (var one in new DirectoryInfo(backupDir).GetFiles().OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(most))
            {
                one.Delete();
            }
            return copy;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
