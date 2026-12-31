using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Cn100Outer;
using PvfCode;
using PvfCode.Dot;
using PvfCode.Models.Pvf.Enums;
using PvfCode.ViewModels.TreeFolder;
using Utools;

namespace PvfUtility.SpeedOpt;

public static class UiTreeAndCacheOpt
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minSize, IntPtr maxSize);

    private sealed class LazyFolderNode
    {
        public readonly string Name;
        public readonly string FullPath;
        public readonly short Level;
        public int[] ChildFolderIds;
        public int FileStart;
        public int FileCount;
        public int SubtreeFileCount;

        public LazyFolderNode(string name, string fullPath, short level)
        {
            Name = name;
            FullPath = fullPath;
            Level = level;
        }
    }

    private sealed class LazyRootIndex
    {
        public readonly PvfGroup Pvf;
        public readonly string[] Paths;
        public readonly LazyFolderNode[] Folders;

        public LazyRootIndex(PvfGroup pvf, string[] paths, LazyFolderNode[] folders)
        {
            Pvf = pvf;
            Paths = paths;
            Folders = folders;
        }
    }

    private sealed class LazyFolderBinding
    {
        public readonly LazyRootIndex Index;
        public readonly int FolderId;
        public readonly object Sync = new object();

        public LazyFolderBinding(LazyRootIndex index, int folderId)
        {
            Index = index;
            FolderId = folderId;
        }

        public LazyFolderNode Node => Index.Folders[FolderId];
        public bool HasAnyChildren => Node.FileCount > 0 || (Node.ChildFolderIds != null && Node.ChildFolderIds.Length > 0);
        public int DirectChildCount => Node.FileCount + (Node.ChildFolderIds?.Length ?? 0);
        public int SubtreeFileCount => Node.SubtreeFileCount;
    }

    private static readonly ConditionalWeakTable<PvfTreeFileBase, LazyFolderBinding> _lazyFolders =
        new ConditionalWeakTable<PvfTreeFileBase, LazyFolderBinding>();

    private static readonly ConditionalWeakTable<TreeGroup, List<LazyRootIndex>> _lazyTreeRoots =
        new ConditionalWeakTable<TreeGroup, List<LazyRootIndex>>();

    public static Task CreateTreeTaskAsync(
        TreeGroup tg,
        IEnumerable<string> fileList,
        PvfGroup pvf,
        ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> source)
    {
        if (fileList == null || source == null)
            return Task.CompletedTask;

        // If building a small list or a non-primary tree (e.g. search results), build eagerly.
        if (source != tg._Trees)
            return CreateTreeEagerAsync(fileList, pvf, source);

        int estCount = 0;
        if (fileList is ICollection<string> col) estCount = col.Count;
        else if (fileList is IReadOnlyCollection<string> ro) estCount = ro.Count;

        if (estCount > 0 && estCount < 4096)
            return CreateTreeEagerAsync(fileList, pvf, source);

        // Pass 1: Bucket paths by top-level root folder (zero new string copies for file paths!).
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

        // Pass 2: Build compact LazyRootIndex per top-level folder in parallel!
        // Saves ~3,000+ MB on 115CN (67 root PvfTreeFile nodes instead of 6.34M nodes + 6.34M dict entries!).
        var rootEntries = new (string RootKey, List<string> Paths)[buckets.Count];
        int wi = 0;
        foreach (var kv in buckets)
            rootEntries[wi++] = (kv.Key, kv.Value);
        buckets = null;

        var builtRoots = new LazyRootIndex[rootEntries.Length];
        Parallel.For(0, rootEntries.Length, rIdx =>
        {
            string rootKey = rootEntries[rIdx].RootKey;
            var paths = rootEntries[rIdx].Paths;
            builtRoots[rIdx] = BuildLazyRootIndex(pvf, rootKey, paths);
            rootEntries[rIdx] = default; // release List<string> immediately
        });

        var rootIndexList = new List<LazyRootIndex>(builtRoots.Length);
        for (int i = 0; i < builtRoots.Length; i++)
        {
            var idx = builtRoots[i];
            rootIndexList.Add(idx);
            var rootMeta = idx.Folders[0];
            var rootNode = new PvfTreeFile(pvf, rootMeta.FullPath, rootMeta.Name, isFile: false, level: 0);
            _lazyFolders.AddOrUpdate(rootNode, new LazyFolderBinding(idx, 0));
            rootInner.TryAdd(rootMeta.Name, rootNode);
        }

        _lazyTreeRoots.AddOrUpdate(tg, rootIndexList);

        // Background non-blocking Gen2 + LOH compaction to reclaim temporary open/pool buffers!
        _ = Task.Run(() =>
        {
            try
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
            }
            catch { }
        });

        return Task.CompletedTask;
    }

    private static LazyRootIndex BuildLazyRootIndex(PvfGroup pvf, string rootKey, List<string> rawPaths)
    {
        var folders = new List<LazyFolderNode>(64);
        var childLists = new List<List<int>>(64);
        var fileLists = new List<List<string>>(64);
        var folderByPath = new Dictionary<string, int>(128, StringComparer.Ordinal);

        // Folder 0 = root folder
        folders.Add(new LazyFolderNode(rootKey, rootKey, 0));
        childLists.Add(null);
        fileLists.Add(null);
        folderByPath.Add(rootKey, 0);

        string lastDir = null;
        int lastFolderId = 0;

        for (int i = 0; i < rawPaths.Count; i++)
        {
            string fullPath = rawPaths[i];
            int lastSlash = fullPath.LastIndexOf('/');
            if (lastSlash < rootKey.Length)
                lastSlash = fullPath.LastIndexOf('\\');
            if (lastSlash < rootKey.Length)
                continue;

            int folderId;
            if (lastSlash == rootKey.Length)
            {
                folderId = 0;
            }
            else
            {
                ReadOnlySpan<char> dirSpan = fullPath.AsSpan(0, lastSlash);
                if (lastDir != null && dirSpan.SequenceEqual(lastDir.AsSpan()))
                {
                    folderId = lastFolderId;
                }
                else
                {
                    string dirPath = fullPath.Substring(0, lastSlash);
                    if (!folderByPath.TryGetValue(dirPath, out folderId))
                    {
                        folderId = EnsureFolderChain(rootKey, dirPath, folders, childLists, fileLists, folderByPath);
                    }
                    lastDir = dirPath;
                    lastFolderId = folderId;
                }
            }

            var fl = fileLists[folderId];
            if (fl == null)
            {
                fl = new List<string>(8);
                fileLists[folderId] = fl;
            }
            fl.Add(fullPath);
        }

        // Pack all file paths into one contiguous string[] referencing the original strings!
        string[] packedPaths = new string[rawPaths.Count];
        int writePos = 0;
        int folderCount = folders.Count;
        for (int f = 0; f < folderCount; f++)
        {
            var node = folders[f];
            var fl = fileLists[f];
            if (fl != null && fl.Count > 0)
            {
                node.FileStart = writePos;
                node.FileCount = fl.Count;
                for (int j = 0; j < fl.Count; j++)
                    packedPaths[writePos++] = fl[j];
            }
            else
            {
                node.FileStart = 0;
                node.FileCount = 0;
            }

            var cl = childLists[f];
            if (cl != null && cl.Count > 0)
                node.ChildFolderIds = cl.ToArray();
        }
        if (writePos < packedPaths.Length)
            Array.Resize(ref packedPaths, writePos);

        // Compute SubtreeFileCount bottom-up (children always have higher ID than parent!)
        var folderArr = folders.ToArray();
        for (int f = folderCount - 1; f >= 0; f--)
        {
            var node = folderArr[f];
            int total = node.FileCount;
            var children = node.ChildFolderIds;
            if (children != null)
            {
                for (int c = 0; c < children.Length; c++)
                    total += folderArr[children[c]].SubtreeFileCount;
            }
            node.SubtreeFileCount = total;
        }

        return new LazyRootIndex(pvf, packedPaths, folderArr);
    }

    private static int EnsureFolderChain(
        string rootKey,
        string dirPath,
        List<LazyFolderNode> folders,
        List<List<int>> childLists,
        List<List<string>> fileLists,
        Dictionary<string, int> folderByPath)
    {
        int parentId = 0;
        int start = rootKey.Length + 1;
        short level = 1;
        int dirLen = dirPath.Length;
        while (start < dirLen)
        {
            int next = dirPath.IndexOf('/', start);
            if (next < 0)
            {
                int bs = dirPath.IndexOf('\\', start);
                next = bs >= 0 ? bs : dirLen;
            }
            string curPath = next == dirLen ? dirPath : dirPath.Substring(0, next);
            if (!folderByPath.TryGetValue(curPath, out int id))
            {
                string seg = dirPath.Substring(start, next - start);
                id = folders.Count;
                folders.Add(new LazyFolderNode(seg, curPath, level));
                childLists.Add(null);
                fileLists.Add(null);
                folderByPath.Add(curPath, id);

                var pcl = childLists[parentId];
                if (pcl == null)
                {
                    pcl = new List<int>(4);
                    childLists[parentId] = pcl;
                }
                pcl.Add(id);
            }
            parentId = id;
            start = next + 1;
            level++;
        }
        return parentId;
    }

    // --- PvfTreeFileBase Lazy Hooks ---
    public static ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> GetNodeChildren(PvfTreeFileBase node)
    {
        var cur = node._Children;
        if (cur != null) return cur;

        if (_lazyFolders.TryGetValue(node, out var binding))
        {
            lock (binding.Sync)
            {
                cur = node._Children;
                if (cur != null) return cur;

                var meta = binding.Node;
                int childFolderCount = meta.ChildFolderIds?.Length ?? 0;
                int fileCount = meta.FileCount;
                var dict = new ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>();
                var inner = dict.jMlH4TBjN5;
                if (childFolderCount + fileCount > 0)
                    inner.EnsureCapacity(childFolderCount + fileCount);

                var idx = binding.Index;
                var pvf = idx.Pvf;
                short childLevel = (short)(meta.Level + 1);

                // Materialize immediate child folders (still lazy!)
                var childIds = meta.ChildFolderIds;
                if (childIds != null)
                {
                    for (int i = 0; i < childIds.Length; i++)
                    {
                        int cid = childIds[i];
                        var cm = idx.Folders[cid];
                        var cf = new PvfTreeFile(pvf, cm.FullPath, cm.Name, isFile: false, childLevel);
                        _lazyFolders.AddOrUpdate(cf, new LazyFolderBinding(idx, cid));
                        inner.TryAdd(cm.Name, cf);
                    }
                }

                // Materialize immediate leaf files
                var paths = idx.Paths;
                int start = meta.FileStart;
                int end = start + fileCount;
                for (int i = start; i < end; i++)
                {
                    string fullPath = paths[i];
                    int slash = fullPath.LastIndexOf('/');
                    if (slash < 0) slash = fullPath.LastIndexOf('\\');
                    string fileName = slash >= 0 ? fullPath.Substring(slash + 1) : fullPath;
                    var leaf = new PvfTreeFile(pvf, fullPath, fileName, isFile: true, childLevel);
                    inner.TryAdd(fileName, leaf);
                }

                node._Children = dict;
                _lazyFolders.Remove(node);
                return dict;
            }
        }

        cur = new ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>();
        node._Children = cur;
        return cur;
    }

    public static bool NodeHaveChildren(PvfTreeFileBase node)
    {
        if (node._Children != null)
            return node._Children.jMlH4TBjN5.Count > 0;
        if (_lazyFolders.TryGetValue(node, out var binding))
            return binding.HasAnyChildren;
        return false;
    }

    public static int NodeChildrenCount(PvfTreeFileBase node)
    {
        if (node._Children != null)
            return node._Children.jMlH4TBjN5.Count;
        if (_lazyFolders.TryGetValue(node, out var binding))
            return binding.DirectChildCount;
        return 0;
    }

    public static void NodeOrder(PvfTreeFileBase node)
    {
        if (!NodeHaveChildren(node)) return;
        var children = GetNodeChildren(node);
        var sorted = new ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>();
        sorted.AddRange(children.OrderBy(it => it.Key).OrderByDescending(it => it.Value.IsFile));
        node._Children = sorted;
    }

    // --- TreeGroup Lazy Hooks ---
    public static int TreeGroupGetFileCount(TreeGroup tg)
    {
        var trees = tg.Trees;
        if (trees == null) return 0;
        return CountFilesRecursive(trees);
    }

    private static int CountFilesRecursive(ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> dict)
    {
        if (dict == null) return 0;
        int total = 0;
        foreach (var kv in dict.jMlH4TBjN5)
        {
            var node = kv.Value;
            if (node == null) continue;
            if (node.IsFile)
            {
                total++;
            }
            else if (node._Children != null)
            {
                total += CountFilesRecursive(node._Children);
            }
            else if (_lazyFolders.TryGetValue(node, out var binding))
            {
                total += binding.SubtreeFileCount;
            }
        }
        return total;
    }

    public static Task<int> TreeGroupSearchFileList(TreeGroup tg, string keyword)
    {
        if (AppSetting.Instance.PvfConfig.DefaultEncoding == EncodingType.TW
            && tg.SearchPanelOptions.ConvertTw
            && !AppSetting.Instance.TreeSetting.TwConvertSimplified)
        {
            keyword = ChineseHelper.ToTraditional(keyword);
        }

        Stopwatch sw = Stopwatch.StartNew();
        var result = new ConcurrentBag<KeyValuePair<string, PvfTreeFileBase>>();
        var opts = tg.SearchPanelOptions;
        var trees = tg._Trees;

        if (trees != null && trees.jMlH4TBjN5.Count > 0)
        {
            var items = trees.jMlH4TBjN5.ToArray();
            Parallel.ForEach(items, row =>
            {
                SearchNodeOrLazy(row, keyword, opts, result);
            });
        }

        if (tg._SearchResultTrees == null)
            tg._SearchResultTrees = new ObservableConcurrentDictionaryEx<string, PvfTreeFileBase>();
        tg._SearchResultTrees.AddRange(result);
        tg.ShowSearchResulTrees = true;
        tg.DoNotify("Trees");
        sw.Stop();
        ItemNameCache.Flush();
        try
        {
            File.AppendAllText(
                Path.Combine(AppContext.BaseDirectory, "search_timing.log"),
                $"{DateTime.Now:HH:mm:ss.fff} kw={keyword} ms={sw.ElapsedMilliseconds} results={result.Count}{Environment.NewLine}");
        }
        catch { }
        return Task.FromResult(result.Count);
    }

    private static void SearchNodeOrLazy(
        KeyValuePair<string, PvfTreeFileBase> row,
        string keyword,
        SearchPanelOptions opts,
        ConcurrentBag<KeyValuePair<string, PvfTreeFileBase>> result)
    {
        try
        {
            var node = row.Value;
            if (node == null) return;

            if (node.IsFile)
            {
                if (MatchesNode(node, keyword, opts))
                    result.Add(row);
                return;
            }

            // Match folder path itself if FilePath enabled
            if (opts.FilePath && node.FullPath != null && node.FullPath.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                result.Add(row);

            if (node._Children != null)
            {
                foreach (var child in node._Children.jMlH4TBjN5)
                    SearchNodeOrLazy(child, keyword, opts, result);
                return;
            }

            if (_lazyFolders.TryGetValue(node, out var binding))
            {
                SearchLazySubtree(binding.Index, binding.FolderId, keyword, opts, result);
            }
        }
        catch { }
    }

    private static void SearchLazySubtree(
        LazyRootIndex idx,
        int folderId,
        string keyword,
        SearchPanelOptions opts,
        ConcurrentBag<KeyValuePair<string, PvfTreeFileBase>> result)
    {
        var folders = idx.Folders;
        var paths = idx.Paths;
        var pvf = idx.Pvf;
        var stack = new Stack<int>(32);
        stack.Push(folderId);

        while (stack.Count > 0)
        {
            int fid = stack.Pop();
            var f = folders[fid];
            if (fid != folderId && opts.FilePath && f.FullPath != null && f.FullPath.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var fn = new PvfTreeFile(pvf, f.FullPath, f.Name, isFile: false, f.Level);
                _lazyFolders.AddOrUpdate(fn, new LazyFolderBinding(idx, fid));
                result.Add(new KeyValuePair<string, PvfTreeFileBase>(f.Name, fn));
            }

            int start = f.FileStart;
            int end = start + f.FileCount;
            short fileLevel = (short)(f.Level + 1);
            for (int i = start; i < end; i++)
            {
                string fullPath = paths[i];
                bool hit = false;
                string cachedName = null;

                if (opts.FilePath && fullPath.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hit = true;
                }
                else if (opts.ItemName || opts.ItemCode || opts.Comment)
                {
                    if (opts.ItemName)
                    {
                        bool isCand = fullPath.EndsWith(".equ", StringComparison.OrdinalIgnoreCase)
                                   || fullPath.EndsWith(".stk", StringComparison.OrdinalIgnoreCase);
                        PvfFile pf = null;
                        if (!isCand && pvf?.FileList != null && pvf.FileList.TryGetValue(fullPath, out pf) && pf != null && pf.ItemCode.HasValue)
                            isCand = true;
                        if (isCand)
                        {
                            if (ItemNameCache.TryGet(fullPath, out cachedName) && !string.IsNullOrEmpty(cachedName))
                            {
                                if (cachedName.Contains(keyword)) hit = true;
                            }
                            else
                            {
                                if (pf == null && pvf?.FileList != null) pvf.FileList.TryGetValue(fullPath, out pf);
                                if (pf != null)
                                {
                                    string nm = Cn100.SafeItemNameByFile(pvf, pf);
                                    if (!string.IsNullOrEmpty(nm))
                                    {
                                        ItemNameCache.Put(fullPath, nm);
                                        if (nm.Contains(keyword)) hit = true;
                                    }
                                }
                            }
                        }
                    }
                    if (!hit && opts.ItemCode && pvf?.FileList != null && pvf.FileList.TryGetValue(fullPath, out var pfCode) && pfCode?.ItemCode != null)
                    {
                        if ($"<{pfCode.ItemCode}>".Contains(keyword)) hit = true;
                    }
                    if (!hit && opts.Comment)
                    {
                        string comment = fullPath.GetTreeListComment()?.Comment;
                        if (comment != null && ("(" + comment + ")").Contains(keyword)) hit = true;
                    }
                }

                if (hit)
                {
                    int slash = fullPath.LastIndexOf('/');
                    if (slash < 0) slash = fullPath.LastIndexOf('\\');
                    string fileName = slash >= 0 ? fullPath.Substring(slash + 1) : fullPath;
                    var leaf = new PvfTreeFile(pvf, fullPath, fileName, isFile: true, fileLevel);
                    result.Add(new KeyValuePair<string, PvfTreeFileBase>(fileName, leaf));
                }
            }

            var childIds = f.ChildFolderIds;
            if (childIds != null)
            {
                for (int c = childIds.Length - 1; c >= 0; c--)
                    stack.Push(childIds[c]);
            }
        }
    }

    private static bool MatchesNode(PvfTreeFileBase value, string keyword, SearchPanelOptions opts)
    {
        if (opts.FilePath && value.FullPath != null && value.FullPath.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        if (opts.ItemName && ItemNameCache.IsCandidate(value))
        {
            string itemName = value.ItemName;
            if (itemName != null && itemName.Contains(keyword))
                return true;
        }
        if (opts.Comment)
        {
            string comment = value.Comment;
            if (comment != null && comment.Contains(keyword))
                return true;
        }
        if (opts.ItemCode)
        {
            string itemCodeStr = value.ItemCodeStr;
            if (itemCodeStr != null && itemCodeStr.Contains(keyword))
                return true;
        }
        return false;
    }

    public static void TreeGroupClear(TreeGroup tg)
    {
        _lazyTreeRoots.Remove(tg);
        tg._Trees = null;
        tg._SearchResultTrees = null;
        tg.Trees = null;
        tg.ClearSearchResult();
    }

    private static Task CreateTreeEagerAsync(
        IEnumerable<string> fileList,
        PvfGroup pvf,
        ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> source)
    {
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
                bucket = lastBucket;
            else
            {
                string rootKey = fullPath.Substring(0, firstSlash);
                if (!buckets.TryGetValue(rootKey, out bucket))
                {
                    bucket = new List<string>(256);
                    buckets.Add(rootKey, bucket);
                }
                lastRoot = rootKey;
                lastBucket = bucket;
            }
            bucket.Add(fullPath);
        }

        if (buckets.Count == 0) return Task.CompletedTask;

        var workItems = new (string RootKey, ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> RootChildren, List<string> Paths)[buckets.Count];
        int wi = 0;
        foreach (var kv in buckets)
        {
            ObservableConcurrentDictionaryEx<string, PvfTreeFileBase> childDict;
            if (rootInner.TryGetValue(kv.Key, out var existing))
                childDict = existing.Children;
            else
            {
                var folder = new PvfTreeFile(pvf, kv.Key, kv.Key, isFile: false, level: 0);
                rootInner.TryAdd(kv.Key, folder);
                childDict = folder.Children;
            }
            workItems[wi++] = (kv.Key, childDict, kv.Value);
        }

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
                if (lastSlash < rootKey.Length) lastSlash = fullPath.LastIndexOf('\\');
                if (lastSlash < rootKey.Length) continue;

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
                                next = (bs >= 0 && bs <= lastSlash) ? bs : lastSlash;
                            }
                            string seg = fullPath.Substring(start, next - start);
                            var pInner = parentDict.jMlH4TBjN5;
                            if (pInner.TryGetValue(seg, out var existing))
                                parentDict = existing.Children;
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
        catch { }
    }

    public static Task AppCoreClearMemory()
    {
        return Task.Run(() =>
        {
            try
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: false, compacting: true);
                using var proc = Process.GetCurrentProcess();
                SetProcessWorkingSetSize(proc.Handle, (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        });
    }
}
