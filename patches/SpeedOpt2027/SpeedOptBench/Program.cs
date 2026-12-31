using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using Cn100Outer;
using Collections.Pooled;
using PvfCode;
using PvfCode.LoggerBase;
using PvfCode.Models.Pvf;
using PvfCode.Models.Pvf.Enums;
using PvfCode.Services;
using PvfCode.Services.PvfNkpi;
using PvfCode.ViewModels.TreeFolder;
using Utools;

[assembly: IgnoresAccessChecksTo("PvfCode.Models")]
[assembly: IgnoresAccessChecksTo("PvfCode.Services")]
[assembly: IgnoresAccessChecksTo("pvfUtility")]
[assembly: IgnoresAccessChecksTo("Utools")]
[assembly: IgnoresAccessChecksTo("Collections.Pooled")]

namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class IgnoresAccessChecksToAttribute : Attribute
    {
        public string AssemblyName { get; }
        public IgnoresAccessChecksToAttribute(string assemblyName) => AssemblyName = assemblyName;
    }
}

internal sealed class NullProgress : IProgress<double>
{
    public void Report(double value) { }
}

internal static class Program
{
    private static string _runtimeDir = "";

    [STAThread]
    private static int Main(string[] args)
    {
        // Args: <mode: probe|bench> <runtimeDir> [pvfPath...]
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: SpeedOptBench <probe|bench> <runtimeDir> [legacyOutOrPvf...]");
            return 1;
        }
        string mode = args[0];
        _runtimeDir = Path.GetFullPath(args[1]);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        AssemblyLoadContext.Default.Resolving += (ctx, asmName) =>
        {
            string p = Path.Combine(_runtimeDir, asmName.Name + ".dll");
            if (File.Exists(p)) return ctx.LoadFromAssemblyPath(p);
            return null;
        };

        return RunCore(mode, args.Skip(2).ToArray());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunCore(string mode, string[] extra)
    {
        if (mode == "probe")
        {
            DecodeConstants();
            return 0;
        }
        if (mode == "verify-names")
        {
            if (extra.Length < 1)
            {
                Console.Error.WriteLine("Usage: SpeedOptBench verify-names <runtimeDir> <pvfPath>");
                return 1;
            }
            return VerifyNames(extra[0]);
        }
        if (mode == "mem-bench")
        {
            if (extra.Length < 1)
            {
                Console.Error.WriteLine("Usage: SpeedOptBench mem-bench <runtimeDir> <pvfPath>");
                return 1;
            }
            return MemBench(extra[0]);
        }
        if (mode == "save-test")
        {
            if (extra.Length < 1)
            {
                Console.Error.WriteLine("Usage: SpeedOptBench save-test <runtimeDir> <pvfPath>");
                return 1;
            }
            return SaveTest(extra[0]);
        }
        if (mode == "verify-shops")
        {
            if (extra.Length < 1)
            {
                Console.Error.WriteLine("Usage: SpeedOptBench verify-shops <runtimeDir> <pvfPath>");
                return 1;
            }
            return VerifyShops(extra[0]);
        }
        if (mode == "bench")
        {
            // Verify IgnoresAccessChecksTo works with real runtime DLLs
            var grp = new PvfGroup();
            Console.WriteLine($"IgnoresAccessChecksTo OK! Runtime PvfCode.Services from: {typeof(PvfGroup).Assembly.Location}");
            Console.WriteLine($"Runtime PvfCode.Models from: {typeof(PvfFile).Assembly.Location}");
            Console.WriteLine($"Runtime pvfUtility from: {typeof(TreeGroup).Assembly.Location}");
            bool hasSpeedOpt = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PvfUtility.SpeedOpt");
            Console.WriteLine($"PvfUtility.SpeedOpt loaded initially: {hasSpeedOpt}");

            RunCryptoUnitChecks();

            string[] pvfs = extra.Length > 0 ? extra : new[]
            {
                @"D:\DNF\client\DNF_JP_90\Script.pvf",
                @"D:\DNF\client\115CN\地下城与勇士：创新世纪\SideGamePlay\Script_SGM.pvf",
                @"D:\DNF\client\100US\DFO\Script.pvf",
                @"D:\DNF\client\115US\DFO115US\Script.pvf",
                @"D:\DNF\client\115CN\地下城与勇士：创新世纪\Script.pvf",
            };

            foreach (var pvf in pvfs)
            {
                if (!File.Exists(pvf))
                {
                    Console.WriteLine($"SKIP missing: {pvf}");
                    continue;
                }
                BenchNewNkpi(pvf);
                GC.Collect(2, GCCollectionMode.Forced, true);
                GC.WaitForPendingFinalizers();
            }

            // Synthetic Legacy PVF benchmark
            string legacyPath = Path.Combine(Path.GetTempPath(), "pvf_speedopt_legacy_bench.pvf");
            if (!File.Exists(legacyPath))
            {
                Console.WriteLine("Generating synthetic Legacy PVF (50,000 files)...");
                GenerateSyntheticLegacyPvf(legacyPath, 50000);
            }
            BenchLegacy(legacyPath);
            return 0;
        }
        return 1;
    }

    private static void PrintMem(string label)
    {
        long gcLive = GC.GetTotalMemory(forceFullCollection: true);
        using var proc = Process.GetCurrentProcess();
        proc.Refresh();
        Console.WriteLine($"  [MEM] {label,-32} GC={gcLive / 1048576.0,7:F1} MB | WS={proc.WorkingSet64 / 1048576.0,7:F1} MB | Priv={proc.PrivateMemorySize64 / 1048576.0,7:F1} MB");
    }

    private static int MemBench(string pvfPath)
    {
        if (!File.Exists(pvfPath))
        {
            Console.Error.WriteLine($"Missing PVF: {pvfPath}");
            return 2;
        }
        Console.WriteLine($"=== MEM-BENCH: {pvfPath} ({new FileInfo(pvfPath).Length / 1048576.0:F1} MB) ===");
        PrintMem("0. Startup");

        var sw = Stopwatch.StartNew();
        var grp = new PvfGroup();
        bool ok = grp.OpenPvfPack(pvfPath, new NullProgress()).GetAwaiter().GetResult();
        long tOpen = sw.ElapsedMilliseconds;
        Console.WriteLine($"OpenPvfPack ok={ok}, ms={tOpen}, fileCount={grp.FileList?.Count ?? 0:N0}, pool={Cn100._poolTexts?.Count ?? -1:N0}");
        // Also check Cn100.LastEnsureError / pool / GC breakdown in MemBench
        PrintMem("1. After OpenPvfPack");
        Console.WriteLine($"    [DEBUG] pool[0]=[{Cn100._poolTexts?[0]}] safeNameId={Cn100.SafeStringTableId(grp.Strtable, "[name]")}");

        // Wait for background grp.Init()
        sw.Restart();
        int last = -1, stable = 0;
        while (sw.ElapsedMilliseconds < 45000)
        {
            int cur = (grp.ListFileTable.CodeDic?.Count ?? 0) * 10000 + (grp.ListFileTable.LstCountCode?.Count ?? 0);
            if ((grp.ListFileTable.CodeDic?.Count ?? 0) > 0 && cur == last) { if (++stable >= 5) break; }
            else { stable = 0; last = cur; }
            System.Threading.Thread.Sleep(200);
        }
        Console.WriteLine($"Background Init wait ms={sw.ElapsedMilliseconds}, codeDics={grp.ListFileTable.CodeDic?.Count ?? 0}");
        PrintMem("2. After Background Init");

        grp.PvfIsOpen = true;
        sw.Restart();
        var tg = new TreeGroup(TreeViewType.FileList);
        tg.Trees = new ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>();
        tg.CreateTreeTaskAsync(new PooledList<string>(grp.FileList.Keys), grp, tg._Trees).GetAwaiter().GetResult();
        long tTree = sw.ElapsedMilliseconds;
        int fileCount = tg.FileCount;
        Console.WriteLine($"TreeGroup built ms={tTree}, rootKeys={tg._Trees.Keys.Count}, tg.FileCount={fileCount:N0} (matches FileList={fileCount == grp.FileList.Count})");
        PrintMem("3. After TreeGroup");

        // Expand exact path from screenshot via FilePathGetTreeNode
        string target = grp.FileList.Keys.FirstOrDefault(k => k.EndsWith("imperialknight/avatar/coat/118500009.equ", StringComparison.OrdinalIgnoreCase))
                     ?? grp.FileList.Keys.FirstOrDefault(k => k.EndsWith(".equ", StringComparison.OrdinalIgnoreCase));
        if (target != null)
        {
            sw.Restart();
            var found = tg.FilePathGetTreeNode(target, tg._Trees);
            string nodeName = found?.Value?.ItemName ?? "(missing)";
            string safeName = Cn100.SafeItemNameByFile(grp, grp.FileList[target]) ?? "";
            Console.WriteLine($"Expand [{target}] ms={sw.ElapsedMilliseconds}: Tree.ItemName=[{Escape(nodeName)}] Safe=[{Escape(safeName)}]");
        }
        PrintMem("4. After Expand + ItemName");

        // SearchFileList test
        sw.Restart();
        tg.SearchPanelOptions.FilePath = true;
        tg.SearchPanelOptions.ItemName = false;
        tg.SearchPanelOptions.Comment = false;
        tg.SearchPanelOptions.ItemCode = false;
        tg._SearchResultTrees = new ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>();
        int hits = tg.SearchFileList("118500009").GetAwaiter().GetResult();
        Console.WriteLine($"SearchFileList('118500009') ms={sw.ElapsedMilliseconds}, hits={hits}");
        PrintMem("5. After SearchFileList");

        // Clear & reclaim
        // Track weak references to see what survived Clear + GC
        var wrGrp = new WeakReference(grp);
        var wrArc = new WeakReference(grp.WxF2V56eDh);
        var wrPool = new WeakReference(grp.WxF2V56eDh?.StringPool);
        var wrStrs = new WeakReference(grp.WxF2V56eDh?.StringPool?.OldStrings);
        var wrFiles = new WeakReference(grp.FileList);
        var wrTg = new WeakReference(tg);

        tg.Clear();
        tg = null;
        grp.Clear();
        grp = null;
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        PrintMem("6. After Clear + GC");
        Console.WriteLine($"    [DEBUG] after Clear: _archive==null:{Cn100._archive == null}, _poolOwner==null:{Cn100._poolOwner == null}, _poolTexts==null:{Cn100._poolTexts == null}, _locOwner==null:{Cn100._locOwner == null}, _tagIds==null:{Cn100._tagIds == null}");
        Console.WriteLine($"    [WEAK] alive: grp={wrGrp.IsAlive} arc={wrArc.IsAlive} pool={wrPool.IsAlive} strs={wrStrs.IsAlive} files={wrFiles.IsAlive} tg={wrTg.IsAlive}");
        System.Threading.Thread.Sleep(5000);
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, true, true);
        PrintMem("7. After 5s + GC");
        Console.WriteLine($"    [WEAK 5s] alive: grp={wrGrp.IsAlive} arc={wrArc.IsAlive} pool={wrPool.IsAlive} strs={wrStrs.IsAlive} files={wrFiles.IsAlive} tg={wrTg.IsAlive}");

        Console.WriteLine($"ERRORS: ItemName=[{Cn100.LastItemNameError}] GetName=[{Cn100.LastGetNameError}] Loc=[{Cn100.LastLocError}]");
        return (ok && fileCount > 0 && string.IsNullOrEmpty(Cn100.LastItemNameError) && string.IsNullOrEmpty(Cn100.LastGetNameError)) ? 0 : 3;
    }

    private static int SaveTest(string pvfPath)
    {
        if (!File.Exists(pvfPath))
        {
            Console.Error.WriteLine($"Missing PVF: {pvfPath}");
            return 2;
        }
        string outOrig = Path.Combine(Path.GetTempPath(), "pvf_memopt_save_orig.pvf");
        string outMod = Path.Combine(Path.GetTempPath(), "pvf_memopt_save_mod.pvf");
        if (File.Exists(outOrig)) File.Delete(outOrig);
        if (File.Exists(outMod)) File.Delete(outMod);

        Console.WriteLine($"=== SAVE-TEST: {pvfPath} ===");
        var grp = new PvfGroup();
        bool ok = grp.OpenPvfPack(pvfPath, new NullProgress()).GetAwaiter().GetResult();
        if (!ok) { Console.Error.WriteLine("Open failed!"); return 2; }
        int origCount = grp.FileList.Count;
        string sampleKey = grp.FileList.Keys.FirstOrDefault(k => k.EndsWith(".equ", StringComparison.OrdinalIgnoreCase)) ?? grp.FileList.Keys.First();
        var samplePf = grp.FileList[sampleKey];
        byte[] sampleOrig = (byte[])(Cn100.EnsureFileData(samplePf)?.Clone() ?? Array.Empty<byte>());
        int sampleOrigLen = samplePf.DataLen;

        // 1. SaveOriginal
        var sw = Stopwatch.StartNew();
        grp.WxF2V56eDh.SaveOriginal(outOrig, new NullProgress());
        Console.WriteLine($"SaveOriginal -> {outOrig} ({new FileInfo(outOrig).Length:N0} B) in {sw.ElapsedMilliseconds} ms");

        var grp2 = new PvfGroup();
        bool ok2 = grp2.OpenPvfPack(outOrig, new NullProgress()).GetAwaiter().GetResult();
        var pf2 = grp2.FileList[sampleKey];
        byte[] d2 = Cn100.EnsureFileData(pf2) ?? Array.Empty<byte>();
        bool match1 = ok2 && grp2.FileList.Count == origCount && pf2.DataLen == sampleOrigLen && d2.AsSpan(0, sampleOrigLen).SequenceEqual(sampleOrig.AsSpan(0, sampleOrigLen));
        Console.WriteLine($"Re-open SaveOriginal ok={ok2}, count={grp2.FileList.Count:N0}/{origCount:N0}, sampleMatch={match1}");
        grp2.Clear();

        // 2. SaveWithTemplate (add a real .lua text/raw dummy file and verify sample item name + bytes)
        string sampleNameBefore = Cn100.SafeItemNameByFile(grp, samplePf) ?? "";
        var addedPf = new PvfFile("speedopt_memtest_dummy.lua");
        byte[] dummyData = Encoding.UTF8.GetBytes("return 1\n");
        addedPf.InitPlainFile(dummyData, dummyData.Length, isUpdated: true);
        addedPf.IsNewFile = true;
        addedPf.ContainerFormat = PvfContainerFormat.NewNkpi;
        addedPf.NewPvfDataType = 4;
        grp.FileList[addedPf.FileName] = addedPf;
        grp.PvfIsOpen = true;
        sw.Restart();
        var res = grp.SavePvfPack(outMod, false, new NullProgress(), true).GetAwaiter().GetResult();
        Console.WriteLine($"SaveWithTemplate -> {outMod} ({(File.Exists(outMod) ? new FileInfo(outMod).Length : 0):N0} B) in {sw.ElapsedMilliseconds} ms, err=[{res?.Msg}]");

        var grp3 = new PvfGroup();
        bool ok3 = grp3.OpenPvfPack(outMod, new NullProgress()).GetAwaiter().GetResult();
        bool hasDummy = grp3.FileList.TryGetValue("speedopt_memtest_dummy.lua", out var dummyRead);
        byte[] dummyBytes = hasDummy ? (Cn100.EnsureFileData(dummyRead) ?? Array.Empty<byte>()) : Array.Empty<byte>();
        bool dummyMatch = hasDummy && dummyRead.DataLen == dummyData.Length && dummyBytes.AsSpan(0, dummyData.Length).SequenceEqual(dummyData);
        var pf3 = grp3.FileList[sampleKey];
        string sampleNameAfter = Cn100.SafeItemNameByFile(grp3, pf3) ?? "";
        byte[] d3 = Cn100.EnsureFileData(pf3) ?? Array.Empty<byte>();
        bool sampleNameMatch = sampleNameBefore == sampleNameAfter && !string.IsNullOrEmpty(sampleNameAfter);
        bool sampleLenMatch = pf3.DataLen == sampleOrigLen;
        Console.WriteLine($"Re-open SaveWithTemplate ok={ok3}, count={grp3.FileList.Count:N0}/{origCount + 1:N0}, dummyMatch={dummyMatch}, sampleName=[{sampleNameBefore}]->[{sampleNameAfter}] (match={sampleNameMatch}), sampleLenMatch={sampleLenMatch}");
        if (!dummyMatch)
            Console.WriteLine($"  DEBUG dummy: has={hasDummy}, idx={dummyRead?.NewPvfOriginalIndex}, dt={dummyRead?.NewPvfDataType}, dl={dummyRead?.DataLen}/{dummyData.Length}, buf={dummyBytes.Length}, err=[{Cn100.LastEnsureError}]");
        grp3.Clear();
        grp.Clear();

        try { File.Delete(outOrig); } catch { }
        try { File.Delete(outMod); } catch { }
        return (match1 && ok3 && dummyMatch && sampleNameMatch && sampleLenMatch) ? 0 : 4;
    }

    private static int VerifyNames(string pvfPath)
    {
        if (!File.Exists(pvfPath))
        {
            Console.Error.WriteLine($"Missing PVF: {pvfPath}");
            return 2;
        }

        Console.WriteLine($"=== VERIFY-NAMES: {pvfPath} ===");
        Console.WriteLine($"RuntimeDir: {_runtimeDir}");
        var grp = new PvfGroup();
        var sw = Stopwatch.StartNew();
        bool ok = grp.OpenPvfPack(pvfPath, new NullProgress()).GetAwaiter().GetResult();
        sw.Stop();
        Console.WriteLine($"OpenPvfPack ok={ok}, ms={sw.ElapsedMilliseconds}, fileCount={grp.FileList?.Count ?? 0:N0}");
        Console.WriteLine($"Cn100.Session={Cn100.Session}, _poolTexts!=null: {Cn100._poolTexts != null}, _poolTexts.Count={Cn100._poolTexts?.Count ?? -1}");

        sw.Restart();
        int lastCodes = -1;
        int stableTicks = 0;
        while (sw.ElapsedMilliseconds < 45000)
        {
            int curCodes = grp.ListFileTable.CodeDic?.Count ?? 0;
            int curLst = grp.ListFileTable.LstCountCode?.Count ?? 0;
            int combined = curCodes * 10000 + curLst;
            if (curCodes > 0 && combined == lastCodes)
            {
                stableTicks++;
                if (stableTicks >= 5) break;
            }
            else
            {
                stableTicks = 0;
                lastCodes = combined;
            }
            System.Threading.Thread.Sleep(200);
        }
        Console.WriteLine($"Background grp.Init() wait ms={sw.ElapsedMilliseconds}, codeDics={grp.ListFileTable.CodeDic?.Count ?? 0}, lstCounts={grp.ListFileTable.LstCountCode?.Count ?? 0}");

        sw.Restart();
        grp.PvfIsOpen = true;
        var tg = new TreeGroup(TreeViewType.FileList);
        tg.Trees = new ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>();
        tg.CreateTreeTaskAsync(new PooledList<string>(grp.FileList.Keys), grp, tg._Trees).GetAwaiter().GetResult();
        Console.WriteLine($"TreeGroup built ms={sw.ElapsedMilliseconds}, rootKeys={tg._Trees.Keys.Count}");

        int nameTagId = Cn100.SafeStringTableId(grp.Strtable, "[name]");
        Console.WriteLine($"SafeStringTableId('[name]') = {nameTagId}");

        // Find Name_Type enum dynamically (or fall back to string tags)
        Type nameTypeEnum = AppDomain.CurrentDomain.GetAssemblies()
            .SelectMany(a => { try { return a.GetTypes(); } catch { return Array.Empty<Type>(); } })
            .FirstOrDefault(t => t.IsEnum && (t.Name == "Name_Type" || t.Name == "NameType"));
        Console.WriteLine($"NameTypeEnum = {nameTypeEnum?.FullName ?? "(not found)"}");

        string[] tagNames = { "name2", "basic_explain", "Detail_Explain", "explain", "flavor_text" };
        var tagArgs = new (string Label, object Arg)[tagNames.Length];
        for (int i = 0; i < tagNames.Length; i++)
        {
            object arg = null;
            if (nameTypeEnum != null)
            {
                try { arg = Enum.Parse(nameTypeEnum, tagNames[i], ignoreCase: true); } catch { }
            }
            tagArgs[i] = (tagNames[i], arg ?? tagNames[i]);
        }

        // Collect target files: exact screenshot file first, then diverse .equ/.stk/.skl/.mob/.npc
        var targets = new List<string>();
        string exactHit = grp.FileList.Keys.FirstOrDefault(k => k.EndsWith("imperialknight/avatar/coat/118500009.equ", StringComparison.OrdinalIgnoreCase))
                       ?? grp.FileList.Keys.FirstOrDefault(k => k.EndsWith("118500009.equ", StringComparison.OrdinalIgnoreCase));
        if (exactHit != null) targets.Add(exactHit);

        string[] exts = { ".equ", ".stk", ".skl", ".mob", ".npc" };
        foreach (var ext in exts)
        {
            int picked = 0;
            foreach (var kv in grp.FileList)
            {
                if (!kv.Key.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) continue;
                if (targets.Contains(kv.Key)) continue;
                var pf = kv.Value;
                byte[] d = Cn100.EnsureFileData(pf);
                if (d == null || d.Length < 8) continue;
                targets.Add(kv.Key);
                picked++;
                if (picked >= 2) break;
            }
        }

        foreach (var key in targets)
        {
            var pf = grp.FileList[key];
            string itemName = Cn100.SafeItemNameByFile(grp, pf) ?? "";
            var node = FindTreeNode(tg._Trees, key, out string missReason);
            string treeItemName = node != null ? node.ItemName : $"(node-missing:{missReason})";

            Console.WriteLine($"FILE: {key}");
            Console.WriteLine($"  SafeItemNameByFile = [{Escape(itemName)}]");
            Console.WriteLine($"  Tree.ItemName      = [{Escape(treeItemName)}]");
            foreach (var (label, arg) in tagArgs)
            {
                string val = null;
                bool found = Cn100.SafeGetName(pf, grp, arg, ref val);
                if (found && !string.IsNullOrEmpty(val))
                    Console.WriteLine($"  SafeGetName({label}) = [{Escape(val)}]");
            }
        }

        Console.WriteLine($"ERRORS: LastItemNameError=[{Cn100.LastItemNameError}] LastGetNameError=[{Cn100.LastGetNameError}] LastLocError=[{Cn100.LastLocError}]");
        bool pass = Cn100._poolTexts != null && string.IsNullOrEmpty(Cn100.LastItemNameError) && string.IsNullOrEmpty(Cn100.LastGetNameError);
        grp.Clear();
        return pass ? 0 : 3;
    }

    private static PvfTreeFileBase FindTreeNode(ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> root, string fullPath, out string missReason)
    {
        missReason = "";
        if (root == null || string.IsNullOrEmpty(fullPath)) { missReason = "null-root"; return null; }
        string[] parts = fullPath.Split('/');
        var cur = root;
        PvfTreeFileBase node = null;
        for (int i = 0; i < parts.Length; i++)
        {
            var dict = cur?.jMlH4TBjN5;
            if (dict == null) { missReason = $"null-dict@{i}({parts[i]})"; return null; }
            if (!dict.TryGetValue(parts[i], out node))
            {
                var sample = string.Join(",", dict.Keys.Take(5));
                missReason = $"notfound@{i}({parts[i]}) cnt={dict.Count} sample=[{sample}]";
                return null;
            }
            if (i < parts.Length - 1)
                cur = node.Children;
        }
        return node;
    }

    private static string Escape(string s)
        => s == null ? "(null)" : s.Replace("\r", "\\r").Replace("\n", "\\n");

    private static void DecodeConstants()
    {
        var mod = typeof(PvfGroup).Assembly.ManifestModule;
        var dec = mod.GetType("wxkTGCeUrJrCQfEQ96.KnxdpUysk2rHjB63WF")
            .GetMethod("llvMSInNg", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        var holder = mod.GetType("<Module>{82195035-2c80-4141-acd6-ee1e0970028d}");
        var field = holder.GetField("m_e5ebfda1d2574e0fa23eccdb674b6553", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!;
        object inst = field.GetValue(null)!;
        var ft = inst.GetType();
        int F(string name) => (int)ft.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(inst)!;
        string S(int id) => (string)dec.Invoke(null, new object[] { id })!;
        void Show(string label, int id) => Console.WriteLine($"{label} => [{S(id)}]");

        Console.WriteLine("=== PvfGroup.OpenPvfPack ===");
        Show("line 298 skip folder", 0x7A672EAB ^ F("m_80d6ff2024f74a4da402e41dd1c20e30"));
        Show("line 312 dup suffix", 0x61F7985A ^ F("m_321c961d55934f9880129bafd21afddb"));
        Show("line 345 stringtable1", 0x43854336 ^ F("m_6193e7a753b94bef8e8723349e628e30"));
        Show("line 348 stringtable2", 0x1B19B6CB ^ F("m_03d80e4c70154a8bb2cc3ef1419db73c"));
        Show("line 356 st missing err", -68042843 ^ -1459977055 ^ F("m_67a9abc9719c44cfb70ba7989ee181a5"));
        Show("line 365 strlst err", 0x314568F5 ^ F("m_73fa6585a7db4fac97f9c6140077f87a"));
        Show("line 381 open err", 0x112A5839 ^ F("m_9e01a85601144b69926c7a9281f7c40f"));

        Console.WriteLine("=== PvfGroup.y7yM1yqr4 ===");
        Show("line 1679 blank name", 0x4302219A ^ F("m_331a5805ffff4479ac2845dfc2eaaa33"));
        Show("line 1698 dup suffix", 0x618EBA79 ^ F("m_d4af642a693d4ac59d126c1c4b7705c4"));
        Show("catch err", -1579142604 ^ -219474774 ^ F("m_67a9abc9719c44cfb70ba7989ee181a5"));

        Console.WriteLine("=== NewNkpiArchive ===");
        Show("IsNewNkpi key", 0xB55227 ^ F("m_a368febad8e24e5fbc24fa799c1914c4"));
        Show("Open too small", 0x5CC9B41C ^ F("m_6dfdff5089ec4bf593543079e85aa06a"));
        Show("Open header key", 0x2D012FB7 ^ F("m_f2158c0844af421a80ba1a9b69a65e3a"));
        Show("Open bad sig", 0x5DC60D84 ^ F("m_68180464d38a4509a947a52d7df9537c"));
        Show("Open bad len", -2110743806 ^ -922444676 ^ F("m_af7b4c5cee804ae5bd6eeb4abef4c160"));
        Show("xuVdysTAY9 hash key", 0x5DC60DC8 ^ F("m_68180464d38a4509a947a52d7df9537c"));
        Show("uridosD7Yl group key", 0x43A0E078 ^ F("m_8d2b100ec7574faf943036c3d645f8fc"));
        Show("chunk body key", 22144);
        Show("Normalize prefix1", 0x30F569F8 ^ F("m_8074f4ac5747481881d2aee6471c93c4"));
        Show("Normalize prefix2", 0x38325325 ^ F("m_32006befa1734816912369ccd47ee1e2"));
        Show("Normalize prefix3", 0x7F85A501 ^ F("m_b99c5d11ae4646e5babe7bd91b832997"));
        Show("CombinePath sep", 0x4C91822B ^ F("m_2512e20b0e52406d93502da5a77ac2a8"));

        Console.WriteLine("=== NewNkpiStringPool ===");
        Show("pool ansi key", 0x38320D9B ^ F("m_32006befa1734816912369ccd47ee1e2"));
        Show("pool uni key", 0x5864698E ^ F("m_7b1a485ef8044af9b3dd06ae809c2416"));

        Console.WriteLine("=== ServiceItemCodeTable ===");
        Show("line 25 ext", 0x26E6821C ^ F("m_fd818f0d383b4b12a5f74fcbe4add280"));
        Show("line 31 lst1", 0x510523D4 ^ F("m_bb0fcf56b66f4255b40e81e26a270ca4"));
        Show("line 33 lst1b", 0x314556A5 ^ F("m_73fa6585a7db4fac97f9c6140077f87a"));
        Show("line 35 lst2", 0x281DD794 ^ F("m_3aab98fd9a60404d9b58fd0cd18d4904"));
        Show("line 37 lst2b", 0x736A6F18 ^ F("m_1374ec1f03a14999b91ffda39f88085b"));
        Show("line 39 lst3", 0x39FFD218 ^ F("m_27733a85db7a45ef84fafa5568632341"));
        Show("line 41 lst3b", 0x5CC9C9D6 ^ F("m_6dfdff5089ec4bf593543079e85aa06a"));
        Show("line 70 skill", 0x736A6884 ^ F("m_1374ec1f03a14999b91ffda39f88085b"));
        Show("line 74 skill fallback", 0x7EF670C2 ^ F("m_a3c40703a1d64d5b96b26369f05087a3"));
        Show("line 77 special lst", 0xB52C11 ^ F("m_a368febad8e24e5fbc24fa799c1914c4"));
        Show("line 79 special key", 0x61F7BD0C ^ F("m_321c961d55934f9880129bafd21afddb"));
        Show("line 159 skill lst", 0x1B199555 ^ F("m_03d80e4c70154a8bb2cc3ef1419db73c"));
        Show("line 172 skill dir", 0x77206A57 ^ F("m_731dc220bcb0404baa8005534d232d4b"));
        Show("line 202 skill hdr", 0x4C91A635 ^ F("m_2512e20b0e52406d93502da5a77ac2a8"));
    }

    private static void RunCryptoUnitChecks()
    {
        var rng = new Random(12345);
        byte[] buf = new byte[4096];
        rng.NextBytes(buf);
        uint crc = PvfAlgorithmHelper.CreateBuffKey(buf, buf.Length, 0x12345678u);
        byte[] enc = PvfAlgorithmHelper.EncryptionPvf(buf, buf.Length, crc);
        byte[] dec = PvfAlgorithmHelper.DecryptionPvf(enc, buf.Length, crc);
        bool ok = DataHelper.BytesEquals(buf, dec);
        uint nameHash = DataHelper.GetFileNameHashCode(Encoding.ASCII.GetBytes("equipment/weapon/ssword/10000.equ"));
        Console.WriteLine($"CryptoCheck: ok={ok}, crc=0x{crc:x8}, nameHash=0x{nameHash:x8}");
        if (!ok) throw new Exception("Crypto round-trip FAILED!");
    }

    private static void BenchNewNkpi(string path)
    {
        Console.WriteLine($"\n=== BENCH NewNkpi: {Path.GetFileName(Path.GetDirectoryName(path))}/{Path.GetFileName(path)} ({new FileInfo(path).Length / 1048576.0:F1} MB) ===");
        long alloc0 = GC.GetAllocatedBytesForCurrentThread();
        var swTotal = Stopwatch.StartNew();

        var sw = Stopwatch.StartNew();
        bool isNkpi = NewNkpiArchive.IsNewNkpi(path);
        long tDetect = sw.ElapsedMilliseconds;
        Console.WriteLine($"  IsNewNkpi={isNkpi} (session={Cn100.Session}): {tDetect} ms");
        if (!isNkpi) return;

        sw.Restart();
        byte[] inner = Cn100.ReadInnerOrPlain(path);
        long tUnwrap = sw.ElapsedMilliseconds;
        Console.WriteLine($"  ReadInnerOrPlain ({inner.Length:N0} B, wrapped={Cn100.SessionOpenedWrapped}): {tUnwrap} ms");

        sw.Restart();
        var arc = NewNkpiArchive.Open(path);
        long tOpen = sw.ElapsedMilliseconds;
        Console.WriteLine($"  NewNkpiArchive.Open (files={arc.Entries.Count:N0}, groups={arc.SVlX2lOZRR.Count:N0}, pool={arc.StringPool.OldStrings.Count:N0}): {tOpen} ms");

        sw.Restart();
        var grp = new PvfGroup();
        grp.ContainerFormat = PvfContainerFormat.NewNkpi;
        grp.WxF2V56eDh = arc;
        grp.Guid = arc.Header.Guid;
        arc.StringPool.InitStringtable(grp.Strtable);
        long tStrTable = sw.ElapsedMilliseconds;
        Console.WriteLine($"  InitStringtable ({grp.Strtable.pca6MhGPci.Count:N0} strings): {tStrTable} ms");

        // Build FileList via exact PvfGroup.y7yM1yqr4
        sw.Restart();
        var grpFull = new PvfGroup();
        bool opened = grpFull.y7yM1yqr4(path, null).GetAwaiter().GetResult();
        long tFullY7 = sw.ElapsedMilliseconds;
        Console.WriteLine($"  PvfGroup.y7yM1yqr4 (total open incl FileList, ok={opened}, count={grpFull.FileList?.Count ?? 0:N0}): {tFullY7} ms");

        // Wait a tiny bit? No, measure ServiceItemCodeTable.Init directly on a fresh copy? Wait - y7yM1yqr4 already spawns background tasks!
        // Let's sample 20 random files (raw + EnsureFileData) and compute checksum digest
        var sampleEntries = arc.Entries.Where(e => e.DataSize > 0).Where((_, i) => i % Math.Max(1, arc.Entries.Count / 20) == 0).Take(20).ToList();
        sw.Restart();
        ulong digest = 14695981039346656037UL;
        int nonEmpty = 0;
        foreach (var e in sampleEntries)
        {
            string k = NewNkpiArchive.CombinePath(e.Path, e.Name);
            if (grpFull.FileList.TryGetValue(k, out var pf))
            {
                byte[] d = Cn100.EnsureFileData(pf);
                if (d != null && d.Length > 0) nonEmpty++;
                if (d != null)
                {
                    int dl = pf.DataLen > 0 ? Math.Min(pf.DataLen, d.Length) : d.Length;
                    foreach (byte b in d.AsSpan(0, dl)) { digest ^= b; digest *= 1099511628211UL; }
                }
            }
        }
        long tSample = sw.ElapsedMilliseconds;
        Console.WriteLine($"  Sample 20 EnsureFileData (nonEmpty={nonEmpty}, digest=0x{digest:x16}): {tSample} ms");

        // Tree build
        sw.Restart();
        grp.PvfIsOpen = true;
        var tg = new TreeGroup(TreeViewType.FileList);
        tg.Trees = new ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>();
        var list = new PooledList<string>(grpFull.FileList.Keys);
        tg.CreateTreeTaskAsync(list, grpFull, tg._Trees).GetAwaiter().GetResult();
        long tTree = sw.ElapsedMilliseconds;
        int treeNodes = CountTreeNodes(tg._Trees);
        Console.WriteLine($"  TreeGroup.CreateTreeTaskAsync (nodes={treeNodes:N0}, root={tg._Trees.Keys.Count}): {tTree} ms");

        // ServiceItemCodeTable.Init
        sw.Restart();
        grpFull.Init();
        long tItemCodes = sw.ElapsedMilliseconds;
        int codeTotal = grpFull.ListFileTable.CodeDic.Values.Sum(d => d.Count);
        Console.WriteLine($"  ServiceItemCodeTable.Init (dics={grpFull.ListFileTable.CodeDic.Count}, codes={codeTotal:N0}): {tItemCodes} ms");

        long alloc1 = GC.GetAllocatedBytesForCurrentThread();
        swTotal.Stop();
        Console.WriteLine($"  TOTAL (incl duplicate Open in y7yM1yqr4): {swTotal.ElapsedMilliseconds} ms | ThreadAlloc={(alloc1 - alloc0) / 1048576.0:F1} MB");
        grpFull.Clear();
    }

    private static int CountTreeNodes(ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> dict)
    {
        if (dict == null) return 0;
        int c = 0;
        foreach (var kv in dict)
        {
            c++;
            if (!kv.Value.IsFile)
                c += CountTreeNodes(kv.Value.Children);
        }
        return c;
    }

    private static void GenerateSyntheticLegacyPvf(string path, int fileCount)
    {
        var rng = new Random(42);
        byte[] guid = Encoding.ASCII.GetBytes("00000000-0000-0000-0000-000000000000");

        // Build stringtable.bin (20,000 strings)
        int strCount = 20000;
        using var stMs = new MemoryStream();
        stMs.Write(BitConverter.GetBytes(strCount));
        var strPayloads = new byte[strCount][];
        int off = strCount * 4 + 4;
        for (int i = 0; i < strCount; i++)
        {
            string s = i == 0 ? "[name]" : (i == 1 ? "[rarity]" : $"string_entry_{i}_sample_text");
            strPayloads[i] = Encoding.UTF8.GetBytes(s);
            stMs.Write(BitConverter.GetBytes(off));
            off += strPayloads[i].Length;
        }
        stMs.Write(BitConverter.GetBytes(off));
        foreach (var p in strPayloads) stMs.Write(p);
        byte[] stBytes = stMs.ToArray();

        // Prepare files
        var files = new List<(string Name, byte[] NameBytes, uint NameHash, byte[] Data, uint Crc, int BlockLen)>(fileCount + 1);
        byte[] stName = Encoding.GetEncoding(949).GetBytes("stringtable.bin");
        uint stHash = DataHelper.GetFileNameHashCode(stName);
        int stBlock = (stBytes.Length + 3) & -4;
        byte[] stPad = new byte[stBlock];
        Buffer.BlockCopy(stBytes, 0, stPad, 0, stBytes.Length);
        files.Add(("stringtable.bin", stName, stHash, stPad, PvfAlgorithmHelper.CreateBuffKey(stPad, stBlock, stHash), stBlock));

        for (int i = 0; i < fileCount; i++)
        {
            string name = $"equipment/cat{i % 20}/sub{i % 50}/item_{i}.equ";
            byte[] nb = Encoding.ASCII.GetBytes(name);
            uint nh = DataHelper.GetFileNameHashCode(nb);
            int dlen = 128 + (i % 512) * 2;
            int blen = (dlen + 3) & -4;
            byte[] data = new byte[blen];
            data[0] = 0xB0; data[1] = 0xD0;
            for (int j = 2; j + 5 <= dlen; j += 5)
            {
                data[j] = 2;
                BitConverter.TryWriteBytes(data.AsSpan(j + 1, 4), i + j);
            }
            uint crc = PvfAlgorithmHelper.CreateBuffKey(data, blen, nh);
            files.Add((name, nb, nh, data, crc, blen));
        }

        // Build tree
        int treeLen = (files.Sum(f => f.NameBytes.Length + 20) + 3) & -4;
        byte[] tree = new byte[treeLen];
        int tp = 0;
        int dataOff = 0;
        foreach (var f in files)
        {
            BitConverter.TryWriteBytes(tree.AsSpan(tp, 4), f.NameHash); tp += 4;
            BitConverter.TryWriteBytes(tree.AsSpan(tp, 4), f.NameBytes.Length); tp += 4;
            Buffer.BlockCopy(f.NameBytes, 0, tree, tp, f.NameBytes.Length); tp += f.NameBytes.Length;
            BitConverter.TryWriteBytes(tree.AsSpan(tp, 4), f.Data.Length); tp += 4;
            BitConverter.TryWriteBytes(tree.AsSpan(tp, 4), f.Crc); tp += 4;
            BitConverter.TryWriteBytes(tree.AsSpan(tp, 4), dataOff); tp += 4;
            dataOff += f.BlockLen;
        }
        uint treeCrc = PvfAlgorithmHelper.CreateBuffKey(tree, treeLen, (uint)files.Count);
        byte[] treeEnc = PvfAlgorithmHelper.EncryptionPvf(tree, treeLen, treeCrc);

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 1024);
        fs.Write(BitConverter.GetBytes(guid.Length));
        fs.Write(guid);
        fs.Write(BitConverter.GetBytes(1)); // FileVersion
        fs.Write(BitConverter.GetBytes(treeLen));
        fs.Write(BitConverter.GetBytes(treeCrc));
        fs.Write(BitConverter.GetBytes(files.Count));
        fs.Write(treeEnc);
        foreach (var f in files)
        {
            byte[] enc = PvfAlgorithmHelper.EncryptionPvf(f.Data, f.BlockLen, f.Crc);
            fs.Write(enc);
        }
        byte[] tail = Encoding.ASCII.GetBytes("\0This pvf Pack was created by pvfUtility.");
        fs.Write(tail);
    }

    private static void BenchLegacy(string path)
    {
        Console.WriteLine($"\n=== BENCH Legacy: {Path.GetFileName(path)} ({new FileInfo(path).Length / 1048576.0:F1} MB) ===");
        var grp = new PvfGroup();
        var sw = Stopwatch.StartNew();
        bool ok = grp.OpenPvfPack(path, new NullProgress()).GetAwaiter().GetResult();
        long tOpen = sw.ElapsedMilliseconds;
        Console.WriteLine($"  OpenPvfPack (ok={ok}, files={grp.FileList?.Count ?? 0:N0}): {tOpen} ms");

        // Wait briefly? No, call Loadstringtable explicitly to measure accurately
        var stFile = grp.GetFile("stringtable.bin");
        var st = new Stringtable();
        sw.Restart();
        st.Loadstringtable(stFile.Data, EncodingType.UTF8, grp);
        long tSt = sw.ElapsedMilliseconds;
        Console.WriteLine($"  Stringtable.Loadstringtable ({st.pca6MhGPci.Count:N0} strings): {tSt} ms");

        sw.Restart();
        byte[] rebuilt = st.CreateStringTable(false);
        long tStSave = sw.ElapsedMilliseconds;
        Console.WriteLine($"  Stringtable.CreateStringTable ({rebuilt.Length:N0} B): {tStSave} ms");

        sw.Restart();
        grp.PvfIsOpen = true;
        var tg = new TreeGroup(TreeViewType.FileList);
        tg.Trees = new ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>();
        tg.CreateTreeTaskAsync(new PooledList<string>(grp.FileList.Keys), grp, tg._Trees).GetAwaiter().GetResult();
        long tTree = sw.ElapsedMilliseconds;
        Console.WriteLine($"  TreeGroup.CreateTreeTaskAsync (nodes={CountTreeNodes(tg._Trees):N0}): {tTree} ms");
        grp.Clear();
    }

    private static int VerifyShops(string pvfPath)
    {
        Console.WriteLine($"\n=== VERIFY-SHOPS: {pvfPath} ===");
        var grp = new PvfGroup();
        var sw = Stopwatch.StartNew();
        bool ok = grp.OpenPvfPack(pvfPath, new NullProgress()).GetAwaiter().GetResult();
        Console.WriteLine($"  Opened ({grp.ContainerFormat}, ok={ok}, files={grp.FileList?.Count ?? 0:N0}) in {sw.ElapsedMilliseconds} ms");
        if (!ok) return 2;

        // Ensure PvfUtility.SpeedOpt is loaded
        var shopAsm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "PvfUtility.SpeedOpt")
                      ?? AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(_runtimeDir, "PvfUtility.SpeedOpt.dll"));
        var bridgeType = shopAsm.GetType("PvfUtility.SpeedOpt.Shop100Bridge", throwOnError: true)!;
        var docType = shopAsm.GetType("PvfUtility.SpeedOpt.Shop100Document", throwOnError: true)!;
        var bootstrapType = typeof(PvfGroup).Assembly.GetType("PvfCode.Compatibility.Shop115Bootstrap", throwOnError: true)!;
        var mBootstrapCall = bootstrapType.GetMethod("Call", BindingFlags.Public | BindingFlags.Static)!;

        var mReadBytes = bridgeType.GetMethod("ReadFileBytes")!;
        var mDetect = bridgeType.GetMethod("DetectFormat")!;
        var mParseDoc = bridgeType.GetMethod("ParseDocument")!;
        var mEnsureCodes = bridgeType.GetMethod("EnsureShopCodesReady")!;
        var mResolveItemName = bridgeType.GetMethod("ResolveItemName")!;
        var mResolveNpc = bridgeType.GetMethod("ResolveNpcInfo")!;
        var mTagId = bridgeType.GetMethod("TagId")!;

        var swCodes = Stopwatch.StartNew();
        mEnsureCodes.Invoke(null, new object[] { grp });
        Console.WriteLine($"  EnsureShopCodesReady took {swCodes.ElapsedMilliseconds} ms (filled={Cn100.LastShopCodesFilled:N0})");

        var shopPaths = grp.FileList.Keys
            .Where(k => k.StartsWith("itemshop/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".shp", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        Console.WriteLine($"  Total .shp files: {shopPaths.Length}");

        var formatCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        int invalidCount = 0;
        int mismatchCount = 0;
        int warningFiles = 0;
        var badSamples = new List<string>();
        var warningSamples = new List<string>();

        int sampledItems = 0;
        int resolvedNames = 0;
        var sampleShopNames = new List<string>();

        foreach (string sp in shopPaths)
        {
            var pf = grp.FileList[sp];
            byte[] data = (byte[])mReadBytes.Invoke(null, new object[] { pf })!;
            string fmt = mDetect.Invoke(null, new object[] { data, grp })!.ToString()!;
            formatCounts[fmt] = formatCounts.GetValueOrDefault(fmt) + 1;

            if (fmt == "Legacy")
                continue;

            object doc = mParseDoc.Invoke(null, new object[] { data, grp })!;
            bool isValid = (bool)docType.GetProperty("IsValid")!.GetValue(doc)!;
            var warnings = ((System.Collections.IList)docType.GetProperty("Warnings")!.GetValue(doc)!);
            if (warnings.Count > 0)
            {
                warningFiles++;
                if (warningSamples.Count < 5)
                    warningSamples.Add($"{sp}: {warnings[0]}");
            }

            if (!isValid)
            {
                invalidCount++;
                if (badSamples.Count < 10)
                {
                    var errs = (System.Collections.IEnumerable)docType.GetProperty("Errors")!.GetValue(doc)!;
                    badSamples.Add($"{sp} [{fmt}]: {string.Join("; ", errs.Cast<object>().Take(2))}");
                }
                continue;
            }

            byte[] roundTrip = (byte[])docType.GetMethod("ToBytes")!.Invoke(doc, null)!;
            if (!data.AsSpan().SequenceEqual(roundTrip))
            {
                mismatchCount++;
                if (badSamples.Count < 10)
                    badSamples.Add($"{sp} [{fmt}]: byte mismatch (orig={data.Length}, rt={roundTrip.Length})");
            }

            if (sampledItems < 20 && (fmt == "Modern115" || fmt == "V100ItemList"))
            {
                var items = (System.Collections.IList)docType.GetProperty("Items")!.GetValue(doc)!;
                if (items.Count > 0)
                {
                    var firstItem = items[0]!;
                    int? code = (int?)firstItem.GetType().GetProperty("ItemCode")!.GetValue(firstItem);
                    if (code.HasValue && code.Value >= 0)
                    {
                        string nm = (string)mResolveItemName.Invoke(null, new object[] { grp, code.Value })!;
                        sampledItems++;
                        if (!string.IsNullOrWhiteSpace(nm) && nm != "未找到物品定义" && nm != "物品名称暂不可用")
                            resolvedNames++;
                        if (sampleShopNames.Count < 5)
                        {
                            var npcTuple = mResolveNpc.Invoke(null, new object[] { grp, pf })!;
                            int npcId = (int)npcTuple.GetType().GetField("Item1")!.GetValue(npcTuple)!;
                            string npcName = (string)npcTuple.GetType().GetField("Item2")!.GetValue(npcTuple)!;
                            sampleShopNames.Add($"{sp} [{fmt}] npc=({npcId}:{npcName}) item0=({code}:{nm})");
                        }
                    }
                }
            }
        }

        Console.WriteLine("  Format breakdown: " + string.Join(", ", formatCounts.Select(kv => $"{kv.Key}={kv.Value}")));
        Console.WriteLine($"  Invalid={invalidCount}, ByteMismatch={mismatchCount}, WarningFiles={warningFiles}");
        Console.WriteLine($"  Sampled item names resolved: {resolvedNames}/{sampledItems}");
        foreach (var s in sampleShopNames) Console.WriteLine("    SAMPLE: " + s);
        foreach (var w in warningSamples) Console.WriteLine("    WARN: " + w);
        foreach (var b in badSamples) Console.WriteLine("    FAIL: " + b);

        // Edit round-trip & PreviewSnapshot tests on known shops
        Func<string, int> tagIdFn = t => (int)mTagId.Invoke(null, new object[] { grp, t })!;
        string[] testShops =
        {
            "itemshop/100001774_enchant_book.shp",
            "itemshop/100000332_siroco_aganzo.shp",
            "itemshop/100000712_hugh_fitzrary.shp",
            "itemshop/100000607_odruz.shp"
        };
        int editFailures = 0;
        foreach (string tsp in testShops)
        {
            if (!grp.FileList.TryGetValue(tsp, out var tpf))
                continue;
            byte[] orig = (byte[])mReadBytes.Invoke(null, new object[] { tpf })!;
            string fmt = mDetect.Invoke(null, new object[] { orig, grp })!.ToString()!;
            Console.WriteLine($"  [TEST] {tsp} ({fmt}, {orig.Length} B)");

            // PreviewSnapshot + PreviewNames via hooked Shop115Bootstrap.Call
            object snapObj = mBootstrapCall.Invoke(null, new object[] { "PreviewSnapshot", new object[] { tpf, grp } });
            if (snapObj is not PvfFile snap)
            {
                Console.WriteLine($"    FAIL PreviewSnapshot returned null for {tsp}");
                editFailures++;
            }
            else
            {
                var names = mBootstrapCall.Invoke(null, new object[] { "PreviewNames", new object[] { snap } }) as List<string>;
                int sellId = Cn100.ShopSellItemId(grp.Strtable, "[sell item]");
                bool hasSection = snap.FindSectionIndex(sellId, out _);
                Console.WriteLine($"    PreviewSnapshot OK: hasSection={hasSection}, tabs={names?.Count ?? 0} ({string.Join(" | ", (names ?? new List<string>()).Take(3))})");
                if (!hasSection || names == null || names.Count == 0)
                    editFailures++;
            }

            // Edit round-trip test
            object doc = mParseDoc.Invoke(null, new object[] { orig, grp })!;
            var lists = (System.Collections.IList)docType.GetProperty("Lists")!.GetValue(doc)!;
            var items = (System.Collections.IList)docType.GetProperty("Items")!.GetValue(doc)!;
            if (lists.Count == 0) continue;

            int origItemCount = items.Count;
            int origListCount = lists.Count;

            // Find unused slot for Modern115
            var used = new HashSet<int>();
            foreach (var it in items)
            {
                var sv = (int?)it.GetType().GetProperty("Slot")!.GetValue(it);
                if (sv.HasValue) used.Add(sv.Value);
            }
            int newSlot = 0; while (used.Contains(newSlot)) newSlot++;
            int cloneSlot = newSlot + 1; while (used.Contains(cloneSlot)) cloneSlot++;

            var added = docType.GetMethod("AddItem")!.Invoke(doc, new object[] { 0, newSlot, 999999, tagIdFn })!;
            var cloned = docType.GetMethod("CloneItem")!.Invoke(doc, new object[] { added, cloneSlot })!;
            var codeTok = cloned.GetType().GetProperty("CodeToken")!.GetValue(cloned)!;
            docType.GetMethod("SetInteger")!.Invoke(doc, new object[] { codeTok, 888888 });

            if (fmt == "Modern115")
            {
                docType.GetMethod("AddIntegerField")!.Invoke(doc, new object[] { cloned, "[price]", new[] { 12345 }, tagIdFn });
                docType.GetMethod("RemoveOptionalField")!.Invoke(doc, new object[] { cloned, "[price]" });
            }

            docType.GetMethod("DeleteItem")!.Invoke(doc, new object[] { cloned });
            docType.GetMethod("DeleteItem")!.Invoke(doc, new object[] { added });

            // New arrangement primitives round-trip verification: InsertItemAt, MoveItem, MoveItemToList, SetOrAddIntegerField
            var ins0 = docType.GetMethod("InsertItemAt")!.Invoke(doc, new object[] { 0, 0, newSlot, 777777, tagIdFn })!;
            var movedEnd = docType.GetMethod("MoveItem")!.Invoke(doc, new object[] { ins0, origItemCount })!; // clamped to end of list 0
            if (fmt == "Modern115")
            {
                movedEnd = docType.GetMethod("SetOrAddIntegerField")!.Invoke(doc, new object[] { movedEnd, "[price]", new[] { 1000 }, tagIdFn })!;
                movedEnd = docType.GetMethod("SetOrAddIntegerField")!.Invoke(doc, new object[] { movedEnd, "[price]", new[] { 2500 }, tagIdFn })!;
                movedEnd = docType.GetMethod("SetOrAddIntegerField")!.Invoke(doc, new object[] { movedEnd, "[need material]", new[] { 1001, 2, 1002, 5 }, tagIdFn })!;
                movedEnd = docType.GetMethod("SetOrAddIntegerField")!.Invoke(doc, new object[] { movedEnd, "[need material]", new[] { 1001, 3 }, tagIdFn })!;
                movedEnd = docType.GetMethod("SetOrAddIntegerField")!.Invoke(doc, new object[] { movedEnd, "[need material]", Array.Empty<int>(), tagIdFn })!;
                movedEnd = docType.GetMethod("SetOrAddIntegerField")!.Invoke(doc, new object[] { movedEnd, "[price]", Array.Empty<int>(), tagIdFn })!;
            }
            if (origListCount > 1)
            {
                var movedOther = docType.GetMethod("MoveItemToList")!.Invoke(doc, new object[] { movedEnd, 1, 0 })!;
                movedEnd = docType.GetMethod("MoveItemToList")!.Invoke(doc, new object[] { movedOther, 0, 0 })!;
            }
            docType.GetMethod("DeleteItem")!.Invoke(doc, new object[] { movedEnd });

            // Reorder existing item forward and back if list 0 has >= 2 items
            var curList0 = ((System.Collections.IList)docType.GetProperty("Lists")!.GetValue(doc)!)[0]!;
            var curList0Items = (System.Collections.IList)curList0.GetType().GetProperty("Items")!.GetValue(curList0)!;
            if (curList0Items.Count >= 2)
            {
                var firstOrig = curList0Items[0]!;
                var shifted = docType.GetMethod("MoveItem")!.Invoke(doc, new object[] { firstOrig, 1 })!;
                docType.GetMethod("MoveItem")!.Invoke(doc, new object[] { shifted, 0 });
            }

            byte[] afterEdit = (byte[])docType.GetMethod("ToBytes")!.Invoke(doc, null)!;
            object reParsed = mParseDoc.Invoke(null, new object[] { afterEdit, grp })!;
            bool rpValid = (bool)docType.GetProperty("IsValid")!.GetValue(reParsed)!;
            int rpLists = ((System.Collections.IList)docType.GetProperty("Lists")!.GetValue(reParsed)!).Count;
            int rpItems = ((System.Collections.IList)docType.GetProperty("Items")!.GetValue(reParsed)!).Count;
            bool exactRestore = orig.AsSpan().SequenceEqual(afterEdit);
            Console.WriteLine($"    EditRoundTrip+Arrange: valid={rpValid}, lists={rpLists}/{origListCount}, items={rpItems}/{origItemCount}, exactRestore={exactRestore}");
            if (!rpValid || rpLists != origListCount || rpItems != origItemCount || !exactRestore)
                editFailures++;
        }

        // Verify GetItemVisualMeta & SearchItems (numeric + Chinese query)
        var mVisualMeta = bridgeType.GetMethod("GetItemVisualMeta")!;
        var mSearch4 = bridgeType.GetMethod("SearchItems", new[] { typeof(PvfPack), typeof(string), typeof(string), typeof(int) })!;
        if (mVisualMeta != null && mSearch4 != null)
        {
            var initialPal = (System.Collections.IList)mSearch4.Invoke(null, new object[] { grp, "", "stackable", 10 })!;
            Console.WriteLine($"  Palette initial stackable count: {initialPal.Count}");
            if (initialPal.Count > 0)
            {
                var first = initialPal[0]!;
                int fCode = (int)first.GetType().GetField("Item1")!.GetValue(first)!;
                string fName = (string)first.GetType().GetField("Item2")!.GetValue(first)!;
                var meta = mVisualMeta.Invoke(null, new object[] { grp, fCode })!;
                int rarity = (int)meta.GetType().GetField("Rarity")!.GetValue(meta)!;
                Console.WriteLine($"  VisualMeta sample: code={fCode}, name=[{fName}], rarity={rarity}");
                var byCode = (System.Collections.IList)mSearch4.Invoke(null, new object[] { grp, fCode.ToString(), "all", 10 })!;
                if (byCode.Count == 0)
                {
                    Console.WriteLine($"  FAIL SearchItems by code {fCode} returned 0!");
                    editFailures++;
                }
            }

            // Verify item-file purchase cost parsing (materials, price, purchase limit) & PatchItemCostBytes round-trip
            var mPatchCost = bridgeType.GetMethod("PatchItemCostBytes")!;
            if (grp.FileList.ContainsKey("itemshop/100000608_lucille_raid.shp"))
            {
                Console.WriteLine("  [COST-META] 100000608_lucille_raid.shp:");
                foreach (var testCode in new[] { 490019755, 490019984, 10317419, 10400400, 10316564 })
                {
                    var cm = mVisualMeta.Invoke(null, new object[] { grp, testCode })!;
                    var cName = (string)cm.GetType().GetField("Name")!.GetValue(cm)!;
                    var cPrice = (int?)cm.GetType().GetField("DefaultPrice")!.GetValue(cm);
                    var cLimit = (string)cm.GetType().GetField("PurchaseLimitText")!.GetValue(cm)!;
                    var cMats = (System.Collections.IList)cm.GetType().GetField("DefaultMaterials")!.GetValue(cm)!;
                    var matStrs = new List<string>();
                    foreach (var pair in cMats)
                    {
                        int mc = (int)pair.GetType().GetField("Item1")!.GetValue(pair)!;
                        int mn = (int)pair.GetType().GetField("Item2")!.GetValue(pair)!;
                        string mmName = (string)mResolveItemName.Invoke(null, new object[] { grp, mc })!;
                        matStrs.Add($"{mc}({mmName})×{mn}");
                    }
                    Console.WriteLine($"    {testCode} [{cName}] price={cPrice?.ToString() ?? "-"} mats=[{string.Join(", ", matStrs)}] limit=[{cLimit}]");

                    if (testCode == 490019755 && (cMats.Count != 1 || (int)cMats[0]!.GetType().GetField("Item1")!.GetValue(cMats[0])! != 10317419 || (int)cMats[0]!.GetType().GetField("Item2")!.GetValue(cMats[0])! != 235))
                    {
                        Console.WriteLine("    FAIL expected 490019755 -> 10317419 x 235!");
                        editFailures++;
                    }
                    if (testCode == 490019984 && (cMats.Count != 1 || (int)cMats[0]!.GetType().GetField("Item2")!.GetValue(cMats[0])! != 120))
                    {
                        Console.WriteLine("    FAIL expected 490019984 -> 10317419 x 120!");
                        editFailures++;
                    }
                    if (testCode == 10400400 && cName != "未找到物品定义" && cPrice != 10000)
                    {
                        Console.WriteLine("    FAIL expected 10400400 price=10000!");
                        editFailures++;
                    }
                    if (testCode == 10316564 && string.IsNullOrEmpty(cLimit))
                    {
                        Console.WriteLine("    FAIL expected 10316564 PurchaseLimitText!");
                        editFailures++;
                    }
                }

                // Pure byte-level PatchItemCostBytes exact round-trip test
                foreach (var (tc, isPriceTest) in new[] { (490019984, false), (10400400, true) })
                {
                    var pf = grp.ListFileTable.ItemCodeConvertPvfFile(grp, tc, new[] { "stackable", "equipment" });
                    if (pf == null) continue;
                    byte[] origBytes = (byte[])mReadBytes.Invoke(null, new object[] { pf })!;
                    byte[] restoredBytes;
                    if (isPriceTest)
                    {
                        byte[] mod = (byte[])mPatchCost.Invoke(null, new object[] { origBytes, grp, (int?)55555, Array.Empty<(int, int)>(), true, false })!;
                        restoredBytes = (byte[])mPatchCost.Invoke(null, new object[] { mod, grp, (int?)10000, Array.Empty<(int, int)>(), true, false })!;
                    }
                    else
                    {
                        var modMats = new (int, int)[] { (10317419, 99), (490023251, 3) };
                        var origMats = new (int, int)[] { (10317419, 120) };
                        byte[] mod = (byte[])mPatchCost.Invoke(null, new object[] { origBytes, grp, null, modMats, false, true })!;
                        restoredBytes = (byte[])mPatchCost.Invoke(null, new object[] { mod, grp, null, origMats, false, true })!;
                    }
                    bool exact = origBytes.AsSpan().SequenceEqual(restoredBytes);
                    Console.WriteLine($"    PatchItemCostBytes({tc}, price={isPriceTest}): exactRestore={exact}");
                    if (!exact) editFailures++;
                }
            }
        }

        grp.Clear();
        return (invalidCount == 0 && mismatchCount == 0 && editFailures == 0) ? 0 : 1;
    }
}
