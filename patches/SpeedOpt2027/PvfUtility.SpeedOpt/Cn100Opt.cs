using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Cn100Outer;
using PvfCode;
using PvfCode.Models.Pvf.Enums;
using PvfCode.Services.PvfNkpi;

namespace PvfUtility.SpeedOpt;

public static class Cn100Opt
{
    private const int ChunkBudgetCount = 256;
    private const long ChunkBudgetBytes = 48L * 1024 * 1024;
    private const long LoadedBudgetBytes = 32L * 1024 * 1024;
    private const int FileReadBufferSize = 1024 * 1024;
    private const int SegmentSize = 10485760;
    private const int SegmentHead = 10240;

    private static readonly byte[] ZeroIv = new byte[16];

    private static byte[][] _cachedCn100Keys;
    private static byte[][] _cachedUs110Keys;
    private static byte[][] _cachedUs115Keys;
    private static readonly object _keyCacheLock = new object();
    private static readonly object _poolBindLock = new object();

    public static void BindPoolState(NewNkpiStringPool sp)
    {
        if (sp == null || ReferenceEquals(Volatile.Read(ref Cn100._poolOwner), sp))
            return;
        lock (_poolBindLock)
        {
            if (ReferenceEquals(Cn100._poolOwner, sp))
                return;
            Cn100._poolTexts = sp.EPsmqu4RRt;
            Cn100._poolResolve = sp.Resolve;
            Cn100._poolOldId = sp.GetOldIdByMagic;
            Cn100._poolMagicByOldId = sp.GetMagicByOldId;
            Cn100._tagIds = null;
            Cn100._legacyToMagic = new Dictionary<int, int>();
            Volatile.Write(ref Cn100._poolOwner, sp);
        }
    }

    private sealed class ChunkBudgetState
    {
        public readonly Queue<int> Order = new Queue<int>(ChunkBudgetCount + 16);
        public readonly Dictionary<int, int> Sizes = new Dictionary<int, int>(ChunkBudgetCount + 16);
        public long TotalBytes;
    }

    private static readonly ConditionalWeakTable<NewNkpiArchive, ChunkBudgetState> _chunkBudgets =
        new ConditionalWeakTable<NewNkpiArchive, ChunkBudgetState>();

    private static void EnsureStaticKeys()
    {
        if (_cachedCn100Keys != null && _cachedUs110Keys != null && _cachedUs115Keys != null)
            return;
        lock (_keyCacheLock)
        {
            _cachedCn100Keys ??= Cn100.DeriveKeys(
                Cn100.GetEmbeddedSk(),
                Cn100.EmbeddedPem,
                Cn100.HexToBytes(Cn100.EmbeddedAesHex));
            _cachedUs110Keys ??= Cn100.SplitKeys(Cn100.EmbeddedUS110KeysB64);
            _cachedUs115Keys ??= Cn100.SplitKeys(Cn100.EmbeddedUS115KeysB64);
        }
    }

    public static byte[][] TryProfiles(string path, string dir)
    {
        int num = 0;
        try
        {
            num = Cn100.CountSegments(new FileInfo(path).Length);
        }
        catch
        {
        }

        EnsureStaticKeys();

        if (_cachedCn100Keys != null && _cachedCn100Keys.Length >= num && HeadUnwrapsToNkpiFast(path, _cachedCn100Keys))
        {
            Cn100._version = 1;
            return _cachedCn100Keys;
        }
        if (_cachedUs110Keys != null && _cachedUs110Keys.Length >= num && HeadUnwrapsToNkpiFast(path, _cachedUs110Keys))
        {
            Cn100._version = 2;
            return _cachedUs110Keys;
        }
        if (_cachedUs115Keys != null && _cachedUs115Keys.Length >= num && HeadUnwrapsToNkpiFast(path, _cachedUs115Keys))
        {
            Cn100._version = 3;
            return _cachedUs115Keys;
        }

        if (!string.IsNullOrEmpty(dir))
        {
            byte[] sk = Cn100.TryReadWholeFile(Path.Combine(dir, "sk.dat"), 1048576);
            if (sk != null && sk.Length >= 128 && sk.Length % 128 == 0)
            {
                string[] exeInfo = Cn100.TryScanDnfExe(Path.Combine(dir, "DNF.exe"))
                                ?? Cn100.TryScanDnfExe(Path.Combine(dir, "DFO.exe"));
                if (exeInfo != null)
                {
                    byte[][] keys = Cn100.DeriveKeys(sk, exeInfo[0], Cn100.HexToBytes(exeInfo[1]));
                    if (keys != null && keys.Length >= num && HeadUnwrapsToNkpiFast(path, keys))
                    {
                        Cn100._version = 4;
                        return keys;
                    }
                }
            }
        }
        return null;
    }

    private static bool HeadUnwrapsToNkpiFast(string path, byte[][] keys)
    {
        try
        {
            if (keys == null || keys.Length == 0 || keys[0] == null)
                return false;
            byte[] buf = Cn100.ReadBytesAt(path, 0L, SegmentHead);
            if (buf == null) return false;
            using Aes aes = Aes.Create();
            aes.Key = keys[0];
            byte[] dec = new byte[48];
            Span<byte> head = stackalloc byte[SegmentHead];
            aes.DecryptCbc(buf.AsSpan(0, SegmentHead), ZeroIv, head, PaddingMode.None);
            CryptoAndHashOpt.StreamXorSeedSpan(head.Slice(0, 48), unchecked((int)447656710u), 2531011);
            return BitConverter.ToUInt32(head.Slice(0, 4)) == 1768975214u;
        }
        catch
        {
            return false;
        }
    }

    public static byte[] ReadInnerOrPlain(string path)
    {
        byte[][] keys = Cn100.ResolveKeysFor(path);
        if (keys == null)
        {
            Cn100._wrapped = false;
            byte[] plain = ReadFileSequential(path);
            Cn100.DetectSession(plain);
            return plain;
        }
        Cn100._wrapped = true;
        Cn100._keys = keys;
        byte[] unwrapped = UnwrapFile(path, keys);
        Cn100.DetectSession(unwrapped);
        return unwrapped;
    }

    private static byte[] ReadFileSequential(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileReadBufferSize, FileOptions.SequentialScan);
        long length = fs.Length;
        if (length > int.MaxValue)
            throw new InvalidDataException("PVF exceeds 2 GB, cannot load in memory");
        byte[] data = new byte[length];
        ReadFull(fs, data, 0, (int)length);
        return data;
    }

    public static byte[] UnwrapFile(string path, byte[][] keys)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileReadBufferSize, FileOptions.SequentialScan);
        long length = fs.Length;
        if (length > int.MaxValue)
            throw new InvalidDataException("CN100: pvf exceeds 2 GB, cannot unwrap in memory");
        int segCount = Cn100.CountSegments(length);
        if (segCount > keys.Length)
            throw new InvalidDataException("CN100: file needs " + segCount + " segment keys but only " + keys.Length + " are available");

        byte[] data = new byte[length];
        ReadFull(fs, data, 0, (int)length);

        // Decrypt all 10KB segment heads in parallel with thread-local Aes instance
        Parallel.For(
            0,
            segCount,
            () => Aes.Create(),
            (i, _, aes) =>
            {
                long off = (long)i * SegmentSize;
                int segLen = (int)Math.Min(SegmentSize, length - off);
                if (segLen >= SegmentHead)
                {
                    aes.Key = keys[i];
                    var span = data.AsSpan((int)off, SegmentHead);
                    Span<byte> tmp = stackalloc byte[SegmentHead];
                    aes.DecryptCbc(span, ZeroIv, tmp, PaddingMode.None);
                    tmp.CopyTo(span);
                }
                return aes;
            },
            aes => aes.Dispose());

        return data;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReadFull(Stream s, byte[] buf, int off, int len)
    {
        int read = 0;
        while (read < len)
        {
            int n = s.Read(buf, off + read, len - read);
            if (n <= 0)
                throw new EndOfStreamException("CN100: unexpected end of file");
            read += n;
        }
    }

    public static byte[] EnsureFileData(object pvfFile)
    {
        if (pvfFile is not PvfFile pf)
            return null;

        byte[] cur = pf.ufrLVGBfZR;
        if (cur != null && cur.Length != 0)
        {
            Cn100.EnsureHits++;
            return cur;
        }
        if (pf.IsUpdated || pf.IsNewFile)
        {
            return cur ?? Array.Empty<byte>();
        }

        Cn100.EnsureMisses++;
        if (pf.ContainerFormat != PvfContainerFormat.NewNkpi || Cn100._archive is not NewNkpiArchive arc)
            return cur;

        try
        {
            int idx = pf.NewPvfOriginalIndex;
            int dataSize;
            int dataType;
            int chunkIndex;
            int dataOffset;

            if (DiskBackedArchive.Table.TryGetValue(arc, out var disk) && disk.Entries != null)
            {
                if ((uint)idx >= (uint)disk.Entries.Length)
                    return cur;
                ref readonly var ce = ref disk.Entries[idx];
                dataSize = ce.DataSize;
                dataType = ce.DataType;
                chunkIndex = ce.ChunkIndex;
                dataOffset = ce.DataOffset;
            }
            else
            {
                var entries = arc.Entries;
                if ((uint)idx >= (uint)entries.Count)
                    return cur;
                NewNkpiFileEntry entry = entries[idx];
                dataSize = entry.DataSize;
                dataType = entry.DataType;
                chunkIndex = entry.ChunkIndex;
                dataOffset = entry.DataOffset;
            }

            if (dataSize <= 0)
            {
                if (dataType == 1)
                {
                    byte[] emptyScript = new byte[2] { 176, 208 };
                    pf.InitPlainFile(emptyScript, 2, isUpdated: false);
                    return emptyScript;
                }
                return Array.Empty<byte>();
            }

            byte[] raw = NewNkpiOpt.GetFileRawData(arc, chunkIndex, dataOffset, dataSize);
            if (raw == null || raw.Length == 0)
                return cur;

            if (dataType == 1)
            {
                raw = DecodeToLegacyScript(raw, arc.StringPool);
            }

            pf.InitPlainFile(raw, raw.Length, isUpdated: false);
            RememberLoadedFast(pf, raw.Length);
            return pf.ufrLVGBfZR;
        }
        catch (Exception ex)
        {
            Cn100.LastEnsureError = ex.GetBaseException().ToString();
            return null;
        }
    }

    public static byte[] DecodeToLegacyScript(byte[] newData, object pool)
    {
        if (newData == null || newData.Length == 0)
            return new byte[2] { 176, 208 };

        if (pool is not NewNkpiStringPool sp)
            return DecodeToLegacyScriptFallback(newData, pool);

        BindPoolState(sp);

        int count = newData.Length / 5;
        byte[] dst = new byte[2 + count * 5];
        dst[0] = 176;
        dst[1] = 208;

        CompactPoolState.PoolTable.TryGetValue(sp, out var compact);
        var oldMap = compact == null ? sp.ECpmmZ8jAc : null;
        int w = 2;
        for (int i = 0; i < count; i++)
        {
            int r = i * 5;
            byte b = newData[r];
            int val = Unsafe.ReadUnaligned<int>(ref newData[r + 1]);
            switch (b)
            {
                case 0:
                    dst[w] = 2;
                    break;
                case 2:
                    dst[w] = 4;
                    break;
                case 3:
                case 5:
                case 6:
                case 7:
                    int oldId;
                    if (compact != null)
                    {
                        if (!compact.TryGetOldIdByMagic(val, out oldId))
                            oldId = compact.GetOldIdByMagic(sp, val);
                    }
                    else if (!oldMap.TryGetValue(val, out oldId))
                    {
                        oldId = sp.GetOldIdByMagic(val);
                    }
                    dst[w] = b == 3 ? (byte)5 : (byte)(b + 1);
                    val = oldId;
                    break;
                case 8:
                    dst[w] = 9;
                    break;
                default:
                    dst[w] = 3;
                    val = (b << 24) | (val & 0xFFFFFF);
                    break;
            }
            Unsafe.WriteUnaligned(ref dst[w + 1], val);
            w += 5;
        }
        return dst;
    }

    private static byte[] DecodeToLegacyScriptFallback(byte[] newData, object pool)
    {
        Cn100.InitPoolDelegates(pool);
        int count = newData.Length / 5;
        byte[] dst = new byte[2 + count * 5];
        dst[0] = 176;
        dst[1] = 208;
        int w = 2;
        for (int i = 0; i < count; i++)
        {
            int r = i * 5;
            byte b = newData[r];
            int val = Unsafe.ReadUnaligned<int>(ref newData[r + 1]);
            switch (b)
            {
                case 0: dst[w] = 2; break;
                case 2: dst[w] = 4; break;
                case 3:
                case 5:
                case 6:
                case 7:
                    int oldId = Cn100.OldIdOf(val);
                    dst[w] = b == 3 ? (byte)5 : (byte)(b + 1);
                    val = oldId;
                    break;
                case 8: dst[w] = 9; break;
                default:
                    dst[w] = 3;
                    val = (b << 24) | (val & 0xFFFFFF);
                    break;
            }
            Unsafe.WriteUnaligned(ref dst[w + 1], val);
            w += 5;
        }
        return dst;
    }

    public static byte[] EncodeFromLegacyScript(byte[] legacyData, int dataLen, object pool, object resolveOldString)
    {
        if (legacyData == null || dataLen <= 2)
            return Array.Empty<byte>();

        NewNkpiStringPool sp = pool as NewNkpiStringPool;
        CompactPoolState compact = null;
        if (sp != null) CompactPoolState.PoolTable.TryGetValue(sp, out compact);
        var magicMap = (sp != null && compact == null) ? sp.CDXmZ0QI82 : null;
        Func<int, string> resolver = resolveOldString as Func<int, string>;
        if (sp != null)
            BindPoolState(sp);
        else
            Cn100.InitPoolDelegates(pool);

        int start = (legacyData.Length >= 2 && legacyData[0] == 176 && legacyData[1] == 208) ? 2 : 0;
        if (dataLen > legacyData.Length) dataLen = legacyData.Length;
        byte[] dst = new byte[Math.Max(0, (dataLen - start) / 5) * 5];
        int w = 0;

        for (int i = start; i + 4 < dataLen; i += 5)
        {
            byte b = legacyData[i];
            int val = Unsafe.ReadUnaligned<int>(ref legacyData[i + 1]);
            byte outB;
            switch (b)
            {
                case 2: outB = 0; break;
                case 4: outB = 2; break;
                case 5: outB = 3; val = LookupMagic(val, sp, compact, magicMap, resolver); break;
                case 6: outB = 5; val = LookupMagic(val, sp, compact, magicMap, resolver); break;
                case 7: outB = 6; val = LookupMagic(val, sp, compact, magicMap, resolver); break;
                case 8: outB = 7; val = LookupMagic(val, sp, compact, magicMap, resolver); break;
                case 9: outB = 8; break;
                case 10: outB = 6; val = LookupMagic(val, sp, compact, magicMap, resolver); break;
                case 3:
                    byte origB = (byte)((val >> 24) & 0xFF);
                    if (origB == 0) continue;
                    outB = origB;
                    val &= 0xFFFFFF;
                    break;
                default:
                    continue;
            }
            dst[w] = outB;
            Unsafe.WriteUnaligned(ref dst[w + 1], val);
            w += 5;
        }
        if (w == dst.Length) return dst;
        byte[] trimmed = new byte[w];
        Buffer.BlockCopy(dst, 0, trimmed, 0, w);
        return trimmed;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int LookupMagic(int oldId, NewNkpiStringPool sp, CompactPoolState compact, Dictionary<int, int> magicMap, Func<int, string> resolver)
    {
        if (compact != null)
        {
            if (compact.TryGetMagicByOldId(oldId, out int cm))
                return cm;
            return compact.GetMagicByOldId(sp, oldId, resolver);
        }
        if (magicMap != null && magicMap.TryGetValue(oldId, out int magic))
            return magic;
        if (sp != null)
            return sp.GetMagicByOldId(oldId, resolver ?? (id => (uint)id < (uint)sp.EPsmqu4RRt.Count ? sp.EPsmqu4RRt[id] : string.Empty));
        return Cn100.RecallMagic(oldId, resolver);
    }

    private static void RememberLoadedFast(PvfFile pf, int size)
    {
        if (size < 0) return;
        object[] ring = Cn100._loadedRing;
        int[] sizes = Cn100._loadedSize;
        lock (ring)
        {
            for (int i = 0; i < ring.Length; i++)
            {
                if (ReferenceEquals(ring[i], pf))
                {
                    Cn100._loadedBytes -= sizes[i];
                    ring[i] = null;
                    sizes[i] = 0;
                }
            }

            int pos = Cn100._loadedPos & (ring.Length - 1);
            if (ring[pos] is PvfFile oldPf && !oldPf.IsUpdated && !oldPf.IsNewFile)
            {
                Cn100._loadedBytes -= sizes[pos];
                oldPf.InitPlainFile(null, 0, isUpdated: false);
            }
            ring[pos] = pf;
            sizes[pos] = size;
            Cn100._loadedBytes += size;
            Cn100._loadedPos = (pos + 1) & (ring.Length - 1);

            if (Cn100._loadedBytes > LoadedBudgetBytes)
            {
                for (int j = 0; j < ring.Length && Cn100._loadedBytes > LoadedBudgetBytes; j++)
                {
                    int idx = (Cn100._loadedPos + j) & (ring.Length - 1);
                    if (ring[idx] is PvfFile evict && !ReferenceEquals(evict, pf))
                    {
                        Cn100._loadedBytes -= sizes[idx];
                        ring[idx] = null;
                        sizes[idx] = 0;
                        if (!evict.IsUpdated && !evict.IsNewFile)
                            evict.InitPlainFile(null, 0, isUpdated: false);
                    }
                }
            }
        }
    }

    public static void TrackChunkAdded(NewNkpiArchive arc, int chunkIndex, int byteLen)
    {
        var state = _chunkBudgets.GetOrCreateValue(arc);
        if (!state.Sizes.ContainsKey(chunkIndex))
        {
            state.Order.Enqueue(chunkIndex);
            state.Sizes[chunkIndex] = byteLen;
            state.TotalBytes += byteLen;
        }
        EnforceChunkBudgetFast(arc, state);
    }

    private static void EnforceChunkBudgetFast(NewNkpiArchive arc, ChunkBudgetState state)
    {
        var cache = arc.Ni6XahVXdm;
        while (state.Order.Count > 0 && (cache.Count > ChunkBudgetCount || state.TotalBytes > ChunkBudgetBytes))
        {
            int oldIdx = state.Order.Dequeue();
            if (state.Sizes.Remove(oldIdx, out int sz))
            {
                state.TotalBytes -= sz;
                cache.Remove(oldIdx);
            }
        }
    }

    public static void EnforceChunkBudgetUnlocked(object archive)
    {
        if (archive is not NewNkpiArchive arc) return;
        Cn100._archive = arc;
        if (_chunkBudgets.TryGetValue(arc, out var state))
        {
            EnforceChunkBudgetFast(arc, state);
        }
        else if (arc.Ni6XahVXdm.Count > ChunkBudgetCount)
        {
            // Rebuild tracking state once if populated externally
            state = _chunkBudgets.GetOrCreateValue(arc);
            foreach (var kv in arc.Ni6XahVXdm)
            {
                int sz = kv.Value?.Length ?? 0;
                state.Order.Enqueue(kv.Key);
                state.Sizes[kv.Key] = sz;
                state.TotalBytes += sz;
            }
            EnforceChunkBudgetFast(arc, state);
        }
    }

    public static void TrimChunkCacheUnlocked(object archive)
    {
        if (archive is not NewNkpiArchive arc) return;
        Cn100._archive = arc;
        arc.Ni6XahVXdm?.Clear();
        if (_chunkBudgets.TryGetValue(arc, out var state))
        {
            state.Order.Clear();
            state.Sizes.Clear();
            state.TotalBytes = 0;
        }
        if (DiskBackedArchive.Table.TryGetValue(arc, out var disk))
        {
            disk.CloseHandle();
        }
        // NO blocking GC.Collect() + WaitForPendingFinalizers() + GC.Collect()!
    }
}
