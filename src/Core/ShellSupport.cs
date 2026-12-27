using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Startup
{
    internal const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ApprovedRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    internal const string ValueName = "TrayBox";
    private static readonly byte[] ApprovedEnabledBytes = { 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
    private static string cachedExecutablePath;

    internal static string CurrentExecutablePath()
    {
        if (!String.IsNullOrEmpty(cachedExecutablePath)) return cachedExecutablePath;
        string path = null;
        try
        {
            using (var current = Process.GetCurrentProcess())
            {
                var module = current.MainModule;
                if (module != null) path = module.FileName;
            }
        }
        catch { }
        if (String.IsNullOrWhiteSpace(path)) path = Application.ExecutablePath;
        string normalized = NormalizePath(path);
        if (!String.IsNullOrEmpty(normalized)) cachedExecutablePath = normalized;
        return normalized;
    }

    internal static string ParseCommandPath(string command)
    {
        if (String.IsNullOrWhiteSpace(command)) return "";
        string trimmed = command.Trim();
        string extracted;
        if (trimmed[0] == '"')
        {
            int end = trimmed.IndexOf('"', 1);
            extracted = end > 1 ? trimmed.Substring(1, end - 1) : trimmed.Trim('"');
        }
        else
        {
            int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx >= 0)
            {
                int afterExe = exeIdx + 4;
                extracted = afterExe == trimmed.Length || Char.IsWhiteSpace(trimmed[afterExe])
                    ? trimmed.Substring(0, afterExe)
                    : trimmed;
            }
            else
            {
                int space = trimmed.IndexOf(' ');
                extracted = space > 0 ? trimmed.Substring(0, space) : trimmed;
            }
        }
        return NormalizePath(extracted);
    }

    internal static string NormalizePath(string path)
    {
        if (String.IsNullOrWhiteSpace(path)) return "";
        try { return Path.GetFullPath(path.Trim().Trim('"')); }
        catch { return path.Trim().Trim('"'); }
    }

    internal static bool IsApprovedBytesEnabled(byte[] data)
    {
        // Windows 10/11 StartupApproved\Run stores a 12-byte REG_BINARY where
        // even status bytes (0x02, 0x06) mean enabled and odd bytes (0x03, 0x07) mean disabled.
        if (data == null || data.Length == 0) return true;
        return (data[0] & 1) == 0;
    }

    internal static bool IsEnabledFor(string runKeyPath, string approvedKeyPath, string expectedExePath)
    {
        string expected = NormalizePath(expectedExePath);
        if (String.IsNullOrEmpty(expected)) return false;

        string registered = null;
        using (var runKey = Registry.CurrentUser.OpenSubKey(runKeyPath))
        {
            if (runKey != null) registered = runKey.GetValue(ValueName) as string;
        }
        if (String.IsNullOrWhiteSpace(registered)) return false;

        string registeredPath = ParseCommandPath(registered);
        if (!String.Equals(registeredPath, expected, StringComparison.OrdinalIgnoreCase)) return false;

        using (var approvedKey = Registry.CurrentUser.OpenSubKey(approvedKeyPath))
        {
            if (approvedKey != null)
            {
                var data = approvedKey.GetValue(ValueName) as byte[];
                if (!IsApprovedBytesEnabled(data)) return false;
            }
        }
        return true;
    }

    internal static void SetEnabledFor(string runKeyPath, string approvedKeyPath, string exePath, bool enabled)
    {
        string normalized = NormalizePath(exePath);
        using (var runKey = Registry.CurrentUser.CreateSubKey(runKeyPath))
        {
            if (enabled) runKey.SetValue(ValueName, "\"" + normalized + "\"", RegistryValueKind.String);
            else runKey.DeleteValue(ValueName, false);
        }

        if (enabled)
        {
            using (var approvedKey = Registry.CurrentUser.OpenSubKey(approvedKeyPath, true))
            {
                if (approvedKey != null)
                {
                    var data = approvedKey.GetValue(ValueName) as byte[];
                    if (!IsApprovedBytesEnabled(data))
                        approvedKey.SetValue(ValueName, ApprovedEnabledBytes, RegistryValueKind.Binary);
                }
            }
        }
        else
        {
            using (var approvedKey = Registry.CurrentUser.OpenSubKey(approvedKeyPath, true))
            {
                if (approvedKey != null) approvedKey.DeleteValue(ValueName, false);
            }
        }
    }

    /// <summary>
    /// If TrayBox startup was previously enabled but points to a moved/deleted executable
    /// (for example after renaming dist-fluent to dist), automatically update the Run entry
    /// to the current executable path unless the user explicitly disabled it in Task Manager.
    /// </summary>
    internal static bool RepairStalePathFor(string runKeyPath, string approvedKeyPath, string currentExePath)
    {
        try
        {
            string current = NormalizePath(currentExePath);
            if (String.IsNullOrEmpty(current) || !File.Exists(current)) return false;

            string registered = null;
            using (var runKey = Registry.CurrentUser.OpenSubKey(runKeyPath))
            {
                if (runKey != null) registered = runKey.GetValue(ValueName) as string;
            }
            if (String.IsNullOrWhiteSpace(registered)) return false;

            using (var approvedKey = Registry.CurrentUser.OpenSubKey(approvedKeyPath))
            {
                if (approvedKey != null)
                {
                    var data = approvedKey.GetValue(ValueName) as byte[];
                    if (!IsApprovedBytesEnabled(data)) return false;
                }
            }

            string registeredPath = ParseCommandPath(registered);
            if (String.IsNullOrEmpty(registeredPath)) return false;
            if (String.Equals(registeredPath, current, StringComparison.OrdinalIgnoreCase)) return false;
            if (File.Exists(registeredPath)) return false;
            if (!String.Equals(Path.GetFileName(registeredPath), Path.GetFileName(current), StringComparison.OrdinalIgnoreCase))
                return false;

            using (var runKey = Registry.CurrentUser.CreateSubKey(runKeyPath))
            {
                runKey.SetValue(ValueName, "\"" + current + "\"", RegistryValueKind.String);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    internal static bool RepairStalePathIfNeeded()
    {
        return RepairStalePathFor(RunKeyPath, ApprovedRunKeyPath, CurrentExecutablePath());
    }

    internal static bool Enabled
    {
        get { return IsEnabledFor(RunKeyPath, ApprovedRunKeyPath, CurrentExecutablePath()); }
        set { SetEnabledFor(RunKeyPath, ApprovedRunKeyPath, CurrentExecutablePath(), value); }
    }
}

internal static class Resources
{
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    internal static Icon CreateIcon()
    {
        using (var bmp = new Bitmap(32, 32))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var brush = new SolidBrush(Color.FromArgb(70, 115, 216))) FillRoundedRectangle(g, brush, new RectangleF(2, 3, 28, 26), 7);
            using (var pen = new Pen(Color.White, 2.2f))
            {
                g.DrawLine(pen, 8, 12, 24, 12); g.DrawLine(pen, 11, 18, 21, 18); g.DrawLine(pen, 13, 23, 19, 23);
            }
            IntPtr handle = bmp.GetHicon();
            try { using (var nativeIcon = Icon.FromHandle(handle)) return (Icon)nativeIcon.Clone(); }
            finally { DestroyIcon(handle); }
        }
    }
    private static void FillRoundedRectangle(Graphics g, Brush b, RectangleF r, float radius)
    {
        using (var path = new GraphicsPath())
        {
            float d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure(); g.FillPath(b, path);
        }
    }
}
