using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;

const string ExpectedBaselineHash = "1FBF978A69AC68DCAD100BB622853564E91DD7B46E62FECA2BB12BE0765E2401";

string searchDir = @"D:\Deepseek\PVFut\_splash_patch\extracted";
string srcPvf = Path.Combine(searchDir, "pvfUtility.dll");
string helperDll = @"D:\Deepseek\PVFut\_splash_patch\helper\bin\Release\net6.0-windows\DynamicSplashHelper.dll";
string outPvf = @"D:\Deepseek\PVFut\_splash_patch\out\pvfUtility.dll";
Directory.CreateDirectory(Path.GetDirectoryName(outPvf)!);

using (var f = File.OpenRead(srcPvf))
{
    var actual = Convert.ToHexString(SHA256.HashData(f));
    if (actual != ExpectedBaselineHash)
        throw new InvalidDataException($"Unexpected baseline pvfUtility.dll SHA256: {actual}");
}

var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(searchDir);
resolver.AddSearchDirectory(Path.GetDirectoryName(helperDll)!);
var readerParams = new ReaderParameters { AssemblyResolver = resolver };

using var targetAsm = AssemblyDefinition.ReadAssembly(srcPvf, readerParams);
using var helperAsm = AssemblyDefinition.ReadAssembly(helperDll, readerParams);
var targetMod = targetAsm.MainModule;
var helperMod = helperAsm.MainModule;

string[] cloneNames =
{
    "PvfCode.DynamicSplashCanvas",
    "PvfCode.DynamicSplashBuilder"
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

    if (scopeName == "DynamicSplashHelper" && typeMap.TryGetValue(src.FullName, out var clonedTd))
        return clonedTd;

    if (scopeName == "pvfUtility")
    {
        var existingTd = targetMod.GetType(src.FullName);
        if (existingTd != null) return existingTd;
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

    if (scopeName == "DynamicSplashHelper" && fieldMap.TryGetValue(src.FullName, out var clonedFd))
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

    if (scopeName == "DynamicSplashHelper" && methodMap.TryGetValue(src.FullName, out var clonedMd))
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

// Phase 1: create TypeDefinition shells
foreach (var name in cloneNames)
{
    var old = targetMod.GetType(name);
    if (old != null) targetMod.Types.Remove(old);
    var srcTd = helperMod.GetType(name) ?? throw new InvalidDataException($"Missing helper type: {name}");
    var newTd = new TypeDefinition(srcTd.Namespace, srcTd.Name, srcTd.Attributes);
    targetMod.Types.Add(newTd);
    typeMap[srcTd.FullName] = newTd;
}

// Phase 2: set base types, fields, method signatures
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

// Phase 3: clone IL method bodies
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

// Inject DynamicSplashBuilder.Build(this) into PvfCodeSplashScreenWindow..ctor()
var splashType = targetMod.GetType("PvfCode.SplashScreen.PvfCodeSplashScreenWindow")
    ?? throw new InvalidDataException("Missing PvfCode.SplashScreen.PvfCodeSplashScreenWindow");
var splashCtor = splashType.Methods.Single(m => m.IsConstructor && !m.IsStatic);
var buildMethod = typeMap["PvfCode.DynamicSplashBuilder"].Methods.Single(m => m.Name == "Build");
{
    var il = splashCtor.Body.GetILProcessor();
    var retIns = splashCtor.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret);
    il.InsertBefore(retIns, il.Create(OpCodes.Ldarg_0));
    il.InsertBefore(retIns, il.Create(OpCodes.Call, buildMethod));
}

targetAsm.Write(outPvf);

// Re-read & verify
using var verify = AssemblyDefinition.ReadAssembly(outPvf, readerParams);
var vMod = verify.MainModule;
foreach (var n in cloneNames)
{
    var td = vMod.GetType(n) ?? throw new InvalidDataException($"Missing cloned type: {n}");
    Console.WriteLine($"Verified type: {td.FullName} (fields={td.Fields.Count}, methods={td.Methods.Count})");
}
var vCtor = vMod.GetType("PvfCode.SplashScreen.PvfCodeSplashScreenWindow").Methods.Single(m => m.IsConstructor && !m.IsStatic);
bool hasBuildCall = vCtor.Body.Instructions.Any(i => i.Operand is MethodReference mr && mr.Name == "Build" && mr.DeclaringType.FullName == "PvfCode.DynamicSplashBuilder");
if (!hasBuildCall)
    throw new InvalidDataException("Verification failed: Build call missing from SplashScreen..ctor");
Console.WriteLine("Verified DynamicSplashBuilder.Build call injected in PvfCodeSplashScreenWindow..ctor");

var vRes = vMod.Resources.OfType<EmbeddedResource>().FirstOrDefault(r => r.Name == "startpage.html");
Console.WriteLine($"Verified startpage.html preserved: {(vRes != null ? vRes.GetResourceData().Length : -1)} bytes");
Console.WriteLine($"Verified LoggerBarOptimizer preserved: {vMod.GetType("PvfCode.LoggerBarOptimizer") != null}");
var vProduct = verify.CustomAttributes.FirstOrDefault(ca => ca.AttributeType.Name == "AssemblyProductAttribute")?.ConstructorArguments[0].Value;
Console.WriteLine($"Verified AssemblyProduct: {vProduct}");
using var fs = File.OpenRead(outPvf);
Console.WriteLine($"Patched pvfUtility.dll SHA256: {Convert.ToHexString(SHA256.HashData(fs))}");
