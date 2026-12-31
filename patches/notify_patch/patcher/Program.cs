using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;

const string ExpectedPvfUtilityHash = "54B2F2FD0954333D248E632BAFB9428192BF9B003D086569DC32447BD9A4845B";
const string ExpectedServicesHash = "81CBE90DA60D0A45864320542C97F78BB98675A7499624001A92E84F0F9CCEC7";
const string NewAppName = "PVFut_2027";
const string NewBanner = "═══ PVFut_2027 通知与运行日志 ═══\r\n";

string searchDir = @"D:\Deepseek\PVFut\_notify_patch\extracted";
string srcPvf = Path.Combine(searchDir, "pvfUtility.dll");
string srcSvc = Path.Combine(searchDir, "PvfCode.Services.dll");
string helperDll = @"D:\Deepseek\PVFut\_notify_patch\helper\bin\Release\net6.0-windows\NotifyHelper.dll";
string outDir = @"D:\Deepseek\PVFut\_notify_patch\out";
string outPvf = Path.Combine(outDir, "pvfUtility.dll");
string outSvc = Path.Combine(outDir, "PvfCode.Services.dll");
Directory.CreateDirectory(outDir);

static void CheckSha256(string path, string expected)
{
    using var f = File.OpenRead(path);
    var actual = Convert.ToHexString(SHA256.HashData(f));
    if (actual != expected)
        throw new InvalidDataException($"Unexpected SHA256 for {path}: {actual} != {expected}");
}

CheckSha256(srcPvf, ExpectedPvfUtilityHash);
CheckSha256(srcSvc, ExpectedServicesHash);

var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(searchDir);
resolver.AddSearchDirectory(Path.GetDirectoryName(helperDll)!);
var readerParams = new ReaderParameters { AssemblyResolver = resolver };

// ===================== PATCH A: PvfCode.Services.dll =====================
using (var svcAsm = AssemblyDefinition.ReadAssembly(srcSvc, readerParams))
{
    var cn = svcAsm.MainModule.GetType("Cn100Outer.Cn100")
        ?? throw new InvalidDataException("Missing Cn100Outer.Cn100 in PvfCode.Services.dll");
    var setAppName = cn.Methods.Single(m => m.Name == "SetAppName");
    int count = 0;
    foreach (var ins in setAppName.Body.Instructions)
    {
        if (ins.OpCode == OpCodes.Ldstr && (string)ins.Operand == "pvfUtility_2022_2026.09")
        {
            ins.Operand = NewAppName;
            count++;
        }
    }
    if (count == 0)
        throw new InvalidDataException("No old app name found in Cn100::SetAppName");
    svcAsm.Write(outSvc);
    Console.WriteLine($"Patched PvfCode.Services.dll: replaced {count} string(s) in Cn100::SetAppName");
}

// Verify PvfCode.Services.dll
using (var vSvc = AssemblyDefinition.ReadAssembly(outSvc, readerParams))
{
    var strs = vSvc.MainModule.GetType("Cn100Outer.Cn100").Methods.Single(m => m.Name == "SetAppName")
        .Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr).Select(i => (string)i.Operand).ToList();
    if (!strs.Contains(NewAppName) || strs.Contains("pvfUtility_2022_2026.09"))
        throw new InvalidDataException($"Services verification failed: [{string.Join(", ", strs)}]");
    using var fs = File.OpenRead(outSvc);
    Console.WriteLine($"Verified out\\PvfCode.Services.dll SHA256: {Convert.ToHexString(SHA256.HashData(fs))}");
}

// ===================== PATCH B: pvfUtility.dll =====================
using (var targetAsm = AssemblyDefinition.ReadAssembly(srcPvf, readerParams))
using (var helperAsm = AssemblyDefinition.ReadAssembly(helperDll, readerParams))
{
    var targetMod = targetAsm.MainModule;
    var helperMod = helperAsm.MainModule;

    // 1. Update AssemblyProduct & AssemblyTitle attributes
    int attrUpdated = 0;
    foreach (var ca in targetAsm.CustomAttributes)
    {
        if (ca.AttributeType.Name is "AssemblyProductAttribute" or "AssemblyTitleAttribute")
        {
            if (ca.ConstructorArguments.Count == 1 && ca.ConstructorArguments[0].Value is string s && s == "pvfUtility_2022_2026.09")
            {
                ca.ConstructorArguments[0] = new CustomAttributeArgument(ca.ConstructorArguments[0].Type, NewAppName);
                attrUpdated++;
            }
        }
    }
    Console.WriteLine($"Updated {attrUpdated} assembly metadata attribute(s) -> {NewAppName}");

    // 2. Update MainWindowViewModel..ctor
    var mvm = targetMod.GetType("PvfCode.ViewModels.MainWindowViewModel")
        ?? throw new InvalidDataException("Missing MainWindowViewModel");
    int mvmCount = 0;
    foreach (var ins in mvm.Methods.Single(m => m.IsConstructor && !m.IsStatic).Body.Instructions)
    {
        if (ins.OpCode == OpCodes.Ldstr && (string)ins.Operand == "pvfUtility_2022_2026.09")
        {
            ins.Operand = NewAppName;
            mvmCount++;
        }
    }
    if (mvmCount == 0)
        throw new InvalidDataException("No old app name found in MainWindowViewModel..ctor");

    // 3. Update LoggerViewModel..ctor banner
    var loggerType = targetMod.GetType("PvfCode.ViewModels.LoggerViewModel")
        ?? throw new InvalidDataException("Missing LoggerViewModel");
    int loggerBannerCount = 0;
    foreach (var ins in loggerType.Methods.Single(m => m.IsConstructor && !m.IsStatic).Body.Instructions)
    {
        if (ins.OpCode == OpCodes.Ldstr && ((string)ins.Operand).StartsWith("pvfUtility_2022_2026.09", StringComparison.Ordinal))
        {
            ins.Operand = NewBanner;
            loggerBannerCount++;
        }
    }
    if (loggerBannerCount == 0)
        throw new InvalidDataException("No old banner found in LoggerViewModel..ctor");

    // 4. Update WindowAbout..ctor version 2026.09 -> 2026.12 if present
    var about = targetMod.GetType("PvfCode.Views.WindowAbout");
    int aboutUpdated = 0;
    if (about != null)
    {
        foreach (var ctor in about.Methods.Where(m => m.IsConstructor && !m.IsStatic && m.HasBody))
        {
            foreach (var ins in ctor.Body.Instructions)
            {
                if (ins.OpCode == OpCodes.Ldstr && (string)ins.Operand == "2026.09")
                {
                    ins.Operand = "2026.12";
                    aboutUpdated++;
                }
            }
        }
    }
    Console.WriteLine($"Updated WindowAbout version strings: {aboutUpdated}");

    // 5. Clone helper types into targetMod (two-phase)
    string[] cloneNames =
    {
        "PvfCode.LoggerBarOptimizer",
        "PvfCode.LoggerAppendWork"
    };

    var typeMap = new Dictionary<string, TypeDefinition>(StringComparer.Ordinal);
    var fieldMap = new Dictionary<string, FieldDefinition>(StringComparer.Ordinal);
    var methodMap = new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);

    AssemblyNameReference MapAsmRef(AssemblyNameReference srcRef)
    {
        var existing = targetMod.AssemblyReferences.FirstOrDefault(r => string.Equals(r.Name, srcRef.Name, StringComparison.Ordinal));
        if (existing != null) return existing;
        var copy = new AssemblyNameReference(srcRef.Name, srcRef.Version)
        {
            Culture = srcRef.Culture,
            PublicKeyToken = srcRef.PublicKeyToken,
            Attributes = srcRef.Attributes
        };
        targetMod.AssemblyReferences.Add(copy);
        return copy;
    }

    TypeReference MapType(TypeReference src)
    {
        if (src == null) return null;
        if (src is ByReferenceType br) return new ByReferenceType(MapType(br.ElementType));
        if (src is ArrayType at) return new ArrayType(MapType(at.ElementType), at.Rank);
        if (src is GenericParameter gp) return gp;
        if (src is GenericInstanceType git)
        {
            var mapped = new GenericInstanceType(MapType(git.ElementType));
            foreach (var ga in git.GenericArguments)
                mapped.GenericArguments.Add(MapType(ga));
            return mapped;
        }

        var scopeName = src.Scope?.Name;
        if (scopeName != null && scopeName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            scopeName = scopeName[..^4];

        if (scopeName == "NotifyHelper" && typeMap.TryGetValue(src.FullName, out var clonedTd))
            return clonedTd;

        if (scopeName == "pvfUtility")
        {
            var existingTd = targetMod.GetType(src.FullName);
            if (existingTd != null) return existingTd;
            var resolved = src.Resolve();
            if (resolved != null)
            {
                var t = targetMod.GetType(resolved.FullName.Replace('+', '/'));
                if (t != null) return t;
            }
            throw new InvalidDataException($"Cannot map pvfUtility type: {src.FullName}");
        }

        var imported = targetMod.ImportReference(src);
        if (imported.Scope is AssemblyNameReference anr)
        {
            var targetRef = MapAsmRef(anr);
            if (!ReferenceEquals(imported.Scope, targetRef))
                imported.Scope = targetRef;
        }
        return imported;
    }

    FieldReference MapField(FieldReference src)
    {
        var decl = src.DeclaringType;
        var scopeName = decl.Scope?.Name;
        if (scopeName != null && scopeName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            scopeName = scopeName[..^4];

        if (scopeName == "NotifyHelper" && fieldMap.TryGetValue(src.FullName, out var clonedFd))
            return clonedFd;

        if (scopeName == "pvfUtility")
        {
            var td = (TypeDefinition)MapType(decl);
            return td.Fields.First(f => f.Name == src.Name);
        }

        return new FieldReference(src.Name, MapType(src.FieldType), MapType(decl));
    }

    MethodReference MapMethod(MethodReference src)
    {
        if (src is GenericInstanceMethod gim)
        {
            var res = new GenericInstanceMethod(MapMethod(gim.ElementMethod));
            foreach (var ga in gim.GenericArguments)
                res.GenericArguments.Add(MapType(ga));
            return res;
        }

        var decl = src.DeclaringType;
        var scopeName = decl.Scope?.Name;
        if (scopeName != null && scopeName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            scopeName = scopeName[..^4];

        if (scopeName == "NotifyHelper" && methodMap.TryGetValue(src.FullName, out var clonedMd))
            return clonedMd;

        if (scopeName == "pvfUtility")
        {
            var td = (TypeDefinition)MapType(decl);
            return td.Methods.First(m =>
                m.Name == src.Name &&
                m.Parameters.Count == src.Parameters.Count &&
                m.Parameters.Select((p, i) => p.ParameterType.FullName == src.Parameters[i].ParameterType.FullName).All(b => b));
        }

        var mr = new MethodReference(src.Name, MapType(src.ReturnType), MapType(decl))
        {
            HasThis = src.HasThis,
            ExplicitThis = src.ExplicitThis,
            CallingConvention = src.CallingConvention
        };
        foreach (var p in src.Parameters)
            mr.Parameters.Add(new ParameterDefinition(p.Name, p.Attributes, p.ParameterType is GenericParameter ? p.ParameterType : MapType(p.ParameterType)));
        foreach (var gp in src.GenericParameters)
            mr.GenericParameters.Add(new GenericParameter(gp.Name, mr));
        return mr;
    }

    foreach (var name in cloneNames)
    {
        var old = targetMod.GetType(name);
        if (old != null) targetMod.Types.Remove(old);
        var srcTd = helperMod.GetType(name) ?? throw new InvalidDataException($"Missing helper type: {name}");
        var newTd = new TypeDefinition(srcTd.Namespace, srcTd.Name, srcTd.Attributes);
        targetMod.Types.Add(newTd);
        typeMap[srcTd.FullName] = newTd;
    }

    foreach (var name in cloneNames)
    {
        var srcTd = helperMod.GetType(name)!;
        var dstTd = typeMap[srcTd.FullName];
        dstTd.BaseType = MapType(srcTd.BaseType);

        foreach (var sf in srcTd.Fields)
        {
            var df = new FieldDefinition(sf.Name, sf.Attributes, MapType(sf.FieldType));
            if (sf.HasConstant) df.Constant = sf.Constant;
            dstTd.Fields.Add(df);
            fieldMap[sf.FullName] = df;
        }

        foreach (var sm in srcTd.Methods)
        {
            var dm = new MethodDefinition(sm.Name, sm.Attributes, MapType(sm.ReturnType))
            {
                ImplAttributes = sm.ImplAttributes,
                HasThis = sm.HasThis,
                ExplicitThis = sm.ExplicitThis,
                CallingConvention = sm.CallingConvention
            };
            foreach (var sp in sm.Parameters)
                dm.Parameters.Add(new ParameterDefinition(sp.Name, sp.Attributes, MapType(sp.ParameterType)));
            dstTd.Methods.Add(dm);
            methodMap[sm.FullName] = dm;
        }
    }

    foreach (var name in cloneNames)
    {
        var srcTd = helperMod.GetType(name)!;
        foreach (var sm in srcTd.Methods)
        {
            if (!sm.HasBody) continue;
            var dm = methodMap[sm.FullName];
            var sb = sm.Body;
            var db = dm.Body;
            db.InitLocals = sb.InitLocals;
            db.MaxStackSize = sb.MaxStackSize;

            foreach (var sv in sb.Variables)
                db.Variables.Add(new VariableDefinition(MapType(sv.VariableType)));

            var insMap = new Dictionary<Instruction, Instruction>();
            var il = db.GetILProcessor();
            foreach (var si in sb.Instructions)
            {
                Instruction di = si.Operand switch
                {
                    null => il.Create(si.OpCode),
                    TypeReference tr => il.Create(si.OpCode, MapType(tr)),
                    FieldReference fr => il.Create(si.OpCode, MapField(fr)),
                    MethodReference mr => il.Create(si.OpCode, MapMethod(mr)),
                    VariableDefinition vd => il.Create(si.OpCode, db.Variables[vd.Index]),
                    ParameterDefinition pd => il.Create(si.OpCode, dm.Parameters[pd.Index]),
                    string s => il.Create(si.OpCode, s),
                    int iv => il.Create(si.OpCode, iv),
                    long lv => il.Create(si.OpCode, lv),
                    sbyte sbv => il.Create(si.OpCode, sbv),
                    byte bv => il.Create(si.OpCode, bv),
                    float fv => il.Create(si.OpCode, fv),
                    double dv => il.Create(si.OpCode, dv),
                    Instruction => il.Create(si.OpCode, Instruction.Create(OpCodes.Nop)),
                    Instruction[] arr => il.Create(si.OpCode, new Instruction[arr.Length]),
                    _ => throw new NotSupportedException($"Unsupported operand {si.Operand.GetType().FullName} in {sm.FullName}")
                };
                insMap[si] = di;
                il.Append(di);
            }

            for (int i = 0; i < sb.Instructions.Count; i++)
            {
                var si = sb.Instructions[i];
                var di = db.Instructions[i];
                if (si.Operand is Instruction target) di.Operand = insMap[target];
                else if (si.Operand is Instruction[] targets) di.Operand = targets.Select(t => insMap[t]).ToArray();
            }

            foreach (var seh in sb.ExceptionHandlers)
            {
                db.ExceptionHandlers.Add(new ExceptionHandler(seh.HandlerType)
                {
                    TryStart = seh.TryStart != null ? insMap[seh.TryStart] : null,
                    TryEnd = seh.TryEnd != null ? insMap[seh.TryEnd] : null,
                    HandlerStart = seh.HandlerStart != null ? insMap[seh.HandlerStart] : null,
                    HandlerEnd = seh.HandlerEnd != null ? insMap[seh.HandlerEnd] : null,
                    FilterStart = seh.FilterStart != null ? insMap[seh.FilterStart] : null,
                    CatchType = seh.CatchType != null ? MapType(seh.CatchType) : null
                });
            }
        }
    }

    // 6. Rewrite LoggerViewModel.AppedText(string) & ClearMessage()
    var optTd = typeMap["PvfCode.LoggerBarOptimizer"];
    var mAppend = optTd.Methods.Single(m => m.Name == "AppendFormatted");
    var mClear = optTd.Methods.Single(m => m.Name == "ClearWithBanner");

    void ResetBody(MethodDefinition m)
    {
        m.Body.Instructions.Clear();
        m.Body.Variables.Clear();
        m.Body.ExceptionHandlers.Clear();
        m.Body.InitLocals = false;
    }

    var appedText = loggerType.Methods.Single(m => m.Name == "AppedText" && m.Parameters.Count == 1);
    ResetBody(appedText);
    {
        var il = appedText.Body.GetILProcessor();
        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Ldarg_1));
        il.Append(il.Create(OpCodes.Call, mAppend));
        il.Append(il.Create(OpCodes.Ret));
    }

    var clearMsg = loggerType.Methods.Single(m => m.Name == "ClearMessage" && m.Parameters.Count == 0);
    ResetBody(clearMsg);
    {
        var il = clearMsg.Body.GetILProcessor();
        il.Append(il.Create(OpCodes.Ldarg_0));
        il.Append(il.Create(OpCodes.Call, mClear));
        il.Append(il.Create(OpCodes.Ret));
    }

    targetAsm.Write(outPvf);
    Console.WriteLine($"Wrote patched pvfUtility.dll: {outPvf}");
}

// Verify pvfUtility.dll
using (var vAsm = AssemblyDefinition.ReadAssembly(outPvf, readerParams))
{
    var vMod = vAsm.MainModule;
    // Check no remaining "pvfUtility_2022_2026.09" in IL strings
    foreach (var t in vMod.GetTypes())
    {
        foreach (var m in t.Methods)
        {
            if (!m.HasBody) continue;
            foreach (var ins in m.Body.Instructions)
            {
                if (ins.OpCode == OpCodes.Ldstr && ((string)ins.Operand).Contains("pvfUtility_2022_2026.09", StringComparison.Ordinal))
                    throw new InvalidDataException($"Old name still present in {t.FullName}::{m.Name}: {ins.Operand}");
            }
        }
    }
    // Check assembly attributes
    foreach (var ca in vAsm.CustomAttributes)
    {
        if (ca.AttributeType.Name is "AssemblyProductAttribute" or "AssemblyTitleAttribute")
            Console.WriteLine($"Verified [AsmAttr] {ca.AttributeType.Name}({ca.ConstructorArguments[0].Value})");
    }
    // Check helper types
    foreach (var n in new[] { "PvfCode.LoggerBarOptimizer", "PvfCode.LoggerAppendWork" })
    {
        var td = vMod.GetType(n) ?? throw new InvalidDataException($"Missing cloned type: {n}");
        Console.WriteLine($"Verified type: {td.FullName} (fields={td.Fields.Count}, methods={td.Methods.Count})");
    }
    // Check startpage.html & SplashScreen preserved
    var spRes = vMod.Resources.OfType<EmbeddedResource>().FirstOrDefault(r => r.Name == "startpage.html")
        ?? throw new InvalidDataException("startpage.html missing!");
    Console.WriteLine($"Verified startpage.html preserved: {spRes.GetResourceData().Length} bytes");
    var splashStrs = vMod.GetType("PvfCode.SplashScreen.PvfCodeSplashScreenWindow")
        .Methods.Single(m => m.IsConstructor && !m.IsStatic).Body.Instructions
        .Where(i => i.OpCode == OpCodes.Ldstr).Select(i => (string)i.Operand).ToList();
    Console.WriteLine($"Verified SplashScreen strings: [{string.Join(", ", splashStrs)}]");
    using var fs = File.OpenRead(outPvf);
    Console.WriteLine($"Verified out\\pvfUtility.dll SHA256: {Convert.ToHexString(SHA256.HashData(fs))}");
}
