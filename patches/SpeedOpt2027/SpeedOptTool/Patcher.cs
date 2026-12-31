using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.DotNet.Writer;

namespace SpeedOptTool;

internal static partial class Program
{
    private static void PatchAll(string extractedFilesDir, string speedOptDllPath, string outPatchedDir)
    {
        Directory.CreateDirectory(outPatchedDir);

        var resolver = new AssemblyResolver();
        resolver.PreSearchPaths.Add(extractedFilesDir);
        resolver.PreSearchPaths.Add(Path.GetDirectoryName(Path.GetFullPath(speedOptDllPath))!);
        var modCtx = new ModuleContext(resolver);

        using var speedOptMod = ModuleDefMD.Load(speedOptDllPath, modCtx);
        var hooksType = speedOptMod.Find("PvfUtility.SpeedOpt.SpeedOptHooks", isReflectionName: true)
            ?? throw new InvalidOperationException("SpeedOptHooks not found in PvfUtility.SpeedOpt.dll");

        // 1. PvfCode.Models.dll
        PatchModule(
            Path.Combine(extractedFilesDir, "PvfCode.Models.dll"),
            Path.Combine(outPatchedDir, "PvfCode.Models.dll"),
            modCtx,
            hooksType,
            mod =>
            {
                int count = 0;
                count += Forward(mod, "PvfCode.Models.Pvf.PvfAlgorithmHelper", "DecryptionPvf", 3, hooksType, "DecryptionPvf");
                count += Forward(mod, "PvfCode.Models.Pvf.PvfAlgorithmHelper", "EncryptionPvf", 3, hooksType, "EncryptionPvf");
                count += Forward(mod, "PvfCode.Models.Pvf.PvfAlgorithmHelper", "CreateBuffKey", 3, hooksType, "CreateBuffKey");
                count += Forward(mod, "PvfCode.Models.Pvf.DataHelper", "GetFileNameHashCode", 1, hooksType, "GetFileNameHashCode");
                count += Forward(mod, "PvfCode.Models.Pvf.DataHelper", "BytesEquals", 2, hooksType, "BytesEquals");
                count += Forward(mod, "PvfCode.PvfFile", "get_FileName", 0, hooksType, "PvfFileGetFileName");
                count += PatchPvfFileCtorString(mod, hooksType);
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "InitFromStrings", 2, hooksType, "StringtableInitFromStrings");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "Loadstringtable", 3, hooksType, "StringtableLoadstringtable");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "CreateStringTable", 1, hooksType, "StringtableCreateStringTable");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "Clear", 0, hooksType, "StringtableClear");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "IsAny", 0, hooksType, "StringtableIsAny");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "GetStringItem", 2, hooksType, "StringtableGetStringItem");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "GetStringTableId", 1, hooksType, "StringtableGetStringTableId");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "AppendFromStrings", 2, hooksType, "StringtableAppendFromStrings");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "AddStringItem", 1, hooksType, "StringtableAddStringItem");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "FindStringItem", 5, hooksType, "StringtableFindStringItem");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "SearchPanelGetKeywords", 1, hooksType, "StringtableSearchPanelGetKeywords");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "WebApiGetStringTab", 0, hooksType, "StringtableWebApiGetStringTab");
                count += Forward(mod, "PvfCode.Models.Pvf.Stringtable", "GetDocumentText", 0, hooksType, "StringtableGetDocumentText");
                count += Forward(mod, "PvfCode.Models.Pvf.StringView", "InitStringData", 3, hooksType, "StringViewInitStringData");
                return count;
            });

        // 2. PvfCode.Services.dll
        PatchModule(
            Path.Combine(extractedFilesDir, "PvfCode.Services.dll"),
            Path.Combine(outPatchedDir, "PvfCode.Services.dll"),
            modCtx,
            hooksType,
            mod =>
            {
                int count = 0;
                count += Forward(mod, "Cn100Outer.Cn100", "TryProfiles", 2, hooksType, "Cn100TryProfiles");
                count += Forward(mod, "Cn100Outer.Cn100", "UnwrapFile", 2, hooksType, "Cn100UnwrapFile");
                count += Forward(mod, "Cn100Outer.Cn100", "ReadInnerOrPlain", 1, hooksType, "Cn100ReadInnerOrPlain");
                count += Forward(mod, "Cn100Outer.Cn100", "LcgXor", 3, hooksType, "Cn100LcgXor");
                count += Forward(mod, "Cn100Outer.Cn100", "StreamXor", 1, hooksType, "Cn100StreamXor");
                count += Forward(mod, "Cn100Outer.Cn100", "StreamXorSeed", 3, hooksType, "Cn100StreamXorSeed");
                count += Forward(mod, "Cn100Outer.Cn100", "EnsureFileData", 1, hooksType, "Cn100EnsureFileData");
                count += Forward(mod, "Cn100Outer.Cn100", "DecodeToLegacyScript", 2, hooksType, "Cn100DecodeToLegacyScript");
                count += Forward(mod, "Cn100Outer.Cn100", "EncodeFromLegacyScript", 4, hooksType, "Cn100EncodeFromLegacyScript");
                count += Forward(mod, "Cn100Outer.Cn100", "TrimChunkCache_Unlocked20261104", 1, hooksType, "Cn100TrimChunkCacheUnlocked");
                count += Forward(mod, "Cn100Outer.Cn100", "EnforceChunkBudget_Unlocked20261104", 1, hooksType, "Cn100EnforceChunkBudgetUnlocked");
                count += Forward(mod, "Cn100Outer.Cn100", "StrTableGet", 2, hooksType, "Cn100StrTableGet");

                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiArchive", "Open", 1, hooksType, "NewNkpiArchiveOpen", castReturn: true);
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiArchive", "wUsdjhHhZU_Unlocked20261104", 1, hooksType, "NewNkpiGetChunkUnlocked");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiArchive", "EASd55wMlM", 1, hooksType, "NewNkpiGetRawChunkSlice");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiArchive", "SaveOriginal", 2, hooksType, "NewNkpiSaveOriginal");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiArchive", "SaveWithTemplate", 5, hooksType, "NewNkpiSaveWithTemplate");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiArchive", "CombinePath", 2, hooksType, "NewNkpiCombinePath");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiArchive", "NormalizePath", 1, hooksType, "NewNkpiNormalizePath");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiDecryptor", "ZlibDecompress", 1, hooksType, "NewNkpiZlibDecompress");
                count += PatchNewNkpiStringPoolCtor(mod, hooksType);
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiStringPool", "Resolve", 1, hooksType, "NewNkpiPoolResolve");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiStringPool", "GetOldIdByMagic", 1, hooksType, "NewNkpiPoolGetOldIdByMagic");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiStringPool", "GetMagicByOldId", 2, hooksType, "NewNkpiPoolGetMagicByOldId");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiStringPool", "GetOrAddMagic", 1, hooksType, "NewNkpiPoolGetOrAddMagic");
                count += Forward(mod, "PvfCode.Services.PvfNkpi.NewNkpiStringPool", "ToNameBytes", 0, hooksType, "NewNkpiPoolToNameBytes");

                count += Forward(mod, "PvfCode.PvfGroup", "OpenPvfPack", 2, hooksType, "PvfGroupOpenPvfPack");
                count += Forward(mod, "PvfCode.PvfGroup", "y7yM1yqr4", 2, hooksType, "PvfGroupOpenNewNkpi");
                count += Forward(mod, "PvfCode.PvfGroup", "elOh2Oib4", 0, hooksType, "PvfGroupHasChanges");
                count += Forward(mod, "PvfCode.PvfGroup", "IavtLc8XT", 1, hooksType, "PvfGroupPostSaveRefresh");
                count += Forward(mod, "PvfCode.Services.ServiceItemCodeTable", "Init", 1, hooksType, "ServiceItemCodeTableInit");
                count += Forward(mod, "PvfCode.Services.ServiceItemCodeTable", "LoadLstFileItemCodes", 2, hooksType, "ServiceItemCodeTableLoadLst");
                count += PatchStaticCtorNoOp(mod, "PvfCode.Compatibility.Shop115Bootstrap");
                count += Forward(mod, "PvfCode.Compatibility.Shop115Bootstrap", "Call", 2, hooksType, "Shop115BootstrapCall");
                count += Forward(mod, "Cn100Outer.Cn100", "ShopFillItemCodes", 1, hooksType, "Cn100ShopFillItemCodes");
                return count;
            });

        // 3. pvfUtility.dll
        PatchModule(
            Path.Combine(extractedFilesDir, "pvfUtility.dll"),
            Path.Combine(outPatchedDir, "pvfUtility.dll"),
            modCtx,
            hooksType,
            mod =>
            {
                int count = 0;
                count += Forward(mod, "PvfCode.ViewModels.TreeFolder.TreeGroup", "CreateTreeTaskAsync", 3, hooksType, "TreeGroupCreateTreeTaskAsync");
                count += Forward(mod, "PvfCode.ViewModels.TreeFolder.TreeGroup", "GetFileCount", 0, hooksType, "TreeGroupGetFileCount");
                count += Forward(mod, "PvfCode.ViewModels.TreeFolder.TreeGroup", "SearchFileList", 1, hooksType, "TreeGroupSearchFileList");
                count += Forward(mod, "PvfCode.ViewModels.TreeFolder.TreeGroup", "Clear", 0, hooksType, "TreeGroupClear");
                count += Forward(mod, "PvfCode.PvfTreeFileBase", "get_Children", 0, hooksType, "NodeGetChildren", castReturn: true);
                count += Forward(mod, "PvfCode.PvfTreeFileBase", "HaveChildren", 0, hooksType, "NodeHaveChildren");
                count += Forward(mod, "PvfCode.PvfTreeFileBase", "ChildrenCount", 0, hooksType, "NodeChildrenCount");
                count += Forward(mod, "PvfCode.PvfTreeFileBase", "Order", 0, hooksType, "NodeOrder");
                count += Forward(mod, "PvfCode.ItemNameCache", "Load", 0, hooksType, "ItemNameCacheLoad");
                count += Forward(mod, "PvfCode.AppCore", "ClearMemory", 0, hooksType, "AppCoreClearMemory");
                count += Forward(mod, "PvfCode.PetPreviewInfo", "GetAdditionalSkillText", 2, hooksType, "PetPreviewGetAdditionalSkillText");
                count += Forward(mod, "PvfCode.ViewModels.NpcShopEditor.FindNpcShopSource", "Create", 0, hooksType, "FindNpcShopSourceCreate", castReturn: true);
                count += Forward(mod, "PvfCode.ViewModels.NpcShopEditor.FindNpcShopSource", "get_NpcName", 0, hooksType, "FindNpcShopSourceGetNpcName");
                count += Forward(mod, "PvfCode.ViewModels.NpcShopEditor.NpcShopEditorViewModel", "InitItemsSource", 0, hooksType, "NpcShopEditorInitItemsSource");
                count += Forward(mod, "PvfCode.MainWindow", "LoadDockLayout", 0, hooksType, "MainWindowLoadDockLayout");
                count += Forward(mod, "PvfCode.ViewModels.DocumentFolder.DocumentRoot", "AddControl", 1, hooksType, "DocumentRootAddControl", castReturn: true);
                count += Forward(mod, "PvfCode.ViewModels.DocumentFolder.DocumentIndexViewModel", "LoadedView2", 1, hooksType, "DocumentIndexLoadedView2");
                return count;
            });
    }

    private static void PatchModule(
        string srcPath,
        string dstPath,
        ModuleContext modCtx,
        TypeDef hooksType,
        Func<ModuleDefMD, int> apply)
    {
        using var mod = ModuleDefMD.Load(srcPath, modCtx);
        int count = apply(mod);
        var opts = new ModuleWriterOptions(mod);
        opts.MetadataOptions.Flags |= MetadataFlags.KeepOldMaxStack;
        foreach (var mr in mod.GetModuleRefs())
        {
            if (mr.Name.String.Contains("SpeedOpt", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Forbidden ModuleRef '{mr.Name}' emitted in {mod.Name}");
        }
        mod.Write(dstPath, opts);
        Console.WriteLine($"Patched {Path.GetFileName(srcPath)}: {count} methods -> {dstPath}");
    }

    private static int Forward(
        ModuleDefMD mod,
        string typeName,
        string methodName,
        int paramCount,
        TypeDef hooksType,
        string hookName,
        bool castReturn = false)
    {
        var type = mod.Find(typeName, isReflectionName: true)
            ?? throw new InvalidOperationException($"Type not found: {typeName} in {mod.Name}");
        var method = type.Methods.FirstOrDefault(m => m.Name == methodName && m.Parameters.Count == (m.IsStatic ? paramCount : paramCount + 1))
            ?? throw new InvalidOperationException($"Method not found: {typeName}.{methodName}({paramCount}) in {mod.Name}");
        var hook = hooksType.FindMethod(hookName)
            ?? throw new InvalidOperationException($"Hook not found: {hookName}");
        var importedHook = mod.Import(hook);

        var body = new CilBody { InitLocals = false, MaxStack = 8, KeepOldMaxStack = false };
        for (int i = 0; i < method.Parameters.Count; i++)
        {
            body.Instructions.Add(OpCodes.Ldarg.ToInstruction(method.Parameters[i]));
        }
        body.Instructions.Add(OpCodes.Call.ToInstruction(importedHook));
        if (castReturn && method.ReturnType.ElementType != ElementType.Void)
        {
            body.Instructions.Add(OpCodes.Castclass.ToInstruction(method.ReturnType.ToTypeDefOrRef()));
        }
        body.Instructions.Add(OpCodes.Ret.ToInstruction());

        method.Body = body;
        Console.WriteLine($"  Hooked {typeName}.{methodName} -> {hookName}");
        return 1;
    }

    private static int PatchStaticCtorNoOp(ModuleDefMD mod, string typeName)
    {
        var type = mod.Find(typeName, isReflectionName: true)
            ?? throw new InvalidOperationException($"Type not found: {typeName} in {mod.Name}");
        var cctor = type.Methods.FirstOrDefault(m => m.IsStatic && m.Name == ".cctor");
        if (cctor == null)
            return 0;
        var body = new CilBody { InitLocals = false, MaxStack = 1, KeepOldMaxStack = false };
        body.Instructions.Add(OpCodes.Ret.ToInstruction());
        cctor.Body = body;
        Console.WriteLine($"  NoOp {typeName}..cctor");
        return 1;
    }

    private static int PatchPvfFileCtorString(ModuleDefMD mod, TypeDef hooksType)
    {
        var type = mod.Find("PvfCode.PvfFile", isReflectionName: true)
            ?? throw new InvalidOperationException("PvfFile not found");
        var ctor = type.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 2 && m.Parameters[1].Type.ElementType == ElementType.String)
            ?? throw new InvalidOperationException("PvfFile..ctor(string) not found");
        var baseCtor = ctor.Body.Instructions.FirstOrDefault(ins => ins.OpCode == OpCodes.Call && ins.Operand is IMethod im && im.Name == ".ctor")
            ?? throw new InvalidOperationException("Base ctor call not found in PvfFile..ctor(string)");
        var hook = mod.Import(hooksType.FindMethod("PvfFileCtorString")!);

        var body = new CilBody { InitLocals = false, MaxStack = 4, KeepOldMaxStack = false };
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Call.ToInstruction((IMethod)baseCtor.Operand));
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Ldarg_1.ToInstruction());
        body.Instructions.Add(OpCodes.Call.ToInstruction(hook));
        body.Instructions.Add(OpCodes.Ret.ToInstruction());
        ctor.Body = body;
        Console.WriteLine("  Hooked PvfCode.PvfFile..ctor(string) -> PvfFileCtorString");
        return 1;
    }

    private static int PatchNewNkpiStringPoolCtor(ModuleDefMD mod, TypeDef hooksType)
    {
        var type = mod.Find("PvfCode.Services.PvfNkpi.NewNkpiStringPool", isReflectionName: true)
            ?? throw new InvalidOperationException("NewNkpiStringPool not found");
        var ctor = type.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 2)
            ?? throw new InvalidOperationException("NewNkpiStringPool..ctor(byte[]) not found");

        // Keep original instructions up through setting dAtmeu7jMX/LkUmf0dXKL? Better: grab exact field refs & init cleanly!
        var fEM = type.FindField("EMamdfNO5e")!;
        var fJB = type.FindField("jBxmXj4sJr")!;
        var fEC = type.FindField("ECpmmZ8jAc")!;
        var fCD = type.FindField("CDXmZ0QI82")!;
        var fIe = type.FindField("Ie3mggo9Kg")!;
        var fEP = type.FindField("EPsmqu4RRt")!;
        var fdA = type.FindField("dAtmeu7jMX")!;
        var fLk = type.FindField("LkUmf0dXKL")!;

        // Reuse exact existing MemberRefs from original ctor body to avoid generic instantiation mismatches
        var origIns = ctor.Body.Instructions;
        IMethod dictIntStrCtor = FindNewObjBeforeField(origIns, fEM);
        IMethod dictStrIntOrdCtor = FindNewObjBeforeField(origIns, fJB);
        IMethod dictIntIntCtor = FindNewObjBeforeField(origIns, fEC);
        IMethod listStrCtor = FindNewObjBeforeField(origIns, fEP);
        IMethod listByteCtor = FindNewObjBeforeField(origIns, fdA);
        IMethod objCtor = mod.Import(typeof(object).GetConstructor(Type.EmptyTypes)!);
        var hook = mod.Import(hooksType.FindMethod("NewNkpiStringPoolInit")!);

        var body = new CilBody { InitLocals = false, MaxStack = 4, KeepOldMaxStack = false };
        // base()
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Call.ToInstruction(objCtor));
        // EMamdfNO5e = new Dictionary<int, string>();
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Newobj.ToInstruction(dictIntStrCtor));
        body.Instructions.Add(OpCodes.Stfld.ToInstruction(fEM));
        // jBxmXj4sJr = new Dictionary<string, int>(StringComparer.Ordinal);
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Call.ToInstruction(mod.Import(typeof(StringComparer).GetProperty("Ordinal")!.GetGetMethod()!)));
        body.Instructions.Add(OpCodes.Newobj.ToInstruction(dictStrIntOrdCtor));
        body.Instructions.Add(OpCodes.Stfld.ToInstruction(fJB));
        // ECpmmZ8jAc = new Dictionary<int, int>();
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Newobj.ToInstruction(dictIntIntCtor));
        body.Instructions.Add(OpCodes.Stfld.ToInstruction(fEC));
        // CDXmZ0QI82 = new Dictionary<int, int>();
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Newobj.ToInstruction(dictIntIntCtor));
        body.Instructions.Add(OpCodes.Stfld.ToInstruction(fCD));
        // Ie3mggo9Kg = new Dictionary<string, int>(StringComparer.Ordinal);
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Call.ToInstruction(mod.Import(typeof(StringComparer).GetProperty("Ordinal")!.GetGetMethod()!)));
        body.Instructions.Add(OpCodes.Newobj.ToInstruction(dictStrIntOrdCtor));
        body.Instructions.Add(OpCodes.Stfld.ToInstruction(fIe));
        // EPsmqu4RRt = new List<string>();
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Newobj.ToInstruction(listStrCtor));
        body.Instructions.Add(OpCodes.Stfld.ToInstruction(fEP));
        // dAtmeu7jMX = new List<byte>();
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Newobj.ToInstruction(listByteCtor));
        body.Instructions.Add(OpCodes.Stfld.ToInstruction(fdA));
        // LkUmf0dXKL = new List<byte>();
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Newobj.ToInstruction(listByteCtor));
        body.Instructions.Add(OpCodes.Stfld.ToInstruction(fLk));
        // SpeedOptHooks.NewNkpiStringPoolInit(this, nameBytes);
        body.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        body.Instructions.Add(OpCodes.Ldarg_1.ToInstruction());
        body.Instructions.Add(OpCodes.Call.ToInstruction(hook));
        body.Instructions.Add(OpCodes.Ret.ToInstruction());

        ctor.Body = body;
        Console.WriteLine("  Hooked NewNkpiStringPool..ctor(byte[]) -> NewNkpiStringPoolInit");
        return 1;
    }

    private static IMethod FindNewObjBeforeField(IList<Instruction> ins, FieldDef targetField)
    {
        for (int i = 1; i < ins.Count; i++)
        {
            if (ins[i].OpCode == OpCodes.Stfld && ins[i].Operand is FieldDef fd && fd == targetField)
            {
                for (int j = i - 1; j >= 0; j--)
                {
                    if (ins[j].OpCode == OpCodes.Newobj && ins[j].Operand is IMethod m)
                    {
                        // For List<byte>, grab the parameterless ctor from the TypeSpec if needed
                        if (targetField.Name == "dAtmeu7jMX" && m.MethodSig.Params.Count > 0)
                        {
                            var spec = m.DeclaringType;
                            var listCtorSig = MethodSig.CreateInstance(m.Module.CorLibTypes.Void);
                            return new MemberRefUser(m.Module, ".ctor", listCtorSig, spec);
                        }
                        return m;
                    }
                }
            }
        }
        throw new InvalidOperationException($"Could not find Newobj before stfld {targetField.Name}");
    }
}
