using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.Models.Pvf.Enums;

namespace PvfUtility.SpeedOpt;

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

        int cap = 0;
        if (strings is IReadOnlyCollection<string> roc) cap = roc.Count;
        else if (strings is ICollection<string> col) cap = col.Count;

        var list = cap > 0
            ? new List<Stringtable.q1Wyq1vbJrJeUvXsuJn>(cap)
            : new List<Stringtable.q1Wyq1vbJrJeUvXsuJn>();
        var dict = cap > 0
            ? new Dictionary<string, Stringtable.q1Wyq1vbJrJeUvXsuJn>(cap)
            : new Dictionary<string, Stringtable.q1Wyq1vbJrJeUvXsuJn>();

        if (strings is IList<string> ilist)
        {
            int n = ilist.Count;
            var arr = new Stringtable.q1Wyq1vbJrJeUvXsuJn[n];
            Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, n), range =>
            {
                for (int i = range.Item1; i < range.Item2; i++)
                {
                    string text = ilist[i] ?? string.Empty;
                    arr[i] = new Stringtable.q1Wyq1vbJrJeUvXsuJn
                    {
                        ArNvlcuBy9 = i,
                        VjNvzdK7s7 = null, // Lazy encode on CreateStringTable!
                        DM4Cu4i1jm = text
                    };
                }
            });
            list.AddRange(arr);
            for (int i = 0; i < n; i++)
            {
                var entry = arr[i];
                dict.TryAdd(entry.DM4Cu4i1jm, entry);
            }
        }
        else if (strings != null)
        {
            int i = 0;
            foreach (string s in strings)
            {
                string text = s ?? string.Empty;
                var entry = new Stringtable.q1Wyq1vbJrJeUvXsuJn
                {
                    ArNvlcuBy9 = i++,
                    VjNvzdK7s7 = null,
                    DM4Cu4i1jm = text
                };
                list.Add(entry);
                dict.TryAdd(text, entry);
            }
        }

        st.pca6MhGPci = list;
        st.qQq6sG3Wpg = dict;
        st.IsStringTableUpdated = false;
        st.cYT6qccFfV();
    }

    public static void StringtableLoadstringtable(Stringtable st, byte[] stBytes, EncodingType encoding, PvfPack pvf)
    {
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

        var list = st.pca6MhGPci;
        int count = list.Count;
        Encoding enc = Encoding.GetEncoding((int)st.NbF62BTgTq);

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
