// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Matrix.Common.Files;
using Microsoft.Win32.SafeHandles;

namespace Matrix.Shell;

/// <summary>The disks of this computer, asked in such a way that no question leaves it: links are read and not followed, and what a cloud only shows the name of is not fetched.</summary>
public sealed class LocalDisk : IDisk
{
    private const uint ReadAttributes = 0x80, GenericRead = 0x80000000, ShareAll = 7, OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000, OpenLinkItself = 0x00200000, NoRecall = 0x00100000, Sequential = 0x08000000;

    /// <summary>FILE_ATTRIBUTE_OFFLINE, …_RECALL_ON_OPEN and …_RECALL_ON_DATA_ACCESS.</summary>
    private const uint Away = 0x1000 | 0x40000 | 0x400000;

    private const uint IsFolder = 0x10, IsLinked = 0x400;

    /// <summary>More than this is no workbook anybody could work with.</summary>
    private const long MostBytes = 1_500_000_000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint QueryDosDeviceW(string name, [Out] char[] target, uint length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, [Out] uint[] info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, IntPtr give, uint giveSize, [Out] byte[] take, uint takeSize, out uint taken, IntPtr overlapped);

    [DllImport("kernel32.dll")]
    private static extern uint GetFileType(SafeFileHandle file);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    public string? DeviceOf(char letter)
    {
        var target = new char[2048];
        var n = QueryDosDeviceW(letter + ":", target, (uint)target.Length);
        // Several texts, one after the other; the first is the one that counts.
        return n == 0 ? null : new string(target, 0, Math.Max(0, Array.IndexOf(target, '\0')));
    }

    public DiskEntry? Look(string path)
    {
        using var file = CreateFileW(@"\\?\" + path, ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics | OpenLinkItself | NoRecall, IntPtr.Zero);
        if (file.IsInvalid)
        {
            return Failed(path);
        }
        var (attributes, tag) = About(file);
        var (target, relative) = (attributes & IsLinked) != 0 && tag is 0xA0000003 or 0xA000000C ? TargetOf(file, tag) : (null, false);
        return new DiskEntry((attributes & IsFolder) != 0, (attributes & Away) != 0, (attributes & IsLinked) != 0 ? tag : 0, target, relative);
    }

    private static DiskEntry? Failed(string path) => Marshal.GetLastWin32Error() switch
    {
        // Not there, no such folder, no such name, no such drive, not ready.
        2 or 3 or 123 or 161 or 15 or 21 => null,
        5 => throw new UnauthorizedAccessException(path),
        var other => throw new IOException(path, new Win32Exception(other)),
    };

    private static (uint Attributes, uint Tag) About(SafeFileHandle file)
    {
        // FileAttributeTagInfo
        var info = new uint[2];
        return GetFileInformationByHandleEx(file, 9, info, 8) ? (info[0], info[1]) : throw new IOException("attributes", new Win32Exception());
    }

    /// <summary>What is written in a link.</summary>
    private static (string? Target, bool IsRelative) TargetOf(SafeFileHandle file, uint tag)
    {
        var data = new byte[16 * 1024];
        // FSCTL_GET_REPARSE_POINT
        if (!DeviceIoControl(file, 0x000900A8, IntPtr.Zero, 0, data, (uint)data.Length, out var taken, IntPtr.Zero) || taken < 20)
        {
            return (null, false);
        }
        int offset = BitConverter.ToUInt16(data, 8), length = BitConverter.ToUInt16(data, 10), begin = tag == 0xA000000C ? 20 : 16;
        return begin + offset + length > taken ? (null, false) : (Encoding.Unicode.GetString(data, begin + offset, length), tag == 0xA000000C && (BitConverter.ToUInt32(data, 16) & 1) != 0);
    }

    /// <summary>
    /// All of a file that has been found (<see cref="LocalPlaces.Find"/>). It is opened as what it was found to be: should somebody have put a link there meanwhile, nothing is read. The file is
    /// left as it is, and another program may have it open.
    /// </summary>
    public static byte[] Read(string path, Action? look = null)
    {
        using var file = CreateFileW(@"\\?\" + path, GenericRead, ShareAll, IntPtr.Zero, OpenExisting, OpenLinkItself | NoRecall | Sequential, IntPtr.Zero);
        if (file.IsInvalid)
        {
            _ = Failed(path);
            throw new FileNotFoundException(path);
        }
        var (attributes, tag) = About(file);
        var name = new char[33_000];
        var n = GetFinalPathNameByHandleW(file, name, (uint)name.Length, 0);
        var found = n is < 7 or > 32_999 ? "" : new string(name, 0, (int)n);
        // By now Windows knows where it really is: on a disk with a letter or a number, never on another computer.
        var isHere = found.StartsWith(@"\\?\", StringComparison.Ordinal) && (found[5] == ':' || found.AsSpan(4).StartsWith("Volume{", StringComparison.OrdinalIgnoreCase));
        if (GetFileType(file) != 1 || (attributes & (Away | IsFolder)) != 0 || (attributes & IsLinked) != 0 && (tag & 0x20000000) != 0 || !isHere)
        {
            throw new UnauthorizedAccessException(path);
        }
        using var stream = new FileStream(file, FileAccess.Read, 1 << 16);
        if (stream.Length > MostBytes)
        {
            throw new FileOpenException(OpenProblem.TooLarge, "the other file is too large");
        }
        var bytes = new byte[stream.Length];
        for (var at = 0; at < bytes.Length;)
        {
            look?.Invoke();
            var read = stream.Read(bytes, at, Math.Min(1 << 22, bytes.Length - at));
            if (read == 0)
            {
                // It has become shorter while it was read.
                throw new IOException(path);
            }
            at += read;
        }
        return bytes;
    }
}
