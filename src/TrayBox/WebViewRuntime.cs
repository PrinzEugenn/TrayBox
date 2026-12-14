using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace TrayBoxFluent;

internal static class WebViewRuntime
{
    internal const string VirtualHost = "traybox.local";

    private static readonly object gate = new object();
    private static readonly Dictionary<string, Task<CoreWebView2Environment>> environments =
        new Dictionary<string, Task<CoreWebView2Environment>>(StringComparer.OrdinalIgnoreCase);

    // MainWindow and QuickMenu must use the same environment so they share one browser process.
    internal static Task<CoreWebView2Environment> GetEnvironmentAsync(string profileDir)
    {
        string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profileDir));
        lock (gate)
        {
            if (environments.TryGetValue(normalized, out Task<CoreWebView2Environment> cached)) return cached;

            string webDataDir = Path.Combine(normalized, "WebView2");
            Directory.CreateDirectory(webDataDir);
            var options = new CoreWebView2EnvironmentOptions();
            Task<CoreWebView2Environment> created = CoreWebView2Environment.CreateWithOptionsAsync(
                null, webDataDir, options).AsTask();
            environments[normalized] = created;
            // A failed creation must not stay cached, otherwise a transient failure blocks every retry.
            _ = created.ContinueWith(task =>
            {
                if (!task.IsFaulted && !task.IsCanceled) return;
                if (task.IsFaulted && task.Exception != null) _ = task.Exception;
                lock (gate)
                {
                    if (environments.TryGetValue(normalized, out Task<CoreWebView2Environment> current) &&
                        ReferenceEquals(current, task))
                    {
                        environments.Remove(normalized);
                    }
                }
            }, TaskScheduler.Default);
            return created;
        }
    }

    internal static string ResolveUiFolder()
    {
        string baseDir = AppContext.BaseDirectory;
        string bundled = Path.Combine(baseDir, "ui");
        if (File.Exists(Path.Combine(bundled, "index.html"))) return bundled;

        // Development fallback: the UI lives in ui\dist a few levels above the build output.
        string current = baseDir;
        for (int level = 0; level <= 6; level++)
        {
            string candidate = Path.Combine(current, "ui", "dist");
            if (File.Exists(Path.Combine(candidate, "index.html"))) return candidate;
            DirectoryInfo parent = Directory.GetParent(current);
            if (parent == null) break;
            current = parent.FullName;
        }
        return bundled;
    }

    internal static void ConfigureCore(CoreWebView2 core)
    {
        if (core == null) throw new ArgumentNullException(nameof(core));
        core.SetVirtualHostNameToFolderMapping(VirtualHost, ResolveUiFolder(), CoreWebView2HostResourceAccessKind.Allow);

        CoreWebView2Settings settings = core.Settings;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
    }
}
