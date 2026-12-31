using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.VisualBasic;
using Microsoft.VisualBasic.CompilerServices;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.Models.Pvf.Enums;

namespace PvfUtility.SpeedOpt;

public sealed class CompactStringtableState
{
    public static readonly ConditionalWeakTable<Stringtable, CompactStringtableState> Table =
        new ConditionalWeakTable<Stringtable, CompactStringtableState>();

    public readonly List<string> Strings;
    public readonly CompactPoolState PoolState; // null if not backed by NewNkpiStringPool
    private Dictionary<string, int> _localTagIndex;
    private CompactStringIndex _localTextIndex;
    private readonly object _sync = new object();

    public CompactStringtableState(List<string> strings, CompactPoolState poolState)
    {
        Strings = strings;
        PoolState = poolState;
    }

    public bool TryGetId(string text, out int id)
    {
        if (text == null)
        {
            id = -1;
            return false;
        }
        if (PoolState != null && ReferenceEquals(PoolState.Strings, Strings))
            return PoolState.TryGetAnyId(text, out id);

        if (text.Length >= 3 && text[0] == '[' && text[text.Length - 1] == ']')
        {
            EnsureLocalTagIndex();
            return _localTagIndex.TryGetValue(text, out id);
        }
        EnsureLocalTextIndex();
        return _localTextIndex.TryGet(text, out id);
    }

    public void NotifyAppended(int id, string text)
    {
        if (text == null) return;
        lock (_sync)
        {
            if (_localTagIndex != null && text.Length >= 3 && text[0] == '[' && text[text.Length - 1] == ']')
                _localTagIndex.TryAdd(text, id);
            _localTextIndex?.AddExisting(id, text);
        }
    }

    private void EnsureLocalTagIndex()
    {
        if (System.Threading.Volatile.Read(ref _localTagIndex) != null) return;
        lock (_sync)
        {
            if (_localTagIndex != null) return;
            var dict = new Dictionary<string, int>(4096, StringComparer.Ordinal);
            var strs = Strings;
            for (int i = 0; i < strs.Count; i++)
            {
                string s = strs[i];
                if (s != null && s.Length >= 3 && s[0] == '[' && s[s.Length - 1] == ']')
                    dict.TryAdd(s, i);
            }
            System.Threading.Volatile.Write(ref _localTagIndex, dict);
        }
    }

    private void EnsureLocalTextIndex()
    {
        if (System.Threading.Volatile.Read(ref _localTextIndex) != null) return;
        lock (_sync)
        {
            if (_localTextIndex != null) return;
            var idx = CompactStringIndex.BuildFromList(Strings);
            System.Threading.Volatile.Write(ref _localTextIndex, idx);
        }
    }
}

public static class ModelsOpt
{
    private static Encoding _cp949;
    private static readonly Encoding _ascii = Encoding.ASCII;

    private static Encoding GetCp949()
    {
        if (_cp949 != null) return _cp949;
        try
        {
            _cp949 = Encoding.GetEncoding(949);
        }
        catch
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _cp949 = Encoding.GetEncoding(949);
        }
        return _cp949;
    }

    public static string PvfFileGetFileName(PvfFile pf)
    {
        string cached = pf.ahLLv0s7gq;
        if (cached != null) return cached;

        byte[] bytes = pf.rG3LqXKLYP;
        if (bytes == null || bytes.Length == 0)
            return string.Empty;

        int len = bytes.Length;
        while (len > 0 && bytes[len - 1] == 0) len--;
        if (len == 0) return string.Empty;

        bool isAscii = true;
        for (int i = 0; i < len; i++)
        {
            if ((bytes[i] & 0x80) != 0) { isAscii = false; break; }
        }
        string decoded = isAscii ? _ascii.GetString(bytes, 0, len) : GetCp949().GetString(bytes, 0, len);
        pf.ahLLv0s7gq = decoded;
        return decoded;
    }

    public static void PvfFileCtorString(PvfFile pf, string fileName)
    {
        pf.k5WL1Jwojo = -1;
        string norm = NewNkpiOpt.NormalizePath(fileName);
        pf.ahLLv0s7gq = norm;
        byte[] nb = EncodeFileNameFast(norm);
        pf.rG3LqXKLYP = nb;
        uint nh = CryptoAndHashOpt.GetFileNameHashCodeSpan(nb);
        pf.a4DLwoiWVn = nh;
        pf.n6uLeGhF4x = nh;
        pf.VXULMnU5T0 = true;
        pf.HfLL269w1y = true;
    }

    internal static byte[] EncodeFileNameFast(string norm)
    {
        int len = norm.Length;
        bool isAscii = true;
        for (int i = 0; i < len; i++)
        {
            if (norm[i] > '\u007f') { isAscii = false; break; }
        }
        if (isAscii)
        {
            byte[] b = new byte[len];
            for (int i = 0; i < len; i++) b[i] = (byte)norm[i];
            return b;
        }
        return GetCp949().GetBytes(norm);
    }

    public static void StringtableInitFromStrings(Stringtable st, IEnumerable<string> strings, EncodingType encoding)
    {
        st.NameLableOrSetNameLable = new HashSet<int>();
        st.NbF62BTgTq = encoding;

        if (strings is List<string> list)
        {
            // Shadow-backed mode: ZERO q1Wyq1vbJrJeUvXsuJn objects, ZERO Dictionary!
            CompactPoolState.StringsTable.TryGetValue(list, out var poolState);
            var cs = new CompactStringtableState(list, poolState);
            CompactStringtableState.Table.AddOrUpdate(st, cs);
            st.pca6MhGPci = new List<Stringtable.q1Wyq1vbJrJeUvXsuJn>(0);
            st.qQq6sG3Wpg = new Dictionary<string, Stringtable.q1Wyq1vbJrJeUvXsuJn>(0);
            st.IsStringTableUpdated = false;
            st.cYT6qccFfV();
            return;
        }

        // Non-List fallback: copy into a single List<string> and shadow-back!
        CompactStringtableState.Table.Remove(st);
        var copyList = strings != null ? new List<string>(strings) : new List<string>();
        for (int i = 0; i < copyList.Count; i++)
            if (copyList[i] == null) copyList[i] = string.Empty;
        var cs2 = new CompactStringtableState(copyList, null);
        CompactStringtableState.Table.AddOrUpdate(st, cs2);
        st.pca6MhGPci = new List<Stringtable.q1Wyq1vbJrJeUvXsuJn>(0);
        st.qQq6sG3Wpg = new Dictionary<string, Stringtable.q1Wyq1vbJrJeUvXsuJn>(0);
        st.IsStringTableUpdated = false;
        st.cYT6qccFfV();
    }

    public static void StringtableClear(Stringtable st)
    {
        CompactStringtableState.Table.Remove(st);
        st.IsStringTableUpdated = false;
        st.qQq6sG3Wpg?.Clear();
        st.qQq6sG3Wpg = new Dictionary<string, Stringtable.q1Wyq1vbJrJeUvXsuJn>();
        st.pca6MhGPci = new List<Stringtable.q1Wyq1vbJrJeUvXsuJn>();
    }

    public static bool StringtableIsAny(Stringtable st)
    {
        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
            return st.kEf6pqgB0C != null && cs.Strings != null;
        return st.kEf6pqgB0C != null && st.qQq6sG3Wpg != null && st.pca6MhGPci != null;
    }

    public static string StringtableGetStringItem(Stringtable st, int tableId, bool autoConvertStr)
    {
        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
        {
            var strs = cs.Strings;
            if ((uint)tableId >= (uint)strs.Count)
                return string.Format(AppSetting.Instance.GetIlogger()?.GetStrNoReplace("mess_StringError"), tableId);
            string s = strs[tableId];
            if (s == null)
                return string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_LocalStringTableDeleted"), tableId);
            if (!autoConvertStr)
                return s;
            var cfg = AppSetting.Instance.PvfConfig;
            return cfg != null ? cfg.FileTextTraditionalConvertSimplifiedAutoMethods(s) : s;
        }

        var list = st.pca6MhGPci;
        if (list == null || (uint)tableId >= (uint)list.Count)
            return string.Format(AppSetting.Instance.GetIlogger()?.GetStrNoReplace("mess_StringError"), tableId);
        var entry = list[tableId];
        if (entry == null)
            return string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_LocalStringTableDeleted"), tableId);
        if (!autoConvertStr)
            return entry.DM4Cu4i1jm;
        return AppSetting.Instance.PvfConfig.FileTextTraditionalConvertSimplifiedAutoMethods(entry.DM4Cu4i1jm);
    }

    public static int StringtableGetStringTableId(Stringtable st, string str)
    {
        var cfg = AppSetting.Instance.PvfConfig;
        string converted = cfg != null ? cfg.StrTableAndStrViewConvertStrContent(str) : str;

        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
        {
            return cs.TryGetId(converted, out int id) ? id : -1;
        }

        if (st.qQq6sG3Wpg != null && converted != null && st.qQq6sG3Wpg.TryGetValue(converted, out var entry))
            return entry.ArNvlcuBy9;
        return -1;
    }

    public static void StringtableAppendFromStrings(Stringtable st, IReadOnlyList<string> strings, EncodingType encoding)
    {
        if (strings == null) return;
        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
        {
            if (st.NameLableOrSetNameLable == null || st.kEf6pqgB0C == null)
            {
                StringtableInitFromStrings(st, strings, encoding);
                return;
            }
            st.NbF62BTgTq = encoding;
            // If backed by the exact same List<string>, additions are already visible!
            if (ReferenceEquals(cs.Strings, strings))
                return;
            lock (st)
            {
                for (int i = cs.Strings.Count; i < strings.Count; i++)
                {
                    string s = strings[i] ?? string.Empty;
                    cs.Strings.Add(s);
                    cs.NotifyAppended(i, s);
                }
            }
            return;
        }

        // Fallback original logic for Legacy Stringtable
        if (st.qQq6sG3Wpg == null || st.pca6MhGPci == null || st.NameLableOrSetNameLable == null || st.kEf6pqgB0C == null)
        {
            StringtableInitFromStrings(st, strings, encoding);
            return;
        }
        if (st.pca6MhGPci.Count >= strings.Count)
            return;
        st.NbF62BTgTq = encoding;
        Encoding enc = Encoding.GetEncoding((int)encoding);
        lock (st)
        {
            for (int i = st.pca6MhGPci.Count; i < strings.Count; i++)
            {
                string text = strings[i] ?? string.Empty;
                var entry = new Stringtable.q1Wyq1vbJrJeUvXsuJn
                {
                    ArNvlcuBy9 = i,
                    DM4Cu4i1jm = text,
                    VjNvzdK7s7 = enc.GetBytes(text)
                };
                st.pca6MhGPci.Add(entry);
                st.qQq6sG3Wpg.TryAdd(text, entry);
            }
        }
    }

    public static int StringtableAddStringItem(Stringtable st, string str)
    {
        var cfg = AppSetting.Instance.PvfConfig;
        string text = cfg != null ? cfg.StrTableAndStrViewConvertStrContent(str) : (str ?? string.Empty);

        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
        {
            lock (st)
            {
                int id = cs.Strings.Count;
                cs.Strings.Add(text ?? string.Empty);
                cs.NotifyAppended(id, text ?? string.Empty);
                st.IsStringTableUpdated = true;
                return id;
            }
        }

        var entry = new Stringtable.q1Wyq1vbJrJeUvXsuJn
        {
            ArNvlcuBy9 = st.pca6MhGPci.Count,
            DM4Cu4i1jm = text,
            VjNvzdK7s7 = Encoding.GetEncoding((int)st.NbF62BTgTq).GetBytes(text)
        };
        lock (st)
        {
            st.pca6MhGPci.Add(entry);
            st.qQq6sG3Wpg.Remove(text);
            st.qQq6sG3Wpg.TryAdd(text, entry);
            st.IsStringTableUpdated = true;
        }
        return entry.ArNvlcuBy9;
    }

    public static void StringtableFindStringItem(Stringtable st, HashSet<int> list, string keyword, bool startMatch, bool useLike, Regex regex)
    {
        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
        {
            var strs = cs.Strings;
            int count = strs.Count;
            for (int i = 0; i < count; i++)
            {
                string s = strs[i];
                if (s == null) continue;
                bool match;
                if (regex != null) match = regex.IsMatch(s);
                else if (useLike) match = LikeOperator.LikeString(s, keyword, CompareMethod.Binary);
                else if (startMatch) match = s.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) == 0;
                else match = s.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
                if (match) list.Add(i);
            }
            return;
        }

        var entries = st.pca6MhGPci;
        if (entries == null) return;
        for (int i = 0; i < entries.Count; i++)
        {
            var item = entries[i];
            if (item == null) continue;
            string s = item.DM4Cu4i1jm;
            bool match;
            if (regex != null) match = regex.IsMatch(s);
            else if (useLike) match = LikeOperator.LikeString(s, keyword, CompareMethod.Binary);
            else if (startMatch) match = s.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) == 0;
            else match = s.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
            if (match) list.Add(item.ArNvlcuBy9);
        }
    }

    public static IEnumerable<string> StringtableSearchPanelGetKeywords(Stringtable st, string keyword)
    {
        int take = AppSetting.Instance.PublicSearchServiceOptions.TakeNumber;
        string pattern = Regex.Escape(keyword);
        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
        {
            var strs = cs.Strings;
            if (strs == null || strs.Count == 0) return null;
            var res = new List<string>(Math.Min(take, 64));
            var rx = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace);
            for (int i = 0; i < strs.Count && res.Count < take; i++)
            {
                string s = strs[i];
                if (s != null && rx.IsMatch(s)) res.Add(s);
            }
            return res;
        }
        if (st.pca6MhGPci == null || st.pca6MhGPci.Count == 0) return null;
        return st.qQq6sG3Wpg.Keys.Where(x => Regex.IsMatch(x, pattern, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace)).Take(take);
    }

    public static IEnumerable<string> StringtableWebApiGetStringTab(Stringtable st)
    {
        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
            return cs.Strings;
        if (st.pca6MhGPci == null)
            return new List<string>();
        return st.pca6MhGPci.Select(it => it.DM4Cu4i1jm);
    }

    public static Task<string> StringtableGetDocumentText(Stringtable st)
    {
        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
        {
            var strs = cs.Strings;
            if (strs == null) return Task.FromResult(string.Empty);
            var sb = new StringBuilder(AppSetting.Instance.GetIlogger()?.GetStr("mess_FileHeader"));
            for (int i = 0; i < strs.Count; i++)
            {
                string s = strs[i];
                if (s != null)
                    sb.Append('[').Append(i).Append("]\t`").Append(s.Replace("\r\n", "\\n")).AppendLine("`");
            }
            return Task.FromResult(sb.ToString());
        }

        if (st.pca6MhGPci == null) return Task.FromResult(string.Empty);
        var sb2 = new StringBuilder(AppSetting.Instance.GetIlogger()?.GetStr("mess_FileHeader"));
        foreach (var item in st.pca6MhGPci)
        {
            if (item != null)
                sb2.Append('[').Append(item.ArNvlcuBy9).Append("]\t`").Append(item.DM4Cu4i1jm.Replace("\r\n", "\\n")).AppendLine("`");
        }
        return Task.FromResult(sb2.ToString());
    }

    public static string StrTableGetFast(object pvfPack, int id)
    {
        if (pvfPack is not PvfPack pk) return null;
        Stringtable st = pk.Strtable;
        if (st == null || id < 0) return null;

        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
        {
            var strs = cs.Strings;
            if ((uint)id >= (uint)strs.Count) return null;
            string s = strs[id];
            if (s == null) return null;
            var cfg = AppSetting.Instance.PvfConfig;
            return cfg != null ? cfg.FileTextTraditionalConvertSimplifiedAutoMethods(s) : s;
        }

        var list = st.pca6MhGPci;
        if (list == null || (uint)id >= (uint)list.Count || list[id] == null)
            return null;
        return st.GetStringItem(id, autoConvertStr: true);
    }

    public static void StringtableLoadstringtable(Stringtable st, byte[] stBytes, EncodingType encoding, PvfPack pvf)
    {
        CompactStringtableState.Table.Remove(st);
        st.NameLableOrSetNameLable = new HashSet<int>();
        st.NbF62BTgTq = encoding;
        if (stBytes == null)
        {
            st.pca6MhGPci = new List<Stringtable.q1Wyq1vbJrJeUvXsuJn>();
            st.qQq6sG3Wpg = new Dictionary<string, Stringtable.q1Wyq1vbJrJeUvXsuJn>();
            AppSetting.Instance.GetIlogger()?.Error("stringtable.bin文件 是Null");
            return;
        }

        int count = BitConverter.ToInt32(stBytes, 0);
        int fileLen = stBytes.Length;
        var entries = new Stringtable.q1Wyq1vbJrJeUvXsuJn[count];
        Encoding enc = Encoding.GetEncoding((int)encoding);
        var pvfCfg = AppSetting.Instance.PvfConfig;

        bool error = false;
        Parallel.For(0, count, (i, state) =>
        {
            int off0 = BitConverter.ToInt32(stBytes, i * 4 + 4);
            int len = BitConverter.ToInt32(stBytes, i * 4 + 8) - off0;
            if (len < 0 || len > fileLen)
            {
                error = true;
                state.Stop();
                return;
            }
            byte[] raw = new byte[len];
            Buffer.BlockCopy(stBytes, off0 + 4, raw, 0, len);
            int trimLen = len;
            while (trimLen > 0 && raw[trimLen - 1] == 0) trimLen--;
            string str = trimLen == 0 ? string.Empty : enc.GetString(raw, 0, trimLen);
            if (pvfCfg != null)
                str = pvfCfg.StrTableAndStrViewConvertStrContent(str);

            entries[i] = new Stringtable.q1Wyq1vbJrJeUvXsuJn
            {
                ArNvlcuBy9 = i,
                VjNvzdK7s7 = raw,
                DM4Cu4i1jm = str
            };
        });

        if (error)
        {
            st.R7q6Bfejw5().ShowMsg(AppSetting.Instance.GetIlogger()?.GetStr("mess_StringTableBinError"), isError: true);
            return;
        }

        var list = new List<Stringtable.q1Wyq1vbJrJeUvXsuJn>(count);
        list.AddRange(entries);
        var dict = new Dictionary<string, Stringtable.q1Wyq1vbJrJeUvXsuJn>(count);
        for (int i = 0; i < count; i++)
        {
            var e = entries[i];
            dict.TryAdd(e.DM4Cu4i1jm, e);
        }

        st.pca6MhGPci = list;
        st.qQq6sG3Wpg = dict;
        st.IsStringTableUpdated = false;
        st.cYT6qccFfV();
        st.R7q6Bfejw5()?.Success(string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_StringTableLoadSuccess"), st.NbF62BTgTq));
    }

    public static byte[] StringtableCreateStringTable(Stringtable st, bool encode)
    {
        if (st.GetStringTableId("此StringTable由 pvfUtility 2022 或更高版本生成.") < 0)
        {
            st.AddStringItem("此StringTable由 pvfUtility 2022 或更高版本生成.");
        }

        Encoding enc = Encoding.GetEncoding((int)st.NbF62BTgTq);
        if (CompactStringtableState.Table.TryGetValue(st, out var cs))
        {
            var strs = cs.Strings;
            int cnt = strs.Count;
            byte[][] encoded = new byte[cnt][];
            int dSize = 0;
            for (int i = 0; i < cnt; i++)
            {
                byte[] b = enc.GetBytes(strs[i] ?? string.Empty);
                encoded[i] = b;
                dSize += b.Length;
            }
            int hdrSize = cnt * 4 + 4;
            int total = hdrSize + 4 + dSize;
            byte[] res = new byte[total];
            BitConverter.TryWriteBytes(res.AsSpan(0, 4), (uint)cnt);
            int o = hdrSize;
            int wp = hdrSize + 4;
            for (int i = 0; i < cnt; i++)
            {
                BitConverter.TryWriteBytes(res.AsSpan(i * 4 + 4, 4), (uint)o);
                byte[] b = encoded[i];
                if (b.Length > 0)
                {
                    Buffer.BlockCopy(b, 0, res, wp, b.Length);
                    wp += b.Length;
                    o += b.Length;
                }
            }
            BitConverter.TryWriteBytes(res.AsSpan(cnt * 4 + 4, 4), (uint)o);
            if (encode) st.Encode_Stringtable(res, total, 2478138381u);
            return res;
        }

        var list = st.pca6MhGPci;
        int count = list.Count;

        int dataSize = 0;
        for (int i = 0; i < count; i++)
        {
            var item = list[i];
            if (item == null) continue;
            byte[] b = item.VjNvzdK7s7;
            if (b == null)
            {
                b = enc.GetBytes(item.DM4Cu4i1jm ?? string.Empty);
                item.VjNvzdK7s7 = b;
            }
            dataSize += b.Length;
        }

        int headerSize = count * 4 + 4;
        int totalSize = headerSize + 4 + dataSize;
        byte[] result = new byte[totalSize];
        BitConverter.TryWriteBytes(result.AsSpan(0, 4), (uint)count);

        int off = headerSize;
        int w = headerSize + 4;
        for (int i = 0; i < count; i++)
        {
            BitConverter.TryWriteBytes(result.AsSpan(i * 4 + 4, 4), (uint)off);
            var item = list[i];
            if (item != null)
            {
                byte[] b = item.VjNvzdK7s7;
                if (b.Length > 0)
                {
                    Buffer.BlockCopy(b, 0, result, w, b.Length);
                    w += b.Length;
                    off += b.Length;
                }
            }
        }
        BitConverter.TryWriteBytes(result.AsSpan(count * 4 + 4, 4), (uint)off);

        if (encode)
        {
            st.Encode_Stringtable(result, totalSize, 2478138381u);
        }
        return result;
    }

    public static void StringViewInitStringData(StringView sv, PvfFile file, PvfPack pvf, EncodingType type)
    {
        if (file == null || !file.IsScriptFile)
            return;

        int dataLen = file.DataLen;
        int count = (dataLen - 2) / 10;
        var arr = new StringView.StrListFile[count];
        sv.hDw6WcLsPw = arr;

        var items = new List<(string Key, int Index)>(count);
        var seen = new HashSet<string>(count);
        int idx = 0;
        byte[] fdata = file.Data;
        for (int i = 2; i < dataLen; i += 10)
        {
            string name = pvf.Strtable.GetStringItem(BitConverter.ToInt32(fdata, i + 6));
            if (!seen.Add(name))
            {
                AppSetting.Instance.GetIlogger()?.Error("n_string.lst 文件中存在重复的kor.str文件名:" + name);
            }
            else
            {
                items.Add((name, idx));
            }
            idx++;
        }

        Encoding enc = Encoding.GetEncoding((int)type);
        var pvfCfg = AppSetting.Instance.PvfConfig;

        Parallel.For(0, items.Count, i =>
        {
            var (name, slot) = items[i];
            string text = string.Empty;
            if (pvf.FileList.TryGetValue(name.ToLower(), out var strFile))
            {
                byte[] sd = strFile.Data;
                if (sd != null)
                {
                    int slen = sd.Length;
                    while (slen > 0 && sd[slen - 1] == 0) slen--;
                    if (slen > 0)
                        text = enc.GetString(sd, 0, slen);
                }
            }
            else
            {
                sv.SDC6jr9uFC()?.Warning(string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_FileNotFound"), new KeyValuePair<string, int>(name, slot)));
            }

            try
            {
                var slf = new StringView.StrListFile(name);
                var dict = new Dictionary<string, StringView.StrListFileData>();
                ReadOnlySpan<char> span = text.AsSpan();
                while (!span.IsEmpty)
                {
                    int nl = span.IndexOfAny('\r', '\n');
                    ReadOnlySpan<char> line;
                    if (nl >= 0)
                    {
                        line = span.Slice(0, nl);
                        span = span.Slice(nl + 1);
                    }
                    else
                    {
                        line = span;
                        span = ReadOnlySpan<char>.Empty;
                    }
                    if (line.IsEmpty) continue;
                    int gt = line.IndexOf('>');
                    if (gt > 0 && !(line.Length > 2 && line[0] == '/' && line[1] == '/'))
                    {
                        string k = line.Slice(0, gt).ToString();
                        string v = line.Slice(gt + 1).ToString();
                        if (pvfCfg != null)
                            v = pvfCfg.StrTableAndStrViewConvertStrContent(v);
                        dict.Add(k, new StringView.StrListFileData(v));
                    }
                }
                slf.StringLst = dict;
                arr[slot] = slf;
            }
            catch (Exception ex)
            {
                sv.SDC6jr9uFC()?.Error(string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_StringLinkLoadError"), name, ex.Message, slot));
            }
        });

        sv.SDC6jr9uFC()?.Success(string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_StringLinkLoadSuccess"), count));
    }
}
