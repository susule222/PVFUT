using System;
using System.IO;
using System.Linq;
using dnlib.DotNet;
using dnlib.DotNet.Emit;
using dnlib.DotNet.Writer;

class Program
{
    static int Main(string[] args)
    {
        var mode = args[0];
        if (mode == "models")
            return PatchModels(args[1], args[2]);
        if (mode == "services")
            return PatchServices(args[1], args[2], args[3]);
        Console.Error.WriteLine("Unknown mode: " + mode);
        return 1;
    }

    static int PatchModels(string srcDll, string outDll)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outDll)!);
        using var mod = ModuleDefMD.Load(srcDll);
        var enumType = mod.Find("PvfCode.Models.Pvf.Enums.EquipmentType", false)
            ?? throw new InvalidOperationException("EquipmentType enum not found");

        var additions = new (string name, int val)[]
        {
            ("武器装扮", 27),
            ("护石", 28),
            ("耳环", 29),
            ("融合石", 30),
            ("誓约", 31),
            ("星蕴石", 32),
            ("勋章", 33),
            ("护符", 34),
            ("名称装饰卡", 35),
            ("辅助武器", 36),
            ("奇异装备", 37),
            ("技能武器", 38),
            ("技能上衣", 39),
        };

        var enumSig = new FieldSig(enumType.ToTypeSig());
        var flags = FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault;

        foreach (var (name, val) in additions)
        {
            if (enumType.Fields.Any(f => f.Name == name))
            {
                Console.WriteLine($"SKIP existing: {name}");
                continue;
            }
            var fd = new FieldDefUser(name, enumSig, flags)
            {
                Constant = new ConstantUser(val)
            };
            enumType.Fields.Add(fd);
            Console.WriteLine($"ADDED: {name} = {val}");
        }

        var opts = new ModuleWriterOptions(mod);
        opts.MetadataOptions.Flags |= MetadataFlags.KeepOldMaxStack | MetadataFlags.PreserveAll;
        mod.Write(outDll, opts);
        Console.WriteLine($"MODELS_WRITTEN: {outDll}");
        return 0;
    }

    static int PatchServices(string srcDll, string compatDll, string outDll)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outDll)!);
        using var mod = ModuleDefMD.Load(srcDll);

        // 1. Replace embedded resource PvfUtility.Equipment115.Compat.dll
        const string resName = "PvfUtility.Equipment115.Compat.dll";
        int resIdx = -1;
        for (int i = 0; i < mod.Resources.Count; i++)
        {
            if (mod.Resources[i].Name == resName) { resIdx = i; break; }
        }
        if (resIdx < 0) throw new InvalidOperationException("Resource not found: " + resName);
        var oldRes = mod.Resources[resIdx];
        var newCompatBytes = File.ReadAllBytes(compatDll);
        mod.Resources[resIdx] = new EmbeddedResource(resName, newCompatBytes, oldRes.Attributes);
        Console.WriteLine($"RESOURCE_REPLACED: {resName} ({newCompatBytes.Length} bytes)");

        // Find Equipment115Bootstrap.Call(string, object[])
        var bootstrapType = mod.Find("PvfCode.Compatibility.Equipment115Bootstrap", false)
            ?? throw new InvalidOperationException("Equipment115Bootstrap not found");
        var callMethod = bootstrapType.Methods.First(m => m.Name == "Call" && m.Parameters.Count == 2);
        var objTypeSig = mod.CorLibTypes.Object;
        var objTypeRef = objTypeSig.ToTypeDefOrRef();

        MethodDef FindMethod(string typeName, string methodName, int paramCount = -1)
        {
            var t = mod.Find(typeName, false) ?? throw new InvalidOperationException($"Type not found: {typeName}");
            var matches = t.Methods.Where(m => m.Name == methodName && (paramCount < 0 || m.Parameters.Count == paramCount)).ToList();
            if (matches.Count != 1)
                throw new InvalidOperationException($"Expected 1 match for {typeName}::{methodName} (p={paramCount}), got {matches.Count}");
            return matches[0];
        }

        FieldDef FindField(string typeName, string fieldName)
        {
            var t = mod.Find(typeName, false) ?? throw new InvalidOperationException($"Type not found: {typeName}");
            return t.Fields.FirstOrDefault(f => f.Name == fieldName)
                ?? throw new InvalidOperationException($"Field not found: {typeName}::{fieldName}");
        }

        MethodDef FindBasePropGetter(string baseTypeName, string getterName)
        {
            var t = mod.Find(baseTypeName, false) ?? throw new InvalidOperationException($"Type not found: {baseTypeName}");
            return t.Methods.FirstOrDefault(m => m.Name == getterName)
                ?? throw new InvalidOperationException($"Getter not found: {baseTypeName}::{getterName}");
        }

        // Helper to replace a method body with:
        // return (TRet)Equipment115Bootstrap.Call(entryMethodName, new object[] { ...argEmitters });
        void ReplaceWithForward(MethodDef target, string entryMethod, Action<CilBody>[] argEmitters)
        {
            var body = new CilBody { InitLocals = false, MaxStack = 8 };
            body.Instructions.Add(OpCodes.Ldstr.ToInstruction(entryMethod));
            body.Instructions.Add(OpCodes.Ldc_I4.ToInstruction(argEmitters.Length));
            body.Instructions.Add(OpCodes.Newarr.ToInstruction(objTypeRef));
            for (int i = 0; i < argEmitters.Length; i++)
            {
                body.Instructions.Add(OpCodes.Dup.ToInstruction());
                body.Instructions.Add(OpCodes.Ldc_I4.ToInstruction(i));
                argEmitters[i](body);
                body.Instructions.Add(OpCodes.Stelem_Ref.ToInstruction());
            }
            body.Instructions.Add(OpCodes.Call.ToInstruction(callMethod));

            var retSig = target.ReturnType;
            if (retSig.ElementType == ElementType.Void)
            {
                body.Instructions.Add(OpCodes.Pop.ToInstruction());
            }
            else if (retSig.IsValueType)
            {
                body.Instructions.Add(OpCodes.Unbox_Any.ToInstruction(retSig.ToTypeDefOrRef()));
            }
            else if (retSig.ElementType != ElementType.Object)
            {
                body.Instructions.Add(OpCodes.Castclass.ToInstruction(retSig.ToTypeDefOrRef()));
            }
            body.Instructions.Add(OpCodes.Ret.ToInstruction());

            target.Body = body;
            target.Body.KeepOldMaxStack = false;
            Console.WriteLine($"FORWARDED: {target.FullName} -> {entryMethod}({argEmitters.Length})");
        }

        void EmitArg(CilBody b, int idx) => b.Instructions.Add(OpCodes.Ldarg.ToInstruction(new Parameter(idx)));
        void EmitThis(CilBody b) => b.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
        void EmitThisField(CilBody b, FieldDef f)
        {
            b.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
            b.Instructions.Add(OpCodes.Ldfld.ToInstruction(f));
        }
        void EmitThisCall(CilBody b, IMethod m)
        {
            b.Instructions.Add(OpCodes.Ldarg_0.ToInstruction());
            b.Instructions.Add(m.MethodSig.HasThis ? OpCodes.Callvirt.ToInstruction(m) : OpCodes.Call.ToInstruction(m));
        }

        // Resolve File / Pvf getters on FilePreviewDataBase (check MethodRefs in PvfCode.Services)
        IMethod ResolveBaseGetter(string typeName, string getterName)
        {
            var m = mod.GetMemberRefs().FirstOrDefault(r => r.IsMethodRef && r.DeclaringType.FullName == typeName && r.Name == getterName);
            if (m != null) return m;
            var t = mod.Find(typeName, false);
            if (t != null)
            {
                var md = t.Methods.FirstOrDefault(x => x.Name == getterName);
                if (md != null) return md;
            }
            throw new InvalidOperationException($"Could not resolve getter {typeName}::{getterName}");
        }

        var getFile = ResolveBaseGetter("PvfCode.Services.PreviewPvfFileFolder.FilePreviewDataBase", "get_File");
        var getPvf = ResolveBaseGetter("PvfCode.Services.PreviewPvfFileFolder.FilePreviewDataBase", "get_Pvf");

        // 2. PvfFilePreviewHelper
        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.PvfFilePreviewHelper", "GetEquWhiteAttributes", 3),
            "FormatWhite",
            new Action<CilBody>[] { b => b.Instructions.Add(OpCodes.Ldarg_0.ToInstruction()), b => b.Instructions.Add(OpCodes.Ldarg_1.ToInstruction()), b => b.Instructions.Add(OpCodes.Ldarg_2.ToInstruction()) });

        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.PvfFilePreviewHelper", "EquBlueAttributes", 3),
            "FormatBlue",
            new Action<CilBody>[] { b => b.Instructions.Add(OpCodes.Ldarg_0.ToInstruction()), b => b.Instructions.Add(OpCodes.Ldarg_1.ToInstruction()), b => b.Instructions.Add(OpCodes.Ldarg_2.ToInstruction()) });

        // 3. FilePreviewData_Equ
        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.FilePreviewData_Equ", "get_ItemGroupNameStr", 1),
            "ItemGroupNameStr",
            new Action<CilBody>[] { b => EmitThisCall(b, getFile), b => EmitThisCall(b, getPvf) });

        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.FilePreviewData_Equ", "get_EquipmentTypeEnum", 1),
            "EquipmentTypeEnum",
            new Action<CilBody>[] { b => EmitThisCall(b, getFile), b => EmitThisCall(b, getPvf) });

        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.FilePreviewData_Equ", "get_IsAvatar", 1),
            "IsAvatar",
            new Action<CilBody>[] { b => EmitThisCall(b, getFile), b => EmitThisCall(b, getPvf) });

        var getGrpWhite = FindMethod("PvfCode.Services.PreviewPvfFileFolder.FilePreviewData_Equ", "get_EquGrouphiteAttributes", 1);
        var getGrpBlue = FindMethod("PvfCode.Services.PreviewPvfFileFolder.FilePreviewData_Equ", "get_EquGroupBlueAttributes", 1);
        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.FilePreviewData_Equ", "get_EquGroupAttributesText", 1),
            "JoinBlocks",
            new Action<CilBody>[] { b => EmitThisCall(b, getGrpWhite), b => EmitThisCall(b, getGrpBlue) });

        // Wrap every ret in FilePreviewData_Equ.InitEquGroup() with PostInitEquGroup(this)
        var initEquGroup = FindMethod("PvfCode.Services.PreviewPvfFileFolder.FilePreviewData_Equ", "InitEquGroup", 1);
        {
            var body = initEquGroup.Body;
            var instrs = body.Instructions;
            for (int i = instrs.Count - 1; i >= 0; i--)
            {
                if (instrs[i].OpCode == OpCodes.Ret)
                {
                    var retInstr = instrs[i];
                    var insert = new[]
                    {
                        OpCodes.Ldstr.ToInstruction("PostInitEquGroup"),
                        OpCodes.Ldc_I4_1.ToInstruction(),
                        OpCodes.Newarr.ToInstruction(objTypeRef),
                        OpCodes.Dup.ToInstruction(),
                        OpCodes.Ldc_I4_0.ToInstruction(),
                        OpCodes.Ldarg_0.ToInstruction(),
                        OpCodes.Stelem_Ref.ToInstruction(),
                        OpCodes.Call.ToInstruction(callMethod),
                        OpCodes.Pop.ToInstruction(),
                    };
                    retInstr.OpCode = insert[0].OpCode;
                    retInstr.Operand = insert[0].Operand;
                    int pos = i + 1;
                    for (int k = 1; k < insert.Length; k++)
                        instrs.Insert(pos++, insert[k]);
                    instrs.Insert(pos, OpCodes.Ret.ToInstruction());
                }
            }
            body.KeepOldMaxStack = false;
            body.MaxStack = Math.Max((ushort)8, body.MaxStack);
            body.SimplifyBranches();
            body.OptimizeBranches();
            Console.WriteLine($"WRAPPED: {initEquGroup.FullName} -> PostInitEquGroup");
        }

        // 4. StackableOrEquPreviewBase
        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.StackableOrEquPreviewBase", "get_UsableJobStr", 1),
            "UsableJobStr",
            new Action<CilBody>[] { b => EmitThisCall(b, getFile), b => EmitThisCall(b, getPvf) });

        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.StackableOrEquPreviewBase", "get_AttachType", 1),
            "AttachTypeStr",
            new Action<CilBody>[] { b => EmitThisCall(b, getFile), b => EmitThisCall(b, getPvf) });

        // Wrap every ret in StackableOrEquPreviewBase.get_ItemName() with CleanItemName(val)
        var getItemName = FindMethod("PvfCode.Services.PreviewPvfFileFolder.StackableOrEquPreviewBase", "get_ItemName", 1);
        {
            var body = getItemName.Body;
            var tmpLocal = new Local(mod.CorLibTypes.Object);
            body.Variables.Add(tmpLocal);
            body.InitLocals = true;
            var instrs = body.Instructions;
            for (int i = instrs.Count - 1; i >= 0; i--)
            {
                if (instrs[i].OpCode == OpCodes.Ret)
                {
                    // Replace ret with: stloc tmp; ldstr "CleanItemName"; ldc.i4.1; newarr object; dup; ldc.i4.0; ldloc tmp; stelem.ref; call Call; castclass string; ret
                    var retInstr = instrs[i];
                    var insert = new[]
                    {
                        OpCodes.Stloc.ToInstruction(tmpLocal),
                        OpCodes.Ldstr.ToInstruction("CleanItemName"),
                        OpCodes.Ldc_I4_1.ToInstruction(),
                        OpCodes.Newarr.ToInstruction(objTypeRef),
                        OpCodes.Dup.ToInstruction(),
                        OpCodes.Ldc_I4_0.ToInstruction(),
                        OpCodes.Ldloc.ToInstruction(tmpLocal),
                        OpCodes.Stelem_Ref.ToInstruction(),
                        OpCodes.Call.ToInstruction(callMethod),
                        OpCodes.Castclass.ToInstruction(mod.CorLibTypes.String.ToTypeDefOrRef()),
                    };
                    // Mutate retInstr into first instruction so branch targets pointing to ret still land on our wrapper!
                    retInstr.OpCode = insert[0].OpCode;
                    retInstr.Operand = insert[0].Operand;
                    int pos = i + 1;
                    for (int k = 1; k < insert.Length; k++)
                        instrs.Insert(pos++, insert[k]);
                    instrs.Insert(pos, OpCodes.Ret.ToInstruction());
                }
            }
            body.KeepOldMaxStack = false;
            body.MaxStack = Math.Max((ushort)8, body.MaxStack);
            body.SimplifyBranches();
            body.OptimizeBranches();
            Console.WriteLine($"WRAPPED: {getItemName.FullName} -> CleanItemName");
        }

        // 5. StackablePreviewBase
        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.Stackable.StackablePreviewBase", "get_StackableType", 1),
            "StackableType",
            new Action<CilBody>[] { b => EmitThisCall(b, getFile), b => EmitThisCall(b, getPvf) });

        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.Stackable.StackablePreviewBase", "get_StackableTypeToGameText", 1),
            "StackableTypeToGameText",
            new Action<CilBody>[] { b => EmitThisCall(b, getFile), b => EmitThisCall(b, getPvf) });

        // 6. PieceSetAbility
        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.PieceSetAbility", "get_Text", 1),
            "PieceSetText",
            new Action<CilBody>[] { EmitThis });

        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.PieceSetAbility", "OD7mP9t1DB", 3),
            "ParsePieceSetSkillDataUp",
            new Action<CilBody>[] { EmitThis, b => b.Instructions.Add(OpCodes.Ldarg_1.ToInstruction()), b => b.Instructions.Add(OpCodes.Ldarg_2.ToInstruction()) });

        // 7. EnchantCardInfo
        var getEquipParts = FindMethod("PvfCode.Services.PreviewPvfFileFolder.Stackable.EnchantCardInfo", "get_EquipParts", 1);
        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.Stackable.EnchantCardInfo", "get_EquipPartsText", 1),
            "EnchantEquipPartsText",
            new Action<CilBody>[] { b => EmitThisCall(b, getEquipParts) });

        var fEncParser = FindField("PvfCode.Services.PreviewPvfFileFolder.Stackable.EnchantCardInfo", "iLaZBFoDX3");
        var fEncFile = FindField("PvfCode.Services.PreviewPvfFileFolder.Stackable.EnchantCardInfo", "IdkZvi89hW");
        var fEncPvf = FindField("PvfCode.Services.PreviewPvfFileFolder.Stackable.EnchantCardInfo", "SQxZ1fDlyg");
        ReplaceWithForward(
            FindMethod("PvfCode.Services.PreviewPvfFileFolder.Stackable.EnchantCardInfo", "get_EquBlueAttributes", 1),
            "EnchantBlueText",
            new Action<CilBody>[] { b => EmitThisField(b, fEncParser), b => EmitThisField(b, fEncFile), b => EmitThisField(b, fEncPvf) });

        var opts = new ModuleWriterOptions(mod);
        opts.MetadataOptions.Flags |= MetadataFlags.KeepOldMaxStack | MetadataFlags.PreserveAll;
        mod.Write(outDll, opts);
        Console.WriteLine($"SERVICES_WRITTEN: {outDll}");
        return 0;
    }
}
