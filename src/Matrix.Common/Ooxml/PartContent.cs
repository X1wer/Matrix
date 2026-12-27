// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Compression;

namespace Matrix.Common.Ooxml;

/// <summary>What a part of a package holds, and where: this never changes, a changed part gets another content.</summary>
internal abstract class PartContent
{
    /// <summary>Parts longer than this are not kept unpacked: the sheet of a long list takes half a gigabyte that way, and 90 MB packed.</summary>
    public const int Large = 4 << 20;

    /// <summary>Null while nobody knows: a part that is only made when the file is written.</summary>
    public abstract long? Length { get; }

    /// <summary>All of it. For a large part it is unpacked anew every time.</summary>
    public abstract byte[] Bytes();

    public abstract Stream Open();

    public virtual void WriteTo(Stream target, CancellationToken stop)
    {
        using var s = Open();
        var buffer = new byte[1 << 17];
        for (int n; (n = s.Read(buffer)) > 0;)
        {
            stop.ThrowIfCancellationRequested();
            Editing.StopSign.Look();
            target.Write(buffer, 0, n);
        }
    }
}

internal sealed class PlainContent(byte[] bytes) : PartContent
{
    public override long? Length => bytes.Length;

    public override byte[] Bytes() => bytes;

    public override Stream Open() => new MemoryStream(bytes, writable: false);

    public override void WriteTo(Stream target, CancellationToken stop) => target.Write(bytes);
}

/// <summary>A large part as it lies in the file, known by its place in there (two could have the same name). Reading it unpacks it piece by piece; several can do so at the same time.</summary>
internal sealed class PackedContent(byte[] file, int entry, long length) : PartContent
{
    public override long? Length => length;

    public override byte[] Bytes()
    {
        var bytes = new byte[length];
        using var s = Open();
        s.ReadExactly(bytes);
        return bytes;
    }

    public override Stream Open()
    {
        var zip = new ZipArchive(new MemoryStream(file, writable: false), ZipArchiveMode.Read);
        return new EntryStream(zip, zip.Entries[entry].Open());
    }

    private sealed class EntryStream(ZipArchive zip, Stream inner) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                zip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

/// <summary>A part that is made at the moment the file is written, straight into it: it is never in memory as a whole.</summary>
internal sealed class MadeContent(Action<Stream> write, bool last) : PartContent
{
    /// <summary>It is made after the others, because it depends on what they have asked for.</summary>
    public bool IsLast => last;

    public override long? Length => null;

    public override byte[] Bytes()
    {
        using var ms = new MemoryStream();
        write(ms);
        return ms.ToArray();
    }

    public override Stream Open() => new MemoryStream(Bytes(), writable: false);

    public override void WriteTo(Stream target, CancellationToken stop) => write(target);
}
