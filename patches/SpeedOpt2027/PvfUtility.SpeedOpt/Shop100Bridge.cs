using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cn100Outer;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.ViewModels.NpcShopEditor;
using TabControl = System.Windows.Controls.TabControl;
using TabItem = System.Windows.Controls.TabItem;
using MessageBox = System.Windows.MessageBox;
using Color = System.Windows.Media.Color;

namespace PvfUtility.SpeedOpt;

/// <summary>
/// Unified bridge replacing PvfUtility.Shop115.Compat.dll and accelerating
/// WinNpcShopEditor / FindNpcShopSource / NpcShopEditorViewModel / Cn100.ShopFillItemCodes.
/// </summary>
public static class Shop100Bridge
{
    private sealed class AttachedHost
    {
        public TabControl Tabs;
        public TabItem ModernTab;
        public TabItem LegacyTab;
        public Shop100EditorPanel Panel;
    }

    public sealed class ItemVisualMeta
    {
        public int Code;
        public string Name;
        public ImageSource Icon;
        public int Rarity = -1;
        public string FilePath;
        public int? DefaultPrice;
        public List<(int ItemCode, int Count)> DefaultMaterials = new();
        public string PurchaseLimitText = string.Empty;
        public List<int> AlternativeMaterials = new();
    }

    private sealed class ItemTagIds
    {
        public int Rarity = -1;
        public int Price = -1;
        public int NeedMaterial = -1;
        public int NeedMaterialEnd = -1;
        public int PurchaseLimit = -1;
        public int AltMaterials = -1;
        public int AltMaterialsEnd = -1;
    }

    private sealed class CodeCacheEntry
    {
        public int FilledCount;
    }

    private static readonly ConditionalWeakTable<object, List<string>> PreviewTabNames = new();
    private static readonly ConditionalWeakTable<object, AttachedHost> Hosts = new();
    private static readonly ConditionalWeakTable<PvfGroup, CodeCacheEntry> ShopCodesReady = new();
    private static readonly ConditionalWeakTable<PvfGroup, Dictionary<int, ItemVisualMeta>> VisualMetaCache = new();
    private static readonly ConditionalWeakTable<PvfGroup, ItemTagIds> ItemTagIdCache = new();
    private static readonly object CodesLock = new();
    private static readonly object VisualLock = new();

    public static object HandleShop115Call(string methodName, object[] args)
    {
        args ??= Array.Empty<object>();
        return methodName switch
        {
            "Attach" => AttachAndReturn(args.Length > 0 ? args[0] : null),
            "Route" => Route(args.Length > 0 ? args[0] : null),
            "GuardSave" => GuardSave(args.Length > 0 ? args[0] : null),
            "PreviewSnapshot" => PreviewSnapshot(args.Length > 0 ? args[0] : null, args.Length > 1 ? args[1] : null),
            "PreviewNames" => PreviewNames(args.Length > 0 ? args[0] : null),
            _ => null
        };
    }

    private static object AttachAndReturn(object target)
    {
        Attach(target);
        return null;
    }

    public static void Attach(object target)
    {
        if (target is not Window window)
            return;

        object origContent = window.Content;
        try
        {
            window.Content = null;
            var tabs = new TabControl();
            var modernTab = new TabItem { Header = "新版商店设计 (100+)" };
            var legacyTab = new TabItem { Header = "传统商店布局", Content = origContent };

            var panel = new Shop100EditorPanel(
                window,
                window.DataContext,
                () => tabs.SelectedItem = modernTab,
                () => tabs.SelectedItem = legacyTab);

            modernTab.Content = panel;
            tabs.Items.Add(modernTab);
            tabs.Items.Add(legacyTab);
            window.Content = tabs;

            double maxW = Math.Max(900, SystemParameters.WorkArea.Width - 40);
            double maxH = Math.Max(640, SystemParameters.WorkArea.Height - 40);
            if (double.IsNaN(window.Width) || window.Width < 1260)
                window.Width = Math.Min(1320, maxW);
            if (double.IsNaN(window.Height) || window.Height < 760)
                window.Height = Math.Min(820, maxH);

            if (window.DataContext != null)
            {
                Hosts.AddOrUpdate(window.DataContext, new AttachedHost
                {
                    Tabs = tabs,
                    ModernTab = modernTab,
                    LegacyTab = legacyTab,
                    Panel = panel
                });
            }

            window.Closing += (_, e) =>
            {
                if (!panel.CanLeave())
                    e.Cancel = true;
            };
        }
        catch (Exception ex)
        {
            if (origContent is FrameworkElement fe && fe.Parent is ContentControl cc)
                cc.Content = null;
            window.Content = origContent;
            MessageBox.Show(window, "新版商店面板加载失败：" + ex.GetBaseException().Message, "NPC商店设计器");
        }
    }

    public static bool Route(object vmObj)
    {
        if (vmObj is not NpcShopEditorViewModel vm)
            return false;

        var shopFile = vm.CurrentNpcShop?.File;
        if (shopFile == null)
            return false;

        var pvf = AppCore.ViewModelBase?.PVF;
        if (pvf == null)
            return false;

        byte[] data = ReadFileBytes(shopFile);
        var fmt = DetectFormat(data, pvf);
        if (fmt == ShopFormat.Legacy)
        {
            if (Hosts.TryGetValue(vm, out var legacyHost))
                legacyHost.Tabs.SelectedItem = legacyHost.LegacyTab;
            return false;
        }

        vm.File = shopFile;
        vm.Pages?.Clear();
        if (Hosts.TryGetValue(vm, out var host))
        {
            host.Panel.Open(shopFile, pvf);
        }
        else
        {
            MessageBox.Show("该商店为 100+ 版本格式，请重新打开 NPC 商店设计器。", "NPC商店设计器");
        }
        return true;
    }

    public static bool GuardSave(object vmObj)
    {
        if (vmObj is not NpcShopEditorViewModel vm)
            return false;

        var shopFile = vm.File;
        var pvf = AppCore.ViewModelBase?.PVF;
        if (shopFile == null || pvf == null)
            return false;

        var fmt = DetectFormat(ReadFileBytes(shopFile), pvf);
        if (fmt == ShopFormat.Legacy)
            return false;

        if (Hosts.TryGetValue(vm, out var host))
            host.Panel.Reveal();

        MessageBox.Show(
            "此商店为 100+ 版本格式，请在“新版商店设计 (100+)”页应用修改以防破坏分类与本地化标签。",
            "NPC商店设计器");
        return true;
    }

    public static object PreviewNames(object file)
    {
        if (file == null || !PreviewTabNames.TryGetValue(file, out var list))
            return null;
        return new List<string>(list);
    }

    public static object PreviewSnapshot(object fileObj, object groupObj)
    {
        if (fileObj is not PvfFile file || groupObj is not PvfPack group)
            return null;

        byte[] data = ReadFileBytes(file);
        var fmt = DetectFormat(data, group);
        if (fmt != ShopFormat.Modern115 && fmt != ShopFormat.V100ItemList)
            return null;

        var doc = ParseDocument(data, group);
        if (!doc.IsValid)
        {
            var errCopy = ClonePlain(file, data);
            PreviewTabNames.AddOrUpdate(errCopy, new List<string>());
            return errCopy;
        }

        int sellItemId = Cn100.ShopSellItemId(group.Strtable, "[sell item]");
        int sellInfoId = TagId(group, "[sell info]");
        int endId = TagId(group, sellItemId == sellInfoId ? "[/sell info]" : "[/sell item]");
        if (endId < 0)
            endId = TagId(group, fmt == ShopFormat.Modern115 ? "[/sell item list]" : "[/item list]");

        int headerLen = (data.Length >= 2 && data[0] == 0xB0 && data[1] == 0xD0) ? 2 : 0;
        int listOpenId = TagId(group, fmt == ShopFormat.Modern115 ? "[sell item list]" : "[item list]");
        int prefixEnd = headerLen;
        for (int i = headerLen; i + 4 < data.Length; i += 5)
        {
            if (data[i] == 5)
            {
                int id = BitConverter.ToInt32(data, i + 1);
                if ((sellInfoId >= 0 && id == sellInfoId) || (listOpenId >= 0 && id == listOpenId))
                {
                    prefixEnd = i;
                    break;
                }
            }
        }

        var bytes = new List<byte>(Math.Max(64, prefixEnd + doc.Items.Count * 5 + 32));
        for (int i = 0; i < prefixEnd; i++)
            bytes.Add(data[i]);

        void WriteToken(byte t, int v)
        {
            bytes.Add(t);
            bytes.Add((byte)(v & 0xFF));
            bytes.Add((byte)((v >> 8) & 0xFF));
            bytes.Add((byte)((v >> 16) & 0xFF));
            bytes.Add((byte)((v >> 24) & 0xFF));
        }

        WriteToken(5, sellItemId);
        var tabNames = new List<string>(doc.Lists.Count);
        foreach (var list in doc.Lists)
        {
            if (tabNames.Count > 0)
                WriteToken(2, -2);

            string title = string.IsNullOrWhiteSpace(list.TabName)
                ? $"商品组 {list.Ordinal + 1}"
                : list.TabName;
            if (!string.IsNullOrWhiteSpace(list.CategoryName))
                title += " / " + list.CategoryName;
            tabNames.Add(title);

            if (list.Items.Count == 0)
            {
                WriteToken(2, -1);
                continue;
            }
            foreach (var item in list.Items)
                WriteToken(2, item.ItemCode ?? -1);
        }
        if (endId >= 0)
            WriteToken(5, endId);

        var copy = ClonePlain(file, bytes.ToArray());
        PreviewTabNames.AddOrUpdate(copy, tabNames);
        return copy;
    }

    private static PvfFile ClonePlain(PvfFile file, byte[] bytes)
    {
        var copy = file.CloneData();
        copy.InitPlainFile(bytes, bytes.Length, false);
        copy.IsNewFile = true;
        return copy;
    }

    public static byte[] ReadFileBytes(PvfFile file)
    {
        if (file == null)
            return Array.Empty<byte>();
        byte[] data = Cn100Opt.EnsureFileData(file) ?? Array.Empty<byte>();
        int len = file.DataLen;
        if (len < 0 || len > data.Length)
            throw new InvalidOperationException("文件长度与数据不一致");
        var res = new byte[len];
        if (len > 0)
            Buffer.BlockCopy(data, 0, res, 0, len);
        return res;
    }

    public static int TagId(PvfPack group, string tag)
    {
        if (group?.Strtable == null || string.IsNullOrEmpty(tag))
            return -1;
        int id = Cn100.SafeStringTableId(group.Strtable, tag);
        if (id >= 0)
            return id;
        try
        {
            return group.Strtable.GetStringTableId(tag);
        }
        catch
        {
            return -1;
        }
    }

    public static string ResolveTag(PvfPack group, int id)
    {
        try
        {
            return group?.Strtable?.GetStringItem(id, false) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static string ResolveStringLink(PvfPack group, int id)
    {
        if (group == null)
            return string.Empty;
        try
        {
            string s = Cn100.SafeItemName(group, id);
            if (!string.IsNullOrWhiteSpace(s))
                return s;
        }
        catch
        {
        }
        return ResolveTag(group, id);
    }

    public static ShopFormat DetectFormat(byte[] data, PvfPack group)
    {
        if (data == null || data.Length < 7 || group?.Strtable == null)
            return ShopFormat.Legacy;

        int sellItemListId = TagId(group, "[sell item list]");
        int itemListId = TagId(group, "[item list]");
        int sellInfoId = TagId(group, "[sell info]");
        int sellItemId = TagId(group, "[sell item]");

        bool hasSellItemList = false;
        bool hasItemList = false;
        bool hasSellInfo = false;
        bool hasSellItem = false;

        int start = (data[0] == 0xB0 && data[1] == 0xD0) ? 2 : 0;
        for (int i = start; i + 4 < data.Length; i += 5)
        {
            if (data[i] != 5)
                continue;
            int id = BitConverter.ToInt32(data, i + 1);
            if (sellItemListId >= 0 && id == sellItemListId) { hasSellItemList = true; break; }
            if (itemListId >= 0 && id == itemListId) hasItemList = true;
            if (sellInfoId >= 0 && id == sellInfoId) hasSellInfo = true;
            if (sellItemId >= 0 && id == sellItemId) hasSellItem = true;
        }

        if (hasSellItemList) return ShopFormat.Modern115;
        if (hasItemList && !hasSellItem) return ShopFormat.V100ItemList;
        if (hasSellInfo && !hasSellItem) return ShopFormat.V100EmptySellInfo;
        return ShopFormat.Legacy;
    }

    public static Shop100Document ParseDocument(byte[] data, PvfPack group)
    {
        var doc = Shop100Document.Parse(data, id => ResolveTag(group, id));
        ResolveDisplayNames(doc, group);
        return doc;
    }

    public static void ResolveDisplayNames(Shop100Document doc, PvfPack group)
    {
        if (doc == null || group == null)
            return;

        string activeTab = null;
        int listIdx = 0;
        var tokens = doc.Tokens;
        for (int i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            if (tok.Type != 5)
                continue;

            string tag = tok.Text.Trim().ToLowerInvariant();
            if (tag == "[tab]")
            {
                activeTab = null;
                if (i + 1 < tokens.Count)
                {
                    var next = tokens[i + 1];
                    if (next.Type == 9)
                    {
                        string resolved = ResolveStringLink(group, next.Value);
                        if (!string.IsNullOrWhiteSpace(resolved))
                            activeTab = resolved;
                    }
                    else if ((next.Type == 7 || next.Type == 8) && !string.IsNullOrWhiteSpace(next.Text))
                    {
                        activeTab = next.Text;
                    }
                }
            }
            else if (tag == "[/tab]")
            {
                activeTab = null;
            }
            else if (tag == "[sell item list]" || tag == "[item list]")
            {
                if (listIdx >= doc.Lists.Count)
                    continue;
                var list = doc.Lists[listIdx];
                if ((list.ListFormat == ShopFormat.Modern115 && tag == "[sell item list]") ||
                    (list.ListFormat == ShopFormat.V100ItemList && tag == "[item list]"))
                {
                    listIdx++;
                    if (activeTab != null)
                    {
                        list.TabName = activeTab;
                        foreach (var item in list.Items)
                            item.TabName = activeTab;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Fast, zero-reflection, session-independent replacement for Cn100.ShopFillItemCodes.
    /// Populates missing ItemCode and ListFileTable.CodeDic entries for equipment and stackable.
    /// </summary>
    public static void EnsureShopCodesReady(PvfGroup group)
    {
        if (group?.ListFileTable == null || group.FileList == null)
            return;
        if (ShopCodesReady.TryGetValue(group, out _))
            return;

        lock (CodesLock)
        {
            if (ShopCodesReady.TryGetValue(group, out _))
                return;

            var codeDic = group.ListFileTable.CodeDic;
            var lstNames = group.ListFileTable.EquAndStkLstNames;
            string equKey = (lstNames != null && lstNames.Length > 0 && !string.IsNullOrEmpty(lstNames[0])) ? lstNames[0] : "equipment";
            string stkKey = (lstNames != null && lstNames.Length > 1 && !string.IsNullOrEmpty(lstNames[1])) ? lstNames[1] : "stackable";

            codeDic.TryGetValue(equKey, out var equDic);
            codeDic.TryGetValue(stkKey, out var stkDic);
            codeDic.TryGetValue("npc", out var npcDic);

            // Load list/npc.lst or npc/npc.lst first so classic NPCs (e.g. 2 -> Npc/Seria.npc) resolve in 100+ NewNkpi PVFs!
            if (npcDic == null || npcDic.Count == 0)
            {
                string[] npcLstCandidates = { "list/npc.lst", "npc/npc.lst" };
                foreach (var lstPath in npcLstCandidates)
                {
                    if (!group.FileList.TryGetValue(lstPath, out var lstFile) || lstFile == null)
                        continue;
                    try
                    {
                        byte[] lstData = ReadFileBytes(lstFile);
                        int start = (lstData.Length >= 2 && lstData[0] == 0xB0 && lstData[1] == 0xD0) ? 2 : 0;
                        int pendingId = int.MinValue;
                        for (int i = start; i + 4 < lstData.Length; i += 5)
                        {
                            byte t = lstData[i];
                            int v = BitConverter.ToInt32(lstData, i + 1);
                            if (t == 2)
                            {
                                pendingId = v;
                            }
                            else if ((t == 7 || t == 8) && pendingId != int.MinValue)
                            {
                                string rawRel = ResolveTag(group, v);
                                if (!string.IsNullOrWhiteSpace(rawRel))
                                {
                                    string norm = rawRel.Replace('\\', '/').Trim().ToLowerInvariant();
                                    string rel = norm.StartsWith("npc/", StringComparison.Ordinal) ? norm.Substring(4) : norm;
                                    string full = "npc/" + rel;
                                    if (npcDic == null)
                                    {
                                        npcDic = new Dictionary<int, LstItem>();
                                        codeDic["npc"] = npcDic;
                                    }
                                    if (!npcDic.ContainsKey(pendingId))
                                    {
                                        npcDic[pendingId] = new LstItem("npc", rel, pendingId);
                                        if (group.FileList.TryGetValue(full, out var npcPf) && npcPf != null && !npcPf.ItemCode.HasValue)
                                            npcPf.ItemCode = pendingId;
                                    }
                                }
                                pendingId = int.MinValue;
                            }
                        }
                        if (npcDic != null && npcDic.Count > 0)
                            break;
                    }
                    catch
                    {
                    }
                }
            }

            int filled = 0;
            foreach (var kv in group.FileList)
            {
                string path = kv.Key;
                int kind; // 0=equ, 1=stk, 2=npc
                int prefixLen;
                if (path.StartsWith("stackable/", StringComparison.OrdinalIgnoreCase))
                {
                    kind = 1;
                    prefixLen = 10;
                }
                else if (path.StartsWith("equipment/", StringComparison.OrdinalIgnoreCase))
                {
                    kind = 0;
                    prefixLen = 10;
                }
                else if (path.StartsWith("npc/", StringComparison.OrdinalIgnoreCase))
                {
                    kind = 2;
                    prefixLen = 4;
                }
                else
                {
                    continue;
                }

                var pf = kv.Value;
                if (pf == null || pf.ItemCode.HasValue)
                    continue;

                int slash = path.LastIndexOf('/');
                string fileName = slash >= 0 ? path.Substring(slash + 1) : path;
                int dot = fileName.LastIndexOf('.');
                if (dot <= 0)
                    continue;

                string ext = fileName.Substring(dot);
                if (kind == 1 && !ext.Equals(".stk", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (kind == 0 && !ext.Equals(".equ", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (kind == 2 && !ext.Equals(".npc", StringComparison.OrdinalIgnoreCase))
                    continue;

                string stem = fileName.Substring(0, dot);
                int code;
                bool parsed = kind == 2 ? TryParseNpcCode(stem, out code) : TryParseItemCode(stem, out code);
                if (!parsed)
                    continue;

                pf.ItemCode = code;
                if (kind == 1)
                {
                    if (stkDic == null)
                    {
                        stkDic = new Dictionary<int, LstItem>();
                        codeDic[stkKey] = stkDic;
                    }
                    if (!stkDic.ContainsKey(code))
                        stkDic[code] = new LstItem("stackable", path.Substring(prefixLen), code);
                }
                else if (kind == 0)
                {
                    if (equDic == null)
                    {
                        equDic = new Dictionary<int, LstItem>();
                        codeDic[equKey] = equDic;
                    }
                    if (!equDic.ContainsKey(code))
                        equDic[code] = new LstItem("equipment", path.Substring(prefixLen), code);
                }
                else
                {
                    if (npcDic == null)
                    {
                        npcDic = new Dictionary<int, LstItem>();
                        codeDic["npc"] = npcDic;
                    }
                    if (!npcDic.ContainsKey(code))
                        npcDic[code] = new LstItem("npc", path.Substring(prefixLen), code);
                }
                filled++;
            }

            ShopCodesReady.AddOrUpdate(group, new CodeCacheEntry { FilledCount = filled });
            Cn100.LastShopCodesFilled = filled;
        }
    }

    private static bool TryParseItemCode(string stem, out int code)
    {
        if (TryAllDigits(stem, out code))
            return true;
        int us = stem.LastIndexOf('_');
        if (us >= 0 && us + 1 < stem.Length)
            return TryAllDigits(stem.Substring(us + 1), out code);
        return false;
    }

    private static bool TryParseNpcCode(string stem, out int code)
    {
        if (TryAllDigits(stem, out code))
            return true;
        int us = stem.IndexOf('_');
        if (us > 0)
            return TryAllDigits(stem.Substring(0, us), out code);
        return false;
    }

    private static bool TryAllDigits(string s, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(s))
            return false;
        long acc = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < '0' || c > '9')
                return false;
            acc = acc * 10 + (c - '0');
            if (acc > int.MaxValue)
                return false;
        }
        value = (int)acc;
        return true;
    }

    private static readonly string[] ItemSearchRoots = { "stackable", "equipment" };
    private static readonly string[] NpcSearchRoots = { "npc" };

    public static string ResolveItemName(PvfPack group, int code)
    {
        if (code < 0)
            return "空条目";
        if (group == null)
            return "物品名称暂不可用";
        try
        {
            if (group is PvfGroup pg)
                EnsureShopCodesReady(pg);
            var itemFile = group.ListFileTable?.ItemCodeConvertPvfFile(group, code, ItemSearchRoots);
            if (itemFile == null)
                return "未找到物品定义";
            string name = Cn100.SafeItemNameByFile(group, itemFile);
            if (!string.IsNullOrWhiteSpace(name))
                return name;
            if (itemFile.GetNameText(group, "[name]", out string fallback) && !string.IsNullOrWhiteSpace(fallback))
                return fallback;
            return itemFile.ShortName ?? $"物品 {code}";
        }
        catch
        {
            return "物品名称暂不可用";
        }
    }

    public static (string Name, ImageSource Icon) DescribeItem(PvfPack group, int code)
    {
        if (code < 0)
            return ("空条目", null);
        if (group == null)
            return ("物品名称暂不可用", null);
        try
        {
            if (group is PvfGroup pg)
                EnsureShopCodesReady(pg);
            var itemFile = group.ListFileTable?.ItemCodeConvertPvfFile(group, code, ItemSearchRoots);
            if (itemFile == null)
                return ("未找到物品定义", null);

            string name = Cn100.SafeItemNameByFile(group, itemFile);
            if (string.IsNullOrWhiteSpace(name) && itemFile.GetNameText(group, "[name]", out string fallback))
                name = fallback;
            if (string.IsNullOrWhiteSpace(name))
                name = itemFile.ShortName ?? $"物品 {code}";

            ImageSource icon = null;
            if (group is PvfGroup grp)
            {
                try
                {
                    ImagePack2Service.Instance?.GetIcon(grp, itemFile, out icon);
                }
                catch
                {
                }
            }
            return (name, icon);
        }
        catch
        {
            return ("物品名称暂不可用", null);
        }
    }

    public static (int NpcId, string NpcName) ResolveNpcInfo(PvfPack group, PvfFile shopFile)
    {
        if (group == null || shopFile == null)
            return (-1, string.Empty);
        try
        {
            Cn100Opt.EnsureFileData(shopFile);
            if (!shopFile.GetNpcId(group, out int npcId))
                return (-1, string.Empty);
            if (npcId < 0)
                return (npcId, "未设定NPC");

            var npcFile = group.ListFileTable?.ItemCodeConvertPvfFile(group, npcId, NpcSearchRoots);
            if (npcFile == null)
                return (npcId, $"未知NPC：{npcId}");

            string name = Cn100.SafeItemNameByFile(group, npcFile);
            if (string.IsNullOrWhiteSpace(name) && npcFile.GetNameText(group, "[name]", out string fallback))
                name = fallback;
            return (npcId, name ?? $"NPC {npcId}");
        }
        catch
        {
            return (-1, string.Empty);
        }
    }

    public static bool ApplyBytes(PvfFile file, byte[] baseline, byte[] edited)
    {
        byte[] current = ReadFileBytes(file);
        if (!current.AsSpan().SequenceEqual(baseline))
            throw new InvalidOperationException("文件已在其他编辑器中更改，请重新载入后再编辑。");
        if (current.AsSpan().SequenceEqual(edited))
            return false;
        file.WriteFileData(edited);
        return true;
    }

    public static object FindNpcShopSourceCreate()
    {
        var pvf = AppCore.ViewModelBase?.PVF;
        if (pvf?.FileList == null)
            return new List<FindNpcShopSource>();

        var result = new List<FindNpcShopSource>(1500);
        foreach (var kv in pvf.FileList)
        {
            string path = kv.Key;
            if (path.StartsWith("itemshop/", StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(".shp", StringComparison.OrdinalIgnoreCase))
            {
                var src = (FindNpcShopSource)RuntimeHelpers.GetUninitializedObject(typeof(FindNpcShopSource));
                src._003CFile_003Ek__BackingField = kv.Value;
                result.Add(src);
            }
        }
        result.Sort((a, b) => string.Compare(a.File?.FileName, b.File?.FileName, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    public static string FindNpcShopSourceGetNpcName(object srcObj)
    {
        if (srcObj is not FindNpcShopSource src || src.File == null)
            return string.Empty;
        var pvf = AppCore.ViewModelBase?.PVF;
        if (pvf == null)
            return string.Empty;
        var (_, name) = ResolveNpcInfo(pvf, src.File);
        return name;
    }

    public static void NpcShopEditorInitItemsSource(object vmObj)
    {
        if (vmObj is not NpcShopEditorViewModel vm)
            return;
        var pvf = AppCore.ViewModelBase?.PVF;
        if (pvf?.FileList == null)
            return;

        EnsureShopCodesReady(pvf);

        var equList = new List<NpcShopItemSource>(8192);
        var stkList = new List<NpcShopItemSource>(8192);

        foreach (var kv in pvf.FileList)
        {
            var pf = kv.Value;
            if (pf == null || !pf.ItemCode.HasValue)
                continue;
            string path = kv.Key;
            if (path.StartsWith("equipment/", StringComparison.OrdinalIgnoreCase))
                equList.Add(new NpcShopItemSource(pf));
            else if (path.StartsWith("stackable/", StringComparison.OrdinalIgnoreCase))
                stkList.Add(new NpcShopItemSource(pf));
        }

        if (equList.Count > 0)
            vm.EquItems?.AddRange(equList);
        if (stkList.Count > 0)
            vm.StkItems?.AddRange(stkList);
    }

    public static object TextEditorForFile(PvfFile file)
    {
        try
        {
            var rootDoc = AppCore.ViewModelBase?.RootDocument;
            return rootDoc?.GetDocument(file.FileName);
        }
        catch
        {
            return null;
        }
    }

    public static string FormatBadge(ShopFormat fmt) => fmt switch
    {
        ShopFormat.Modern115 => "115 新版",
        ShopFormat.V100ItemList => "100/110 列表",
        ShopFormat.V100EmptySellInfo => "100+ 空商店",
        _ => "传统布局"
    };

    public static string GetRarityHex(int rarity) => rarity switch
    {
        0 => "#E6E6E6",
        1 => "#68D5ED",
        2 => "#B36BFF",
        3 => "#FF4FD8",
        4 => "#FFB400",
        5 => "#FF6666",
        6 => "#FF7800",
        7 => "#00E5B0",
        _ => "#DDD7C8"
    };

    public static Color GetRarityColor(int rarity) => rarity switch
    {
        0 => Color.FromRgb(0xE6, 0xE6, 0xE6),
        1 => Color.FromRgb(0x68, 0xD5, 0xED),
        2 => Color.FromRgb(0xB3, 0x6B, 0xFF),
        3 => Color.FromRgb(0xFF, 0x4F, 0xD8),
        4 => Color.FromRgb(0xFF, 0xB4, 0x00),
        5 => Color.FromRgb(0xFF, 0x66, 0x66),
        6 => Color.FromRgb(0xFF, 0x78, 0x00),
        7 => Color.FromRgb(0x00, 0xE5, 0xB0),
        _ => Color.FromRgb(0xDD, 0xD7, 0xC8)
    };

    private static ItemTagIds GetItemTagIds(PvfGroup group)
    {
        if (ItemTagIdCache.TryGetValue(group, out var cached))
            return cached;
        var ids = new ItemTagIds
        {
            Rarity = TagId(group, "[rarity]"),
            Price = TagId(group, "[price]"),
            NeedMaterial = TagId(group, "[need material]"),
            NeedMaterialEnd = TagId(group, "[/need material]"),
            PurchaseLimit = TagId(group, "[purchase limit]"),
            AltMaterials = TagId(group, "[alternative materials]"),
            AltMaterialsEnd = TagId(group, "[/alternative materials]")
        };
        ItemTagIdCache.AddOrUpdate(group, ids);
        return ids;
    }

    private static string FormatPurchaseLimit(string scope, string period, int count)
    {
        string s = (scope ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "account" => "账号",
            "character" => "角色",
            _ => scope ?? string.Empty
        };
        string p = (period ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "daily" => "每日",
            "weekly" => "每周",
            "monthly" => "每月",
            "accumulate" => "累计",
            _ => period ?? string.Empty
        };
        if (string.IsNullOrEmpty(s) && string.IsNullOrEmpty(p))
            return count > 0 ? $"限购 {count}" : string.Empty;
        return $"{s}{p}限购 {count}";
    }

    private static void ReadItemMetaFast(PvfGroup group, PvfFile itemFile, ItemVisualMeta meta)
    {
        if (group == null || itemFile == null || meta == null)
            return;
        try
        {
            var ids = GetItemTagIds(group);
            byte[] data = Cn100Opt.EnsureFileData(itemFile);
            int len = itemFile.DataLen;
            if (data == null || len < 7 || len > data.Length)
                return;

            int start = (data[0] == 0xB0 && data[1] == 0xD0) ? 2 : 0;
            for (int i = start; i + 4 < len; i += 5)
            {
                if (data[i] != 5)
                    continue;
                int tagId = BitConverter.ToInt32(data, i + 1);

                if (ids.Rarity >= 0 && tagId == ids.Rarity)
                {
                    if (i + 9 < len && data[i + 5] == 2)
                    {
                        meta.Rarity = BitConverter.ToInt32(data, i + 6);
                        i += 5;
                    }
                }
                else if (ids.Price >= 0 && tagId == ids.Price)
                {
                    if (i + 9 < len && data[i + 5] == 2)
                    {
                        meta.DefaultPrice = BitConverter.ToInt32(data, i + 6);
                        i += 5;
                    }
                }
                else if (ids.NeedMaterial >= 0 && tagId == ids.NeedMaterial)
                {
                    int k = i + 5;
                    int? pendingCode = null;
                    while (k + 4 < len)
                    {
                        byte kt = data[k];
                        if (kt == 5)
                        {
                            int nextTag = BitConverter.ToInt32(data, k + 1);
                            if (nextTag == ids.NeedMaterialEnd)
                                i = k;
                            else
                                i = k - 5;
                            break;
                        }
                        if (kt == 2)
                        {
                            int kv = BitConverter.ToInt32(data, k + 1);
                            if (!pendingCode.HasValue)
                                pendingCode = kv;
                            else
                            {
                                meta.DefaultMaterials.Add((pendingCode.Value, kv));
                                pendingCode = null;
                            }
                        }
                        k += 5;
                        i = k - 5;
                    }
                }
                else if (ids.PurchaseLimit >= 0 && tagId == ids.PurchaseLimit)
                {
                    string scope = string.Empty;
                    string period = string.Empty;
                    int count = 0;
                    int strIdx = 0;
                    int k = i + 5;
                    while (k + 4 < len)
                    {
                        byte kt = data[k];
                        if (kt == 5)
                        {
                            i = k - 5;
                            break;
                        }
                        int kv = BitConverter.ToInt32(data, k + 1);
                        if (kt == 7 || kt == 8)
                        {
                            string s = ResolveTag(group, kv);
                            if (strIdx == 0) scope = s;
                            else if (strIdx == 1) period = s;
                            strIdx++;
                        }
                        else if (kt == 2)
                        {
                            count = kv;
                        }
                        k += 5;
                        i = k - 5;
                    }
                    string txt = FormatPurchaseLimit(scope, period, count);
                    if (!string.IsNullOrEmpty(txt))
                        meta.PurchaseLimitText = txt;
                }
                else if (ids.AltMaterials >= 0 && tagId == ids.AltMaterials)
                {
                    int k = i + 5;
                    while (k + 4 < len)
                    {
                        byte kt = data[k];
                        if (kt == 5)
                        {
                            int nextTag = BitConverter.ToInt32(data, k + 1);
                            i = (nextTag == ids.AltMaterialsEnd) ? k : (k - 5);
                            break;
                        }
                        if (kt == 2)
                            meta.AlternativeMaterials.Add(BitConverter.ToInt32(data, k + 1));
                        k += 5;
                        i = k - 5;
                    }
                }
            }
        }
        catch
        {
        }
    }

    public static void InvalidateItemVisualMeta(PvfGroup group, int code)
    {
        if (group == null) return;
        lock (VisualLock)
        {
            if (VisualMetaCache.TryGetValue(group, out var dict))
                dict.Remove(code);
        }
    }

    public static byte[] PatchItemCostBytes(
        byte[] source,
        PvfPack group,
        int? newPrice,
        IReadOnlyList<(int Code, int Count)> newMaterials,
        bool updatePrice,
        bool updateMaterials)
    {
        if (source == null || source.Length < 2 || source[0] != 0xB0 || source[1] != 0xD0)
            throw new InvalidOperationException("物品文件缺少 PVF 二进制脚本头 B0 D0。");

        int tailLen = (source.Length - 2) % 5;
        int limit = source.Length - tailLen;
        var tokens = new List<(byte Type, int Value)>(limit / 5 + 8);
        for (int off = 2; off + 4 < limit; off += 5)
            tokens.Add((source[off], BitConverter.ToInt32(source, off + 1)));

        int priceTag = TagId(group, "[price]");
        int matOpenTag = TagId(group, "[need material]");
        int matCloseTag = TagId(group, "[/need material]");

        if (updatePrice)
        {
            if (newPrice.HasValue && newPrice.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(newPrice), "价格不能为负数。");
            if (priceTag < 0)
                throw new InvalidOperationException("字符串表缺少 [price] 标签。");

            int foundIdx = -1;
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Type == 5 && tokens[i].Value == priceTag)
                {
                    foundIdx = i;
                    break;
                }
            }

            if (!newPrice.HasValue)
            {
                if (foundIdx >= 0)
                {
                    int removeCount = (foundIdx + 1 < tokens.Count && tokens[foundIdx + 1].Type == 2) ? 2 : 1;
                    tokens.RemoveRange(foundIdx, removeCount);
                }
            }
            else
            {
                if (foundIdx >= 0)
                {
                    if (foundIdx + 1 < tokens.Count && tokens[foundIdx + 1].Type == 2)
                        tokens[foundIdx + 1] = (2, newPrice.Value);
                    else
                        tokens.Insert(foundIdx + 1, (2, newPrice.Value));
                }
                else
                {
                    tokens.Add((5, priceTag));
                    tokens.Add((2, newPrice.Value));
                }
            }
        }

        if (updateMaterials)
        {
            newMaterials ??= Array.Empty<(int, int)>();
            if (newMaterials.Any(m => m.Code <= 0 || m.Count <= 0))
                throw new ArgumentException("材料代码与数量必须为正整数。", nameof(newMaterials));
            if (newMaterials.Count > 0 && (matOpenTag < 0 || matCloseTag < 0))
                throw new InvalidOperationException("字符串表缺少 [need material] / [/need material] 标签。");

            int foundIdx = -1;
            int endIdx = -1;
            if (matOpenTag >= 0)
            {
                for (int i = 0; i < tokens.Count; i++)
                {
                    if (tokens[i].Type == 5 && tokens[i].Value == matOpenTag)
                    {
                        foundIdx = i;
                        endIdx = tokens.Count;
                        for (int k = i + 1; k < tokens.Count; k++)
                        {
                            if (tokens[k].Type == 5)
                            {
                                endIdx = (tokens[k].Value == matCloseTag) ? (k + 1) : k;
                                break;
                            }
                        }
                        break;
                    }
                }
            }

            int insertAt = tokens.Count;
            if (foundIdx >= 0)
            {
                tokens.RemoveRange(foundIdx, endIdx - foundIdx);
                insertAt = foundIdx;
            }

            if (newMaterials.Count > 0)
            {
                var block = new List<(byte, int)>(newMaterials.Count * 2 + 2) { (5, matOpenTag) };
                foreach (var (c, cnt) in newMaterials)
                {
                    block.Add((2, c));
                    block.Add((2, cnt));
                }
                block.Add((5, matCloseTag));
                tokens.InsertRange(insertAt, block);
            }
        }

        byte[] result = new byte[2 + tokens.Count * 5 + tailLen];
        result[0] = 0xB0;
        result[1] = 0xD0;
        int pos = 2;
        for (int i = 0; i < tokens.Count; i++)
        {
            result[pos] = tokens[i].Type;
            BitConverter.GetBytes(tokens[i].Value).CopyTo(result, pos + 1);
            pos += 5;
        }
        if (tailLen > 0)
            Buffer.BlockCopy(source, limit, result, pos, tailLen);
        return result;
    }

    public static bool UpdateItemFileCost(
        PvfGroup group,
        int itemCode,
        int? newPrice,
        IReadOnlyList<(int Code, int Count)> newMaterials,
        bool updatePrice,
        bool updateMaterials)
    {
        if (group == null) throw new ArgumentNullException(nameof(group));
        EnsureShopCodesReady(group);
        var itemFile = group.ListFileTable?.ItemCodeConvertPvfFile(group, itemCode, ItemSearchRoots)
            ?? throw new InvalidOperationException($"未找到物品 {itemCode} 的定义文件。");

        object textEditor = TextEditorForFile(itemFile);
        if (textEditor != null)
        {
            var prop = textEditor.GetType().GetProperty("TextIsChanged");
            if (prop?.GetValue(textEditor) is bool changed && changed)
                throw new InvalidOperationException($"物品文件 {itemFile.FileName} 在主窗口中有未保存的文本修改，请先保存或撤销。");
        }

        byte[] orig = ReadFileBytes(itemFile);
        byte[] patched = PatchItemCostBytes(orig, group, newPrice, newMaterials, updatePrice, updateMaterials);
        if (orig.AsSpan().SequenceEqual(patched))
            return false;

        itemFile.WriteFileData(patched);
        textEditor?.GetType().GetMethod("RefDocumentText")?.Invoke(textEditor, null);
        InvalidateItemVisualMeta(group, itemCode);
        return true;
    }

    public static ItemVisualMeta GetItemVisualMeta(PvfPack group, int code)
    {
        if (code < 0)
        {
            return new ItemVisualMeta { Code = code, Name = "空位", Icon = null, Rarity = -1, FilePath = string.Empty };
        }
        if (group == null)
        {
            return new ItemVisualMeta { Code = code, Name = $"物品 {code}", Icon = null, Rarity = -1, FilePath = string.Empty };
        }

        if (group is PvfGroup pg)
        {
            lock (VisualLock)
            {
                if (VisualMetaCache.TryGetValue(pg, out var dict) && dict.TryGetValue(code, out var cached))
                    return cached;
            }
            EnsureShopCodesReady(pg);
        }

        var itemFile = group.ListFileTable?.ItemCodeConvertPvfFile(group, code, ItemSearchRoots);
        if (itemFile == null)
        {
            var missing = new ItemVisualMeta { Code = code, Name = "未找到物品定义", Icon = null, Rarity = -1, FilePath = string.Empty };
            if (group is PvfGroup pgMiss)
            {
                lock (VisualLock)
                {
                    var dict = VisualMetaCache.GetValue(pgMiss, _ => new Dictionary<int, ItemVisualMeta>(256));
                    dict[code] = missing;
                }
            }
            return missing;
        }

        string name = string.Empty;
        try
        {
            name = Cn100.SafeItemNameByFile(group, itemFile);
            if (string.IsNullOrWhiteSpace(name) && itemFile.GetNameText(group, "[name]", out string fallback))
                name = fallback;
            if (string.IsNullOrWhiteSpace(name))
                name = itemFile.ShortName ?? $"物品 {code}";
        }
        catch
        {
            name = itemFile.ShortName ?? $"物品 {code}";
        }

        ImageSource icon = null;
        var meta = new ItemVisualMeta
        {
            Code = code,
            Name = name,
            FilePath = itemFile.FileName ?? string.Empty
        };

        if (group is PvfGroup grp)
        {
            try
            {
                ImagePack2Service.Instance?.GetIcon(grp, itemFile, out icon);
                if (icon == null)
                    ImagePack2Service.Instance?.TreeGetIcon(grp, itemFile, out icon);
            }
            catch
            {
            }
            meta.Icon = icon;
            ReadItemMetaFast(grp, itemFile, meta);
        }

        if (group is PvfGroup pgSave)
        {
            lock (VisualLock)
            {
                var dict = VisualMetaCache.GetValue(pgSave, _ => new Dictionary<int, ItemVisualMeta>(256));
                dict[code] = meta;
            }
        }
        return meta;
    }

    public static List<(int Code, string Name, string Path)> SearchItems(PvfPack group, string query, int maxResults = 40)
        => SearchItems(group, query, "all", maxResults);

    public static List<(int Code, string Name, string Path)> SearchItems(PvfPack group, string query, string categoryFilter, int maxResults = 80)
    {
        var results = new List<(int, string, string)>();
        if (group == null)
            return results;

        string cat = (categoryFilter ?? "all").Trim().ToLowerInvariant();
        string[] roots = cat switch
        {
            "equipment" => new[] { "equipment" },
            "stackable" => new[] { "stackable" },
            _ => ItemSearchRoots
        };

        query = (query ?? string.Empty).Trim();
        int exactCode = -1;
        bool isNumeric = query.Length > 0 && TryAllDigits(query, out exactCode);
        if (!isNumeric) exactCode = -1;

        if (group is PvfGroup pg)
            EnsureShopCodesReady(pg);

        var codeDic = group.ListFileTable?.CodeDic;
        if (codeDic == null)
            return results;

        var seen = new HashSet<int>();

        // 0. Empty query: return browsable initial palette items
        if (query.Length == 0)
        {
            foreach (var root in roots)
            {
                if (!codeDic.TryGetValue(root, out var dic) || dic == null)
                    continue;
                foreach (var kv in dic)
                {
                    if (kv.Value == null) continue;
                    if (!seen.Add(kv.Key)) continue;
                    results.Add((kv.Key, ResolveItemName(group, kv.Key), $"{kv.Value.Header}/{kv.Value.ItemPath}"));
                    if (results.Count >= maxResults)
                        return results;
                }
            }
            return results;
        }

        // 1. Exact numeric item code match
        if (isNumeric)
        {
            foreach (var root in roots)
            {
                if (codeDic.TryGetValue(root, out var dic) && dic != null && dic.TryGetValue(exactCode, out var li) && li != null)
                {
                    if (seen.Add(exactCode))
                    {
                        string name = ResolveItemName(group, exactCode);
                        results.Add((exactCode, name, $"{li.Header}/{li.ItemPath}"));
                        if (results.Count >= maxResults)
                            return results;
                    }
                }
            }
        }

        // 2. Chinese / localized item name search via ItemNameCache._names (fast in-memory dictionary!)
        if (!isNumeric && group.FileList != null)
        {
            try
            {
                var nameCache = ItemNameCache._names;
                if (nameCache != null && nameCache.Count > 0)
                {
                    foreach (var kv in nameCache)
                    {
                        string nameVal = kv.Value;
                        if (string.IsNullOrEmpty(nameVal) || !nameVal.Contains(query, StringComparison.OrdinalIgnoreCase))
                            continue;
                        string path = kv.Key;
                        if (cat == "equipment" && !path.StartsWith("equipment/", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (cat == "stackable" && !path.StartsWith("stackable/", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (cat == "all" &&
                            !path.StartsWith("equipment/", StringComparison.OrdinalIgnoreCase) &&
                            !path.StartsWith("stackable/", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (group.FileList.TryGetValue(path, out var pf) && pf?.ItemCode != null)
                        {
                            int code = pf.ItemCode.Value;
                            if (seen.Add(code))
                            {
                                results.Add((code, nameVal, path));
                                if (results.Count >= maxResults)
                                    return results;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        // 3. Fallback scan in CodeDic for code substring or path substring matches
        int checkedCount = 0;
        const int MaxScan = 250000;
        foreach (var root in roots)
        {
            if (!codeDic.TryGetValue(root, out var dic) || dic == null)
                continue;
            foreach (var kv in dic)
            {
                if (kv.Value == null)
                    continue;
                if (seen.Contains(kv.Key))
                    continue;
                if (++checkedCount > MaxScan)
                    return results;

                string path = kv.Value.ItemPath;
                if (isNumeric && kv.Key.ToString().Contains(query, StringComparison.Ordinal))
                {
                    if (seen.Add(kv.Key))
                    {
                        results.Add((kv.Key, ResolveItemName(group, kv.Key), $"{kv.Value.Header}/{path}"));
                        if (results.Count >= maxResults)
                            return results;
                    }
                    continue;
                }
                if (path != null && path.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    if (seen.Add(kv.Key))
                    {
                        results.Add((kv.Key, ResolveItemName(group, kv.Key), $"{kv.Value.Header}/{path}"));
                        if (results.Count >= maxResults)
                            return results;
                    }
                }
            }
        }
        return results;
    }
}
