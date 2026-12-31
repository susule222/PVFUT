using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using PvfCode;
using PvfCode.ViewModels.TreeFolder;
using Utools;

namespace PvfUtility.SpeedOpt;

public static class UiTreeAndCacheOpt
{
    public static Task CreateTreeTaskAsync(
        TreeGroup tg,
        IEnumerable<string> fileList,
        PvfGroup pvf,
        ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> source)
    {
        if (fileList == null || source == null)
            return Task.CompletedTask;

        // Pass 1: Bucket paths by top-level root folder (no locks, no char[] allocs).
        // Root-level files are inserted directly into source.
        var rootInner = source.jMlH4TBjN5;
        var buckets = new Dictionary<string, List<string>>(64, StringComparer.Ordinal);
        string lastRoot = null;
        List<string> lastBucket = null;

        foreach (string fullPath in fileList)
        {
            if (fullPath == null) continue;

            int firstSlash = fullPath.IndexOf('/');
            if (firstSlash < 0)
            {
                // Fallback for backslash-only paths
                firstSlash = fullPath.IndexOf('\\');
                if (firstSlash < 0)
                {
                    var leaf = new PvfTreeFile(pvf, fullPath, fullPath, isFile: true, level: 0);
                    rootInner.TryAdd(fullPath, leaf);
                    continue;
                }
            }

            ReadOnlySpan<char> rootSpan = fullPath.AsSpan(0, firstSlash);
            List<string> bucket;
            if (lastRoot != null && rootSpan.SequenceEqual(lastRoot.AsSpan()))
            {
                bucket = lastBucket;
            }
            else
            {
                string rootKey = fullPath.Substring(0, firstSlash);
                if (!buckets.TryGetValue(rootKey, out bucket))
                {
                    bucket = new List<string>(1024);
                    buckets.Add(rootKey, bucket);
                }
                lastRoot = rootKey;
                lastBucket = bucket;
            }
            bucket.Add(fullPath);
        }

        if (buckets.Count == 0)
            return Task.CompletedTask;

        // Create top-level root folder nodes sequentially in source.
        var workItems = new (string RootKey, ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> RootChildren, List<string> Paths)[buckets.Count];
        int wi = 0;
        foreach (var kv in buckets)
        {
            ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> childDict;
            if (rootInner.TryGetValue(kv.Key, out var existing))
            {
                childDict = existing.Children;
            }
            else
            {
                var folder = new PvfTreeFile(pvf, kv.Key, kv.Key, isFile: false, level: 0);
                rootInner.TryAdd(kv.Key, folder);
                childDict = folder.Children;
            }
            workItems[wi++] = (kv.Key, childDict, kv.Value);
        }

        // Pass 2: Build every top-level root subtree IN PARALLEL with ZERO locks!
        // Each worker owns its own disjoint subtree dictionary + parent-dir cache.
        Parallel.ForEach(workItems, item =>
        {
            string rootKey = item.RootKey;
            int rootStart = rootKey.Length + 1;
            var rootChildren = item.RootChildren;
            var paths = item.Paths;

            string lastDir = null;
            ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> lastDirDict = null;
            short lastLeafLevel = 1;

            for (int p = 0; p < paths.Count; p++)
            {
                string fullPath = paths[p];
                int lastSlash = fullPath.LastIndexOf('/');
                if (lastSlash < rootKey.Length)
                    lastSlash = fullPath.LastIndexOf('\\');
                if (lastSlash < rootKey.Length)
                    continue;

                ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> parentDict;
                short leafLevel;

                if (lastSlash == rootKey.Length)
                {
                    parentDict = rootChildren;
                    leafLevel = 1;
                }
                else
                {
                    ReadOnlySpan<char> dirSpan = fullPath.AsSpan(0, lastSlash);
                    if (lastDir != null && dirSpan.SequenceEqual(lastDir.AsSpan()))
                    {
                        parentDict = lastDirDict;
                        leafLevel = lastLeafLevel;
                    }
                    else
                    {
                        parentDict = rootChildren;
                        int start = rootStart;
                        short level = 1;
                        while (start < lastSlash)
                        {
                            int next = fullPath.IndexOf('/', start);
                            if (next < 0 || next > lastSlash)
                            {
                                int bs = fullPath.IndexOf('\\', start);
                                if (bs >= 0 && bs <= lastSlash) next = bs;
                                else next = lastSlash;
                            }
                            string seg = fullPath.Substring(start, next - start);
                            var pInner = parentDict.jMlH4TBjN5;
                            if (pInner.TryGetValue(seg, out var existing))
                            {
                                parentDict = existing.Children;
                            }
                            else
                            {
                                string dirPath = fullPath.Substring(0, next);
                                var folder = new PvfTreeFile(pvf, dirPath, seg, isFile: false, level);
                                pInner.TryAdd(seg, folder);
                                parentDict = folder.Children;
                            }
                            start = next + 1;
                            level++;
                        }
                        lastDir = fullPath.Substring(0, lastSlash);
                        lastDirDict = parentDict;
                        lastLeafLevel = level;
                        leafLevel = level;
                    }
                }

                string fileName = fullPath.Substring(lastSlash + 1);
                // Leaf node: DO NOT touch .Children! Avoids creating 500K-6M finalizable dicts!
                var leaf = new PvfTreeFile(pvf, fullPath, fileName, isFile: true, leafLevel);
                parentDict.jMlH4TBjN5.TryAdd(fileName, leaf);
            }
        });

        return Task.CompletedTask;
    }

    public static void ItemNameCacheLoad()
    {
        try
        {
            string file = ItemNameCache._cacheFile;
            if (string.IsNullOrEmpty(file) || !File.Exists(file))
                return;

            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
            using var gzip = new GZipStream(fs, CompressionMode.Decompress);
            using var buffered = new BufferedStream(gzip, 65536);
            using var br = new BinaryReader(buffered, Encoding.UTF8);
            if (br.ReadString() != "PVFNAMECACHE1") return;
            if (br.ReadString() != ItemNameCache._cacheKey) return;

            int count = br.ReadInt32();
            var dict = new ConcurrentDictionary<string, string>(Environment.ProcessorCount, Math.Max(16, count), StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string k = br.ReadString();
                string v = br.ReadString();
                dict[k] = v;
            }
            ItemNameCache._names = dict;
        }
        catch
        {
        }
    }

    public static Task AppCoreClearMemory()
    {
        // Non-blocking Gen2 optimized collection so the UI never freezes after opening a PVF!
        return Task.Run(() => GC.Collect(2, GCCollectionMode.Optimized, blocking: false));
    }
}
