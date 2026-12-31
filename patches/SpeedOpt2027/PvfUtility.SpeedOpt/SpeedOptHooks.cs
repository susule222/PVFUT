using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.Models.Pvf.Enums;
using PvfCode.Services.PvfNkpi;
using PvfCode.ViewModels.TreeFolder;
using Utools;

namespace PvfUtility.SpeedOpt;

/// <summary>
/// Public forwarding entry points called by patched IL stubs in
/// PvfCode.Models.dll, PvfCode.Services.dll, and pvfUtility.dll.
/// </summary>
public static class SpeedOptHooks
{
    // --- PvfCode.Models ---
    public static byte[] DecryptionPvf(byte[] sourceBytes, int len, uint checksum)
        => CryptoAndHashOpt.DecryptionPvf(sourceBytes, len, checksum);

    public static byte[] EncryptionPvf(byte[] sourceBytes, int len, uint checksum)
        => CryptoAndHashOpt.EncryptionPvf(sourceBytes, len, checksum);

    public static uint CreateBuffKey(byte[] sourceBytes, int trueLen, uint fileNameBytesHash)
        => CryptoAndHashOpt.CreateBuffKey(sourceBytes, trueLen, fileNameBytesHash);

    public static uint GetFileNameHashCode(IEnumerable<byte> dataBytes)
        => CryptoAndHashOpt.GetFileNameHashCode(dataBytes);

    public static bool BytesEquals(byte[] b1, byte[] b2)
        => CryptoAndHashOpt.BytesEquals(b1, b2);

    public static string PvfFileGetFileName(object pf)
        => ModelsOpt.PvfFileGetFileName((PvfFile)pf);

    public static void PvfFileCtorString(object pf, string fileName)
        => ModelsOpt.PvfFileCtorString((PvfFile)pf, fileName);

    public static void StringtableInitFromStrings(object st, IEnumerable<string> strings, int encoding)
        => ModelsOpt.StringtableInitFromStrings((Stringtable)st, strings, (EncodingType)encoding);

    public static void StringtableLoadstringtable(object st, byte[] stBytes, int encoding, object pvf)
        => ModelsOpt.StringtableLoadstringtable((Stringtable)st, stBytes, (EncodingType)encoding, (PvfPack)pvf);

    public static byte[] StringtableCreateStringTable(object st, bool encode)
        => ModelsOpt.StringtableCreateStringTable((Stringtable)st, encode);

    public static void StringViewInitStringData(object sv, object file, object pvf, int type)
        => ModelsOpt.StringViewInitStringData((StringView)sv, (PvfFile)file, (PvfPack)pvf, (EncodingType)type);

    // --- PvfCode.Services ---
    public static byte[][] Cn100TryProfiles(string path, string dir)
        => Cn100Opt.TryProfiles(path, dir);

    public static byte[] Cn100UnwrapFile(string path, byte[][] keys)
        => Cn100Opt.UnwrapFile(path, keys);

    public static byte[] Cn100ReadInnerOrPlain(string path)
        => Cn100Opt.ReadInnerOrPlain(path);

    public static void Cn100LcgXor(string key, byte[] buffer, int addend)
        => CryptoAndHashOpt.LcgXor(key, buffer, addend);

    public static void Cn100StreamXor(byte[] data)
        => CryptoAndHashOpt.StreamXor(data);

    public static void Cn100StreamXorSeed(byte[] data, int seed, int addend)
        => CryptoAndHashOpt.StreamXorSeed(data, seed, addend);

    public static byte[] Cn100EnsureFileData(object pvfFile)
        => Cn100Opt.EnsureFileData(pvfFile);

    public static byte[] Cn100DecodeToLegacyScript(byte[] newData, object pool)
        => Cn100Opt.DecodeToLegacyScript(newData, pool);

    public static byte[] Cn100EncodeFromLegacyScript(byte[] legacyData, int dataLen, object pool, object resolveOldString)
        => Cn100Opt.EncodeFromLegacyScript(legacyData, dataLen, pool, resolveOldString);

    public static void Cn100TrimChunkCacheUnlocked(object archive)
        => Cn100Opt.TrimChunkCacheUnlocked(archive);

    public static void Cn100EnforceChunkBudgetUnlocked(object archive)
        => Cn100Opt.EnforceChunkBudgetUnlocked(archive);

    public static object NewNkpiArchiveOpen(string filePath)
        => NewNkpiOpt.Open(filePath);

    public static byte[] NewNkpiGetChunkUnlocked(object arc, int chunkIndex)
        => NewNkpiOpt.GetChunkUnlocked((NewNkpiArchive)arc, chunkIndex);

    public static string NewNkpiCombinePath(string path, string name)
        => NewNkpiOpt.CombinePath(path, name);

    public static string NewNkpiNormalizePath(string path)
        => NewNkpiOpt.NormalizePath(path);

    public static byte[] NewNkpiZlibDecompress(byte[] compressed)
        => NewNkpiOpt.ZlibDecompress(compressed);

    public static void NewNkpiStringPoolInit(object pool, byte[] nameBytes)
        => NewNkpiOpt.InitStringPool((NewNkpiStringPool)pool, nameBytes);

    public static Task<bool> PvfGroupOpenPvfPack(object grp, string path, IProgress<double> progress)
        => PvfGroupOpt.OpenPvfPack((PvfGroup)grp, path, progress);

    public static Task<bool> PvfGroupOpenNewNkpi(object grp, string path, IProgress<double> progress)
        => PvfGroupOpt.OpenNewNkpi((PvfGroup)grp, path, progress);

    public static void ServiceItemCodeTableInit(object pvf)
        => PvfGroupOpt.ServiceItemCodeTableInit((PvfGroup)pvf);

    public static void ServiceItemCodeTableLoadLst(object lstPvfFile, object pvf)
        => PvfGroupOpt.LoadLstFileItemCodes((PvfFile)lstPvfFile, (PvfGroup)pvf);

    // --- pvfUtility ---
    public static Task TreeGroupCreateTreeTaskAsync(
        object tg,
        IEnumerable<string> fileList,
        object pvf,
        object source)
        => UiTreeAndCacheOpt.CreateTreeTaskAsync(
            (TreeGroup)tg,
            fileList,
            (PvfGroup)pvf,
            (ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>)source);

    public static void ItemNameCacheLoad()
        => UiTreeAndCacheOpt.ItemNameCacheLoad();

    public static Task AppCoreClearMemory()
        => UiTreeAndCacheOpt.AppCoreClearMemory();
}
