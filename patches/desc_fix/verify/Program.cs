using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using Cn100Outer;
using PvfCode;
using PvfCode.Models.Pvf;
using PvfCode.Models.Pvf.Enums;
using PvfCode.Services;
using PvfCode.Services.PreviewPvfFileFolder;
using PvfCode.Services.PreviewPvfFileFolder.Stackable;
using PvfCode.Services.PvfParsingNew;

class NullLogger : DispatchProxy
{
    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        if (targetMethod.Name == "GetStr")
        {
            var key = args.Length > 0 ? args[0]?.ToString() : "";
            return key switch
            {
                "AttachType_Free" => "自由交易",
                "AttachType_sealing" => "封装",
                "AttachType_trade" => "不可交易",
                "AttachType_account" => "帐号绑定",
                "AttachType_trade_delete" => "无法交易、删除",
                "AttachType_sealing_trade" => "封装且不可交易",
                _ => key ?? ""
            };
        }
        if (targetMethod.ReturnType == typeof(void)) return null;
        if (targetMethod.ReturnType == typeof(string)) return "";
        if (targetMethod.ReturnType.IsValueType) return Activator.CreateInstance(targetMethod.ReturnType);
        return null;
    }
}

class Program
{
    static string _bundleDir;
    static readonly Regex DoubleSignRx = new Regex(@"\+-|--|-\+|\+\+", RegexOptions.Compiled);
    static readonly Regex TrailingDotZeroRx = new Regex(@"\d+\.00(?:%|kg|\))", RegexOptions.Compiled);
    static readonly Regex BadTextRx = new Regex(@"无法识别的职业类型|请联系作者|未能识别的属性攻击", RegexOptions.Compiled);
    static readonly Regex AuraZeroPxRx = new Regex(@"\b0px\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex MarkupRx = new Regex(@"<(?:monster|stc|tst):", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        _bundleDir = args[0];
        var pvfPath = args[1];
        var doFull = args.Length > 2 && args[2] == "full";

        AssemblyLoadContext.Default.Resolving += (ctx, name) =>
        {
            var candidate = Path.Combine(_bundleDir, name.Name + ".dll");
            if (File.Exists(candidate)) return ctx.LoadFromAssemblyPath(candidate);
            return null;
        };

        var cpType = Type.GetType("System.Text.CodePagesEncodingProvider, System.Text.Encoding.CodePages");
        var cpInst = cpType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        Encoding.RegisterProvider((EncodingProvider)cpInst);

        return Run(pvfPath, doFull);
    }

    static void SetupNullLogger()
    {
        var scType = Type.GetType("ServiceLocator.ServiceContainer, ServiceLocator");
        var inst = scType.GetField("Instance", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        var addService = scType.GetMethod("AddService", BindingFlags.Public | BindingFlags.Instance);
        var iloggerType = Type.GetType("PvfCode.LoggerBase.Ilogger, PvfCode.LoggerBase");
        var proxyMethod = typeof(DispatchProxy).GetMethod("Create").MakeGenericMethod(iloggerType, typeof(NullLogger));
        var proxy = proxyMethod.Invoke(null, null);
        addService.MakeGenericMethod(iloggerType).Invoke(inst, new[] { proxy });
    }

    static int Run(string pvfPath, bool doFull)
    {
        SetupNullLogger();
        int failures = 0;
        void Check(string name, bool cond, string detail)
        {
            Console.WriteLine($"  [{(cond ? "PASS" : "FAIL")}] {name}: {detail}");
            if (!cond) failures++;
        }

        // STC Renderer STA test
        var tb = new TextBlock();
        var callM = typeof(PvfCode.Compatibility.Equipment115Bootstrap).GetMethod("Call", BindingFlags.Public | BindingFlags.Static);
        var stcPlain = callM.Invoke(null, new object[] { "RenderStc", new object[] { tb, "<monster::109015454><tst::red_pure::ShakeText>测试<tst::default>" } }) as string;
        Check("StcRenderer.StripMonsterAndTst", stcPlain == "测试", $"plain='{stcPlain}' inlines={tb.Inlines.Count}");

        Console.WriteLine($"OPENING PVF: {pvfPath}");
        var t0 = DateTime.Now;
        var group = new PvfGroup();
        bool ok = group.OpenPvfPack(pvfPath, null).GetAwaiter().GetResult();
        Console.WriteLine($"OpenPvfPack={ok} files={group.FileList?.Count ?? 0} in {(DateTime.Now - t0).TotalSeconds:F1}s");
        if (!ok || group.FileList == null) return 2;

        FilePreviewData_Equ LoadEqu(string path)
        {
            if (!group.FileList.TryGetValue(path, out var f)) return null;
            Cn100.EnsureFileData(f);
            return new FilePreviewData_Equ(group, f);
        }
        StackablePreviewBase LoadStk(string path)
        {
            if (!group.FileList.TryGetValue(path, out var f)) return null;
            Cn100.EnsureFileData(f);
            return new StackablePreviewBase(group, f);
        }

        // 1. 英雄之奥德赛枪锚
        var e1 = LoadEqu("equipment/character/imperialknight/weapon/anchor/118000010.equ");
        if (e1 != null)
        {
            var blue = e1.EquBlueAttributes ?? "";
            Check("118000010.ItemGroupNameStr", e1.ItemGroupNameStr == "枪锚", $"'{e1.ItemGroupNameStr}'");
            Check("118000010.UsableJobStr", (e1.UsableJobStr ?? "").Contains("帝国骑士"), $"'{e1.UsableJobStr}'");
            Check("118000010.EquipmentTypeEnum", e1.EquipmentTypeEnum == EquipmentType.武器, $"'{e1.EquipmentTypeEnum}'");
            Check("118000010.BlueStartsWithNeg8", blue.Replace("\r\n", "\n").StartsWith("攻击速度 -8%"), $"first='{blue.Replace("\r\n", "\n").Split('\n')[0]}'");
        }

        // 2. 妖语黄昏
        var e2 = LoadEqu("equipment/character/archer/weapon/ebow/117030248.equ");
        if (e2 != null)
        {
            var blue = (e2.EquBlueAttributes ?? "").Replace("\r\n", "\n");
            e2.File.GetSectionStringValue("[item group name]", group, out var rawG2);
            Console.WriteLine($"  DEBUG 117030248 raw [item group name]='{rawG2}'");
            Check("117030248.ItemGroupNameStr", string.IsNullOrEmpty(rawG2) || e2.ItemGroupNameStr == "妖影弓", $"raw='{rawG2}' mapped='{e2.ItemGroupNameStr}'");
            Check("117030248.UsableJobStr", (e2.UsableJobStr ?? "").Contains("弓箭手"), $"'{e2.UsableJobStr}'");
            Check("117030248.AwakeningConcise", blue.Contains("【装备觉醒】") && blue.Contains("0阶：技攻 324.7% / 增益 44261") && !blue.Contains("来源："), $"len={blue.Length}");
        }

        // 3. MP最大值 closing paren
        var e3 = LoadEqu("equipment/character/archer/weapon/cbow/417020003.equ");
        if (e3 != null)
        {
            var blue = e3.EquBlueAttributes ?? "";
            Check("417020003.MpMaxParen", blue.Contains("MP最大值 +18500 (实际效果 +32005)"), blue.Split('\n').FirstOrDefault(l => l.Contains("MP最大值"))?.Trim() ?? "<none>");
        }

        // 4. Trailing .00%
        var e4 = LoadEqu("equipment/character/archer/avatar/belt/117530475.equ");
        if (e4 != null)
        {
            var blue = e4.EquBlueAttributes ?? "";
            Check("117530475.NoTrailingDotZero", blue.Contains("城镇内移动速度 +40%") && !blue.Contains("40.00%"), blue.Trim());
        }

        // 5. Archer skill levelup
        var e5 = LoadEqu("equipment/character/archer/avatar/coat/117500004.equ");
        if (e5 != null)
        {
            var blue = e5.EquBlueAttributes ?? "";
            Check("117500004.NoBadSkillMsg", !blue.Contains("无法识别") && !blue.Contains("请联系作者"), $"blue='{blue.Replace("\r\n", " | ").Replace("\n", " | ")}'");
        }

        // 6. Modern equipment types
        var e6 = LoadEqu("equipment/character/common/earring/100390001.equ");
        if (e6 != null)
            Check("100390001.Earring", e6.EquipmentTypeEnum.ToString() == "耳环" && e6.ItemGroupNameStr == "耳环", $"eq={e6.EquipmentTypeEnum} grp={e6.ItemGroupNameStr}");

        var e7 = LoadEqu("equipment/character/common/talisman/100400000.equ");
        if (e7 != null)
            Check("100400000.Talisman", e7.EquipmentTypeEnum.ToString() == "护石" && e7.ItemGroupNameStr == "护石", $"eq={e7.EquipmentTypeEnum} grp={e7.ItemGroupNameStr}");

        var e8 = LoadEqu("equipment/character/archer/avatar/weapon/117600000.equ");
        if (e8 != null)
            Check("117600000.WeaponAvatar", e8.EquipmentTypeEnum.ToString() == "武器装扮" && e8.IsAvatar, $"eq={e8.EquipmentTypeEnum} isAvatar={e8.IsAvatar}");

        // 7. Attach types
        var e9 = LoadEqu("equipment/character/archer/avatar/belt/117530002.equ");
        if (e9 != null)
            Check("117530002.AvatarTrade", e9.AttachType == "装扮可交易", $"'{e9.AttachType}'");

        var e10 = LoadEqu("equipment/character/common/amulet/100301537.equ");
        if (e10 != null)
            Check("100301537.SealingNotReseal", e10.AttachType == "封装(不可重封)", $"'{e10.AttachType}'");

        // 8. Hit recovery vs rigidity
        var e11 = LoadEqu("equipment/character/common/amulet/chn_tour_ruby_necklace1.equ");
        if (e11 != null)
        {
            var blue = e11.EquBlueAttributes ?? "";
            Check("chn_tour_ruby_necklace1.RigidityDistinct", blue.Contains("硬直") && blue.Contains("僵直度"), blue.Replace("\r\n", " | ").Replace("\n", " | "));
        }

        // 9. PieceSetAbility skill data up loop fix
        if (group.FileList.TryGetValue("equipment/character/partset/2choroset1.equ", out var psFile))
        {
            Cn100.EnsureFileData(psFile);
            var p = new ScriptFileParserNew(psFile, group);
            p.PraseStructureMain();
            var firstSec = p.Sections.OfType<PvfSection>().FirstOrDefault(s => s.GetSectionName() == "[piece set ability]");
            var psa = new PieceSetAbility(p, firstSec.Children, group);
            Check("2choroset1.SkillDataUpCount", psa.SkillDataUpItems?.Count == 18, $"count={psa.SkillDataUpItems?.Count}");
        }

        // 10. PieceSetAbility.Text newline fix
        if (group.FileList.TryGetValue("equipment/character/partset4/16098_set_item.equ", out var ps2File))
        {
            Cn100.EnsureFileData(ps2File);
            var p = new ScriptFileParserNew(ps2File, group);
            p.PraseStructureMain();
            var firstSec = p.Sections.OfType<PvfSection>().FirstOrDefault(s => s.GetSectionName() == "[piece set ability]");
            var psa = new PieceSetAbility(p, firstSec.Children, group);
            var txt = (psa.Text ?? "").Replace("\r\n", "\n");
            Check("16098_set_item.NewlineSeparated", txt.Contains("技能攻击力：11%\n攻击时"), txt.Substring(0, Math.Min(txt.Length, 80)).Replace("\n", "\\n"));
        }

        // 11. EnchantCardInfo earring
        if (group.FileList.TryGetValue("stackable/10159001/10159168.stk", out var ecFile))
        {
            Cn100.EnsureFileData(ecFile);
            var svc = new ServiceStackable(group, ecFile);
            if (svc.GetEnchantCardInfo(out EnchantCardInfo card))
                Check("10159168.EnchantEarring", card.EquipPartsText == "耳环", $"'{card.EquipPartsText}'");
            else
                Check("10159168.EnchantEarring", false, "GetEnchantCardInfo returned false");
        }

        // 12. Modern stackable types
        var s1 = LoadStk("stackable/rune/archer/hunter/10355242.stk");
        if (s1 != null)
            Check("10355242.Rune", s1.StackableType.HasValue && s1.StackableTypeToGameText == "符文", $"st={s1.StackableType} txt='{s1.StackableTypeToGameText}'");

        var s2 = LoadStk("stackable/90001/90004.stk");
        if (s2 != null)
            Check("90004.FlagGem", s2.StackableType.HasValue && s2.StackableTypeToGameText == "守护珠", $"st={s2.StackableType} txt='{s2.StackableTypeToGameText}'");

        // 13. ItemName markup stripped
        var e12 = LoadEqu("equipment/character/gunblader/avatar/skin/116580730.equ");
        if (e12 != null)
            Check("116580730.ItemNameClean", !MarkupRx.IsMatch(e12.ItemName ?? ""), $"'{e12.ItemName}'");

        // 14. Sentinel set master (-1 / 0) & part set index (-1 / 0) check
        {
            int negMasterChecked = 0, negMasterBad = 0, posMasterCount = 0;
            int negPartChecked = 0, negPartBad = 0;
            int validSetFound = 0, validLinkFound = 0;
            bool targetHessFound = false;

            int setMasterId = group.Strtable.GetStringTableId("[set item master]");
            int partSetId = group.Strtable.GetStringTableId("[part set index]");
            foreach (var kv in group.FileList)
            {
                if (!kv.Key.EndsWith(".equ", StringComparison.OrdinalIgnoreCase)) continue;
                var f = kv.Value;
                Cn100.EnsureFileData(f);
                bool hasMaster = setMasterId != -1 && f.FindSectionIndex(setMasterId, out _);
                bool hasPart = partSetId != -1 && f.FindSectionIndex(partSetId, out _);
                if (!hasMaster && !hasPart) continue;

                if (hasMaster && f.GetSectionIntValue("[set item master]", group, out int mv))
                {
                    if (mv <= 0)
                    {
                        var vm = new FilePreviewData_Equ(group, f);
                        var nm = vm.ItemName;
                        if (nm.Contains("赫斯的次元护目镜") && !targetHessFound)
                        {
                            targetHessFound = true;
                            Check("Hess.EquGroupTypeNone", vm.EquGroupType == EquGroupType.None, $"path={kv.Key} mv={mv} gt={vm.EquGroupType}");
                            Check("Hess.EquGroupNameNull", vm.EquGroupName == null, $"'{vm.EquGroupName}'");
                            Check("Hess.EquGroupAttrsNull", vm.EquGroupAttributesText == null, $"'{vm.EquGroupAttributesText}'");
                        }
                        negMasterChecked++;
                        if (vm.EquGroupType != EquGroupType.None ||
                            (vm.EquGroupName ?? "").Contains("不存在") ||
                            (vm.EquGroupAttributesText ?? "").Contains("找不到套装主文件"))
                        {
                            negMasterBad++;
                            if (negMasterBad <= 3)
                                Console.WriteLine($"  BAD_NEG_MASTER: {kv.Key} mv={mv} gt={vm.EquGroupType} name='{vm.EquGroupName}'");
                        }
                    }
                    else
                    {
                        posMasterCount++;
                        if (posMasterCount <= 3)
                        {
                            var vm = new FilePreviewData_Equ(group, f);
                            _ = vm.ItemName;
                            Console.WriteLine($"  POS_MASTER_SAMPLE: {kv.Key} mv={mv} gt={vm.EquGroupType} name='{vm.EquGroupName}'");
                        }
                        if (validSetFound == 0)
                        {
                            var vm = new FilePreviewData_Equ(group, f);
                            _ = vm.ItemName;
                            if (vm.EquGroupType == EquGroupType.Children && !string.IsNullOrEmpty(vm.EquGroupName) && !vm.EquGroupName.Contains("不存在"))
                            {
                                validSetFound++;
                                Check("ValidSetMaster.Preserved", true, $"{kv.Key} mv={mv} name='{vm.EquGroupName}'");
                            }
                        }
                    }
                }

                if (hasPart && f.GetSectionIntValue("[part set index]", group, out int pv))
                {
                    if (pv <= 0)
                    {
                        var vm = new FilePreviewData_Equ(group, f);
                        _ = vm.ItemName;
                        negPartChecked++;
                        if (vm.EquGroupType != EquGroupType.None && (vm.EquPartsetFile?.Name ?? "").Contains("未注册"))
                        {
                            negPartBad++;
                            if (negPartBad <= 3)
                                Console.WriteLine($"  BAD_NEG_PART: {kv.Key} pv={pv} gt={vm.EquGroupType} name='{vm.EquPartsetFile?.Name}'");
                        }
                    }
                    else if (validLinkFound == 0)
                    {
                        var vm = new FilePreviewData_Equ(group, f);
                        _ = vm.ItemName;
                        if (vm.EquGroupType == EquGroupType.Link && vm.EquPartsetFile?.EquItems != null)
                        {
                            validLinkFound++;
                            Check("ValidPartSetLink.Preserved", true, $"{kv.Key} pv={pv} name='{vm.EquPartsetFile.Name}'");
                        }
                    }
                }
            }
            Check("Hess.Found", targetHessFound, $"found={targetHessFound}");
            Check("NegSetMaster.AllClean", negMasterBad == 0, $"checked={negMasterChecked} bad={negMasterBad}");
            Check("NegPartSetIndex.AllClean", negPartBad == 0, $"checked={negPartChecked} bad={negPartBad}");
            Check("ValidSetExamples.Found", (posMasterCount == 0 || validSetFound > 0) && validLinkFound > 0, $"posMaster={posMasterCount} set={validSetFound} link={validLinkFound}");
        }

        if (doFull)
        {
            Console.WriteLine("=== FULL 115CN REGRESSION SCAN ===");
            int equTotal = 0, stkTotal = 0, doubleSign = 0, unclosedParen = 0, badMsg = 0, dotZero = 0,
                skillUpMismatch = 0, enchUnrec = 0, auraZeroPx = 0, jobAllUnmapped = 0, weapGrpUnmapped = 0,
                renderErr = 0, itemNameMarkup = 0, itemNameEsc = 0, whiteTrailingNl = 0;
            var samples = new List<string>();
            void Note(string s) { if (samples.Count < 25) samples.Add(s); }

            var equList = group.FileList.Where(kv => kv.Key.EndsWith(".equ", StringComparison.OrdinalIgnoreCase)).ToList();
            var stkList = group.FileList.Where(kv => kv.Key.EndsWith(".stk", StringComparison.OrdinalIgnoreCase)).ToList();

            foreach (var kv in equList)
            {
                equTotal++;
                if (equTotal % 100000 == 0 || equTotal == equList.Count)
                    Console.WriteLine($"  equ {equTotal}/{equList.Count}");
                try
                {
                    Cn100.EnsureFileData(kv.Value);
                    var p = new ScriptFileParserNew(kv.Value, group);
                    p.PraseStructureMain();
                    var w = PvfFilePreviewHelper.GetEquWhiteAttributes(p, p.Sections, group);
                    var b = PvfFilePreviewHelper.EquBlueAttributes(p, p.Sections, group);
                    if (w != null && (w.EndsWith("\n") || w.EndsWith("\r"))) { whiteTrailingNl++; Note($"W_NL: {kv.Key}"); }
                    void ScanText(string kind, string t)
                    {
                        if (string.IsNullOrEmpty(t)) return;
                        foreach (var rawLine in t.Replace("\r\n", "\n").Split('\n'))
                        {
                            var line = rawLine.Trim();
                            if (line.Length == 0) continue;
                            if (DoubleSignRx.IsMatch(line)) { doubleSign++; Note($"DS_{kind}: {kv.Key} | {line}"); }
                            if (line.Count(c => c == '(') != line.Count(c => c == ')')) { unclosedParen++; Note($"PAREN_{kind}: {kv.Key} | {line}"); }
                            if (BadTextRx.IsMatch(line)) { badMsg++; Note($"BAD_{kind}: {kv.Key} | {line}"); }
                            if (TrailingDotZeroRx.IsMatch(line)) { dotZero++; Note($"DZ_{kind}: {kv.Key} | {line}"); }
                            if (AuraZeroPxRx.IsMatch(line)) { auraZeroPx++; Note($"AURA0_{kind}: {kv.Key} | {line}"); }
                        }
                    }
                    ScanText("W", w);
                    ScanText("B", b);

                    // Check ItemName via CleanItemName (without heavy InitStackable/InitEquGroup)
                    var rawName = Cn100.SafeItemNameByFile(group, kv.Value) ?? "";
                    var cleanName = callM.Invoke(null, new object[] { "CleanItemName", new object[] { rawName } }) as string ?? "";
                    if (MarkupRx.IsMatch(cleanName)) { itemNameMarkup++; Note($"NAME_MK: {kv.Key} | {cleanName}"); }
                    if (cleanName.Contains('\n') || cleanName.Contains('\r') || cleanName.Contains("\\n")) { itemNameEsc++; Note($"NAME_ESC: {kv.Key} | {cleanName}"); }

                    // Check weapon group name & usable job via our entrypoints
                    var eqObj = callM.Invoke(null, new object[] { "EquipmentTypeEnum", new object[] { kv.Value, group } });
                    if (eqObj is EquipmentType eqEnum && eqEnum == EquipmentType.武器)
                    {
                        if (kv.Value.GetSectionStringValue("[item group name]", group, out var rawGrp) && !string.IsNullOrWhiteSpace(rawGrp))
                        {
                            var mappedGrp = callM.Invoke(null, new object[] { "ItemGroupNameStr", new object[] { kv.Value, group } }) as string;
                            if (string.IsNullOrEmpty(mappedGrp)) { weapGrpUnmapped++; Note($"WGRP: {kv.Key} | {rawGrp}"); }
                        }
                    }
                    if (p.Sections.Any(s => s.GetSectionName() == "[usable job]"))
                    {
                        var jobStr = callM.Invoke(null, new object[] { "UsableJobStr", new object[] { kv.Value, group } }) as string;
                        if (string.IsNullOrEmpty(jobStr)) { jobAllUnmapped++; Note($"JOB: {kv.Key}"); }
                    }

                    // Check partset
                    if (kv.Key.Contains("partset", StringComparison.OrdinalIgnoreCase) || p.Sections.Any(s => s.GetSectionName() == "[piece set ability]"))
                    {
                        foreach (var ps in p.Sections.OfType<PvfSection>().Where(s => s.GetSectionName() == "[piece set ability]"))
                        {
                            var psa = new PieceSetAbility(p, ps.Children, group);
                            var sku = ps.Children?.OfType<PvfSection>().FirstOrDefault(c => c.GetSectionName() == "[skill data up]");
                            if (sku != null && sku.Children != null)
                            {
                                int rawCount = sku.HasEndSection() ? sku.Children.Count - 2 : sku.Children.Count - 1;
                                if (rawCount > 0 && rawCount % 7 == 0 && (psa.SkillDataUpItems?.Count ?? 0) != rawCount / 7)
                                {
                                    skillUpMismatch++;
                                    Note($"SKILLUP: {kv.Key} exp={rawCount / 7} got={psa.SkillDataUpItems?.Count ?? 0}");
                                }
                            }
                            ScanText("PS", psa.Text);
                        }
                    }
                }
                catch (Exception ex)
                {
                    renderErr++;
                    Note($"ERR_EQU: {kv.Key} | {ex.GetType().Name}: {ex.Message}");
                }
            }

            foreach (var kv in stkList)
            {
                stkTotal++;
                if (stkTotal % 100000 == 0 || stkTotal == stkList.Count)
                    Console.WriteLine($"  stk {stkTotal}/{stkList.Count}");
                try
                {
                    Cn100.EnsureFileData(kv.Value);
                    if (kv.Value.GetStackableType(group, out var st) && st == PvfCode.Models.Pvf.Enums.Stackable.StackableType.材料_附魔卡片_1)
                    {
                        var svc = new ServiceStackable(group, kv.Value);
                        if (svc.GetEnchantCardInfo(out EnchantCardInfo card) && card != null)
                        {
                            if ((card.EquipPartsText ?? "").Contains("未识别"))
                            {
                                enchUnrec++;
                                Note($"ENC_PART: {kv.Key} | {card.EquipPartsText}");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    renderErr++;
                    Note($"ERR_STK: {kv.Key} | {ex.GetType().Name}: {ex.Message}");
                }
            }

            Console.WriteLine($"REGRESSION: equ={equTotal} stk={stkTotal}");
            Console.WriteLine($"  DOUBLE_SIGN          = {doubleSign}");
            Console.WriteLine($"  UNCLOSED_PAREN       = {unclosedParen}");
            Console.WriteLine($"  UNRECOGNIZED_MSG     = {badMsg}");
            Console.WriteLine($"  TRAILING_DOT_ZERO    = {dotZero}");
            Console.WriteLine($"  SKILL_UP_MISMATCH    = {skillUpMismatch}");
            Console.WriteLine($"  ENCHANT_UNREC_PARTS  = {enchUnrec}");
            Console.WriteLine($"  AURA_ZERO_PX         = {auraZeroPx}");
            Console.WriteLine($"  USABLE_JOB_UNMAPPED  = {jobAllUnmapped}");
            Console.WriteLine($"  WEAP_GRP_UNMAPPED    = {weapGrpUnmapped}");
            Console.WriteLine($"  WHITE_TRAILING_NL    = {whiteTrailingNl}");
            Console.WriteLine($"  ITEMNAME_MARKUP      = {itemNameMarkup}");
            Console.WriteLine($"  ITEMNAME_ESC         = {itemNameEsc}");
            Console.WriteLine($"  RENDER_EXCEPTION     = {renderErr}");
            if (samples.Count > 0)
            {
                Console.WriteLine("SAMPLES:");
                foreach (var s in samples) Console.WriteLine("  " + s);
            }
            if (doubleSign + unclosedParen + badMsg + dotZero + skillUpMismatch + enchUnrec + auraZeroPx + jobAllUnmapped + weapGrpUnmapped + whiteTrailingNl + itemNameMarkup + itemNameEsc + renderErr > 0)
                failures++;
        }

        Console.WriteLine($"TOTAL_FAILURES={failures}");
        return failures == 0 ? 0 : 3;
    }
}
