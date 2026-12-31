using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using DevExpress.Xpf.Docking;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using PvfCode;
using PvfCode.Dot.Desktop.Enums;
using PvfCode.ViewModels.DocumentFolder;
using PvfCode.ViewModels.DocumentFolder.Enums;
using PvfCode.ViewModels.PvfDiffTool;
using PvfCode.ViewModels.Store;
using PvfCode.Views.ImportViews;
using Utools;
using Application = System.Windows.Application;

namespace PvfUtility.SpeedOpt;

/// <summary>
/// Fixes Start Page failing to open caused by:
/// 1. Async LoadDockLayout() race restoring stale $ClosedPanels (dockItem4) AFTER ContentRendered adds Start Page.
/// 2. Stale DocumentIndexViewModel left inside RootDocument.Documents blocking re-open.
/// 3. WebView2 visual-tree reload leaving IsLoaded=true with empty Grid, or user-data-folder init failure.
/// </summary>
public static class StartPageOpt
{
    public static void LoadDockLayout(MainWindow win)
    {
        if (win == null)
            return;

        try
        {
            string version = Application.ResourceAssembly?.GetName().Version?.ToString() ?? string.Empty;
            if (!string.IsNullOrEmpty(version) && version != AppSetting.Instance.Version)
            {
                AppSetting.Instance.Version = version;
                try
                {
                    if (File.Exists(AppSetting.LayoutSavePath))
                        File.Delete(AppSetting.LayoutSavePath);
                }
                catch
                {
                }
            }

            if (File.Exists(AppSetting.LayoutSavePath) && win.DemoDockContainer != null)
            {
                try
                {
                    // Synchronous read so layout restore ALWAYS finishes BEFORE MainWindow_ContentRendered adds Start Page!
                    string encrypted = File.ReadAllText(AppSetting.LayoutSavePath);
                    byte[] raw = BytesHelper.StringToBytes(encrypted.TextDecrypt(AppSetting.ConfigPwd));
                    using var stream = raw.BytesToStream();
                    stream.Seek(0L, SeekOrigin.Begin);
                    win.DemoDockContainer.RestoreLayoutFromStream(stream);
                }
                catch
                {
                }
                finally
                {
                    PurgeClosedDocumentPanels(win.DemoDockContainer, targetDocType: null, targetDoc: null);
                }
            }
        }
        catch (Exception ex)
        {
            try
            {
                AppCore.ShowMsg(string.Format(AppSetting.Instance.GetIlogger()?.GetStr("mess_LoadLayoutError") ?? "布局加载失败：{0}", ex.Message));
            }
            catch
            {
            }
        }
    }

    private static void PurgeClosedDocumentPanels(DockLayoutManager dock, PvfFileDocumentType? targetDocType, DocumentBase targetDoc)
    {
        if (dock?.ClosedPanels == null || dock.ClosedPanels.Count == 0)
            return;

        var toRemove = dock.ClosedPanels
            .OfType<DocumentPanel>()
            .Where(p =>
            {
                if (!targetDocType.HasValue && targetDoc == null)
                    return true; // purge all stale serialized DocumentPanels on startup
                if (targetDoc != null && (ReferenceEquals(p.DataContext, targetDoc) || ReferenceEquals(p.Content, targetDoc)))
                    return true;
                if (targetDocType == PvfFileDocumentType.起始页 &&
                    (p.DataContext is DocumentIndexViewModel || p.Content is DocumentIndexViewModel || (p.DataContext == null && p.Content == null)))
                    return true;
                return false;
            })
            .ToArray();

        foreach (var panel in toRemove)
        {
            try
            {
                dock.DockController?.RemovePanel(panel);
            }
            catch
            {
                try { dock.ClosedPanels.Remove(panel); } catch { }
            }
        }
    }

    private static DocumentPanel FindLivePanel(DockLayoutManager dock, DocumentBase doc)
    {
        if (dock == null || doc == null)
            return null;

        var closed = dock.ClosedPanels;
        foreach (var item in dock.GetItems())
        {
            if (item is DocumentPanel dp &&
                (ReferenceEquals(dp.DataContext, doc) || ReferenceEquals(dp.Content, doc)))
            {
                if (closed != null && closed.Contains(dp))
                    continue;
                if (dp.IsClosed)
                    continue;
                return dp;
            }
        }
        return null;
    }

    private static bool IsSameControl(DocumentBase existing, PvfFileDocumentType docType, string docKey)
    {
        if (existing == null)
            return false;
        if (docType == PvfFileDocumentType.起始页 && existing is DocumentIndexViewModel)
            return true;
        return !string.IsNullOrEmpty(docKey) && string.Equals(existing.DocumentPath, docKey, StringComparison.Ordinal);
    }

    public static DocumentBase AddControl(DocumentRoot root, PvfFileDocumentType docType)
    {
        if (root == null)
            return null;

        var mainWin = Application.Current?.MainWindow as MainWindow;
        var dock = mainWin?.DemoDockContainer;

        string docKey = root.PvfFileDocumentTypeToString(docType);
        PurgeClosedDocumentPanels(dock, docType, null);

        var existing = root.Documents.FirstOrDefault(d => IsSameControl(d, docType, docKey));
        if (existing != null)
        {
            var livePanel = FindLivePanel(dock, existing);
            bool healthy = livePanel != null;
            if (healthy && existing is DocumentIndexViewModel idxVm && idxVm.IsLoaded && idxVm.WebView2 == null)
                healthy = false;

            if (healthy)
            {
                existing.IsSelected = true;
                existing.IsActive = true;
                try { dock?.Activate(livePanel); } catch { }
                return existing;
            }

            // Stale / closed / detached entry: clean it up before creating a fresh instance!
            PurgeClosedDocumentPanels(dock, docType, existing);
            try { existing.Dispose(); } catch { }
            try { root.Documents.Remove(existing); } catch { }
        }

        DocumentBase created = docType switch
        {
            PvfFileDocumentType.书签商店 => root.OpenStoreListView(StoreType.书签),
            PvfFileDocumentType.起始页 => new DocumentIndexViewModel(),
            PvfFileDocumentType.PVF差异比较器 => new PvfDiffToolViewModel(),
            PvfFileDocumentType.商店 => root.OpenStoreListView(StoreType.书签),
            PvfFileDocumentType.发布 => new ViewPvfReleaseViewModel(),
            PvfFileDocumentType.导入文件 => new ViewImportFilesViewModel(),
            PvfFileDocumentType.chatGPT => new ChatGPTDocumentVm(),
            _ => null
        };

        if (created == null)
            return null;

        // OpenStoreListView already adds and activates itself
        if (!root.Documents.Contains(created))
            root.Documents.Add(created);

        created.IsSelected = true;
        created.IsActive = true;

        if (dock != null)
        {
            Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
            {
                try
                {
                    var panel = FindLivePanel(dock, created);
                    if (panel != null)
                        dock.Activate(panel);
                }
                catch
                {
                }
            }));
        }

        return created;
    }

    public static void DocumentIndexLoadedView2(DocumentIndexViewModel vm, Grid gridRoot)
    {
        if (vm == null || gridRoot == null)
            return;

        // Already live in this visual tree?
        if (vm.IsLoaded && vm.WebView2 != null && gridRoot.Children.Contains(vm.WebView2))
            return;

        // If WPF re-created the UserControl visual tree, reset stale WebView2 cleanly
        if (vm.IsLoaded || vm.WebView2 != null)
        {
            try { StartPageVisualHost.Dispose(ref vm.WebView2); } catch { vm.WebView2 = null; }
            vm.IsLoaded = false;
        }

        try
        {
            StartPageVisualHost.GetStartPageUrl();
        }
        catch
        {
        }

        int step = 0;
        try
        {
            var webView = new WebView2();
            vm.WebView2 = webView;
            step++;
            gridRoot.Children.Clear();
            gridRoot.Children.Add(webView);
            step++;
            vm.IsLoaded = true;

            var session = StartPageWebViewSession.CreateAndRegister(webView);
            var scheduler = GetUiScheduler();
            InitWebViewWithFallback(webView, session, scheduler);
            step++;
        }
        catch (Exception ex)
        {
            StartPageVisualHost.ShowEdgeError(ex, step);
        }
    }

    private static TaskScheduler GetUiScheduler()
    {
        try
        {
            return TaskScheduler.FromCurrentSynchronizationContext();
        }
        catch
        {
            return TaskScheduler.Default;
        }
    }

    private static void InitWebViewWithFallback(WebView2 webView, StartPageWebViewSession session, TaskScheduler scheduler)
    {
        Task ensureTask;
        try
        {
            ensureTask = webView.EnsureCoreWebView2Async(null, null);
        }
        catch
        {
            TryFallbackTempEnv(webView, session, scheduler);
            return;
        }

        ensureTask.ContinueWith(t =>
        {
            if (t.IsFaulted)
            {
                TryFallbackTempEnv(webView, session, scheduler);
                return;
            }
            session.OnEnsureCompleted(t);
        }, scheduler);
    }

    private static async void TryFallbackTempEnv(WebView2 webView, StartPageWebViewSession session, TaskScheduler scheduler)
    {
        try
        {
            string tempUdf = Path.Combine(Path.GetTempPath(), $"pvfUtility_WebView2_{Environment.ProcessId}");
            Directory.CreateDirectory(tempUdf);
            var env = await CoreWebView2Environment.CreateAsync(null, tempUdf, null);
            await webView.EnsureCoreWebView2Async(env);
            session.OnEnsureCompleted(Task.CompletedTask);
        }
        catch (Exception ex)
        {
            StartPageVisualHost.ShowEdgeError(ex, 4);
        }
    }
}
