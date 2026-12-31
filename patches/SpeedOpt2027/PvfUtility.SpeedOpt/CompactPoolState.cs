using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using Cn100Outer;
using PvfCode.Services.PvfNkpi;

namespace PvfUtility.SpeedOpt;

/// <summary>
/// Compact open-chained 32-bit hash table mapping string text -> index in a List&lt;string&gt;.
/// Uses ~8 bytes/entry instead of ~48 bytes/entry for Dictionary&lt;string, int&gt;.
/// </summary>
public sealed class CompactStringIndex
{
    private int[] _buckets;
    private int[] _next;
    private readonly List<string> _strings;
    private int _count;

    public CompactStringIndex(List<string> strings, int expectedCapacity)
    {
        _strings = strings;
        int cap = NextPow2(Math.Max(16, expectedCapacity));
        // Load factor <= 0.75: double if cap * 3 < expectedCapacity * 4
        if ((long)cap * 3 < (long)expectedCapacity * 4)
            cap <<= 1;
        _buckets = new int[cap];
        Array.Fill(_buckets, -1);
        _next = new int[Math.Max(16, expectedCapacity)];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int NextPow2(int v)
    {
        v--;
        v |= v >> 1;
        v |= v >> 2;
        v |= v >> 4;
        v |= v >> 8;
        v |= v >> 16;
        return v + 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int HashOrdinal(string s)
    {
        return StringComparer.Ordinal.GetHashCode(s) & 0x7FFFFFFF;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGet(string s, out int id)
    {
        int[] buckets = _buckets;
        int mask = buckets.Length - 1;
        int bucket = HashOrdinal(s) & mask;
        int cur = buckets[bucket];
        var strs = _strings;
        int[] next = _next;
        while (cur >= 0)
        {
            if (string.Equals(strs[cur], s, StringComparison.Ordinal))
            {
                id = cur;
                return true;
            }
            cur = next[cur];
        }
        id = -1;
        return false;
    }

    public int GetOrAdd(string s, out bool isNew)
    {
        if (TryGet(s, out int existing))
        {
            isNew = false;
            return existing;
        }
        int id = _strings.Count;
        _strings.Add(s);
        InsertEntry(id, s);
        isNew = true;
        return id;
    }

    public void AddExisting(int id, string s)
    {
        InsertEntry(id, s);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void InsertEntry(int id, string s)
    {
        if (id >= _next.Length)
            Array.Resize(ref _next, Math.Max(_next.Length * 2, id + 1));
        if ((long)(_count + 1) * 4 > (long)_buckets.Length * 3)
            Resize(_buckets.Length * 2);

        int bucket = HashOrdinal(s) & (_buckets.Length - 1);
        _next[id] = _buckets[bucket];
        _buckets[bucket] = id;
        _count++;
    }

    private void Resize(int newCap)
    {
        int[] newBuckets = new int[newCap];
        Array.Fill(newBuckets, -1);
        int mask = newCap - 1;
        var strs = _strings;
        int[] next = _next;
        for (int i = 0; i < newBuckets.Length; i++) { } // keep JIT happy
        // Rehash all entries that were inserted (0.._count-1 when sequential, or walk old buckets)
        int[] oldBuckets = _buckets;
        for (int b = 0; b < oldBuckets.Length; b++)
        {
            int cur = oldBuckets[b];
            while (cur >= 0)
            {
                int nxt = next[cur];
                int nb = HashOrdinal(strs[cur]) & mask;
                next[cur] = newBuckets[nb];
                newBuckets[nb] = cur;
                cur = nxt;
            }
        }
        _buckets = newBuckets;
    }

    public static CompactStringIndex BuildFromList(List<string> strings)
    {
        var idx = new CompactStringIndex(strings, strings.Count);
        for (int i = 0; i < strings.Count; i++)
        {
            string s = strings[i];
            if (s != null)
                idx.AddExisting(i, s);
        }
        return idx;
    }
}

/// <summary>
/// Memory-compact backing state for NewNkpiStringPool.
/// Eliminates the 5 huge Dictionaries + 2 raw byte Lists during read/browse.
/// </summary>
public sealed class CompactPoolState
{
    public static readonly ConditionalWeakTable<NewNkpiStringPool, CompactPoolState> PoolTable =
        new ConditionalWeakTable<NewNkpiStringPool, CompactPoolState>();

    public static readonly ConditionalWeakTable<List<string>, CompactPoolState> StringsTable =
        new ConditionalWeakTable<List<string>, CompactPoolState>();

    public readonly List<string> Strings;
    public readonly int BaseOldCount;
    public int[] OldIdToMagic;
    public int[] AnsiMagics;
    public int[] AnsiOldIds;
    public int[] UniMagics;
    public int[] UniOldIds;
    public Dictionary<string, int> TagToOldId;

    // Lazy extra mappings for newly added strings via GetOrAddMagic
    public Dictionary<int, int> ExtraMagicToOldId;
    public Dictionary<int, int> ExtraOldIdToMagic;
    private CompactStringIndex _lazyTextIndex;
    private readonly object _sync = new object();

    // Source info for lazy raw buffer hydration (only needed on edit/save)
    public DiskBackedArchive Disk;
    public int NameOff;
    public int NameLen;
    public bool RawHydrated;

    public CompactPoolState(
        List<string> strings,
        int[] oldIdToMagic,
        int[] ansiMagics,
        int[] ansiOldIds,
        int[] uniMagics,
        int[] uniOldIds,
        Dictionary<string, int> tagToOldId,
        DiskBackedArchive disk,
        int nameOff,
        int nameLen)
    {
        Strings = strings;
        BaseOldCount = strings.Count;
        OldIdToMagic = oldIdToMagic;
        AnsiMagics = ansiMagics;
        AnsiOldIds = ansiOldIds;
        UniMagics = uniMagics;
        UniOldIds = uniOldIds;
        TagToOldId = tagToOldId;
        Disk = disk;
        NameOff = nameOff;
        NameLen = nameLen;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetOldIdByMagic(int magicOffset, out int oldId)
    {
        if (magicOffset >= 0)
        {
            if ((magicOffset & 1) == 0)
            {
                int idx = Array.BinarySearch(AnsiMagics, magicOffset);
                if (idx >= 0)
                {
                    oldId = AnsiOldIds[idx];
                    return true;
                }
            }
            else
            {
                int idx = Array.BinarySearch(UniMagics, magicOffset);
                if (idx >= 0)
                {
                    oldId = UniOldIds[idx];
                    return true;
                }
            }
        }
        var extra = ExtraMagicToOldId;
        if (extra != null && extra.TryGetValue(magicOffset, out oldId))
            return true;
        oldId = -1;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetMagicByOldId(int oldId, out int magic)
    {
        if ((uint)oldId < (uint)OldIdToMagic.Length)
        {
            magic = OldIdToMagic[oldId];
            return true;
        }
        var extra = ExtraOldIdToMagic;
        if (extra != null && extra.TryGetValue(oldId, out magic))
            return true;
        magic = -1;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetTagId(string text, out int id)
    {
        if (text != null && text.Length >= 3 && text[0] == '[' && text[text.Length - 1] == ']')
            return TagToOldId.TryGetValue(text, out id);
        id = -1;
        return false;
    }

    public bool TryGetAnyId(string text, out int id)
    {
        if (text == null)
        {
            id = -1;
            return false;
        }
        if (TryGetTagId(text, out id))
            return true;

        var idx = System.Threading.Volatile.Read(ref _lazyTextIndex);
        if (idx == null)
        {
            lock (_sync)
            {
                idx = _lazyTextIndex;
                if (idx == null)
                {
                    idx = CompactStringIndex.BuildFromList(Strings);
                    System.Threading.Volatile.Write(ref _lazyTextIndex, idx);
                }
            }
        }
        return idx.TryGet(text, out id);
    }

    public int AddNewMapping(string text, int magic)
    {
        lock (_sync)
        {
            int oldId = Strings.Count;
            Strings.Add(text);
            ExtraMagicToOldId ??= new Dictionary<int, int>();
            ExtraOldIdToMagic ??= new Dictionary<int, int>();
            ExtraMagicToOldId[magic] = oldId;
            ExtraOldIdToMagic[oldId] = magic;
            if (text.Length >= 3 && text[0] == '[' && text[text.Length - 1] == ']')
                TagToOldId.TryAdd(text, oldId);
            _lazyTextIndex?.AddExisting(oldId, text);
            return oldId;
        }
    }

    public void EnsureRawHydrated(NewNkpiStringPool pool)
    {
        if (RawHydrated) return;
        lock (_sync)
        {
            if (RawHydrated) return;
            if (Disk != null && NameLen >= 24)
            {
                byte[] nameBytes = Disk.ReadRange(NameOff, NameLen);
                NewNkpiOpt.HydrateRawBuffersFromNameBytes(pool, nameBytes, 0, NameLen);
            }
            RawHydrated = true;
        }
    }

    public string Resolve(NewNkpiStringPool pool, int magicOffset)
    {
        if (TryGetOldIdByMagic(magicOffset, out int oldId))
            return (uint)oldId < (uint)Strings.Count ? (Strings[oldId] ?? string.Empty) : string.Empty;

        // Rare fallback: unindexed magic offset -> hydrate raw buffers and decode
        if (magicOffset < 0)
            return string.Empty;
        EnsureRawHydrated(pool);
        string val = (magicOffset & 1) != 0
            ? DecodeUniFromList(pool.LkUmf0dXKL, (magicOffset >> 1) * 2)
            : DecodeAnsiFromList(pool.dAtmeu7jMX, magicOffset >> 1);
        int id = AddNewMapping(val, magicOffset);
        return val;
    }

    public int GetOldIdByMagic(NewNkpiStringPool pool, int magicOffset)
    {
        if (TryGetOldIdByMagic(magicOffset, out int oldId))
            return oldId;
        string s = Resolve(pool, magicOffset);
        if (TryGetAnyId(s, out oldId))
        {
            lock (_sync)
            {
                ExtraMagicToOldId ??= new Dictionary<int, int>();
                ExtraMagicToOldId[magicOffset] = oldId;
            }
            return oldId;
        }
        return AddNewMapping(s, magicOffset);
    }

    public int GetMagicByOldId(NewNkpiStringPool pool, int oldId, Func<int, string> resolveOldString)
    {
        if (TryGetMagicByOldId(oldId, out int magic))
            return magic;
        string text = resolveOldString != null ? resolveOldString(oldId) : string.Empty;
        return GetOrAddMagic(pool, text);
    }

    public int GetOrAddMagic(NewNkpiStringPool pool, string text)
    {
        text ??= string.Empty;
        if (TryGetAnyId(text, out int existingId) && TryGetMagicByOldId(existingId, out int existingMagic))
            return existingMagic;

        lock (_sync)
        {
            if (TryGetAnyId(text, out existingId) && TryGetMagicByOldId(existingId, out existingMagic))
                return existingMagic;

            EnsureRawHydrated(pool);

            bool isAscii = true;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] > '\u007f') { isAscii = false; break; }
            }

            int magic;
            if (isAscii)
            {
                var ansiList = pool.dAtmeu7jMX;
                int count = ansiList.Count;
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                ansiList.AddRange(bytes);
                ansiList.Add(0);
                magic = count << 1;
            }
            else
            {
                var uniList = pool.LkUmf0dXKL;
                int num = uniList.Count / 2;
                byte[] bytes = Encoding.Unicode.GetBytes(text);
                uniList.AddRange(bytes);
                uniList.Add(0);
                uniList.Add(0);
                magic = (num << 1) | 1;
            }

            pool.IsModified = true;
            int newId = Strings.Count;
            Strings.Add(text);
            ExtraMagicToOldId ??= new Dictionary<int, int>();
            ExtraOldIdToMagic ??= new Dictionary<int, int>();
            ExtraMagicToOldId[magic] = newId;
            ExtraOldIdToMagic[newId] = magic;
            if (text.Length >= 3 && text[0] == '[' && text[text.Length - 1] == ']')
                TagToOldId.TryAdd(text, newId);
            _lazyTextIndex?.AddExisting(newId, text);
            return magic;
        }
    }

    private static string DecodeAnsiFromList(List<byte> list, int off)
    {
        if (list == null || off < 0 || off >= list.Count)
            return string.Empty;
        int end = off;
        while (end < list.Count && list[end] != 0) end++;
        if (end <= off) return string.Empty;
        byte[] buf = new byte[end - off];
        list.CopyTo(off, buf, 0, buf.Length);
        return Cn100.DecodeAnsi(buf);
    }

    private static string DecodeUniFromList(List<byte> list, int off)
    {
        if (list == null || off < 0 || off >= list.Count)
            return string.Empty;
        int end = off;
        while (end + 1 < list.Count && (list[end] != 0 || list[end + 1] != 0)) end += 2;
        if (end <= off) return string.Empty;
        byte[] buf = new byte[end - off];
        list.CopyTo(off, buf, 0, buf.Length);
        return Encoding.Unicode.GetString(buf);
    }
}
