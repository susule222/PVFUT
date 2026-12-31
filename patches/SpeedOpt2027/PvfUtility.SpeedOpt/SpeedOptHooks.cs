using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.Models.Pvf.Enums;
using PvfCode.Services.PvfNkpi;
using PvfCode.ViewModels.DocumentFolder;
using PvfCode.ViewModels.DocumentFolder.Enums;
using PvfCode.ViewModels.TreeFolder;
using Utools;

namespace PvfUtility.SpeedOpt;

/// <summary>
/// Public forwarding entry points called by patched IL stubs in
/// PvfCode.Models.dll, PvfCode.Services.dll, and pvfUtility.dll.
/// All non-BCL parameter/return types are typed as object/int to prevent
/// dnlib from emitting forbidden ModuleRefs.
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

    public static void StringtableClear(object st)
        => ModelsOpt.StringtableClear((Stringtable)st);

    public static bool StringtableIsAny(object st)
        => ModelsOpt.StringtableIsAny((Stringtable)st);

    public static string StringtableGetStringItem(object st, int tableId, bool autoConvertStr)
        => ModelsOpt.StringtableGetStringItem((Stringtable)st, tableId, autoConvertStr);

    public static int StringtableGetStringTableId(object st, string str)
        => ModelsOpt.StringtableGetStringTableId((Stringtable)st, str);

    public static void StringtableAppendFromStrings(object st, IReadOnlyList<string> strings, int encoding)
        => ModelsOpt.StringtableAppendFromStrings((Stringtable)st, strings, (EncodingType)encoding);

    public static int StringtableAddStringItem(object st, string str)
        => ModelsOpt.StringtableAddStringItem((Stringtable)st, str);

    public static void StringtableFindStringItem(object st, HashSet<int> list, string keyword, bool startMatch, bool useLike, Regex regex)
        => ModelsOpt.StringtableFindStringItem((Stringtable)st, list, keyword, startMatch, useLike, regex);

    public static IEnumerable<string> StringtableSearchPanelGetKeywords(object st, string keyword)
        => ModelsOpt.StringtableSearchPanelGetKeywords((Stringtable)st, keyword);

    public static IEnumerable<string> StringtableWebApiGetStringTab(object st)
        => ModelsOpt.StringtableWebApiGetStringTab((Stringtable)st);

    public static Task<string> StringtableGetDocumentText(object st)
        => ModelsOpt.StringtableGetDocumentText((Stringtable)st);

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

    public static string Cn100StrTableGet(object pvfPack, int id)
        => ModelsOpt.StrTableGetFast(pvfPack, id);

    public static object NewNkpiArchiveOpen(string filePath)
        => NewNkpiOpt.Open(filePath);

    public static byte[] NewNkpiGetChunkUnlocked(object arc, int chunkIndex)
        => NewNkpiOpt.GetChunkUnlocked((NewNkpiArchive)arc, chunkIndex);

    public static byte[] NewNkpiGetRawChunkSlice(object arc, int chunkIndex)
        => NewNkpiOpt.GetRawChunkSlice((NewNkpiArchive)arc, chunkIndex);

    public static void NewNkpiSaveOriginal(object arc, string outputPath, IProgress<double> progress)
        => NewNkpiOpt.SaveOriginal((NewNkpiArchive)arc, outputPath, progress);

    public static void NewNkpiSaveWithTemplate(
        object arc,
        string outputPath,
        object files,
        object stringPool,
        byte[] guid,
        IProgress<double> progress)
        => NewNkpiOpt.SaveWithTemplate(
            (NewNkpiArchive)arc,
            outputPath,
            (IEnumerable<NewNkpiBuildFile>)files,
            (NewNkpiStringPool)stringPool,
            guid,
            progress);

    public static string NewNkpiCombinePath(string path, string name)
        => NewNkpiOpt.CombinePath(path, name);

    public static string NewNkpiNormalizePath(string path)
        => NewNkpiOpt.NormalizePath(path);

    public static byte[] NewNkpiZlibDecompress(byte[] compressed)
        => NewNkpiOpt.ZlibDecompress(compressed);

    public static void NewNkpiStringPoolInit(object pool, byte[] nameBytes)
        => NewNkpiOpt.InitStringPool((NewNkpiStringPool)pool, nameBytes);

    public static string NewNkpiPoolResolve(object pool, int magicOffset)
        => NewNkpiOpt.PoolResolve((NewNkpiStringPool)pool, magicOffset);

    public static int NewNkpiPoolGetOldIdByMagic(object pool, int magicOffset)
        => NewNkpiOpt.PoolGetOldIdByMagic((NewNkpiStringPool)pool, magicOffset);

    public static int NewNkpiPoolGetMagicByOldId(object pool, int oldId, Func<int, string> resolveOldString)
        => NewNkpiOpt.PoolGetMagicByOldId((NewNkpiStringPool)pool, oldId, resolveOldString);

    public static int NewNkpiPoolGetOrAddMagic(object pool, string text)
        => NewNkpiOpt.PoolGetOrAddMagic((NewNkpiStringPool)pool, text);

    public static byte[] NewNkpiPoolToNameBytes(object pool)
        => NewNkpiOpt.PoolToNameBytes((NewNkpiStringPool)pool);

    public static Task<bool> PvfGroupOpenPvfPack(object grp, string path, IProgress<double> progress)
        => PvfGroupOpt.OpenPvfPack((PvfGroup)grp, path, progress);

    public static Task<bool> PvfGroupOpenNewNkpi(object grp, string path, IProgress<double> progress)
        => PvfGroupOpt.OpenNewNkpi((PvfGroup)grp, path, progress);

    public static bool PvfGroupHasChanges(object grp)
        => PvfGroupOpt.PvfGroupHasChanges((PvfGroup)grp);

    public static void PvfGroupPostSaveRefresh(object grp, IProgress<double> progress)
        => PvfGroupOpt.PvfGroupPostSaveRefresh((PvfGroup)grp, progress);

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

    public static object NodeGetChildren(object node)
        => UiTreeAndCacheOpt.GetNodeChildren((PvfTreeFileBase)node);

    public static bool NodeHaveChildren(object node)
        => UiTreeAndCacheOpt.NodeHaveChildren((PvfTreeFileBase)node);

    public static int NodeChildrenCount(object node)
        => UiTreeAndCacheOpt.NodeChildrenCount((PvfTreeFileBase)node);

    public static void NodeOrder(object node)
        => UiTreeAndCacheOpt.NodeOrder((PvfTreeFileBase)node);

    public static int TreeGroupGetFileCount(object tg)
        => UiTreeAndCacheOpt.TreeGroupGetFileCount((TreeGroup)tg);

    public static Task<int> TreeGroupSearchFileList(object tg, string keyword)
        => UiTreeAndCacheOpt.TreeGroupSearchFileList((TreeGroup)tg, keyword);

    public static void TreeGroupClear(object tg)
        => UiTreeAndCacheOpt.TreeGroupClear((TreeGroup)tg);

    public static void ItemNameCacheLoad()
        => UiTreeAndCacheOpt.ItemNameCacheLoad();

    public static Task AppCoreClearMemory()
        => UiTreeAndCacheOpt.AppCoreClearMemory();

    public static string PetPreviewGetAdditionalSkillText(object pvf, object equ)
        => string.Empty;

    // --- Shop 100+ (PvfCode.Services) ---
    public static object Shop115BootstrapCall(string methodName, object[] args)
        => Shop100Bridge.HandleShop115Call(methodName, args);

    public static void Cn100ShopFillItemCodes(object pvfPack)
        => Shop100Bridge.EnsureShopCodesReady(pvfPack as PvfGroup);

    // --- Shop 100+ (pvfUtility) ---
    public static object FindNpcShopSourceCreate()
        => Shop100Bridge.FindNpcShopSourceCreate();

    public static string FindNpcShopSourceGetNpcName(object src)
        => Shop100Bridge.FindNpcShopSourceGetNpcName(src);

    public static void NpcShopEditorInitItemsSource(object vm)
        => Shop100Bridge.NpcShopEditorInitItemsSource(vm);

    // --- StartPage fixes (pvfUtility) ---
    public static void MainWindowLoadDockLayout(object win)
        => StartPageOpt.LoadDockLayout((MainWindow)win);

    public static object DocumentRootAddControl(object root, int docType)
        => StartPageOpt.AddControl((DocumentRoot)root, (PvfFileDocumentType)docType);

    public static void DocumentIndexLoadedView2(object vm, object gridRoot)
        => StartPageOpt.DocumentIndexLoadedView2((DocumentIndexViewModel)vm, (System.Windows.Controls.Grid)gridRoot);
}
