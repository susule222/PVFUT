using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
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
                if (total == expectedLen)
                {
                    return outBuf;
                }
                // Actual length differed from expectedLen
                if (total < expectedLen)
                {
                    Array.Resize(ref outBuf, total);
                    return outBuf;
                }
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

        int rawLen = Unsafe.ReadUnaligned<int>(ref MemoryMarshalRef(nameSpan, offset));
        int rawOrig = Unsafe.ReadUnaligned<int>(ref MemoryMarshalRef(nameSpan, offset + 4));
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
    private static ref byte MemoryMarshalRef(ReadOnlySpan<byte> span, int offset)
        => ref System.Runtime.InteropServices.MemoryMarshal.GetReference(span.Slice(offset));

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
        PopulateStringPool(pool, nameBytes, 0, nameBytes.Length);
    }

    public static void PopulateStringPool(NewNkpiStringPool pool, byte[] allBytes, int baseOffset, int nameLen)
    {
        if (nameLen < 24)
        {
            pool.dAtmeu7jMX.Add(0);
            return;
        }

        // Compute section offsets (skip first 8 bytes header duplicate)
        int off1 = 8;
        int rawLen1 = Unsafe.ReadUnaligned<int>(ref allBytes[baseOffset + off1]);
        uint c1 = Cn100.MapConst(2859747118u);
        int compLen1 = rawLen1 ^ unchecked((int)c1);
        int off2 = off1 + 8 + compLen1;
        uint c2 = Cn100.MapConst(2592272439u);

        byte[] ansiBuf = null;
        byte[] uniBuf = null;

        // Decompress & decrypt ANSI and Unicode pools in parallel!
        Parallel.Invoke(
            () => ansiBuf = DecryptAndDecompressPoolSection(allBytes.AsSpan(baseOffset, nameLen), off1, "sTrA", c1),
            () => uniBuf = DecryptAndDecompressPoolSection(allBytes.AsSpan(baseOffset, nameLen), off2, "sTrW", c2)
        );

        // Store raw byte buffers ONCE (never call .ToArray() again!)
        var ansiList = pool.dAtmeu7jMX;
        var uniList = pool.LkUmf0dXKL;
        ansiList.Clear();
        uniList.Clear();
        ansiList.Capacity = Math.Max(ansiList.Capacity, ansiBuf.Length + 1024);
        ansiList.AddRange(ansiBuf);
        if (ansiList.Count == 0 || ansiList[ansiList.Count - 1] != 0)
            ansiList.Add(0);

        uniList.Capacity = Math.Max(uniList.Capacity, uniBuf.Length + 1024);
        uniList.AddRange(uniBuf);
        if ((uniList.Count & 1) != 0)
            uniList.Add(0);

        // Pass 1: Scan null terminators for ANSI and Unicode in parallel
        TokenSpan[] ansiTokens = null;
        TokenSpan[] uniTokens = null;
        Parallel.Invoke(
            () => ansiTokens = ScanAnsiTokens(ansiBuf),
            () => uniTokens = ScanUniTokens(uniBuf)
        );

        int ansiCount = ansiTokens.Length;
        int uniCount = uniTokens.Length;
        int totalCount = ansiCount + uniCount;
        string[] decoded = new string[totalCount];

        // Pass 2: Decode strings in chunked parallel (fast ASCII path bypasses UTF-8 validator!)
        Encoding fallbackEnc = GetNonUtf8AnsiEncoding();
        if (ansiCount > 0)
        {
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, ansiCount), range =>
            {
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    var tok = ansiTokens[i];
                    decoded[i] = DecodeAnsiFast(ansiBuf, tok.Start, tok.Len, fallbackEnc);
                }
            });
        }
        if (uniCount > 0)
        {
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, uniCount), range =>
            {
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    var tok = uniTokens[i];
                    decoded[ansiCount + i] = _unicode.GetString(uniBuf, tok.Start, tok.Len);
                }
            });
        }

        // Pass 3: Pre-size all dictionaries/lists and run single dedup pass
        var oldStrings = pool.EPsmqu4RRt;
        var textToOldId = pool.Ie3mggo9Kg;
        var magicToText = pool.EMamdfNO5e;
        var textToMagic = pool.jBxmXj4sJr;
        var magicToOldId = pool.ECpmmZ8jAc;
        var oldIdToMagic = pool.CDXmZ0QI82;

        oldStrings.EnsureCapacity(totalCount);
        textToOldId.EnsureCapacity(totalCount);
        magicToText.EnsureCapacity(totalCount);
        textToMagic.EnsureCapacity(totalCount);
        magicToOldId.EnsureCapacity(totalCount);
        oldIdToMagic.EnsureCapacity(totalCount);

        int[] oldIds = new int[totalCount];
        bool[] isNewOldId = new bool[totalCount];

        for (int i = 0; i < totalCount; i++)
        {
            string s = decoded[i] ?? string.Empty;
            decoded[i] = s;
            if (textToOldId.TryGetValue(s, out int existingId))
            {
                oldIds[i] = existingId;
            }
            else
            {
                int newId = oldStrings.Count;
                oldStrings.Add(s);
                textToOldId.Add(s, newId);
                oldIds[i] = newId;
                isNewOldId[i] = true;
            }
        }

        // Populate independent maps in parallel!
        Parallel.Invoke(
            () =>
            {
                for (int i = 0; i < ansiCount; i++)
                    magicToText.TryAdd(ansiTokens[i].Magic, decoded[i]);
                for (int i = 0; i < uniCount; i++)
                    magicToText.TryAdd(uniTokens[i].Magic, decoded[ansiCount + i]);
            },
            () =>
            {
                for (int i = 0; i < ansiCount; i++)
                    textToMagic.TryAdd(decoded[i], ansiTokens[i].Magic);
                for (int i = 0; i < uniCount; i++)
                    textToMagic.TryAdd(decoded[ansiCount + i], uniTokens[i].Magic);
            },
            () =>
            {
                for (int i = 0; i < ansiCount; i++)
                {
                    int magic = ansiTokens[i].Magic;
                    int oldId = oldIds[i];
                    if (isNewOldId[i])
                        oldIdToMagic.Add(oldId, magic);
                    magicToOldId.TryAdd(magic, oldId);
                }
                for (int i = 0; i < uniCount; i++)
                {
                    int idx = ansiCount + i;
                    int magic = uniTokens[i].Magic;
                    int oldId = oldIds[idx];
                    if (isNewOldId[idx])
                        oldIdToMagic.Add(oldId, magic);
                    magicToOldId.TryAdd(magic, oldId);
                }
            }
        );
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
        // Fast check: if pure ASCII (all bytes < 0x80), skip UTF-8 validation completely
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
        byte[] allBytes = Cn100Opt.ReadInnerOrPlain(filePath);
        if (allBytes.Length < 48)
            throw new InvalidDataException("新版 PVF 文件头长度不足");

        string headKey = Cn100.KeyFor("HeaD", 1);
        byte[] hdrBuf = new byte[48];
        Buffer.BlockCopy(allBytes, 0, hdrBuf, 0, 48);
        NewNkpiDecryptor.ApplyHeaderGuard(hdrBuf);
        CryptoAndHashOpt.LcgXorSpan(headKey, hdrBuf, 2531011);
        NewNkpiHeader header = ParseHeader(hdrBuf);

        if (header.Signature == 1768975214u && header.FileCount > 0 && header.FileCount <= 20000000)
        {
            NewNkpiArchive.HeaderUseGuard0 = false;
        }
        else
        {
            Buffer.BlockCopy(allBytes, 0, hdrBuf, 0, 48);
            CryptoAndHashOpt.LcgXorSpan(headKey, hdrBuf, 2531011);
            header = ParseHeader(hdrBuf);
            NewNkpiArchive.HeaderUseGuard0 = true;
        }

        if (header.Signature != 1768975214u)
            throw new InvalidDataException("不是新版 nkpi PVF 文件");

        int entriesOff = 48;
        int entriesLen = header.FileCount * 24;
        int hashOff = entriesOff + entriesLen;
        int nameOff = hashOff + header.HashTableSize;
        int groupOff = nameOff + header.NameTableSize;
        int groupLen = header.GroupCount * 8;
        int bodyOff = groupOff + groupLen;

        if (bodyOff > allBytes.Length)
            throw new InvalidDataException("新版 PVF 索引区长度异常");

        // Construct empty pool and populate directly from allBytes[nameOff..nameOff+NameTableSize] (ZERO copy!)
        var pool = new NewNkpiStringPool(null);
        PopulateStringPool(pool, allBytes, nameOff, header.NameTableSize);

        var arc = new NewNkpiArchive(
            allBytes, header, pool,
            hashOff, header.HashTableSize,
            nameOff, header.NameTableSize,
            bodyOff, header.BodySize);

        var entries = arc.Entries;
        var hashes = arc.HhWXkRPmg7;
        var groups = arc.SVlX2lOZRR;
        entries.EnsureCapacity(header.FileCount);
        groups.EnsureCapacity(header.GroupCount);

        // Parse Entries, HashTable, and GroupTable in parallel!
        NewNkpiFileEntry[] entryArr = new NewNkpiFileEntry[header.FileCount];
        bool hasMissingMagic = false;
        Parallel.Invoke(
            () =>
            {
                var magicMap = pool.EMamdfNO5e;
                Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, header.FileCount), range =>
                {
                    bool localMissing = false;
                    for (int i = range.Item1; i < range.Item2; i++)
                    {
                        int off = entriesOff + i * 24;
                        int nameMagic = Unsafe.ReadUnaligned<int>(ref allBytes[off]);
                        int pathMagic = Unsafe.ReadUnaligned<int>(ref allBytes[off + 4]);
                        if (!magicMap.TryGetValue(nameMagic, out string nm))
                        {
                            localMissing = true;
                            nm = string.Empty;
                        }
                        if (!magicMap.TryGetValue(pathMagic, out string pm))
                        {
                            localMissing = true;
                            pm = string.Empty;
                        }
                        entryArr[i] = new NewNkpiFileEntry
                        {
                            NameOffset = nameMagic,
                            PathOffset = pathMagic,
                            ChunkIndex = Unsafe.ReadUnaligned<int>(ref allBytes[off + 8]),
                            DataOffset = Unsafe.ReadUnaligned<int>(ref allBytes[off + 12]),
                            DataSize = Unsafe.ReadUnaligned<int>(ref allBytes[off + 16]),
                            DataType = Unsafe.ReadUnaligned<int>(ref allBytes[off + 20]),
                            OriginalIndex = i,
                            Name = nm,
                            Path = pm,
                        };
                    }
                    if (localMissing)
                        System.Threading.Volatile.Write(ref hasMissingMagic, true);
                });
            },
            () =>
            {
                if (header.HashTableSize < 8) return;
                byte[] tmp = ArrayPool<byte>.Shared.Rent(header.HashTableSize);
                try
                {
                    Buffer.BlockCopy(allBytes, hashOff, tmp, 0, header.HashTableSize);
                    CryptoAndHashOpt.LcgXorSpan(Cn100.KeyFor("HASH", 2), tmp.AsSpan(0, header.HashTableSize), 2531011);
                    int fc = Unsafe.ReadUnaligned<int>(ref tmp[0]);
                    int cntOff = 4 + fc * 8;
                    if (fc < 0 || cntOff + 4 > header.HashTableSize) return;
                    int hcnt = Unsafe.ReadUnaligned<int>(ref tmp[cntOff]);
                    int dataOff = cntOff + 4;
                    if (hcnt < 0 || dataOff + hcnt * 4 > header.HashTableSize) return;
                    hashes.EnsureCapacity(hcnt);
                    for (int i = 0; i < hcnt; i++)
                    {
                        int v = Unsafe.ReadUnaligned<int>(ref tmp[dataOff + i * 4]);
                        if (v >= 0) hashes.Add(v);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(tmp);
                }
            },
            () =>
            {
                if (groupLen <= 0) return;
                byte[] tmp = ArrayPool<byte>.Shared.Rent(groupLen);
                try
                {
                    Buffer.BlockCopy(allBytes, groupOff, tmp, 0, groupLen);
                    CryptoAndHashOpt.LcgXorSpan(Cn100.KeyFor("GRPI", 3), tmp.AsSpan(0, groupLen), 2531011);
                    for (int i = 0; i < header.GroupCount; i++)
                    {
                        int o = i * 8;
                        groups.Add(new NewNkpiGroupEntry(
                            Unsafe.ReadUnaligned<int>(ref tmp[o]),
                            Unsafe.ReadUnaligned<int>(ref tmp[o + 4])));
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(tmp);
                }
            }
        );

        if (hasMissingMagic)
        {
            for (int i = 0; i < entryArr.Length; i++)
            {
                var e = entryArr[i];
                if (!pool.EMamdfNO5e.ContainsKey(e.NameOffset))
                    e.Name = pool.Resolve(e.NameOffset);
                if (!pool.EMamdfNO5e.ContainsKey(e.PathOffset))
                    e.Path = pool.Resolve(e.PathOffset);
            }
        }

        entries.AddRange(entryArr);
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
            Buffer.BlockCopy(arc.LMNdsbw0b1, arc.XiMdzlHixv + start, tmp, 0, compLen);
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

        // Fast path: both already normalized lowercase without leading/trailing slashes
        if (!NeedsCombineNorm(path, isDir: true) && !NeedsCombineNorm(name, isDir: false))
            return string.Concat(path, "/", name);

        return NormalizePath(string.Concat(path, "/", name));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool NeedsCombineNorm(string s, bool isDir)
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
