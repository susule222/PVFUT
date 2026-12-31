using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Cn100Outer;
using Microsoft.Win32.SafeHandles;
using PvfCode.Services.PvfNkpi;

namespace PvfUtility.SpeedOpt;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly struct CompactEntry
{
    public readonly int NameOffset;
    public readonly int PathOffset;
    public readonly int ChunkIndex;
    public readonly int DataOffset;
    public readonly int DataSize;
    public readonly int DataType;
}

public sealed class DiskBackedArchive : IDisposable
{
    private const int SegmentSize = 10485760; // 10 MB
    private const int SegmentHead = 10240;    // 0x2800

    private static readonly byte[] ZeroIv = new byte[16];

    public static readonly ConditionalWeakTable<NewNkpiArchive, DiskBackedArchive> Table =
        new ConditionalWeakTable<NewNkpiArchive, DiskBackedArchive>();

    public readonly string SourcePath;
    public readonly long FileLength;
    public readonly bool Wrapped;
    public readonly byte[][] Keys;

    public int HashOff;
    public int HashLen;
    public int NameOff;
    public int NameLen;
    public int BodyOff;
    public int BodyLen;

    public CompactEntry[] Entries;

    private readonly object _handleLock = new object();
    private SafeFileHandle _handle;
    private bool _disposed;

    private readonly byte[][] _segHeads;
    private readonly object _segLock = new object();

    public DiskBackedArchive(string sourcePath, long fileLength, bool wrapped, byte[][] keys)
    {
        SourcePath = sourcePath;
        FileLength = fileLength;
        Wrapped = wrapped;
        Keys = keys;
        if (wrapped && keys != null && fileLength > 0)
        {
            int segCount = (int)((fileLength + SegmentSize - 1) / SegmentSize);
            _segHeads = new byte[segCount][];
        }
    }

    ~DiskBackedArchive()
    {
        CloseHandle();
    }

    public void Dispose()
    {
        CloseHandle();
        GC.SuppressFinalize(this);
    }

    private SafeFileHandle GetHandle()
    {
        var h = _handle;
        if (h != null && !h.IsInvalid && !h.IsClosed)
            return h;
        lock (_handleLock)
        {
            h = _handle;
            if (h != null && !h.IsInvalid && !h.IsClosed)
                return h;
            _handle = File.OpenHandle(
                SourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                FileOptions.RandomAccess);
            _disposed = false;
            return _handle;
        }
    }

    public void CloseHandle()
    {
        lock (_handleLock)
        {
            if (_handle != null)
            {
                try { _handle.Dispose(); } catch { }
                _handle = null;
            }
            _disposed = true;
        }
    }

    public bool IsDisposed => _disposed;

    private byte[] GetDecryptedSegHead(int segIdx)
    {
        byte[] head = System.Threading.Volatile.Read(ref _segHeads[segIdx]);
        if (head != null) return head;

        lock (_segLock)
        {
            head = _segHeads[segIdx];
            if (head != null) return head;

            long segStart = (long)segIdx * SegmentSize;
            int segLen = (int)Math.Min(SegmentSize, FileLength - segStart);
            if (segLen < SegmentHead || Keys == null || (uint)segIdx >= (uint)Keys.Length || Keys[segIdx] == null)
            {
                // No encryption on short tail segment
                head = Array.Empty<byte>();
                _segHeads[segIdx] = head;
                return head;
            }

            byte[] raw = new byte[SegmentHead];
            ReadRawAt(segStart, raw.AsSpan());
            byte[] dec = new byte[SegmentHead];
            using (Aes aes = Aes.Create())
            {
                aes.Key = Keys[segIdx];
                aes.DecryptCbc(raw, ZeroIv, dec, PaddingMode.None);
            }
            System.Threading.Volatile.Write(ref _segHeads[segIdx], dec);
            return dec;
        }
    }

    private void ReadRawAt(long offset, Span<byte> dst)
    {
        var h = GetHandle();
        int total = 0;
        while (total < dst.Length)
        {
            int n = RandomAccess.Read(h, dst.Slice(total), offset + total);
            if (n <= 0)
                throw new EndOfStreamException($"Unexpected EOF reading {SourcePath} at {offset + total}");
            total += n;
        }
    }

    public void ReadLogical(long offset, Span<byte> dst)
    {
        if (dst.IsEmpty) return;
        if (offset < 0 || offset + dst.Length > FileLength)
            throw new EndOfStreamException($"Read out of bounds: off={offset}, len={dst.Length}, fileLen={FileLength}");

        ReadRawAt(offset, dst);

        if (!Wrapped || _segHeads == null)
            return;

        long end = offset + dst.Length;
        int firstSeg = (int)(offset / SegmentSize);
        int lastSeg = (int)((end - 1) / SegmentSize);
        for (int s = firstSeg; s <= lastSeg; s++)
        {
            long segStart = (long)s * SegmentSize;
            long headEnd = segStart + SegmentHead;
            long ovStart = Math.Max(offset, segStart);
            long ovEnd = Math.Min(end, headEnd);
            if (ovStart < ovEnd)
            {
                byte[] dec = GetDecryptedSegHead(s);
                if (dec.Length == SegmentHead)
                {
                    int srcOff = (int)(ovStart - segStart);
                    int dstOff = (int)(ovStart - offset);
                    int len = (int)(ovEnd - ovStart);
                    dec.AsSpan(srcOff, len).CopyTo(dst.Slice(dstOff, len));
                }
            }
        }
    }

    public byte[] ReadRange(long offset, int length)
    {
        if (length <= 0) return Array.Empty<byte>();
        byte[] buf = new byte[length];
        ReadLogical(offset, buf.AsSpan());
        return buf;
    }

    public void StreamUnwrappedTo(string outputPath, IProgress<double> progress)
    {
        const int BufSize = 1024 * 1024;
        string dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        bool inPlace = PathsEqual(outputPath, SourcePath);
        string writePath = inPlace ? outputPath + ".tmp_save" : outputPath;

        byte[] buf = new byte[BufSize];
        using (var fs = new FileStream(writePath, FileMode.Create, FileAccess.Write, FileShare.None, BufSize))
        {
            long pos = 0;
            while (pos < FileLength)
            {
                int chunk = (int)Math.Min(BufSize, FileLength - pos);
                ReadLogical(pos, buf.AsSpan(0, chunk));
                fs.Write(buf, 0, chunk);
                pos += chunk;
                progress?.Report(0.05 + (double)pos * 0.9 / Math.Max(1L, FileLength));
            }
            fs.Flush(flushToDisk: true);
        }

        if (inPlace)
        {
            CloseHandle();
            File.Move(writePath, outputPath, overwrite: true);
        }
        progress?.Report(1.0);
    }

    public static bool PathsEqual(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
