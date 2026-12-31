using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;

const string ExpectedBaselineHash = "1FBF978A69AC68DCAD100BB622853564E91DD7B46E62FECA2BB12BE0765E2401";

string searchDir = @"D:\Deepseek\PVFut\_no_addskill_patch\extracted";
string srcPvf = Path.Combine(searchDir, "pvfUtility.dll");
string outPvf = @"D:\Deepseek\PVFut\_no_addskill_patch\out\pvfUtility.dll";
Directory.CreateDirectory(Path.GetDirectoryName(outPvf)!);

using (var f = File.OpenRead(srcPvf))
{
    var actual = Convert.ToHexString(SHA256.HashData(f));
    if (actual != ExpectedBaselineHash)
        throw new InvalidDataException($"Unexpected baseline pvfUtility.dll SHA256: {actual}");
    Console.WriteLine($"Baseline SHA256 OK: {actual}");
}

var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(searchDir);
var readerParams = new ReaderParameters { AssemblyResolver = resolver };

using (var targetAsm = AssemblyDefinition.ReadAssembly(srcPvf, readerParams))
{
    var targetMod = targetAsm.MainModule;
    var petPreview = targetMod.GetType("PvfCode.PetPreviewInfo")
        ?? throw new InvalidDataException("Missing PvfCode.PetPreviewInfo");
    var method = petPreview.Methods.Single(m => m.Name == "GetAdditionalSkillText" && m.Parameters.Count == 2);

    var stringEmptyRef = method.Body.Instructions
        .Where(i => i.OpCode == OpCodes.Ldsfld && i.Operand is FieldReference fr && fr.Name == "Empty" && fr.DeclaringType.FullName == "System.String")
        .Select(i => (FieldReference)i.Operand)
        .FirstOrDefault();

    var body = method.Body;
    body.Instructions.Clear();
    body.Variables.Clear();
    body.ExceptionHandlers.Clear();
    body.InitLocals = false;

    var il = body.GetILProcessor();
    if (stringEmptyRef != null)
    {
        il.Append(il.Create(OpCodes.Ldsfld, stringEmptyRef));
        Console.WriteLine($"Using existing FieldReference: {stringEmptyRef.FullName}");
    }
    else
    {
        il.Append(il.Create(OpCodes.Ldstr, string.Empty));
        Console.WriteLine("Fallback to ldstr \"\"");
    }
    il.Append(il.Create(OpCodes.Ret));

    targetAsm.Write(outPvf);
    Console.WriteLine($"Wrote patched DLL: {outPvf}");
}

// Verify patched assembly
using (var vAsm = AssemblyDefinition.ReadAssembly(outPvf, readerParams))
{
    var vMod = vAsm.MainModule;
    var vPet = vMod.GetType("PvfCode.PetPreviewInfo")
        ?? throw new InvalidDataException("Missing PvfCode.PetPreviewInfo in patched DLL");

    var vAdd = vPet.Methods.Single(m => m.Name == "GetAdditionalSkillText" && m.Parameters.Count == 2);
    if (vAdd.Body.Instructions.Count != 2)
        throw new InvalidDataException($"Expected 2 instructions in GetAdditionalSkillText, got {vAdd.Body.Instructions.Count}");
    var firstOp = vAdd.Body.Instructions[0].OpCode;
    if (firstOp != OpCodes.Ldsfld && firstOp != OpCodes.Ldstr)
        throw new InvalidDataException($"Unexpected first opcode: {firstOp}");
    if (vAdd.Body.Instructions[1].OpCode != OpCodes.Ret)
        throw new InvalidDataException($"Unexpected second opcode: {vAdd.Body.Instructions[1].OpCode}");
    if (vAdd.Body.ExceptionHandlers.Count != 0)
        throw new InvalidDataException($"Expected 0 exception handlers, got {vAdd.Body.ExceptionHandlers.Count}");
    Console.WriteLine($"Verified GetAdditionalSkillText: {firstOp} + ret, 0 EH");

    var vAct = vPet.Methods.Single(m => m.Name == "GetActiveSkillText" && m.Parameters.Count == 2);
    bool hasActiveHeader = vAct.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldstr && (string)i.Operand == "【主动技能】");
    if (!hasActiveHeader)
        throw new InvalidDataException("GetActiveSkillText missing 【主动技能】 header!");
    Console.WriteLine("Verified GetActiveSkillText preserved with 【主动技能】");

    if (vMod.GetType("PvfCode.LoggerBarOptimizer") == null)
        throw new InvalidDataException("Missing PvfCode.LoggerBarOptimizer!");
    Console.WriteLine("Verified PvfCode.LoggerBarOptimizer preserved");

    var spRes = vMod.Resources.OfType<EmbeddedResource>().FirstOrDefault(r => r.Name == "startpage.html")
        ?? throw new InvalidDataException("Missing startpage.html embedded resource!");
    Console.WriteLine($"Verified startpage.html preserved: {spRes.GetResourceData().Length} bytes");

    using var fs = File.OpenRead(outPvf);
    Console.WriteLine($"Patched pvfUtility.dll SHA256: {Convert.ToHexString(SHA256.HashData(fs))}");
}
