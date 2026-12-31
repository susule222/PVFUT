using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using Cn100Outer;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.Models.Pvf.Enums;
using PvfCode.Services;
using PvfCode.Services.PvfNkpi;
using Utools;

namespace PvfUtility.SpeedOpt;

public static class PvfGroupOpt
{
    private const int FileReadBufferSize = 1024 * 1024;
    private static readonly byte[] EmptyNameBytes = Array.Empty<byte>();
    private static readonly Encoding _cp949 = Encoding.GetEncoding(949);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint ComputeFileNameHashInline(string text)
    {
        uint h = 5381u;
        int len = text.Length;
        for (int i = 0; i < len; i++)
        {
            char c = text[i];
            if (c > '\u007f')
                return CryptoAndHashOpt.GetFileNameHashCodeSpan(_cp949.GetBytes(text));
            h = 33u * h + (byte)c;
        }
        return h * 33u;
    }

    public static Task<bool> OpenNewNkpi(PvfGroup grp, string path, IProgress<double> progress)
    {
        try
        {
            grp.PvfPackFilePath = path;
            grp.ContainerFormat = PvfContainerFormat.NewNkpi;
            NewNkpiArchive arc = NewNkpiOpt.Open(path);
            grp.WxF2V56eDh = arc;
            grp.Guid = arc.Header.Guid;
            grp.FileVersion = 0;

            arc.StringPool.InitStringtable(grp.Strtable);
            grp.Strview.InitDefault();

            // Set archive ONCE so EnsureFileData works lazily for ALL NewNkpi sessions (0, 1, 2)!
            Cn100._archive = arc;
            Cn100Opt.BindPoolState(arc.StringPool);

            DiskBackedArchive.Table.TryGetValue(arc, out var disk);
            CompactEntry[] cEntries = disk?.Entries;
            var pool = arc.StringPool;
            CompactPoolState.PoolTable.TryGetValue(pool, out var compactPool);
            var fallbackEntries = cEntries == null ? arc.Entries : null;
            int count = cEntries != null ? cEntries.Length : fallbackEntries.Count;

            byte[] emptyData = Array.Empty<byte>();
            var fileList = new Dictionary<string, PvfFile>(count);

            // Process in 65K batches so scratch arrays stay tiny (~1 MB instead of ~102 MB!)
            const int BatchSize = 65536;
            string[] keys = new string[Math.Min(BatchSize, Math.Max(1, count))];
            PvfFile[] files = new PvfFile[keys.Length];

            for (int baseIdx = 0; baseIdx < count; baseIdx += BatchSize)
            {
                int batchLen = Math.Min(BatchSize, count - baseIdx);
                Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, batchLen), range =>
                {
                    for (int j = range.Item1; j < range.Item2; j++)
                    {
                        int i = baseIdx + j;
                        string ep;
                        string en;
                        int dataType;
                        int origIdx;
                        if (cEntries != null)
                        {
                            ref readonly var ce = ref cEntries[i];
                            ep = compactPool != null ? compactPool.Resolve(pool, ce.PathOffset) : pool.Resolve(ce.PathOffset);
                            en = compactPool != null ? compactPool.Resolve(pool, ce.NameOffset) : pool.Resolve(ce.NameOffset);
                            dataType = ce.DataType;
                            origIdx = i;
                        }
                        else
                        {
                            var entry = fallbackEntries[i];
                            ep = entry.Path;
                            en = entry.Name;
                            dataType = entry.DataType;
                            origIdx = entry.OriginalIndex;
                        }

                        string text = NewNkpiOpt.CombinePath(ep, en);
                        if (string.IsNullOrWhiteSpace(text))
                            text = "unknown_" + i;

                        uint nh = ComputeFileNameHashInline(text);

                        var pf = (PvfFile)RuntimeHelpers.GetUninitializedObject(typeof(PvfFile));
                        pf.ahLLv0s7gq = text;
                        pf.rG3LqXKLYP = EmptyNameBytes;
                        pf.a4DLwoiWVn = nh;
                        pf.n6uLeGhF4x = nh;
                        pf.ufrLVGBfZR = emptyData;
                        pf.IivLBWuM1v = 0;
                        pf.WTkLR9s850 = PvfContainerFormat.NewNkpi;
                        pf.raPL9kc9Ea = dataType;
                        pf.k5WL1Jwojo = origIdx;
                        pf.VXULMnU5T0 = false;
                        pf.HfLL269w1y = false;

                        keys[j] = text;
                        files[j] = pf;
                    }
                });

                for (int j = 0; j < batchLen; j++)
                {
                    string k = keys[j];
                    if (!fileList.TryAdd(k, files[j]))
                    {
                        string dup = k;
                        do
                        {
                            dup += "(diff)";
                        } while (!fileList.TryAdd(dup, files[j]));
                    }
                    keys[j] = null;
                    files[j] = null;
                }
            }
            keys = null;
            files = null;
            grp.FileList = fileList;
            progress?.Report(1.0);

            // Background metadata initialization (matching original behavior)
            Task.Run(() =>
            {
                Task.Run(() =>
                {
                    grp.GetEquipmentpartsetInfo(grp, out Dictionary<int, Dictionary<string, EquipmentPartSet>> dic);
                    grp.EquipmentPartSetTable.Init(grp, dic);
                });
                Task.Run(() =>
                {
                    grp.Init();
                });
            });

            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            grp.R0D23fovTv?.Error(string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_OpenPackageError"), ex.Message));
            grp.ContainerFormat = PvfContainerFormat.Legacy;
            grp.WxF2V56eDh = null;
            return Task.FromResult(false);
        }
    }

    public static Task<bool> OpenPvfPack(PvfGroup grp, string path, IProgress<double> progress)
    {
        lock (grp)
        {
            try
            {
                if (NewNkpiArchive.IsNewNkpi(path))
                {
                    return OpenNewNkpi(grp, path, progress);
                }

                grp.ContainerFormat = PvfContainerFormat.Legacy;
                grp.WxF2V56eDh = null;
                grp.PvfPackFilePath = path;

                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileReadBufferSize, FileOptions.SequentialScan))
                {
                    bool hasTail = grp.Y1Iwbt1DE(fs);
                    Span<byte> hdr = stackalloc byte[4];

                    ReadFullSpan(fs, hdr);
                    grp._guidLen = Unsafe.ReadUnaligned<int>(ref hdr[0]);
                    byte[] guid = new byte[grp._guidLen];
                    ReadFull(fs, guid, 0, grp._guidLen);
                    grp.Guid = guid;

                    ReadFullSpan(fs, hdr);
                    grp.FileVersion = Unsafe.ReadUnaligned<int>(ref hdr[0]);

                    ReadFullSpan(fs, hdr);
                    int treeLen = Unsafe.ReadUnaligned<int>(ref hdr[0]);
                    grp._fileTreeLength = treeLen;

                    ReadFullSpan(fs, hdr);
                    uint treeCrc = Unsafe.ReadUnaligned<uint>(ref hdr[0]);
                    grp._fileTreeChecksum = treeCrc;

                    ReadFullSpan(fs, hdr);
                    int fileCount = Unsafe.ReadUnaligned<int>(ref hdr[0]);

                    byte[] treeBuf = new byte[treeLen];
                    ReadFull(fs, treeBuf, 0, treeLen);
                    CryptoAndHashOpt.DecryptInPlace(treeBuf, treeCrc);

                    var fileList = new Dictionary<string, PvfFile>(fileCount);
                    var dupFiles = hasTail ? null : new HashSet<PvfFile>();
                    var dataFiles = new List<PvfFile>(fileCount);

                    int pos = 0;
                    for (int i = 0; i < fileCount; i++)
                    {
                        uint nameCrc = Unsafe.ReadUnaligned<uint>(ref treeBuf[pos]); pos += 4;
                        int nameLen = Unsafe.ReadUnaligned<int>(ref treeBuf[pos]); pos += 4;
                        byte[] nameBytes = new byte[nameLen];
                        Buffer.BlockCopy(treeBuf, pos, nameBytes, 0, nameLen); pos += nameLen;
                        int dataLen = Unsafe.ReadUnaligned<int>(ref treeBuf[pos]); pos += 4;
                        uint checksum = Unsafe.ReadUnaligned<uint>(ref treeBuf[pos]); pos += 4;
                        int offset = Unsafe.ReadUnaligned<int>(ref treeBuf[pos]); pos += 4;

                        var pf = new PvfFile(nameCrc, nameBytes, dataLen, checksum, offset);
                        string fname = ModelsOpt.PvfFileGetFileName(pf);

                        // Zero-alloc first segment check matching original "506807329_"
                        if (ShouldSkipFirstSegment(fname))
                            continue;

                        if (hasTail)
                        {
                            fileList.Add(fname, pf);
                        }
                        else if (fileList.TryAdd(fname, pf))
                        {
                            // added
                        }
                        else
                        {
                            string dup = fname;
                            do
                            {
                                dup += "(diff)";
                            } while (!fileList.TryAdd(dup, pf));
                            dupFiles.Add(pf);
                            pf.Rename(dup);
                        }

                        if (dataLen > 0)
                            dataFiles.Add(pf);

                        if ((i & 2047) == 0)
                            progress?.Report(ProgressHelper.GetProgressNum(i, fileCount));
                    }

                    treeBuf = null;
                    grp.FileList = fileList;
                    long dataBase = fs.Position;

                    // Sort by offset for pure sequential disk I/O (zero redundant seeks!)
                    for (int i = 0; i < dataFiles.Count; i++)
                        dataFiles[i].Offset += dataBase;
                    dataFiles.Sort((a, b) => a.Offset.CompareTo(b.Offset));

                    long curPos = dataBase;
                    for (int i = 0; i < dataFiles.Count; i++)
                    {
                        var pf = dataFiles[i];
                        if (pf.Offset != curPos)
                        {
                            fs.Seek(pf.Offset, SeekOrigin.Begin);
                            curPos = pf.Offset;
                        }
                        int blockLen = (pf.IivLBWuM1v + 3) & -4;
                        byte[] buf = new byte[blockLen];
                        ReadFull(fs, buf, 0, blockLen);
                        curPos += blockLen;
                        pf.ufrLVGBfZR = buf;
                    }

                    // Decrypt & zero-pad ALL file buffers in parallel with SIMD!
                    Parallel.For(0, dataFiles.Count, i =>
                    {
                        var pf = dataFiles[i];
                        byte[] buf = pf.ufrLVGBfZR;
                        int blockLen = buf.Length;
                        CryptoAndHashOpt.DecryptInPlace(buf, pf.n6uLeGhF4x);
                        int pad = blockLen - pf.IivLBWuM1v;
                        for (int k = 0; k < pad; k++)
                            buf[pf.IivLBWuM1v + k] = 0;
                    });
                    dataFiles = null;

                    progress?.Report(100.0);
                }

                // Background initialization (matching original behavior)
                Task.Run(() =>
                {
                    PvfFile stFile = grp.GetFile("stringtable.bin");
                    if (stFile != null)
                    {
                        grp.Strtable.Loadstringtable(stFile.Data, grp.OverAllEncodingType, grp);
                    }
                    else
                    {
                        Cn100.RestorePoolStringtable(grp);
                        grp.R0D23fovTv?.Error(AppSetting.Instance.GetIlogger()?.GetStr("mess_StringTableNotFound"));
                    }
                    string strLstName = AppSetting.Instance.PvfConfig.StringLstFileName;
                    if (grp.FileAny(strLstName))
                    {
                        grp.Strview.InitStringData(grp.GetFile(strLstName), grp, grp.OverAllEncodingType);
                    }
                    else
                    {
                        grp.Strview.InitDefault();
                        grp.R0D23fovTv?.Error(string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_StringLstNotFound"), strLstName));
                    }
                    Task.Run(() =>
                    {
                        grp.GetEquipmentpartsetInfo(grp, out Dictionary<int, Dictionary<string, EquipmentPartSet>> dic);
                        grp.EquipmentPartSetTable.Init(grp, dic);
                    });
                    Task.Run(() =>
                    {
                        grp.Init();
                    });
                });

                return Task.FromResult(true);
            }
            catch (Exception ex)
            {
                grp.R0D23fovTv?.Error(string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_OpenPackageError"), ex.Message));
                return Task.FromResult(false);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ShouldSkipFirstSegment(string fname)
    {
        if (string.IsNullOrEmpty(fname)) return false;
        int start = 0;
        while (start < fname.Length && (fname[start] == '/' || fname[start] == '\\')) start++;
        if (start >= fname.Length) return false;
        int end = fname.AsSpan(start).IndexOfAny('/', '\\');
        ReadOnlySpan<char> seg = end >= 0 ? fname.AsSpan(start, end) : fname.AsSpan(start);
        return seg.IndexOf("506807329_".AsSpan(), StringComparison.Ordinal) >= 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReadFullSpan(Stream s, Span<byte> buf)
    {
        int read = 0;
        while (read < buf.Length)
        {
            int n = s.Read(buf.Slice(read));
            if (n <= 0) throw new EndOfStreamException();
            read += n;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReadFull(Stream s, byte[] buf, int off, int len)
    {
        int read = 0;
        while (read < len)
        {
            int n = s.Read(buf, off + read, len - read);
            if (n <= 0) throw new EndOfStreamException();
            read += n;
        }
    }

    public static void ServiceItemCodeTableInit(PvfGroup pvf)
    {
        pvf.ListFileTable.CodeDic = new Dictionary<string, Dictionary<int, LstItem>>();
        pvf.ListFileTable.LstCountCode = new Dictionary<string, int>();

        var list = new List<PvfFile>();
        foreach (var kv in pvf.FileList)
        {
            string key = kv.Key;
            // Fast suffix check BEFORE calling DirectoryName / PathFix!
            if (!key.EndsWith(".lst", StringComparison.Ordinal))
                continue;

            string dir = kv.Value.DirectoryName;
            string expected = PathsHelper.PathFix(dir) + dir + ".lst";
            if (key == expected)
                list.Add(kv.Value);
        }

        AddIfPresent(pvf, list, "n_quest/quest.lst");
        AddIfPresent(pvf, list, "pvp_mission/mission.lst");
        AddIfPresent(pvf, list, "etc/independentdrop.lst");

        for (int i = 0; i < list.Count; i++)
            LoadLstFileItemCodes(list[i], pvf);

        var skillLsts = CollectSkillLsts(pvf);
        for (int i = 0; i < skillLsts.Count; i++)
            LoadLstFileItemCodes(skillLsts[i], pvf);
    }

    private static void AddIfPresent(PvfGroup pvf, List<PvfFile> list, string path)
    {
        if (pvf.FileList.TryGetValue(path, out var pf) && pf != null)
            list.Add(pf);
    }

    private static List<PvfFile> CollectSkillLsts(PvfGroup pvf)
    {
        var list = new List<PvfFile>();
        if (!pvf.FileList.TryGetValue("skill/skilllist.lst", out var file) || file == null)
            return list;
        byte[] data = Cn100Opt.EnsureFileData(file);
        if (data == null || !file.IsScriptFile) return list;
        int dataLen = Math.Min(file.DataLen, data.Length);
        if (dataLen < 12) return list;
        var st = pvf.Strtable;
        for (int i = 2; i < dataLen - 5; i += 10)
        {
            string item = st.GetStringItem(Unsafe.ReadUnaligned<int>(ref data[i + 6]));
            if (item == null) continue;
            string key = NewNkpiOpt.CombinePath("skill", item);
            if (pvf.FileList.TryGetValue(key, out var val) && val != null)
                list.Add(val);
        }
        return list;
    }

    public static void LoadLstFileItemCodes(PvfFile lstPvfFile, PvfGroup pvf)
    {
        if (lstPvfFile == null || pvf == null) return;
        Stringtable strtable = pvf.Strtable;
        if (strtable == null) return;

        byte[] data = Cn100Opt.EnsureFileData(lstPvfFile);
        int dataLen = data != null ? Math.Min(lstPvfFile.DataLen, data.Length) : 0;

        string dir = lstPvfFile.DirectoryName;
        string codeKey = dir;
        bool isSkill = lstPvfFile.IsSkillLst();
        if (isSkill)
        {
            dir = "skill";
            codeKey = (data != null && lstPvfFile.IsScriptFile && dataLen >= 12)
                ? (GetSkillLstSubPath(pvf, lstPvfFile, data, dataLen) ?? "skill")
                : "skill";
        }
        if (lstPvfFile.FileName == "etc/independentdrop.lst")
            codeKey = "independentdrop";

        if (string.IsNullOrWhiteSpace(codeKey) || !lstPvfFile.FileName.Contains(dir, StringComparison.Ordinal))
            return;

        var lft = pvf.ListFileTable;
        if (!lft.CodeDic.TryGetValue(codeKey, out var dict))
        {
            dict = new Dictionary<int, LstItem>(dataLen >= 12 ? dataLen / 10 : 0);
            lft.CodeDic.Add(codeKey, dict);
        }
        else
        {
            dict.Clear();
            if (dataLen >= 12)
                dict.EnsureCapacity(dataLen / 10);
        }

        lft.LstFilePaths.TryAdd(codeKey, lstPvfFile.FileName);
        lft.LstCountCode.Remove(lstPvfFile.FileName);

        if (data == null || !lstPvfFile.IsScriptFile || dataLen < 12)
            return;

        string prefix = PathsHelper.PathFix(dir);
        var fileList = pvf.FileList;
        int maxCode = int.MinValue;
        bool hasAny = false;

        for (int i = 2; i < dataLen - 5; i += 10)
        {
            int code = Unsafe.ReadUnaligned<int>(ref data[i + 1]);
            string itemPath = strtable.GetStringItem(Unsafe.ReadUnaligned<int>(ref data[i + 6]));
            if (itemPath == null) continue;

            if (dict.TryAdd(code, new LstItem(dir, itemPath, code)))
            {
                if (!hasAny || code > maxCode) { maxCode = code; hasAny = true; }
            }

            if (fileList != null)
            {
                string fullKey = prefix + NormalizeRel(itemPath);
                if (fileList.TryGetValue(fullKey, out var target))
                {
                    target.ItemCode = code;
                    if (isSkill) target.SkillLstItemPath = itemPath;
                }
            }
        }

        if (hasAny)
            lft.LstCountCode[lstPvfFile.FileName] = maxCode;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string NormalizeRel(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\' || (c >= 'A' && c <= 'Z'))
                return s.Replace('\\', '/').ToLowerInvariant();
        }
        return s;
    }

    public static bool PvfGroupHasChanges(PvfGroup grp)
    {
        var arc = grp.WxF2V56eDh;
        var fileList = grp.FileList;
        if (arc == null || fileList == null)
            return true;

        if (DiskBackedArchive.Table.TryGetValue(arc, out var disk) && disk.Entries != null && arc.Entries.Count == 0)
        {
            var cEntries = disk.Entries;
            if (fileList.Count != cEntries.Length)
                return true;
            var pool = arc.StringPool;
            CompactPoolState.PoolTable.TryGetValue(pool, out var compact);
            for (int i = 0; i < cEntries.Length; i++)
            {
                ref readonly var ce = ref cEntries[i];
                string ep = compact != null ? compact.Resolve(pool, ce.PathOffset) : pool.Resolve(ce.PathOffset);
                string en = compact != null ? compact.Resolve(pool, ce.NameOffset) : pool.Resolve(ce.NameOffset);
                string key = NewNkpiOpt.CombinePath(ep, en);
                if (!fileList.TryGetValue(key, out var pf))
                    return true;
                if (pf.IsUpdated || pf.IsNewFile)
                    return true;
                if (pf.NewPvfOriginalIndex != i || pf.NewPvfDataType != ce.DataType)
                    return true;
            }
            return false;
        }

        if (fileList.Count != arc.Entries.Count)
            return true;
        for (int i = 0; i < arc.Entries.Count; i++)
        {
            var entry = arc.Entries[i];
            string key = NewNkpiOpt.CombinePath(entry.Path, entry.Name);
            if (!fileList.TryGetValue(key, out var pf))
                return true;
            if (pf.IsUpdated || pf.IsNewFile)
                return true;
            if (pf.NewPvfOriginalIndex != i || pf.NewPvfDataType != entry.DataType)
                return true;
        }
        return false;
    }

    public static void PvfGroupPostSaveRefresh(PvfGroup grp, IProgress<double> progress)
    {
        var arc = grp.WxF2V56eDh;
        if (arc == null) return;
        var fileList = grp.FileList;

        if (DiskBackedArchive.Table.TryGetValue(arc, out var disk) && disk.Entries != null && arc.Entries.Count == 0)
        {
            var cEntries = disk.Entries;
            var pool = arc.StringPool;
            CompactPoolState.PoolTable.TryGetValue(pool, out var compact);
            for (int i = 0; i < cEntries.Length; i++)
            {
                ref readonly var ce = ref cEntries[i];
                string ep = compact != null ? compact.Resolve(pool, ce.PathOffset) : pool.Resolve(ce.PathOffset);
                string en = compact != null ? compact.Resolve(pool, ce.NameOffset) : pool.Resolve(ce.NameOffset);
                string key = NewNkpiOpt.CombinePath(ep, en);
                if (fileList.TryGetValue(key, out var pf))
                {
                    pf.NewPvfOriginalIndex = i;
                    pf.NewPvfDataType = ce.DataType;
                    if (ce.DataType == 1)
                    {
                        Cn100._archive = arc;
                        pf.NewPvfRawData = null;
                    }
                    if ((i & 2047) == 0)
                        progress?.Report(0.94 + (double)i * 0.05 / Math.Max(1, cEntries.Length));
                }
            }
        }
        else
        {
            for (int i = 0; i < arc.Entries.Count; i++)
            {
                var entry = arc.Entries[i];
                string key = NewNkpiOpt.CombinePath(entry.Path, entry.Name);
                if (fileList.TryGetValue(key, out var pf))
                {
                    pf.NewPvfOriginalIndex = i;
                    pf.NewPvfDataType = entry.DataType;
                    if (entry.DataType == 1)
                    {
                        if (Cn100._session == 1)
                        {
                            Cn100._archive = arc;
                            pf.NewPvfRawData = null;
                        }
                        else
                        {
                            pf.NewPvfRawData = arc.GetFileRawData(entry);
                        }
                    }
                    if ((i & 2047) == 0)
                        progress?.Report(0.94 + (double)i * 0.05 / Math.Max(1, arc.Entries.Count));
                }
            }
        }

        if (progress != null)
        {
            progress.Report(0.99);
            Cn100Opt.TrimChunkCacheUnlocked(arc);
        }
    }

    private static string GetSkillLstSubPath(PvfGroup pvf, PvfFile pf, byte[] data, int dataLen)
    {
        var st = pvf.Strtable;
        for (int i = 2; i < dataLen - 5; i += 10)
        {
            string s = st.GetStringItem(Unsafe.ReadUnaligned<int>(ref data[i + 6]));
            if (s == null) continue;
            int slash = s.IndexOf('/');
            if (slash != -1)
                return ("skill/" + s.Substring(0, slash)).ToLowerInvariant();
        }
        return null;
    }
}
