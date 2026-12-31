using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Cn100Outer;
using PvfCode.Services.PvfNkpi;

namespace PvfUtility.SpeedOpt;

public static class NewNkpiOpt
{
    private readonly struct TokenSpan
    {
        public readonly int Start;
        public readonly int Len;
        public readonly int Magic;
        public TokenSpan(int start, int len, int magic)
        {
            Start = start;
            Len = len;
            Magic = magic;
        }
    }

    private static readonly Encoding _utf8 = Encoding.UTF8;
    private static readonly Encoding _unicode = Encoding.Unicode;
    private static readonly Encoding _ascii = Encoding.ASCII;

    public static byte[] ZlibDecompress(byte[] compressed)
    {
        if (compressed == null || compressed.Length < 6)
            return Array.Empty<byte>();
        return ZlibDecompressSpan(compressed.AsSpan(), -1);
    }

    public static unsafe byte[] ZlibDecompressSpan(ReadOnlySpan<byte> compressed, int expectedLen)
    {
        if (compressed.Length < 6)
            return Array.Empty<byte>();

        fixed (byte* ptr = compressed)
        {
            using var ums = new UnmanagedMemoryStream(ptr + 2, compressed.Length - 6);
            using var ds = new DeflateStream(ums, CompressionMode.Decompress, leaveOpen: false);

            if (expectedLen >= 0)
            {
                byte[] outBuf = new byte[expectedLen];
                int total = 0;
                while (total < expectedLen)
                {
                    int n = ds.Read(outBuf, total, expectedLen - total);
                    if (n <= 0) break;
                    total += n;
                }
                if (total < expectedLen)
                    Array.Resize(ref outBuf, total);
                return outBuf;
            }

            using var ms = new MemoryStream(Math.Max(64, compressed.Length * 3));
            ds.CopyTo(ms);
            return ms.ToArray();
        }
    }

    private static byte[] DecryptAndDecompressPoolSection(
        ReadOnlySpan<byte> nameSpan, int offset, string key, uint xorConst)
    {
        if (offset + 8 > nameSpan.Length)
            return Array.Empty<byte>();

        int rawLen = Unsafe.ReadUnaligned<int>(ref MemoryMarshal.GetReference(nameSpan.Slice(offset)));
        int rawOrig = Unsafe.ReadUnaligned<int>(ref MemoryMarshal.GetReference(nameSpan.Slice(offset + 4)));
        int compLen = rawLen ^ unchecked((int)xorConst);
        if (compLen <= 0 || offset + 8 + compLen > nameSpan.Length)
            return Array.Empty<byte>();

        byte[] tmp = ArrayPool<byte>.Shared.Rent(compLen);
        try
        {
            nameSpan.Slice(offset + 8, compLen).CopyTo(tmp.AsSpan(0, compLen));
            string k = Cn100.KeyFor(key, key == "sTrA" ? 5 : 6);
            int seed = GetKeySeed(k);
            CryptoAndHashOpt.StreamXorSeedSpan(tmp.AsSpan(0, compLen), seed, 2531017);
            int expectedLen = rawOrig ^ compLen;
            return ZlibDecompressSpan(tmp.AsSpan(0, compLen), expectedLen >= 0 ? expectedLen : -1);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(tmp);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int GetKeySeed(string key)
    {
        if (Cn100._session == 2)
            return 1988257537 * (byte)key[0] + 449 * ((byte)key[3] + 449 * ((byte)key[2] + 449 * (byte)key[1]));
        return 866031377 * ((byte)key[0] ^ 0x20) + 915 * (((byte)key[3] ^ 0x20) + 915 * (((byte)key[2] ^ 0x20) + 915 * ((byte)key[1] ^ 0x20)));
    }

    public static void InitStringPool(NewNkpiStringPool pool, byte[] nameBytes)
    {
        if (nameBytes == null || nameBytes.Length < 24)
        {
            pool.dAtmeu7jMX.Add(0);
            return;
        }
        PopulateStringPoolCompact(pool, null, 0, nameBytes.Length, nameBytes, hydrateRaw: true);
    }

    public static void HydrateRawBuffersFromNameBytes(NewNkpiStringPool pool, byte[] allBytes, int baseOffset, int nameLen)
    {
        if (nameLen < 24)
        {
            var al = pool.dAtmeu7jMX;
            al.Clear();
            al.Add(0);
            pool.LkUmf0dXKL.Clear();
            return;
        }

        int off1 = 8;
        int rawLen1 = Unsafe.ReadUnaligned<int>(ref allBytes[baseOffset + off1]);
        uint c1 = Cn100.MapConst(2859747118u);
        int compLen1 = rawLen1 ^ unchecked((int)c1);
        int off2 = off1 + 8 + compLen1;
        uint c2 = Cn100.MapConst(2592272439u);

        byte[] ansiBuf = null;
        byte[] uniBuf = null;
        Parallel.Invoke(
            () => ansiBuf = DecryptAndDecompressPoolSection(allBytes.AsSpan(baseOffset, nameLen), off1, "sTrA", c1),
            () => uniBuf = DecryptAndDecompressPoolSection(allBytes.AsSpan(baseOffset, nameLen), off2, "sTrW", c2)
        );

        var ansiList = pool.dAtmeu7jMX;
        var uniList = pool.LkUmf0dXKL;
        ansiList.Clear();
        uniList.Clear();
        ansiList.Capacity = ansiBuf.Length + 64;
        ansiList.AddRange(ansiBuf);
        if (ansiList.Count == 0 || ansiList[ansiList.Count - 1] != 0)
            ansiList.Add(0);

        uniList.Capacity = uniBuf.Length + 64;
        uniList.AddRange(uniBuf);
        if ((uniList.Count & 1) != 0)
            uniList.Add(0);
    }

    private static void PopulateStringPoolCompact(
        NewNkpiStringPool pool,
        DiskBackedArchive disk,
        int nameOff,
        int nameLen,
        byte[] nameBytes,
        bool hydrateRaw)
    {
        if (nameLen < 24 || nameBytes == null)
        {
            pool.dAtmeu7jMX.Add(0);
            return;
        }

        int off1 = 8;
        int rawLen1 = Unsafe.ReadUnaligned<int>(ref nameBytes[off1]);
        uint c1 = Cn100.MapConst(2859747118u);
        int compLen1 = rawLen1 ^ unchecked((int)c1);
        int off2 = off1 + 8 + compLen1;
        uint c2 = Cn100.MapConst(2592272439u);

        byte[] ansiBuf = null;
        byte[] uniBuf = null;
        Parallel.Invoke(
            () => ansiBuf = DecryptAndDecompressPoolSection(nameBytes.AsSpan(0, nameLen), off1, "sTrA", c1),
            () => uniBuf = DecryptAndDecompressPoolSection(nameBytes.AsSpan(0, nameLen), off2, "sTrW", c2)
        );

        if (hydrateRaw)
        {
            var ansiList = pool.dAtmeu7jMX;
            var uniList = pool.LkUmf0dXKL;
            ansiList.Clear();
            uniList.Clear();
            ansiList.Capacity = ansiBuf.Length + 64;
            ansiList.AddRange(ansiBuf);
            if (ansiList.Count == 0 || ansiList[ansiList.Count - 1] != 0)
                ansiList.Add(0);
            uniList.Capacity = uniBuf.Length + 64;
            uniList.AddRange(uniBuf);
            if ((uniList.Count & 1) != 0)
                uniList.Add(0);
        }
        else
        {
            // Keep raw byte lists EMPTY until edit/save! Saves ~350 MB on 115CN!
            pool.dAtmeu7jMX.Clear();
            pool.LkUmf0dXKL.Clear();
        }

        // Scan null terminators for ANSI and Unicode in parallel
        TokenSpan[] ansiTokens = null;
        TokenSpan[] uniTokens = null;
        Parallel.Invoke(
            () => ansiTokens = ScanAnsiTokens(ansiBuf),
            () => uniTokens = ScanUniTokens(uniBuf)
        );

        int ansiCount = ansiTokens.Length;
        int uniCount = uniTokens.Length;
        int totalCount = ansiCount + uniCount;

        // Decode directly into compact parallel arrays & immediately release raw byte buffers!
        Encoding fallbackEnc = GetNonUtf8AnsiEncoding();
        string[] decoded = new string[totalCount];
        int[] ansiMagics = new int[ansiCount];
        int[] uniMagics = new int[uniCount];

        if (ansiCount > 0)
        {
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, ansiCount), range =>
            {
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    var tok = ansiTokens[i];
                    ansiMagics[i] = tok.Magic;
                    decoded[i] = DecodeAnsiFast(ansiBuf, tok.Start, tok.Len, fallbackEnc) ?? string.Empty;
                }
            });
        }
        ansiBuf = null;
        ansiTokens = null;

        if (uniCount > 0)
        {
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, uniCount), range =>
            {
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    var tok = uniTokens[i];
                    uniMagics[i] = tok.Magic;
                    decoded[ansiCount + i] = _unicode.GetString(uniBuf, tok.Start, tok.Len) ?? string.Empty;
                }
            });
        }
        uniBuf = null;
        uniTokens = null;

        // Deduplicate using transient CompactStringIndex (~60 MB instead of 400+ MB Dictionaries!)
        var oldStrings = pool.EPsmqu4RRt;
        oldStrings.Clear();
        oldStrings.Capacity = Math.Max(16, totalCount); // upper bound; TrimExcess() right after

        var tempIdx = new CompactStringIndex(oldStrings, totalCount);
        int[] ansiOldIds = new int[ansiCount];
        int[] uniOldIds = new int[uniCount];
        var oldIdToMagicList = new List<int>(totalCount);
        var tagToOldId = new Dictionary<string, int>(8192, StringComparer.Ordinal);

        for (int i = 0; i < ansiCount; i++)
        {
            string s = decoded[i];
            decoded[i] = null; // allow GC earlier
            int oldId = tempIdx.GetOrAdd(s, out bool isNew);
            ansiOldIds[i] = oldId;
            if (isNew)
            {
                oldIdToMagicList.Add(ansiMagics[i]);
                if (s.Length >= 3 && s[0] == '[' && s[s.Length - 1] == ']')
                    tagToOldId.TryAdd(s, oldId);
            }
        }
        for (int i = 0; i < uniCount; i++)
        {
            int di = ansiCount + i;
            string s = decoded[di];
            decoded[di] = null;
            int oldId = tempIdx.GetOrAdd(s, out bool isNew);
            uniOldIds[i] = oldId;
            if (isNew)
            {
                oldIdToMagicList.Add(uniMagics[i]);
                if (s.Length >= 3 && s[0] == '[' && s[s.Length - 1] == ']')
                    tagToOldId.TryAdd(s, oldId);
            }
        }

        // Release temporary structures immediately
        decoded = null;
        tempIdx = null;
        oldStrings.TrimExcess();

        // ansiMagics and uniMagics are already strictly ascending (scanned sequentially from 0)
        int[] oldIdToMagic = oldIdToMagicList.ToArray();
        oldIdToMagicList = null;

        // Keep original 5 Dictionaries on NewNkpiStringPool completely EMPTY!
        var state = new CompactPoolState(
            oldStrings,
            oldIdToMagic,
            ansiMagics,
            ansiOldIds,
            uniMagics,
            uniOldIds,
            tagToOldId,
            disk,
            nameOff,
            nameLen)
        {
            RawHydrated = hydrateRaw
        };

        CompactPoolState.PoolTable.AddOrUpdate(pool, state);
        CompactPoolState.StringsTable.AddOrUpdate(oldStrings, state);
    }

    private static TokenSpan[] ScanAnsiTokens(byte[] buf)
    {
        var list = new List<TokenSpan>(Math.Max(16, buf.Length / 16));
        int start = 0;
        int len = buf.Length;
        for (int i = 0; i <= len; i++)
        {
            if (i >= len || buf[i] == 0)
            {
                if (i > start)
                    list.Add(new TokenSpan(start, i - start, start << 1));
                start = i + 1;
            }
        }
        return list.ToArray();
    }

    private static TokenSpan[] ScanUniTokens(byte[] buf)
    {
        if (buf.Length < 2) return Array.Empty<TokenSpan>();
        var list = new List<TokenSpan>(Math.Max(16, buf.Length / 24));
        int start = 0;
        int len = buf.Length;
        for (int i = 0; i + 1 < len; i += 2)
        {
            if (buf[i] == 0 && buf[i + 1] == 0)
            {
                if (i > start)
                    list.Add(new TokenSpan(start, i - start, ((start >> 1) << 1) | 1));
                start = i + 2;
            }
        }
        return list.ToArray();
    }

    private static Encoding GetNonUtf8AnsiEncoding()
    {
        if (Cn100._session == 2)
            return Cn100.GetCp949();
        if (Cn100._session == 1)
            return (Cn100._version == 2 || Cn100._version == 3) ? Cn100.GetCp949() : Cn100.GetGb18030();
        return null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string DecodeAnsiFast(byte[] bytes, int start, int len, Encoding fallbackEnc)
    {
        int end = start + len;
        bool isAscii = true;
        for (int i = start; i < end; i++)
        {
            if ((bytes[i] & 0x80) != 0)
            {
                isAscii = false;
                break;
            }
        }
        if (isAscii)
            return _ascii.GetString(bytes, start, len);

        if (fallbackEnc != null && !IsValidUtf8Fast(bytes, start, len))
            return fallbackEnc.GetString(bytes, start, len);
        return _utf8.GetString(bytes, start, len);
    }

    private static bool IsValidUtf8Fast(byte[] b, int start, int len)
    {
        int i = start;
        int end = start + len;
        while (i < end)
        {
            byte b0 = b[i];
            if (b0 < 128) { i++; continue; }
            int cont;
            if ((b0 & 0xE0) == 192) { cont = 1; if (b0 < 194) return false; }
            else if ((b0 & 0xF0) == 224) { cont = 2; }
            else if ((b0 & 0xF8) == 240) { cont = 3; if (b0 > 244) return false; }
            else return false;
            if (i + cont >= end) return false;
            for (int j = 1; j <= cont; j++)
                if ((b[i + j] & 0xC0) != 128) return false;
            i += cont + 1;
        }
        return true;
    }

    public static NewNkpiArchive Open(string filePath)
    {
        long fileLength = new FileInfo(filePath).Length;
        if (fileLength < 48)
            throw new InvalidDataException("新版 PVF 文件头长度不足");

        // Resolve keys WITHOUT reading the whole 800MB+ PVF file into memory!
        byte[][] keys = Cn100.ResolveKeysFor(filePath);
        bool wrapped = keys != null;
        Cn100._wrapped = wrapped;
        Cn100._keys = wrapped ? keys : null;

        var disk = new DiskBackedArchive(filePath, fileLength, wrapped, keys);

        byte[] rawHdr = disk.ReadRange(0, 48);
        Cn100.DetectSession(rawHdr);

        string headKey = Cn100.KeyFor("HeaD", 1);
        byte[] hdrBuf = new byte[48];
        Buffer.BlockCopy(rawHdr, 0, hdrBuf, 0, 48);
        NewNkpiDecryptor.ApplyHeaderGuard(hdrBuf);
        CryptoAndHashOpt.LcgXorSpan(headKey, hdrBuf, 2531011);
        NewNkpiHeader header = ParseHeader(hdrBuf);

        if (header.Signature == 1768975214u && header.FileCount > 0 && header.FileCount <= 20000000)
        {
            NewNkpiArchive.HeaderUseGuard0 = false;
        }
        else
        {
            Buffer.BlockCopy(rawHdr, 0, hdrBuf, 0, 48);
            CryptoAndHashOpt.LcgXorSpan(headKey, hdrBuf, 2531011);
            header = ParseHeader(hdrBuf);
            NewNkpiArchive.HeaderUseGuard0 = true;
        }

        if (header.Signature != 1768975214u)
        {
            disk.Dispose();
            throw new InvalidDataException("不是新版 nkpi PVF 文件");
        }

        int entriesOff = 48;
        int entriesLen = header.FileCount * 24;
        int hashOff = entriesOff + entriesLen;
        int nameOff = hashOff + header.HashTableSize;
        int groupOff = nameOff + header.NameTableSize;
        int groupLen = header.GroupCount * 8;
        int bodyOff = groupOff + groupLen;

        if (bodyOff > fileLength)
        {
            disk.Dispose();
            throw new InvalidDataException("新版 PVF 索引区长度异常");
        }

        disk.HashOff = hashOff;
        disk.HashLen = header.HashTableSize;
        disk.NameOff = nameOff;
        disk.NameLen = header.NameTableSize;
        disk.BodyOff = bodyOff;
        disk.BodyLen = header.BodySize;

        // Read Entries directly into packed 24-byte struct array (~152 MB vs ~1,100 MB objects!)
        var compactEntries = new CompactEntry[header.FileCount];
        disk.ReadLogical(entriesOff, MemoryMarshal.AsBytes(compactEntries.AsSpan()));
        disk.Entries = compactEntries;

        // Read ONLY NameTable and GroupTable from disk (skip HashTable & Body entirely!)
        var pool = new NewNkpiStringPool(null);
        byte[] nameBytes = disk.ReadRange(nameOff, header.NameTableSize);
        PopulateStringPoolCompact(pool, disk, nameOff, header.NameTableSize, nameBytes, hydrateRaw: false);
        nameBytes = null;

        var arc = new NewNkpiArchive(
            Array.Empty<byte>(), header, pool,
            hashOff, header.HashTableSize,
            nameOff, header.NameTableSize,
            bodyOff, header.BodySize);

        if (groupLen > 0)
        {
            var groups = arc.SVlX2lOZRR;
            groups.EnsureCapacity(header.GroupCount);
            byte[] grpBuf = ArrayPool<byte>.Shared.Rent(groupLen);
            try
            {
                disk.ReadLogical(groupOff, grpBuf.AsSpan(0, groupLen));
                CryptoAndHashOpt.LcgXorSpan(Cn100.KeyFor("GRPI", 3), grpBuf.AsSpan(0, groupLen), 2531011);
                for (int i = 0; i < header.GroupCount; i++)
                {
                    int o = i * 8;
                    groups.Add(new NewNkpiGroupEntry(
                        Unsafe.ReadUnaligned<int>(ref grpBuf[o]),
                        Unsafe.ReadUnaligned<int>(ref grpBuf[o + 4])));
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(grpBuf);
            }
        }

        DiskBackedArchive.Table.AddOrUpdate(arc, disk);
        Cn100._archive = arc;
        Cn100Opt.BindPoolState(pool);
        return arc;
    }

    private static NewNkpiHeader ParseHeader(byte[] buf)
    {
        byte[] guid = new byte[20];
        Buffer.BlockCopy(buf, 4, guid, 0, 20);
        return new NewNkpiHeader
        {
            Signature = Unsafe.ReadUnaligned<uint>(ref buf[0]),
            Guid = guid,
            FileCount = Unsafe.ReadUnaligned<int>(ref buf[24]),
            Padding = Unsafe.ReadUnaligned<int>(ref buf[28]),
            BodySize = Unsafe.ReadUnaligned<int>(ref buf[32]),
            GroupCount = Unsafe.ReadUnaligned<int>(ref buf[36]),
            HashTableSize = Unsafe.ReadUnaligned<int>(ref buf[40]),
            NameTableSize = Unsafe.ReadUnaligned<int>(ref buf[44])
        };
    }

    public static byte[] GetChunkUnlocked(NewNkpiArchive arc, int chunkIndex)
    {
        if (arc.Ni6XahVXdm.TryGetValue(chunkIndex, out byte[] cached))
            return cached;

        var groups = arc.SVlX2lOZRR;
        if ((uint)chunkIndex >= (uint)groups.Count)
            return Array.Empty<byte>();

        int start = chunkIndex > 0 ? groups[chunkIndex - 1].CompressedSize : 0;
        var grp = groups[chunkIndex];
        int compLen = grp.CompressedSize - start;
        if (compLen <= 0 || start + compLen > arc.Sj9XbASV0g)
            return Array.Empty<byte>();

        byte[] tmp = ArrayPool<byte>.Shared.Rent(compLen);
        byte[] decomp;
        try
        {
            if (DiskBackedArchive.Table.TryGetValue(arc, out var disk))
            {
                disk.ReadLogical((long)arc.XiMdzlHixv + start, tmp.AsSpan(0, compLen));
            }
            else
            {
                Buffer.BlockCopy(arc.LMNdsbw0b1, arc.XiMdzlHixv + start, tmp, 0, compLen);
            }
            CryptoAndHashOpt.LcgXorSpan(Cn100.KeyFor("BodY", 4), tmp.AsSpan(0, compLen), 2531011);
            decomp = ZlibDecompressSpan(tmp.AsSpan(0, compLen), grp.OriginalSize);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(tmp);
        }

        arc.Ni6XahVXdm[chunkIndex] = decomp;
        Cn100Opt.TrackChunkAdded(arc, chunkIndex, decomp.Length);
        return decomp;
    }

    public static byte[] GetFileRawData(NewNkpiArchive arc, int chunkIndex, int dataOffset, int dataSize)
    {
        if (dataSize <= 0)
            return Array.Empty<byte>();
        byte[] chunk;
        lock (arc)
        {
            chunk = GetChunkUnlocked(arc, chunkIndex);
        }
        if (dataOffset < 0 || dataOffset + dataSize > chunk.Length)
            return Array.Empty<byte>();
        byte[] dst = new byte[dataSize];
        Buffer.BlockCopy(chunk, dataOffset, dst, 0, dataSize);
        return dst;
    }

    public static byte[] GetRawChunkSlice(NewNkpiArchive arc, int chunkIndex)
    {
        var groups = arc.SVlX2lOZRR;
        if ((uint)chunkIndex >= (uint)groups.Count)
            return Array.Empty<byte>();
        int start = chunkIndex > 0 ? groups[chunkIndex - 1].CompressedSize : 0;
        int compLen = groups[chunkIndex].CompressedSize - start;
        if (compLen <= 0 || start + compLen > arc.Sj9XbASV0g)
            return Array.Empty<byte>();

        if (DiskBackedArchive.Table.TryGetValue(arc, out var disk))
            return disk.ReadRange((long)arc.XiMdzlHixv + start, compLen);

        byte[] dst = new byte[compLen];
        Buffer.BlockCopy(arc.LMNdsbw0b1, arc.XiMdzlHixv + start, dst, 0, compLen);
        return dst;
    }

    public static void HydrateEntriesAndHashesIfNeeded(NewNkpiArchive arc, bool needHashes)
    {
        if (!DiskBackedArchive.Table.TryGetValue(arc, out var disk))
            return;

        var entries = arc.Entries;
        if (entries.Count == 0 && disk.Entries != null && disk.Entries.Length > 0)
        {
            var cEntries = disk.Entries;
            var pool = arc.StringPool;
            entries.EnsureCapacity(cEntries.Length);
            for (int i = 0; i < cEntries.Length; i++)
            {
                ref readonly var ce = ref cEntries[i];
                entries.Add(new NewNkpiFileEntry
                {
                    NameOffset = ce.NameOffset,
                    PathOffset = ce.PathOffset,
                    ChunkIndex = ce.ChunkIndex,
                    DataOffset = ce.DataOffset,
                    DataSize = ce.DataSize,
                    DataType = ce.DataType,
                    OriginalIndex = i,
                    Name = pool.Resolve(ce.NameOffset),
                    Path = pool.Resolve(ce.PathOffset)
                });
            }
        }

        if (needHashes && arc.HhWXkRPmg7.Count == 0 && disk.HashLen >= 8)
        {
            byte[] tmp = disk.ReadRange(disk.HashOff, disk.HashLen);
            CryptoAndHashOpt.LcgXorSpan(Cn100.KeyFor("HASH", 2), tmp.AsSpan(), 2531011);
            int fc = Unsafe.ReadUnaligned<int>(ref tmp[0]);
            int cntOff = 4 + fc * 8;
            if (fc >= 0 && cntOff + 4 <= tmp.Length)
            {
                int hcnt = Unsafe.ReadUnaligned<int>(ref tmp[cntOff]);
                int dataOff = cntOff + 4;
                if (hcnt >= 0 && dataOff + hcnt * 4 <= tmp.Length)
                {
                    var hashes = arc.HhWXkRPmg7;
                    hashes.EnsureCapacity(hcnt);
                    for (int i = 0; i < hcnt; i++)
                    {
                        int v = Unsafe.ReadUnaligned<int>(ref tmp[dataOff + i * 4]);
                        if (v >= 0) hashes.Add(v);
                    }
                }
            }
        }
    }

    public static void SaveOriginal(NewNkpiArchive arc, string outputPath, IProgress<double> progress)
    {
        if (DiskBackedArchive.Table.TryGetValue(arc, out var disk))
        {
            disk.StreamUnwrappedTo(outputPath, progress);
            return;
        }

        // Fallback if in-memory LMNdsbw0b1 exists
        string dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        progress?.Report(0.01);
        byte[] all = arc.LMNdsbw0b1;
        using var fs = File.Create(outputPath);
        for (int i = 0; i < all.Length; i += 1048576)
        {
            int n = Math.Min(1048576, all.Length - i);
            fs.Write(all, i, n);
            progress?.Report(0.05 + (double)(i + n) * 0.9 / Math.Max(1, all.Length));
        }
        progress?.Report(1.0);
    }

    public static void SaveWithTemplate(
        NewNkpiArchive arc,
        string outputPath,
        IEnumerable<NewNkpiBuildFile> files,
        NewNkpiStringPool stringPool,
        byte[] guid,
        IProgress<double> progress)
    {
        DiskBackedArchive.Table.TryGetValue(arc, out var disk);
        if (disk != null)
            HydrateEntriesAndHashesIfNeeded(arc, needHashes: false);

        progress?.Report(0.01);
        List<NewNkpiBuildFile> list = NewNkpiArchive.aLNdIogdW4(files);
        List<NewNkpiFileEntry> modifiedEntries = new List<NewNkpiFileEntry>(list.Count);
        List<(NewNkpiBuildFile, NewNkpiFileEntry)> newFiles = new List<(NewNkpiBuildFile, NewNkpiFileEntry)>();
        Dictionary<int, byte[]> updatedMap = new Dictionary<int, byte[]>();
        bool structuralChange = list.Count != arc.Entries.Count;

        foreach (NewNkpiBuildFile bf in list)
        {
            string normPath = NormalizePath(bf.FullPath);
            (string dir, string fname) = NewNkpiArchive.FVgdKoVmah(normPath);
            if (bf.OriginalIndex >= 0 && bf.OriginalIndex < arc.Entries.Count)
            {
                NewNkpiFileEntry orig = arc.Entries[bf.OriginalIndex];
                string origFull = CombinePath(orig.Path, orig.Name);
                bool renamed = !normPath.Equals(origFull, StringComparison.OrdinalIgnoreCase);
                bool typeChanged = bf.DataType != orig.DataType;
                structuralChange |= renamed | typeChanged;
                var entry = new NewNkpiFileEntry
                {
                    Name = fname,
                    Path = dir,
                    NameOffset = renamed ? stringPool.GetOrAddMagic(fname) : orig.NameOffset,
                    PathOffset = renamed ? NewNkpiArchive.iOud0Ev9tO(dir, stringPool) : orig.PathOffset,
                    ChunkIndex = orig.ChunkIndex,
                    DataOffset = orig.DataOffset,
                    DataSize = orig.DataSize,
                    DataType = bf.DataType,
                    OriginalIndex = bf.OriginalIndex
                };
                if (bf.IsUpdated && arc.jkZduRJJsM(orig, bf.RawData))
                    updatedMap[bf.OriginalIndex] = bf.RawData ?? Array.Empty<byte>();
                modifiedEntries.Add(entry);
            }
            else
            {
                structuralChange = true;
                var entry = new NewNkpiFileEntry
                {
                    Name = fname,
                    Path = dir,
                    NameOffset = stringPool.GetOrAddMagic(fname),
                    PathOffset = NewNkpiArchive.iOud0Ev9tO(dir, stringPool),
                    ChunkIndex = -1,
                    DataOffset = 0,
                    DataSize = bf.RawData?.Length ?? 0,
                    DataType = bf.DataType,
                    OriginalIndex = -1
                };
                modifiedEntries.Add(entry);
                newFiles.Add((bf, entry));
            }
        }

        if (!structuralChange && updatedMap.Count == 0 && !stringPool.IsModified)
        {
            SaveOriginal(arc, outputPath, progress);
            return;
        }

        List<byte[]> newChunkBytesList = arc.Esadvx6dI7(newFiles, arc.SVlX2lOZRR.Count, progress);

        byte[] hashBytes;
        if (structuralChange)
        {
            if (disk != null) HydrateEntriesAndHashesIfNeeded(arc, needHashes: true);
            hashBytes = NewNkpiArchive.Mk2dY5fJXG(modifiedEntries, stringPool, arc.HhWXkRPmg7);
            NewNkpiDecryptor.Decrypt(Cn100.KeyFor("HASH", 2), hashBytes);
        }
        else if (disk != null)
        {
            hashBytes = disk.ReadRange(disk.HashOff, disk.HashLen);
        }
        else
        {
            hashBytes = new byte[arc.aqbd6v2wDe];
            Buffer.BlockCopy(arc.LMNdsbw0b1, arc.nEIdMdFIMK, hashBytes, 0, arc.aqbd6v2wDe);
        }

        byte[] nameBytes;
        if (stringPool.IsModified)
        {
            nameBytes = stringPool.ToNameBytes();
        }
        else if (disk != null)
        {
            nameBytes = disk.ReadRange(disk.NameOff, disk.NameLen);
        }
        else
        {
            nameBytes = new byte[arc.RdddtkQoAI];
            Buffer.BlockCopy(arc.LMNdsbw0b1, arc.PJLdhj8gHg, nameBytes, 0, arc.RdddtkQoAI);
        }

        bool inPlace = disk != null && DiskBackedArchive.PathsEqual(outputPath, disk.SourcePath);
        string writePath = inPlace ? outputPath + ".tmp_save" : outputPath;

        var compatAsm = Array.Find(AppDomain.CurrentDomain.GetAssemblies(), a => string.Equals(a.GetName().Name, "PvfUtility.FullFix.Compat", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("PvfUtility.FullFix.Compat assembly not loaded");
        var rfType = compatAsm.GetType("PvfUtility.FullFix.RuntimeFixes", throwOnError: true);
        var streamWrite = rfType.GetMethod("StreamWriteNkpiBodyAndHeader", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)
            ?? throw new MissingMethodException("RuntimeFixes.StreamWriteNkpiBodyAndHeader");
        streamWrite.Invoke(null, new object[]
        {
            writePath,
            hashBytes,
            nameBytes,
            arc,
            modifiedEntries,
            updatedMap,
            newChunkBytesList,
            guid,
            arc.Header.Padding,
            NewNkpiArchive.HeaderUseGuard0,
            Cn100.KeyFor("HeaD", 1),
            Cn100.KeyFor("GRPI", 3),
            Cn100.KeyFor("BodY", 4),
            progress
        });

        if (inPlace)
        {
            disk.CloseHandle();
            File.Move(writePath, outputPath, overwrite: true);
        }
    }

    // --- NewNkpiStringPool Hooks ---
    public static string PoolResolve(NewNkpiStringPool pool, int magicOffset)
    {
        if (CompactPoolState.PoolTable.TryGetValue(pool, out var st))
            return st.Resolve(pool, magicOffset);

        if (pool.EMamdfNO5e.TryGetValue(magicOffset, out string val))
            return val;
        val = pool.YUSmbLNv35(magicOffset);
        pool.PI7XtVe1Pi(magicOffset, val);
        return val;
    }

    public static int PoolGetOldIdByMagic(NewNkpiStringPool pool, int magicOffset)
    {
        if (CompactPoolState.PoolTable.TryGetValue(pool, out var st))
            return st.GetOldIdByMagic(pool, magicOffset);

        if (pool.ECpmmZ8jAc.TryGetValue(magicOffset, out int val))
            return val;
        return pool.rWiXztDKC4(pool.Resolve(magicOffset), magicOffset);
    }

    public static int PoolGetMagicByOldId(NewNkpiStringPool pool, int oldId, Func<int, string> resolveOldString)
    {
        if (CompactPoolState.PoolTable.TryGetValue(pool, out var st))
            return st.GetMagicByOldId(pool, oldId, resolveOldString);

        if (pool.CDXmZ0QI82.TryGetValue(oldId, out int val))
            return val;
        string text = resolveOldString(oldId);
        return pool.GetOrAddMagic(text);
    }

    public static int PoolGetOrAddMagic(NewNkpiStringPool pool, string text)
    {
        if (CompactPoolState.PoolTable.TryGetValue(pool, out var st))
            return st.GetOrAddMagic(pool, text);

        text ??= string.Empty;
        if (pool.jBxmXj4sJr.TryGetValue(text, out int val))
            return val;
        if (NewNkpiStringPool.IxDmaVFLHF(text))
        {
            int count = pool.dAtmeu7jMX.Count;
            pool.dAtmeu7jMX.AddRange(Encoding.UTF8.GetBytes(text));
            pool.dAtmeu7jMX.Add(0);
            pool.IsModified = true;
            val = count << 1;
            pool.PI7XtVe1Pi(val, text);
            return val;
        }
        int num = pool.LkUmf0dXKL.Count / 2;
        pool.LkUmf0dXKL.AddRange(Encoding.Unicode.GetBytes(text));
        pool.LkUmf0dXKL.Add(0);
        pool.LkUmf0dXKL.Add(0);
        pool.IsModified = true;
        val = (num << 1) | 1;
        pool.PI7XtVe1Pi(val, text);
        return val;
    }

    public static byte[] PoolToNameBytes(NewNkpiStringPool pool)
    {
        if (CompactPoolState.PoolTable.TryGetValue(pool, out var st))
            st.EnsureRawHydrated(pool);

        byte[] ansi = pool.dAtmeu7jMX.ToArray();
        byte[] uni = pool.LkUmf0dXKL.ToArray();
        byte[] compAnsi = NewNkpiDecryptor.ZlibCompress(ansi);
        CryptoAndHashOpt.StreamXorSeedSpan(compAnsi, GetKeySeed(Cn100.KeyFor("sTrA", 5)), 2531017);
        byte[] compUni = NewNkpiDecryptor.ZlibCompress(uni);
        CryptoAndHashOpt.StreamXorSeedSpan(compUni, GetKeySeed(Cn100.KeyFor("sTrW", 6)), 2531017);

        uint c1 = Cn100.MapConst(2859747118u);
        uint c2 = Cn100.MapConst(2592272439u);
        using var ms = new MemoryStream(24 + compAnsi.Length + compUni.Length);
        WritePoolSectionHdr(ms, compAnsi.Length, ansi.Length, c1);
        WritePoolSectionHdr(ms, compAnsi.Length, ansi.Length, c1);
        ms.Write(compAnsi, 0, compAnsi.Length);
        WritePoolSectionHdr(ms, compUni.Length, uni.Length, c2);
        ms.Write(compUni, 0, compUni.Length);
        return ms.ToArray();
    }

    private static void WritePoolSectionHdr(Stream s, int compLen, int origLen, uint xorConst)
    {
        Span<byte> buf = stackalloc byte[8];
        Unsafe.WriteUnaligned(ref buf[0], compLen ^ unchecked((int)xorConst));
        Unsafe.WriteUnaligned(ref buf[4], origLen ^ compLen);
        s.Write(buf);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        int len = path.Length;
        char first = path[0];
        char last = path[len - 1];
        bool needsFix = first == '/' || first == '\\' || first == '.' || char.IsWhiteSpace(first) || last == '/' || last == '\\' || char.IsWhiteSpace(last);
        if (!needsFix)
        {
            for (int i = 0; i < len; i++)
            {
                char c = path[i];
                if (c == '\\' || (c >= 'A' && c <= 'Z'))
                {
                    needsFix = true;
                    break;
                }
            }
            if (!needsFix)
                return path;
        }

        return NormalizePathSlow(path);
    }

    private static string NormalizePathSlow(string path)
    {
        string text = path.Replace('\\', '/').Trim();
        int s = 0;
        while (s < text.Length)
        {
            if (text[s] == '/') { s++; continue; }
            if (s + 1 < text.Length && text[s] == '.' && text[s + 1] == '/') { s += 2; continue; }
            break;
        }
        int e = text.Length;
        while (e > s && text[e - 1] == '/') e--;
        if (s == 0 && e == text.Length)
            return text.ToLowerInvariant();
        if (e <= s) return string.Empty;
        return text.Substring(s, e - s).ToLowerInvariant();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string CombinePath(string path, string name)
    {
        if (string.IsNullOrEmpty(path))
            return NormalizePath(name);
        if (string.IsNullOrEmpty(name))
            return NormalizePath(path);

        if (!NeedsCombineNorm(path) && !NeedsCombineNorm(name))
            return string.Concat(path, "/", name);

        return NormalizePath(string.Concat(path, "/", name));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool NeedsCombineNorm(string s)
    {
        int len = s.Length;
        char first = s[0];
        if (first <= ' ' || first == '/' || first == '\\' || first == '.')
            return true;
        char last = s[len - 1];
        if (last <= ' ' || last == '/' || last == '\\')
            return true;
        for (int i = 0; i < len; i++)
        {
            char c = s[i];
            if (c == '\\' || (c >= 'A' && c <= 'Z'))
                return true;
        }
        return false;
    }
}
