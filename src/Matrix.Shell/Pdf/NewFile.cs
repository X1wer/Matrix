// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Common.Files;

namespace Matrix.Shell.Pdf;

/// <summary>
/// A file that is written piece by piece, such as a long PDF. It gets its name only when it is complete: until then what was there stays as
/// it was, and when the work is given up nothing is left behind.
/// It stands here and not beside <see cref="SafeFile"/>, out of reach for everything that runs macros.
/// </summary>
public sealed class NewFile : IDisposable
{
    private readonly string _path;
    private readonly string _temp;
    private FileStream? _file;

    public NewFile(string path)
    {
        _path = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(folder);
        if (File.Exists(_path) && (File.GetAttributes(_path) & FileAttributes.ReadOnly) != 0)
        {
            throw new UnauthorizedAccessException("read-only: " + _path);
        }
        if (File.Exists(_path))
        {
            // Whoever has the old one open is found out now, not after minutes of work.
            using var _ = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        _temp = Path.Combine(folder, $"{Path.GetFileName(_path)}.{Environment.ProcessId:x}{Random.Shared.Next():x}{SafeFile.TempMark}");
        _file = new FileStream(_temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
    }

    public Stream Content => _file ?? throw new ObjectDisposedException(nameof(NewFile));

    /// <summary>The file is complete.</summary>
    public void Keep()
    {
        _file!.Flush(flushToDisk: true);
        _file.Dispose();
        _file = null;
        if (File.Exists(_path))
        {
            File.Replace(_temp, _path, null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(_temp, _path);
        }
    }

    public void Dispose()
    {
        _file?.Dispose();
        _file = null;
        try
        {
            File.Delete(_temp);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
