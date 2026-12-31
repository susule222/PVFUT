using System.IO.Compression;
using System.Text;
using System.Text.Json;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace SpeedOptTool;

internal static partial class Program
{
    // .NET single-file bundle signature (32 bytes)
    private static readonly byte[] BundleSig = new byte[]
    {
        0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38,
        0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
        0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18,
        0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae
    };

    public sealed class BundleEntryInfo
    {
        public long Offset { get; set; }
        public long Size { get; set; }
        public long CompressedSize { get; set; }
        public byte Type { get; set; }
        public string RelativePath { get; set; } = "";
        public int Alignment { get; set; }
    }

    public sealed class BundleManifestInfo
    {
        public uint MajorVersion { get; set; }
        public uint MinorVersion { get; set; }
        public string BundleId { get; set; } = "";
        public long SigOffset { get; set; }
        public long HeaderOffset { get; set; }
        public long DepsOffset { get; set; }
        public long DepsSize { get; set; }
        public long RuntimeConfigOffset { get; set; }
        public long RuntimeConfigSize { get; set; }
        public ulong Flags { get; set; }
        public long ApphostEnd { get; set; }
        public List<BundleEntryInfo> Entries { get; set; } = new();
    }

    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: SpeedOptTool <extract|publicize|patch|repack|verify-bundle> ...");
            return 1;
        }

        try
        {
            switch (args[0])
            {
                case "extract":
                    Extract(args[1], args[2]);
                    return 0;
                case "publicize":
                    Publicize(args[1], args[2]);
                    return 0;
                case "patch":
                    PatchAll(args[1], args[2], args[3]);
                    return 0;
                case "repack":
                    Repack(args[1], args[2], args[3], args[4], args[5]);
                    return 0;
                case "verify-bundle":
                    VerifyBundle(args[1]);
                    return 0;
                case "check-refs":
                    CheckRefs(args[1]);
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown command: {args[0]}");
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 2;
        }
    }

    private static long FindSignature(FileStream fs)
    {
        fs.Seek(0, SeekOrigin.Begin);
        byte[] buf = new byte[4 * 1024 * 1024];
        long pos = 0;
        while (true)
        {
            int read = fs.Read(buf, 0, buf.Length);
            if (read < BundleSig.Length) return -1;
            int idx = buf.AsSpan(0, read).IndexOf(BundleSig);
            if (idx >= 0) return pos + idx;
            if (read < buf.Length) return -1;
            pos += read - BundleSig.Length + 1;
            fs.Seek(pos, SeekOrigin.Begin);
        }
    }

    private static int Read7BitEncodedInt(BinaryReader br)
    {
        int result = 0;
        int shift = 0;
        while (true)
        {
            byte b = br.ReadByte();
            result |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) return result;
            shift += 7;
        }
    }

    private static void Write7BitEncodedInt(BinaryWriter bw, int value)
    {
        uint v = (uint)value;
        while (v >= 0x80)
        {
            bw.Write((byte)(v | 0x80));
            v >>= 7;
        }
        bw.Write((byte)v);
    }

    private static string ReadBundleString(BinaryReader br)
    {
        int len = Read7BitEncodedInt(br);
        byte[] bytes = br.ReadBytes(len);
        return Encoding.UTF8.GetString(bytes);
    }

    private static void WriteBundleString(BinaryWriter bw, string s)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(s);
        Write7BitEncodedInt(bw, bytes.Length);
        bw.Write(bytes);
    }

    private static int InferAlignment(long offset)
    {
        if (offset == 0) return 1;
        foreach (int a in new[] { 4096, 16, 1 })
        {
            if (offset % a == 0) return a;
        }
        return 1;
    }

    private static BundleManifestInfo ReadManifest(FileStream fs)
    {
        long sigOff = FindSignature(fs);
        if (sigOff < 0) throw new InvalidDataException("Bundle signature not found.");
        fs.Seek(sigOff - 8, SeekOrigin.Begin);
        using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
        long hdrOff = br.ReadInt64();
        fs.Seek(hdrOff, SeekOrigin.Begin);

        var info = new BundleManifestInfo
        {
            MajorVersion = br.ReadUInt32(),
            MinorVersion = br.ReadUInt32(),
        };
        int fileCount = br.ReadInt32();
        info.BundleId = ReadBundleString(br);
        info.SigOffset = sigOff;
        info.HeaderOffset = hdrOff;
        if (info.MajorVersion >= 2)
        {
            info.DepsOffset = br.ReadInt64();
            info.DepsSize = br.ReadInt64();
            info.RuntimeConfigOffset = br.ReadInt64();
            info.RuntimeConfigSize = br.ReadInt64();
            info.Flags = br.ReadUInt64();
        }
        long minOffset = long.MaxValue;
        for (int i = 0; i < fileCount; i++)
        {
            long off = br.ReadInt64();
            long sz = br.ReadInt64();
            long csz = info.MajorVersion >= 6 ? br.ReadInt64() : 0;
            byte ftype = br.ReadByte();
            string relPath = ReadBundleString(br);
            if (off < minOffset) minOffset = off;
            info.Entries.Add(new BundleEntryInfo
            {
                Offset = off,
                Size = sz,
                CompressedSize = csz,
                Type = ftype,
                RelativePath = relPath,
                Alignment = (ftype == 1 && csz == 0) || ftype == 2 ? InferAlignment(off) : 1
            });
        }
        info.ApphostEnd = minOffset;
        return info;
    }

    private static void Extract(string exePath, string outDir)
    {
        Directory.CreateDirectory(outDir);
        string filesDir = Path.Combine(outDir, "files");
        Directory.CreateDirectory(filesDir);

        using var fs = File.OpenRead(exePath);
        var manifest = ReadManifest(fs);
        Console.WriteLine($"Bundle v{manifest.MajorVersion}.{manifest.MinorVersion}, id={manifest.BundleId}, files={manifest.Entries.Count}, sig=0x{manifest.SigOffset:x}, hdr=0x{manifest.HeaderOffset:x}, apphostEnd=0x{manifest.ApphostEnd:x}, flags=0x{manifest.Flags:x}");

        // Save apphost stub
        string apphostPath = Path.Combine(outDir, "apphost.bin");
        fs.Seek(0, SeekOrigin.Begin);
        CopyRange(fs, apphostPath, manifest.ApphostEnd);

        foreach (var e in manifest.Entries)
        {
            string dst = Path.Combine(filesDir, e.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            fs.Seek(e.Offset, SeekOrigin.Begin);
            if (e.CompressedSize > 0)
            {
                byte[] comp = new byte[e.CompressedSize];
                ReadExact(fs, comp);
                using var ms = new MemoryStream(comp);
                using var ds = new DeflateStream(ms, CompressionMode.Decompress);
                using var outFs = File.Create(dst);
                ds.CopyTo(outFs);
                if (outFs.Length != e.Size)
                    throw new InvalidDataException($"Size mismatch for {e.RelativePath}: got {outFs.Length}, expected {e.Size}");
            }
            else
            {
                CopyRange(fs, dst, e.Size);
            }
        }

        string manifestJson = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(outDir, "manifest.json"), manifestJson);
        Console.WriteLine($"Extracted {manifest.Entries.Count} files to {filesDir}");
    }

    private static void CheckRefs(string dir)
    {
        foreach (var fn in new[] { "PvfCode.Models.dll", "PvfCode.Services.dll", "pvfUtility.dll" })
        {
            using var m = ModuleDefMD.Load(Path.Combine(dir, fn));
            Console.WriteLine($"=== {fn} ===");
            foreach (var mr in m.GetModuleRefs())
                if (mr.Name.String.Contains("SpeedOpt") || mr.Name.String.Contains("Pvf"))
                    Console.WriteLine($"  ModuleRef: {mr.Name}");
            foreach (var ar in m.GetAssemblyRefs())
                if (ar.Name.String.Contains("SpeedOpt"))
                    Console.WriteLine($"  AssemblyRef: {ar.FullName}");
            foreach (var tr in m.GetTypeRefs())
                if (tr.FullName.Contains("SpeedOpt") || tr.ResolutionScope is ModuleRef)
                    Console.WriteLine($"  TypeRef: {tr.FullName} scope={tr.ResolutionScope.GetType().Name}({tr.ResolutionScope.Name})");
            foreach (var mem in m.GetMemberRefs())
                if (mem.Class is ModuleRef mr2 && mr2.Name.String.Contains("SpeedOpt"))
                    Console.WriteLine($"  MemberRef on ModuleRef: {mem.FullName}");
            // Check TypeSpecs / ExportedTypes / ImplMap
            if (m.TablesStream.ModuleRefTable.Rows > 0)
            {
                foreach (var mr in m.GetModuleRefs())
                    if (mr.Name.String.Contains("SpeedOpt"))
                        Console.WriteLine($"  BAD ModuleRef rid={mr.Rid}: {mr.Name}");
            }
        }
    }

    private static void VerifyBundle(string exePath)
    {
        using var fs = File.OpenRead(exePath);
        var manifest = ReadManifest(fs);
        Console.WriteLine($"Verifying bundle v{manifest.MajorVersion}.{manifest.MinorVersion}, id={manifest.BundleId}, files={manifest.Entries.Count}, fileLen={fs.Length}, hdr={manifest.HeaderOffset:#x}");
        foreach (var e in manifest.Entries)
        {
            if (e.Offset < manifest.ApphostEnd || e.Offset + (e.CompressedSize > 0 ? e.CompressedSize : e.Size) > manifest.HeaderOffset)
                throw new InvalidDataException($"Out of bounds entry: {e.RelativePath} off={e.Offset:#x} sz={e.Size} csz={e.CompressedSize}");
            fs.Seek(e.Offset, SeekOrigin.Begin);
            if (e.CompressedSize > 0)
            {
                byte[] comp = new byte[e.CompressedSize];
                ReadExact(fs, comp);
                using var ms = new MemoryStream(comp);
                using var ds = new DeflateStream(ms, CompressionMode.Decompress);
                byte[] buf = new byte[65536];
                long total = 0;
                int r;
                while ((r = ds.Read(buf, 0, buf.Length)) > 0) total += r;
                if (total != e.Size)
                    throw new InvalidDataException($"Decompressed size mismatch for {e.RelativePath}: {total} != {e.Size}");
            }
        }
        // Check deps & runtimeconfig match entries
        var deps = manifest.Entries.FirstOrDefault(x => x.Type == 3);
        var rc = manifest.Entries.FirstOrDefault(x => x.Type == 4);
        if (deps == null || deps.Offset != manifest.DepsOffset || deps.Size != manifest.DepsSize)
            throw new InvalidDataException("deps.json offset/size mismatch in manifest header.");
        if (rc == null || rc.Offset != manifest.RuntimeConfigOffset || rc.Size != manifest.RuntimeConfigSize)
            throw new InvalidDataException("runtimeconfig.json offset/size mismatch in manifest header.");
        Console.WriteLine($"OK: all {manifest.Entries.Count} entries verified cleanly.");
    }

    private static void Publicize(string extractedFilesDir, string outRefDir)
    {
        Directory.CreateDirectory(outRefDir);
        string[] targets =
        {
            "PvfCode.Models.dll",
            "PvfCode.Services.dll",
            "pvfUtility.dll",
            "Utools.dll",
            "Collections.Pooled.dll",
            "PvfCode.Dot.dll",
            "PvfCode.LoggerBase.dll",
            "PvfUtility.FullFix.Compat.dll"
        };

        var resolver = new AssemblyResolver();
        resolver.PreSearchPaths.Add(extractedFilesDir);
        var modCtx = new ModuleContext(resolver);

        foreach (var file in targets)
        {
            string src = Path.Combine(extractedFilesDir, file);
            if (!File.Exists(src)) continue;
            using var mod = ModuleDefMD.Load(src, modCtx);
            foreach (var type in mod.GetTypes())
            {
                if (type.IsNested)
                {
                    type.Attributes = (type.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedPublic;
                }
                else
                {
                    type.Attributes = (type.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.Public;
                }

                foreach (var field in type.Fields)
                {
                    if (field.IsPrivate || field.IsFamily || field.IsAssembly || field.IsFamilyOrAssembly || field.IsFamilyAndAssembly)
                        field.Access = FieldAttributes.Public;
                    // Allow writing readonly fields if needed? No, leave InitOnly intact unless needed.
                }

                foreach (var method in type.Methods)
                {
                    if (!method.IsPublic)
                        method.Access = MethodAttributes.Public;
                    if (method.HasBody && !method.IsRuntimeSpecialName)
                    {
                        method.Body = new CilBody();
                        method.Body.Instructions.Add(OpCodes.Ldnull.ToInstruction());
                        method.Body.Instructions.Add(OpCodes.Throw.ToInstruction());
                    }
                    else if (method.HasBody)
                    {
                        // Keep simple valid body for ctors/cctors in compile-time ref dll
                        method.Body = new CilBody();
                        method.Body.Instructions.Add(OpCodes.Ret.ToInstruction());
                    }
                }
            }

            string dst = Path.Combine(outRefDir, file);
            var writerOpts = new dnlib.DotNet.Writer.ModuleWriterOptions(mod);
            writerOpts.MetadataOptions.Flags |= dnlib.DotNet.Writer.MetadataFlags.KeepOldMaxStack;
            mod.Write(dst, writerOpts);
            Console.WriteLine($"Publicized {file} -> {dst}");
        }
    }

    private static void Repack(string extractedDir, string patchedDir, string speedOptDllPath, string outExePath, string bundleId)
    {
        string manifestPath = Path.Combine(extractedDir, "manifest.json");
        var manifest = JsonSerializer.Deserialize<BundleManifestInfo>(File.ReadAllText(manifestPath))!;
        string filesDir = Path.Combine(extractedDir, "files");
        string apphostPath = Path.Combine(extractedDir, "apphost.bin");

        // Update deps.json to register PvfUtility.SpeedOpt/1.0.0 alongside PvfUtility.FullFix.Compat/1.0.0
        string origDepsPath = Path.Combine(filesDir, "pvfUtility.deps.json");
        string patchedDepsPath = Path.Combine(patchedDir, "pvfUtility.deps.json");
        UpdateDepsJson(origDepsPath, patchedDepsPath);

        var entriesToPack = new List<(BundleEntryInfo Info, string SourcePath)>();
        foreach (var e in manifest.Entries)
        {
            string overridePath = Path.Combine(patchedDir, e.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            string srcPath = File.Exists(overridePath)
                ? overridePath
                : Path.Combine(filesDir, e.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            entriesToPack.Add((new BundleEntryInfo
            {
                RelativePath = e.RelativePath,
                Type = e.Type,
                Alignment = e.Alignment,
                CompressedSize = e.CompressedSize
            }, srcPath));
        }

        // Add PvfUtility.SpeedOpt.dll if not already present
        if (!entriesToPack.Any(x => x.Info.RelativePath.Equals("PvfUtility.SpeedOpt.dll", StringComparison.OrdinalIgnoreCase)))
        {
            entriesToPack.Add((new BundleEntryInfo
            {
                RelativePath = "PvfUtility.SpeedOpt.dll",
                Type = 1, // Assembly
                Alignment = 1,
                CompressedSize = 1 // mark as compressible
            }, speedOptDllPath));
        }
        else
        {
            for (int i = 0; i < entriesToPack.Count; i++)
            {
                if (entriesToPack[i].Info.RelativePath.Equals("PvfUtility.SpeedOpt.dll", StringComparison.OrdinalIgnoreCase))
                {
                    entriesToPack[i] = (entriesToPack[i].Info, speedOptDllPath);
                }
            }
        }

        string tmpExe = outExePath + ".tmp";
        byte[] apphost = File.ReadAllBytes(apphostPath);
        long depsOffset = 0, depsSize = 0, rcOffset = 0, rcSize = 0;
        var finalEntries = new List<BundleEntryInfo>(entriesToPack.Count);

        using (var outFs = new FileStream(tmpExe, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1024 * 1024))
        {
            outFs.Write(apphost, 0, apphost.Length);

            foreach (var (info, srcPath) in entriesToPack)
            {
                long cur = outFs.Position;
                if (info.Alignment > 1)
                {
                    long rem = cur % info.Alignment;
                    if (rem != 0)
                    {
                        long pad = info.Alignment - rem;
                        outFs.Write(new byte[pad], 0, (int)pad);
                        cur = outFs.Position;
                    }
                }

                byte[] raw = File.ReadAllBytes(srcPath);
                info.Offset = cur;
                info.Size = raw.Length;

                // Preserve compression policy: managed assemblies (type 1) that were compressed stay compressed.
                // deps.json (type 3), runtimeconfig.json (type 4), and native libs (type 2) stay uncompressed.
                bool shouldCompress = info.Type == 1 && info.CompressedSize > 0;
                if (shouldCompress)
                {
                    using var ms = new MemoryStream();
                    using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                    {
                        ds.Write(raw, 0, raw.Length);
                    }
                    byte[] comp = ms.ToArray();
                    if (comp.Length < raw.Length)
                    {
                        outFs.Write(comp, 0, comp.Length);
                        info.CompressedSize = comp.Length;
                    }
                    else
                    {
                        outFs.Write(raw, 0, raw.Length);
                        info.CompressedSize = 0;
                    }
                }
                else
                {
                    outFs.Write(raw, 0, raw.Length);
                    info.CompressedSize = 0;
                }

                if (info.Type == 3)
                {
                    depsOffset = info.Offset;
                    depsSize = info.Size;
                }
                else if (info.Type == 4)
                {
                    rcOffset = info.Offset;
                    rcSize = info.Size;
                }

                finalEntries.Add(info);
            }

            long headerOffset = outFs.Position;
            using (var bw = new BinaryWriter(outFs, Encoding.UTF8, leaveOpen: true))
            {
                bw.Write(manifest.MajorVersion);
                bw.Write(manifest.MinorVersion);
                bw.Write(finalEntries.Count);
                WriteBundleString(bw, bundleId);
                bw.Write(depsOffset);
                bw.Write(depsSize);
                bw.Write(rcOffset);
                bw.Write(rcSize);
                bw.Write(manifest.Flags);

                foreach (var e in finalEntries)
                {
                    bw.Write(e.Offset);
                    bw.Write(e.Size);
                    if (manifest.MajorVersion >= 6)
                        bw.Write(e.CompressedSize);
                    bw.Write(e.Type);
                    WriteBundleString(bw, e.RelativePath);
                }
                bw.Flush();
            }

            // Patch header offset right before the signature in the apphost
            outFs.Seek(manifest.SigOffset - 8, SeekOrigin.Begin);
            outFs.Write(BitConverter.GetBytes(headerOffset), 0, 8);
            outFs.Flush(flushToDisk: true);
        }

        if (File.Exists(outExePath)) File.Delete(outExePath);
        File.Move(tmpExe, outExePath);
        Console.WriteLine($"Repacked {finalEntries.Count} entries into {outExePath} ({new FileInfo(outExePath).Length:N0} bytes), bundleId={bundleId}");
    }

    private static void UpdateDepsJson(string origPath, string outPath)
    {
        string text = File.ReadAllText(origPath, Encoding.UTF8);
        if (text.Contains("PvfUtility.SpeedOpt", StringComparison.Ordinal))
        {
            File.WriteAllText(outPath, text, new UTF8Encoding(false));
            return;
        }

        const string compatTarget = "\"PvfUtility.FullFix.Compat/1.0.0\": {";
        int idxTarget = text.IndexOf(compatTarget, StringComparison.Ordinal);
        if (idxTarget < 0) throw new InvalidDataException("Could not find PvfUtility.FullFix.Compat/1.0.0 in deps.json");

        // Parse and modify via JsonNode for safety & clean formatting
        var root = System.Text.Json.Nodes.JsonNode.Parse(text)!.AsObject();
        var targets = root["targets"]!.AsObject();
        foreach (var kv in targets)
        {
            var tgtObj = kv.Value!.AsObject();
            if (tgtObj.TryGetPropertyValue("pvfUtility/1.0.0", out var appNode))
            {
                var deps = appNode!["dependencies"]!.AsObject();
                deps["PvfUtility.SpeedOpt"] = "1.0.0";
            }
            if (!tgtObj.ContainsKey("PvfUtility.SpeedOpt/1.0.0"))
            {
                tgtObj["PvfUtility.SpeedOpt/1.0.0"] = System.Text.Json.Nodes.JsonNode.Parse(
                    """
                    {
                      "runtime": {
                        "PvfUtility.SpeedOpt.dll": {
                          "assemblyVersion": "1.0.0.0",
                          "fileVersion": "1.0.0.0"
                        }
                      }
                    }
                    """);
            }
        }
        var libs = root["libraries"]!.AsObject();
        if (!libs.ContainsKey("PvfUtility.SpeedOpt/1.0.0"))
        {
            libs["PvfUtility.SpeedOpt/1.0.0"] = System.Text.Json.Nodes.JsonNode.Parse(
                """
                {
                  "type": "project",
                  "serviceable": false,
                  "sha512": ""
                }
                """);
        }

        string updated = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        File.WriteAllText(outPath, updated, new UTF8Encoding(false));
        Console.WriteLine($"Updated deps.json -> {outPath}");
    }

    // PatchAll is implemented in Patcher.cs

    private static void ReadExact(Stream s, byte[] buf)
    {
        int read = 0;
        while (read < buf.Length)
        {
            int n = s.Read(buf, read, buf.Length - read);
            if (n <= 0) throw new EndOfStreamException();
            read += n;
        }
    }

    private static void CopyRange(Stream src, string dstPath, long len)
    {
        using var dst = File.Create(dstPath);
        byte[] buf = new byte[1024 * 1024];
        long rem = len;
        while (rem > 0)
        {
            int n = src.Read(buf, 0, (int)Math.Min(buf.Length, rem));
            if (n <= 0) throw new EndOfStreamException();
            dst.Write(buf, 0, n);
            rem -= n;
        }
    }
}
