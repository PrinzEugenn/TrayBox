// TrayBox notification-area capture. Based in part on the MIT-licensed
// systray-util architecture: https://github.com/glzr-io/zebar (see THIRD-PARTY.md).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal sealed class TrayItem
{
    public IntPtr Window;
    public uint Id, Callback, Version;
    public Guid Guid;
    public string Tip = "";
    public Icon Image;
    public uint ImageHandle;
    public ulong ImageFingerprint;
    public bool Boxed;
    public bool Pending;
    public uint OwnerProcessId;
    public DateTime MissingSince;
    public string SelectionIdentity;
    public Rectangle Anchor;
    internal Rectangle LastVisibleBounds;
    internal DateTime LastRehiddenAt;
    public string Key { get { return Guid != Guid.Empty ? Guid.ToString("D") : Window.ToInt64().ToString("X") + ":" + Id; } }
    internal string Label(string fallback)
    {
        string name = String.IsNullOrWhiteSpace(Tip) ? fallback : Tip.Replace('\n',' ').Replace('\r',' ').Trim();
        int split = SelectionIdentity == null ? -1 : SelectionIdentity.IndexOf('~');
        return split < 0 ? name : name + " (#" + SelectionIdentity.Substring(split + 1) + ")";
    }
}

internal sealed class TrayEngine : IDisposable
{
    private const uint WM_COPYDATA = 0x4A, WM_USER = 0x400, WM_ACTIVATEAPP = 0x1C, WM_COMMAND = 0x111;
    private const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_STATE = 8, NIF_GUID = 0x20;
    private const uint NIS_HIDDEN = 1;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
    private readonly Dictionary<string, TrayItem> items = new Dictionary<string, TrayItem>();
    private readonly System.Windows.Forms.Timer topTimer = new System.Windows.Forms.Timer();
    private readonly Dictionary<TrayItem,DateTime> clickVisibility = new Dictionary<TrayItem,DateTime>();
    private readonly List<TrayItem> visibilityWatch = new List<TrayItem>();
    private readonly uint reconcileMessage;
    private readonly uint captureInputMessage;
    private bool reconcilePosted;
    private readonly WndProc proc;
    private readonly CaptureMouseHookThread captureHookThread;
    private bool refreshPending;
    private bool pendingRefreshCanRetry;
    internal bool DragInProgress;
    internal string LastOperationError = "";
    internal readonly HashSet<int> DiscoveryDenied = new HashSet<int>();
    internal readonly HashSet<int> DiscoveryNotified = new HashSet<int>();
    private IntPtr realTray;
    private IntPtr window;
    private ushort atom;
    private DateTime captureUntil;
    private DateTime retryRefreshUntil;
    private DateTime nextInventoryCheck;
    private bool disposed;
    private bool selectionDirty;
    private readonly string className = "Shell_TrayWnd";
    private readonly string recoveryPath;
    private readonly string selectionPath;
    private readonly HashSet<string> selections = new HashSet<string>(StringComparer.Ordinal);
    private Dictionary<long,DateTime> ownerRetries = new Dictionary<long,DateTime>();
    private readonly HashSet<string> missingOwnerPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> lastMissingSelections = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<long> notifiedOwnersForMissing = new HashSet<long>();
    private bool ownersChanged = true;
    private DateTime nextOwnerCheck;
    private int ownerCheckSeconds = 2;
    private readonly List<TrayItem> unresolvedRemovals = new List<TrayItem>();
    public event Action Changed;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
    private delegate IntPtr MouseHookProc(int code, IntPtr wParam, IntPtr lParam);
    private delegate bool EnumWindowProc(IntPtr hwnd, IntPtr state);
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct WndClass { public uint Style; public WndProc Proc; public int ClsExtra, WndExtra; public IntPtr Instance, Icon, Cursor, Background; public string Menu, Class; }
    [StructLayout(LayoutKind.Sequential)] private struct CopyData { public IntPtr Kind; public int Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct WireIcon
    {
        public uint Size, Window, Id, Flags, Callback, Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public uint BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    private struct NotifyData
    {
        public uint Size; public IntPtr Window; public uint Id, Flags, Callback; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string InfoTitle;
        public uint InfoFlags; public Guid Guid; public IntPtr BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier { public uint Size; public IntPtr Window; public uint Id; public Guid Guid; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] private static extern ushort RegisterClassW(ref WndClass cls);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] private static extern bool UnregisterClassW(string name, IntPtr instance);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)] private static extern IntPtr CreateWindowExW(uint ex, string cls, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr FindWindowW(string cls, string title);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll", SetLastError=true)] private static extern IntPtr SetWindowsHookEx(int id, MouseHookProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool SendNotifyMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hwnd,StringBuilder name,int capacity);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowProc callback, IntPtr state);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowProc callback, IntPtr state);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out NativeRect rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [StructLayout(LayoutKind.Sequential)] private struct GuiThreadInfo
    {
        public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("shell32.dll", CharSet=CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint action, ref NotifyData data);
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier id, out NativeRect rect);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);

    public TrayEngine(string recoveryFile = null, string selectionFile = null)
    {
        recoveryPath = recoveryFile;
        selectionPath = selectionFile;
        LoadSelections();
        realTray = WaitForRealTray(TimeSpan.FromSeconds(10));
        if (realTray == IntPtr.Zero) throw new InvalidOperationException(TrayText.TextFor(TextKey.TaskbarNotFound));
        proc = HandleMessage;
        reconcileMessage = RegisterWindowMessageW("TrayBox.ReconcileCollectedIcons");
        captureInputMessage = RegisterWindowMessageW("TrayBox.CaptureUserInput");
        captureHookThread = new CaptureMouseHookThread(captureInputMessage);
        var wc = new WndClass { Proc = proc, Class = className, Instance = GetModuleHandleW(null) };
        atom = RegisterClassW(ref wc);
        if (atom == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        topTimer.Interval = 250;
        topTimer.Tick += delegate {
            var now = DateTime.UtcNow;
            if (window != IntPtr.Zero && now >= captureUntil) StopCapture();
            if (!IsWindow(realTray))
            {
                realTray = FindRealTray();
                nextInventoryCheck = DateTime.MinValue;
                if (realTray != IntPtr.Zero)
                {
                    refreshPending = true;
                    pendingRefreshCanRetry = true;
                }
            }
            bool idle = !DragInProgress && !AnyMouseButtonDown();
            if (refreshPending && idle) Refresh(pendingRefreshCanRetry);
            EndClickVisibility(now);
            bool checkInventory = now >= nextInventoryCheck;
            if (IsWindow(realTray))
            {
                if (!IsCapturing && (!checkInventory || !idle)) CheckVisibleBoxedIcons(now);
                if (idle)
                {
                    if (checkInventory) PruneClosedWindows();
                    ReconcileSelections(now, checkInventory);
                    if (checkInventory)
                    {
                        nextInventoryCheck = now.AddSeconds(2);
                        if (!IsCapturing) DiscoverMissingSelections(now);
                    }
                }
            }
            int desiredInterval = now < fastWatchUntil ? 60 : 250;
            if (topTimer.Interval != desiredInterval) topTimer.Interval = desiredInterval;
            if (selectionDirty && TrySaveSelections()) Notify();
        };
        topTimer.Start();
        StartCapture();
    }
    private void LoadSelections()
    {
        if (selectionPath == null || !File.Exists(selectionPath)) return;
        bool changed = false;
        foreach (var raw in File.ReadAllLines(selectionPath))
        {
            if (raw.Length == 0) continue;
            string normalized = ProcessAccess.NormalizeSelectionKey(raw);
            if (!String.Equals(normalized, raw, StringComparison.Ordinal)) changed = true;
            if (!selections.Add(normalized)) changed = true;
        }
        if (changed && !TrySaveSelections()) selectionDirty = true;
    }

    internal static IntPtr WaitForRealTray(TimeSpan timeout)
    {
        IntPtr tray = FindRealTray();
        if (tray != IntPtr.Zero) return tray;
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            System.Threading.Thread.Sleep(200);
            tray = FindRealTray();
            if (tray != IntPtr.Zero) return tray;
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindRealTray()
    {
        IntPtr next = IntPtr.Zero;
        while ((next = FindWindowExW(IntPtr.Zero, next, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            uint pid; GetWindowThreadProcessId(next, out pid);
            try { using (var proc = Process.GetProcessById((int)pid)) { if (String.Equals(proc.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase)) return next; } }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        return IntPtr.Zero;
    }
    private bool StartCapture()
    {
        if (disposed || DragInProgress || AnyMouseButtonDown()) return false;
        if (window == IntPtr.Zero)
        {
            window = CreateWindowExW(0x88, className, className, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
            if (window == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            captureHookThread.Install(window);
        }
        SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
        captureUntil = DateTime.UtcNow.AddMilliseconds(1600);
        return true;
    }
    internal static bool AnyMouseButtonDown() { return (GetAsyncKeyState(1) & 0x8000) != 0 || (GetAsyncKeyState(2) & 0x8000) != 0 || (GetAsyncKeyState(4) & 0x8000) != 0; }
    private void OnCaptureUserInput(uint message)
    {
        if (message != 0x201 && message != 0x204 && message != 0x207 && message != 0x20b) return;
        bool retry = DateTime.UtcNow < retryRefreshUntil;
        StopCapture();
        if (retry && !refreshPending)
        {
            refreshPending = true;
            pendingRefreshCanRetry = false;
        }
    }
    private void StopCapture()
    {
        retryRefreshUntil = DateTime.MinValue;
        reconcilePosted = false;
        if (captureHookThread != null) captureHookThread.Uninstall();
        if (window == IntPtr.Zero) return;
        DestroyWindow(window); window = IntPtr.Zero;
    }

    // Dedicated zero-UI highest-priority thread for the temporary capture WH_MOUSE_LL hook.
    // Prevents WM_COPYDATA forwarding, icon decoding, WebView2, or UIA on the UI thread from
    // ever stalling the OS mouse cursor while capture is active.
    private sealed class CaptureMouseHookThread : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeMsg
        {
            public IntPtr Hwnd;
            public uint Message;
            public IntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public int PtX;
            public int PtY;
        }

        private const uint WmQuit = 0x0012;
        private const uint MsgInstall = 0x8001;
        private const uint MsgUninstall = 0x8002;

        [DllImport("user32.dll")] private static extern bool PeekMessageW(out NativeMsg msg, IntPtr hwnd, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern int GetMessageW(out NativeMsg msg, IntPtr hwnd, uint min, uint max);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref NativeMsg msg);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref NativeMsg msg);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool PostThreadMessageW(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

        private readonly object gate = new object();
        private readonly uint inputMessage;
        private readonly MouseHookProc hookProc;
        private readonly Thread thread;
        private uint nativeThreadId;
        private IntPtr hook;
        private IntPtr targetWindow;
        private bool disposed;

        internal CaptureMouseHookThread(uint notifyMessage)
        {
            inputMessage = notifyMessage;
            hookProc = HookCallback;
            System.Runtime.CompilerServices.RuntimeHelpers.PrepareDelegate(hookProc);
            using (var ready = new ManualResetEventSlim(false))
            {
                thread = new Thread(delegate() { Run(ready); });
                thread.IsBackground = true;
                thread.Priority = ThreadPriority.Highest;
                thread.Name = "TrayBox capture mouse hook";
                thread.Start();
                ready.Wait(TimeSpan.FromSeconds(2));
            }
        }

        internal void Install(IntPtr hwnd)
        {
            lock (gate)
            {
                if (disposed || nativeThreadId == 0) return;
                PostThreadMessageW(nativeThreadId, MsgInstall, hwnd, IntPtr.Zero);
            }
        }

        internal void Uninstall()
        {
            lock (gate)
            {
                if (disposed || nativeThreadId == 0) return;
                PostThreadMessageW(nativeThreadId, MsgUninstall, IntPtr.Zero, IntPtr.Zero);
            }
        }

        private IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                uint msg = unchecked((uint)wParam.ToInt64());
                if ((msg == 0x201 || msg == 0x204 || msg == 0x207 || msg == 0x20b) && targetWindow != IntPtr.Zero && inputMessage != 0)
                    PostMessageW(targetWindow, inputMessage, wParam, IntPtr.Zero);
            }
            return CallNextHookEx(hook, code, wParam, lParam);
        }

        private void Run(ManualResetEventSlim ready)
        {
            NativeMsg msg;
            PeekMessageW(out msg, IntPtr.Zero, 0, 0, 0);
            nativeThreadId = GetCurrentThreadId();
            ready.Set();
            try
            {
                while (GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    if (msg.Hwnd == IntPtr.Zero && msg.Message == MsgInstall)
                    {
                        targetWindow = msg.WParam;
                        if (hook == IntPtr.Zero)
                            hook = SetWindowsHookEx(14, hookProc, IntPtr.Zero, 0);
                        continue;
                    }
                    if (msg.Hwnd == IntPtr.Zero && msg.Message == MsgUninstall)
                    {
                        targetWindow = IntPtr.Zero;
                        if (hook != IntPtr.Zero)
                        {
                            UnhookWindowsHookEx(hook);
                            hook = IntPtr.Zero;
                        }
                        continue;
                    }
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }
            }
            finally
            {
                targetWindow = IntPtr.Zero;
                if (hook != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(hook);
                    hook = IntPtr.Zero;
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                if (nativeThreadId != 0)
                {
                    PostThreadMessageW(nativeThreadId, MsgUninstall, IntPtr.Zero, IntPtr.Zero);
                    PostThreadMessageW(nativeThreadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
                }
            }
            if (thread != null) thread.Join(TimeSpan.FromSeconds(1));
        }
    }
    public void Refresh() { Refresh(true); }
    private void Refresh(bool canRetry)
    {
        if (!StartCapture()) { refreshPending = true; pendingRefreshCanRetry = canRetry; return; }
        refreshPending = false;
        retryRefreshUntil = canRetry ? DateTime.UtcNow.AddMilliseconds(800) : DateTime.MinValue;
        uint message = RegisterWindowMessageW("TaskbarCreated");
        if (message == 0) return;
        if (visibilityWatch.Count == 0)
            SendNotifyMessageW(new IntPtr(0xffff), message, IntPtr.Zero, IntPtr.Zero);
        else
        {
            // Steam deletes and recreates its icon in response to this message.
            // Known owners keep their registrations. Missing icons of the same
            // app can still be requested explicitly through targeted discovery.
            var knownOwners = new HashSet<uint>();
            foreach (var item in visibilityWatch)
            {
                uint pid;
                if (item.MissingSince == DateTime.MinValue && GetWindowThreadProcessId(item.Window,out pid) != 0 && pid == item.OwnerProcessId)
                    knownOwners.Add(pid);
            }
            EnumWindows(delegate(IntPtr hwnd, IntPtr unused) {
                uint pid;
                if (GetWindowThreadProcessId(hwnd,out pid) != 0 && !knownOwners.Contains(pid))
                    SendNotifyMessageW(hwnd,message,IntPtr.Zero,IntPtr.Zero);
                return window != IntPtr.Zero;
            },IntPtr.Zero);
        }
    }
    // Notify only windows belonging to explicitly identified processes, including
    // message-only owners missed by HWND_BROADCAST. Never signal Explorer or self.
    internal bool RefreshProcesses(IEnumerable<int> processIds)
    {
        DiscoveryDenied.Clear();
        DiscoveryNotified.Clear();
        var targets=new HashSet<uint>(); uint shellPid; GetWindowThreadProcessId(realTray,out shellPid);
        uint self; using(var process=Process.GetCurrentProcess()) self=(uint)process.Id;
        foreach (int processId in processIds) if (processId>0 && (uint)processId!=self && (uint)processId!=shellPid) targets.Add((uint)processId);
        if (targets.Count==0) return false;
        var windows=new List<IntPtr>(); var counts=new Dictionary<uint,int>();
        EnumWindowProc callback=delegate(IntPtr hwnd,IntPtr unused) {
            uint pid; GetWindowThreadProcessId(hwnd,out pid);
            if (!targets.Contains(pid)) return true;
            int count; counts.TryGetValue(pid,out count); if (count>=64) return true;
            counts[pid]=count+1;
            windows.Add(hwnd);
            return true;
        };
        EnumWindows(callback,IntPtr.Zero);
        IntPtr messageWindow=IntPtr.Zero; int visited=0;
        while (visited++<4096 && (messageWindow=FindWindowExW(new IntPtr(-3),messageWindow,null,null))!=IntPtr.Zero)
        {
            callback(messageWindow,IntPtr.Zero);
            EnumChildWindows(messageWindow,callback,IntPtr.Zero);
        }
        if (windows.Count==0 || !StartCapture()) return false;
        uint message=RegisterWindowMessageW("TaskbarCreated");
        if (message==0) { StopCapture(); return false; }
        int sent=0;
        foreach(var hwnd in windows)
        {
            if (window==IntPtr.Zero) break;
            uint pid; GetWindowThreadProcessId(hwnd,out pid);
            if (targets.Contains(pid)) {
                if(SendNotifyMessageW(hwnd,message,IntPtr.Zero,IntPtr.Zero)) { sent++; DiscoveryNotified.Add((int)pid); }
                else if(Marshal.GetLastWin32Error()==5) DiscoveryDenied.Add((int)pid);
            }
        }
        if (sent==0) StopCapture();
        return sent>0;
    }
    internal bool IsCapturing { get { return window != IntPtr.Zero; } }
    internal IntPtr NativeTrayWindow { get { return realTray; } }
    public List<TrayItem> Snapshot() { return new List<TrayItem>(items.Values); }
    internal bool ContainsItem(TrayItem item)
    {
        TrayItem current;
        return item != null && items.TryGetValue(item.Key,out current) && current == item;
    }
    private static bool HasSameOwner(TrayItem item,out uint pid)
    {
        return GetWindowThreadProcessId(item.Window,out pid) != 0 && pid != 0 && pid == item.OwnerProcessId;
    }
    private void PruneClosedWindows()
    {
        bool changed = false;
        foreach (var item in Snapshot())
        {
            if (item.Window == IntPtr.Zero) continue;
            uint pid;
            if (GetWindowThreadProcessId(item.Window, out pid) != 0 && (item.OwnerProcessId == 0 || pid == item.OwnerProcessId)) continue;
            RemoveItem(item); changed = true;
        }
        if (changed)
        {
            TryWriteRecovery();
            Notify();
        }
    }
    private void RemoveItem(TrayItem item)
    {
        if (item.SelectionIdentity != null) ownersChanged = true;
        items.Remove(item.Key);
        visibilityWatch.Remove(item);
        clickVisibility.Remove(item);
        if (item.Image != null) item.Image.Dispose();
    }

    private void UpdateMissingOwnerPaths()
    {
        ownersChanged = false;
        nextOwnerCheck = DateTime.MinValue;
        ownerCheckSeconds = 2;
        missingOwnerPaths.Clear();
        var missing = MissingSelections();
        if (!lastMissingSelections.SetEquals(missing))
        {
            ownerRetries.Clear();
            notifiedOwnersForMissing.Clear();
            lastMissingSelections.Clear();
            lastMissingSelections.UnionWith(missing);
        }
        foreach (string selection in missing)
        {
            string path, icon;
            if (DescribeSelection(selection, out path, out icon)) missingOwnerPaths.Add(path);
        }
    }

    internal List<string> MissingSelections()
    {
        var missing = new HashSet<string>(selections, selections.Comparer);
        foreach (var item in items.Values)
            if (item.Callback != 0 && item.SelectionIdentity != null) missing.Remove(item.SelectionIdentity);
        var result = new List<string>(missing);
        result.Sort(StringComparer.Ordinal);
        return result;
    }

    internal static bool DescribeSelection(string selection, out string path, out string icon)
    {
        path = icon = "";
        int slot = selection.IndexOf('~');
        try
        {
            string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(slot < 0 ? selection : selection.Substring(0, slot)));
            int split = decoded.LastIndexOf('|');
            if (split <= 0 || split == decoded.Length - 1) return false;
            path = decoded.Substring(0, split);
            icon = decoded.Substring(split + 1);
            if (slot >= 0) icon += " (#" + selection.Substring(slot + 1) + ")";
            return true;
        }
        catch (FormatException) { return false; }
    }

    internal bool ForgetMissingSelection(string selection)
    {
        if (!MissingSelections().Contains(selection)) return false;
        selections.Remove(selection);
        ownersChanged = true;
        selectionDirty = !TrySaveSelections();
        Notify();
        return true;
    }

    private void DiscoverMissingSelections(DateTime now)
    {
        if (ownersChanged)
        {
            UpdateMissingOwnerPaths();
            if (missingOwnerPaths.Count == 0) ownerRetries.Clear();
        }
        if (missingOwnerPaths.Count == 0 || now < nextOwnerCheck) return;
        var retries = new Dictionary<long,DateTime>();
        var targets = new Dictionary<int,long>();
        int session;
        using (var own = Process.GetCurrentProcess()) session = own.SessionId;
        var nameSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pathsByName = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in missingOwnerPaths)
        {
            string name;
            try { name = Path.GetFileNameWithoutExtension(path); }
            catch (ArgumentException) { continue; }
            if (String.IsNullOrWhiteSpace(name) || name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) continue;
            nameSet.Add(name);
            HashSet<string> expectedPaths;
            if (!pathsByName.TryGetValue(name, out expectedPaths))
            {
                expectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                pathsByName[name] = expectedPaths;
            }
            expectedPaths.Add(path);
        }
        if (nameSet.Count == 0)
        {
            ownerRetries = retries;
            nextOwnerCheck = now.AddSeconds(ownerCheckSeconds);
            ownerCheckSeconds = Math.Min(30, ownerCheckSeconds * 2);
            notifiedOwnersForMissing.IntersectWith(retries.Keys);
            return;
        }
        if (nameSet.Count == 1)
        {
            string singleName = null;
            foreach (string n in nameSet) { singleName = n; break; }
            HashSet<string> singlePaths = pathsByName[singleName];
            foreach (var process in Process.GetProcessesByName(singleName)) using (process)
            {
                ProcessMissingOwner(process, session, singlePaths, now, retries, targets);
            }
        }
        else
        {
            foreach (var process in Process.GetProcesses()) using (process)
            {
                HashSet<string> expectedPaths = null;
                try
                {
                    pathsByName.TryGetValue(process.ProcessName, out expectedPaths);
                }
                catch (InvalidOperationException) { continue; }
                catch (System.ComponentModel.Win32Exception) { continue; }
                if (expectedPaths == null) continue;
                ProcessMissingOwner(process, session, expectedPaths, now, retries, targets);
            }
        }
        ownerRetries = retries;
        nextOwnerCheck = now.AddSeconds(ownerCheckSeconds);
        ownerCheckSeconds = Math.Min(30, ownerCheckSeconds * 2);
        foreach (var retry in retries.Values)
            if (retry < nextOwnerCheck) nextOwnerCheck = retry;
        notifiedOwnersForMissing.IntersectWith(retries.Keys);
        if (targets.Count > 0 && RefreshProcesses(targets.Keys))
            foreach (int pid in DiscoveryNotified) notifiedOwnersForMissing.Add(targets[pid]);
    }

    private void ProcessMissingOwner(Process process, int session, HashSet<string> expectedPaths, DateTime now,
        Dictionary<long,DateTime> retries, Dictionary<int,long> targets)
    {
        try
        {
            string actual; long created; int level, error;
            if (process.SessionId != session || !ProcessAccess.TryRead((uint)process.Id, out actual, out created, out level, out error)
                || !expectedPaths.Contains(ProcessAccess.NormalizeExecutablePath(actual))) return;
            DateTime retry;
            bool tried = ownerRetries.TryGetValue(created, out retry);
            if (now >= retry)
            {
                // One refresh can reveal sibling icons. Repeatedly asking
                // a healthy owner about an offline sibling rebuilds its
                // existing icons every 30 seconds in apps such as Steam.
                if (!notifiedOwnersForMissing.Contains(created) || !visibilityWatch.Exists(item => item.OwnerProcessId == (uint)process.Id && item.MissingSince == DateTime.MinValue))
                    targets[process.Id] = created;
                retry = now.AddSeconds(tried ? 30 : 4);
            }
            retries[created] = retry;
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    internal void ReconcileSelections(DateTime now, bool checkInventory)
    {
        if (!checkInventory)
        {
            bool pending = false;
            foreach (var item in items.Values) if (item.Pending) { pending = true; break; }
            if (!pending) return;
        }
        bool removed = false;
        foreach (var item in Snapshot())
        {
            if ((!item.Pending && !checkInventory) || clickVisibility.ContainsKey(item)) continue;
            bool wasPending = item.Pending;
            item.Pending = false;
            if (!item.Boxed)
            {
                if (item.Callback != 0 && item.SelectionIdentity != null && selections.Contains(item.SelectionIdentity)) Hide(item, true);
                continue;
            }

            // A registered icon can be recreated outside a scan. Reapply the user's
            // choice by its shell identity and give a temporary deletion time to recover.
            var bounds = Rectangle.Empty;
            if (!wasPending && !IsCapturing && item.MissingSince == DateTime.MinValue &&
                QueryIconRectangle(item,out bounds) == 1) continue; // S_FALSE: registered but hidden.
            if (RehideBoxedIcon(item,bounds)) continue;
            if (item.MissingSince == DateTime.MinValue) item.MissingSince = now;
            else if (now - item.MissingSince >= TimeSpan.FromSeconds(2))
            {
                RemoveItem(item);
                removed = true;
            }
        }
        if (!removed) return;
        TryWriteRecovery();
        Notify();
    }
    private DateTime fastWatchUntil;
    internal bool HasHealthyBoxedOwner(uint pid)
    {
        if (pid == 0) return false;
        foreach (var item in visibilityWatch)
        {
            uint actual;
            if (item.MissingSince == DateTime.MinValue &&
                GetWindowThreadProcessId(item.Window, out actual) != 0 &&
                actual == pid && actual == item.OwnerProcessId)
                return true;
        }
        return false;
    }
    private void CheckVisibleBoxedIcons(DateTime now)
    {
        for (int i = 0; i < visibilityWatch.Count; i++)
        {
            var item = visibilityWatch[i];
            if (clickVisibility.ContainsKey(item)) continue;
            Rectangle bounds;
            if (GetIconBounds(item, out bounds) && RehideBoxedIcon(item, bounds))
                fastWatchUntil = now.AddSeconds(15);
        }
    }
    private bool RehideBoxedIcon(TrayItem item,Rectangle bounds)
    {
        if (!SetShellHidden(item,true)) return false;
        if (!bounds.IsEmpty)
        {
            item.LastVisibleBounds = bounds;
            item.LastRehiddenAt = DateTime.UtcNow;
        }
        item.Pending = false;
        item.MissingSince = DateTime.MinValue;
        return true;
    }
    internal TrayItem FindVisibleIconAt(Point point)
    {
        bool needsAccessibleBounds;
        return FindVisibleIconAt(point,out needsAccessibleBounds);
    }
    internal TrayItem FindVisibleIconAt(Point point,out bool needsAccessibleBounds)
    {
        needsAccessibleBounds=false;
        TrayItem match = null;
        foreach (var item in Snapshot())
        {
            if (item.Boxed || item.Callback == 0 || IsOwnIcon(item)) continue;
            Rectangle bounds;
            if (!GetIconBounds(item, out bounds)) { needsAccessibleBounds=true; continue; }
            if (!bounds.Contains(point)) continue;
            if (match != null) { needsAccessibleBounds=false; return null; }
            match = item;
        }
        return match;
    }
    internal static bool GetIconBounds(TrayItem item, out Rectangle bounds)
    {
        return QueryIconRectangle(item,out bounds) == 0 && !bounds.IsEmpty;
    }
    private static int QueryIconRectangle(TrayItem item,out Rectangle bounds)
    {
        var id = new NotifyIconIdentifier { Size = (uint)Marshal.SizeOf(typeof(NotifyIconIdentifier)), Window = item.Window, Id = item.Id, Guid = item.Guid };
        NativeRect rect;
        int result = Shell_NotifyIconGetRect(ref id,out rect);
        bounds = result == 0 && rect.Right > rect.Left && rect.Bottom > rect.Top ?
            Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom) : Rectangle.Empty;
        return result;
    }
    internal bool TryGetBounds(TrayItem item, out Rectangle bounds)
    {
        return GetIconBounds(item, out bounds);
    }
    internal bool IsNativeTrayRegion(Point point)
    {
        NativeRect rect;
        return IsWindow(realTray) && GetWindowRect(realTray, out rect) && Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom).Contains(point);
    }
    public void CancelNativeDrag()
    {
        uint pid; uint thread = GetWindowThreadProcessId(realTray, out pid);
        var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
        if (thread != 0 && GetGUIThreadInfo(thread, ref info) && info.Capture != IntPtr.Zero)
            PostMessageW(info.Capture, 0x001f, IntPtr.Zero, IntPtr.Zero);
    }

    private IntPtr HandleMessage(IntPtr h, uint m, IntPtr w, IntPtr l)
    {
        try
        {
            if (m == captureInputMessage && captureInputMessage != 0)
            {
                if (!disposed) OnCaptureUserInput(unchecked((uint)w.ToInt64()));
                return IntPtr.Zero;
            }
            if (m == reconcileMessage && reconcileMessage != 0)
            {
                if (!reconcilePosted) return IntPtr.Zero;
                reconcilePosted = false;
                if (!disposed && !DragInProgress && !AnyMouseButtonDown()) ReconcileSelections(DateTime.UtcNow,false);
                return IntPtr.Zero;
            }
            if (m == WM_COPYDATA && l != IntPtr.Zero)
            {
                var cd = (CopyData)Marshal.PtrToStructure(l, typeof(CopyData));
                if (cd.Kind.ToInt64() == 1 && cd.Data != IntPtr.Zero && cd.Size >= 8 + 16)
                {
                    uint action = unchecked((uint)Marshal.ReadInt32(cd.Data, 4));
                    IntPtr result = IsWindow(realTray) ? SendMessageW(realTray, m, w, l) : IntPtr.Zero;
                    try { CaptureWire(action, IntPtr.Add(cd.Data, 8), cd.Size - 8); } catch { }
                    return result;
                }
                else if (cd.Kind.ToInt64() == 3 && cd.Data != IntPtr.Zero && cd.Size >= 40)
                {
                    uint command = unchecked((uint)Marshal.ReadInt32(cd.Data, 4));
                    uint handle = unchecked((uint)Marshal.ReadInt32(cd.Data, 16));
                    uint id = unchecked((uint)Marshal.ReadInt32(cd.Data, 20));
                    Guid guid = (Guid)Marshal.PtrToStructure(IntPtr.Add(cd.Data, 24), typeof(Guid));
                    TrayItem owned = null;
                    foreach (var item in items.Values)
                        if (item.Boxed && ((guid != Guid.Empty && item.Guid == guid) || (item.Window.ToInt64() == handle && item.Id == id))) { owned = item; break; }
                    if (owned != null && (command == 1 || command == 2))
                    {
                        var pt = Cursor.Position;
                        Rectangle bounds = owned.Anchor.IsEmpty ? new Rectangle(pt.X, pt.Y, 1, 1) : owned.Anchor;
                        ushort first = unchecked((ushort)(command == 1 ? bounds.Left : bounds.Top));
                        ushort last = unchecked((ushort)(command == 1 ? bounds.Right : bounds.Bottom));
                        return new IntPtr(unchecked((int)((uint)first | ((uint)last << 16))));
                    }
                }
            }
            if ((m == WM_COPYDATA || m == WM_ACTIVATEAPP || m == WM_COMMAND) && IsWindow(realTray))
                return SendMessageW(realTray, m, w, l);
            if (m >= WM_USER && IsWindow(realTray)) { PostMessageW(realTray, m, w, l); return IntPtr.Zero; }
        }
        catch { }
        return DefWindowProcW(h, m, w, l);
    }

    // Shell messages can contain an older, shorter NOTIFYICONDATA layout.
    // Copy only the available bytes into a zero-filled full-size buffer and
    // disregard fields whose bytes are absent; never read past WM_COPYDATA.
    internal void CaptureWire(uint action, IntPtr payload, int length)
    {
        int full = Marshal.SizeOf(typeof(WireIcon));
        if (payload == IntPtr.Zero || length < 16) return;
        int count = Math.Min(length, full);
        var bytes = new byte[full];
        Marshal.Copy(payload, bytes, 0, count);
        IntPtr buffer = Marshal.AllocHGlobal(full);
        try
        {
            Marshal.Copy(bytes, 0, buffer, full);
            var data = (WireIcon)Marshal.PtrToStructure(buffer, typeof(WireIcon));
            if (count < Marshal.OffsetOf(typeof(WireIcon), "Callback").ToInt32() + 4) data.Flags &= ~NIF_MESSAGE;
            if (count < Marshal.OffsetOf(typeof(WireIcon), "Icon").ToInt32() + 4) data.Flags &= ~NIF_ICON;
            if (count < Marshal.OffsetOf(typeof(WireIcon), "Tip").ToInt32() + 2) data.Flags &= ~NIF_TIP;
            if (count < Marshal.OffsetOf(typeof(WireIcon), "StateMask").ToInt32() + 4) data.Flags &= ~NIF_STATE;
            if (count < Marshal.OffsetOf(typeof(WireIcon), "Guid").ToInt32() + 16) data.Flags &= ~NIF_GUID;
            if (action == NIM_SETVERSION && count < Marshal.OffsetOf(typeof(WireIcon), "Version").ToInt32() + 4) return;
            Capture(action, data);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private void Capture(uint action, WireIcon data)
    {
        if (data.Window == 0) return;
        var candidate = new TrayItem { Window = new IntPtr((long)data.Window), Id = data.Id, Guid = (data.Flags & NIF_GUID) != 0 ? data.Guid : Guid.Empty };
        TrayItem item;
        if (!items.TryGetValue(candidate.Key, out item))
        {
            foreach (var old in items.Values)
                if (old.Window == candidate.Window && old.Id == candidate.Id && (candidate.Guid == Guid.Empty || old.Guid == Guid.Empty)) { item = old; break; }
        }
        uint owner;
        GetWindowThreadProcessId(candidate.Window,out owner);
        if (item != null && item.Window == candidate.Window && item.OwnerProcessId != 0 && owner != item.OwnerProcessId)
        {
            if (action != NIM_ADD || owner == 0) return;
            // The window handle and numeric icon ID can be recycled independently of our inventory timer.
            bool hadRecovery = item.Boxed;
            RemoveItem(item);
            if (hadRecovery) TryWriteRecovery();
            item = null;
        }
        if (action == NIM_DELETE)
        {
            if (item == null || item.Window != candidate.Window) return;
            if (item.Boxed)
            {
                if (item.MissingSince == DateTime.MinValue) item.MissingSince = DateTime.UtcNow;
                item.Pending = false;
            }
            else { RemoveItem(item); Notify(); }
            return;
        }
        if (action != NIM_ADD && action != NIM_MODIFY && action != NIM_SETVERSION) return;
        if (item == null && action != NIM_ADD && (data.Flags & (NIF_MESSAGE | NIF_ICON | NIF_TIP)) == 0) return;
        bool changed = false;
        if (item != null && item.Window != candidate.Window)
        {
            if (action != NIM_ADD) return;
            // Keep the choice for a returning GUID, but retire references held by
            // gestures and menus that started on the old callback window.
            if (item.Boxed)
            {
                string identity = Identity(candidate);
                if (identity == null || item.SelectionIdentity == null ||
                    (item.SelectionIdentity != identity && !item.SelectionIdentity.StartsWith(identity+"~",StringComparison.Ordinal))) return;
                candidate.Boxed = true;
                candidate.SelectionIdentity = item.SelectionIdentity;
                candidate.OwnerProcessId = owner;
                items[candidate.Key] = candidate;
                if (!TryWriteRecovery()) { items[item.Key] = item; return; }
            }
            RemoveItem(item);
            if (candidate.Boxed) visibilityWatch.Add(candidate);
            item = null;
        }
        if (item == null) { item = candidate; items[item.Key] = item; changed = true; }
        if (action == NIM_ADD || item.OwnerProcessId == 0) item.OwnerProcessId = owner;
        bool lackedCallback = item.Callback == 0;
        if ((data.Flags & NIF_MESSAGE) != 0 && item.Callback != data.Callback) {
            if (item.SelectionIdentity != null) ownersChanged = true;
            item.Callback = data.Callback; changed = true;
        }
        if ((data.Flags & NIF_TIP) != 0 && item.Tip != (data.Tip ?? "")) { item.Tip = data.Tip ?? ""; changed = true; }
        if (action == NIM_SETVERSION && item.Version != data.Version) { item.Version = data.Version; changed = true; }
        if ((data.Flags & NIF_ICON) != 0 && data.Icon != 0)
        {
            Icon icon = null;
            try
            {
                icon = (Icon)Icon.FromHandle(new IntPtr((long)data.Icon)).Clone();
                ulong fingerprint;
                using (var image = icon.ToBitmap()) fingerprint = Fingerprint(image);
                if (item.Image == null || item.ImageHandle != data.Icon || item.ImageFingerprint != fingerprint)
                {
                    if (item.Image != null) item.Image.Dispose();
                    item.Image = icon; icon = null; item.ImageHandle = data.Icon; item.ImageFingerprint = fingerprint; changed = true;
                }
            }
            catch (ArgumentException) { }
            catch (System.Runtime.InteropServices.ExternalException) { }
            finally { if (icon != null) icon.Dispose(); }
        }
        bool becameVisible = action == NIM_MODIFY && (data.Flags & NIF_STATE) != 0 &&
            (data.StateMask & NIS_HIDDEN) != 0 && (data.State & NIS_HIDDEN) == 0;
        if (item.Boxed && (action == NIM_ADD || becameVisible))
        {
            if (action == NIM_ADD) item.MissingSince = DateTime.MinValue;
            item.Pending = true;
        }
        if (!item.Boxed && item.Callback != 0 && (action == NIM_ADD || lackedCallback) && selections.Count > 0)
        {
            string identity = SelectionKey(item);
            if (identity != null && selections.Contains(identity)) { item.SelectionIdentity = identity; item.Pending = true; ownersChanged = true; }
        }
        if (item.Pending && window != IntPtr.Zero && reconcileMessage != 0 && !reconcilePosted)
            reconcilePosted = PostMessageW(window,reconcileMessage,IntPtr.Zero,IntPtr.Zero);
        if (changed) Notify();
    }
    private void Notify() { var handler = Changed; if (handler != null) handler(); }
    private static ulong Fingerprint(Bitmap image)
    {
        unchecked
        {
            ulong hash = 14695981039346656037UL;
            hash = (hash ^ (uint)image.Width) * 1099511628211UL;
            hash = (hash ^ (uint)image.Height) * 1099511628211UL;
            int columns = Math.Min(16, image.Width), rows = Math.Min(16, image.Height);
            for (int y = 0; y < rows; y++) for (int x = 0; x < columns; x++)
                hash = (hash ^ (uint)image.GetPixel(x * image.Width / columns, y * image.Height / rows).ToArgb()) * 1099511628211UL;
            return hash;
        }
    }

    public bool Hide(TrayItem item, bool hide)
    {
        if (!ContainsItem(item)) { LastOperationError=TrayText.TextFor(TextKey.IdentityChanged); return false; }
        bool wasBoxed = item.Boxed;
        if (hide && recoveryPath != null)
        {
            item.Boxed = true;
            try { WriteRecovery(); }
            catch { item.Boxed = wasBoxed; LastOperationError=TrayText.TextFor(TextKey.RecoveryRecordFailed); return false; }
        }
        bool success = SetShellHidden(item,hide);
        if(!success) LastOperationError=TrayText.TextFor(TextKey.WindowsVisibilityFailed);
        if (success)
        {
            if (hide && !wasBoxed) visibilityWatch.Add(item);
            else if (!hide) visibilityWatch.Remove(item);
            clickVisibility.Remove(item);
            item.Boxed = hide;
            item.Pending = false;
            item.MissingSince = DateTime.MinValue;
        }
        else item.Boxed = wasBoxed;
        if (recoveryPath != null && (!hide || !success)) { try { WriteRecovery(); } catch { } }
        if (item.Boxed != wasBoxed) Notify();
        return success;
    }

    private static string Identity(TrayItem item)
    {
        int error;
        return Identity(item,out error);
    }
    internal string SelectionKey(TrayItem item)
    {
        if (item.SelectionIdentity != null) return item.SelectionIdentity;
        string identity = Identity(item);
        return identity == null ? null : AssignSelectionSlot(item, identity);
    }

    // Legacy single-icon records own slot one. Identical registrations have no
    // durable per-instance ID, so a returning window takes a free saved slot.
    internal string AssignSelectionSlot(TrayItem item, string identity)
    {
        if (item.SelectionIdentity != null) return item.SelectionIdentity;
        var occupied = new HashSet<string>(StringComparer.Ordinal);
        foreach (var other in items.Values)
            if (other.SelectionIdentity != null) occupied.Add(other.SelectionIdentity);
        string chosen = null;
        string prefix = identity + "~";
        int best = Int32.MaxValue;
        foreach (string saved in selections)
        {
            if (occupied.Contains(saved)) continue;
            if (saved == identity) { chosen = saved; break; }
            int slot;
            if (saved.StartsWith(prefix, StringComparison.Ordinal) &&
                Int32.TryParse(saved.Substring(prefix.Length), out slot) && slot >= 2 && slot < best)
            { chosen = saved; best = slot; }
        }
        if (chosen == null)
        {
            chosen = identity;
            for (int slot = 2; occupied.Contains(chosen); slot++)
                chosen = prefix + slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        item.SelectionIdentity = chosen;
        ownersChanged = true;
        return chosen;
    }
    private static string Identity(TrayItem item,out int error)
    {
        error=0;
        try
        {
            uint pid; GetWindowThreadProcessId(item.Window, out pid);
            string path; long created; int integrity;
            if (!ProcessAccess.TryRead(pid,out path,out created,out integrity,out error) || String.IsNullOrEmpty(path)) return null;
            path=ProcessAccess.NormalizeExecutablePath(path);
            string key = path + "|" + (item.Guid != Guid.Empty ? item.Guid.ToString("D") : item.Id.ToString());
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(key));
        }
        catch { return null; }
    }
    internal static string BoxingIssue(TrayItem item)
    {
        if(!IsWindow(item.Window)) return TrayText.TextFor(TextKey.IconWindowGone);
        if(item.Callback==0) return TrayText.TextFor(TextKey.CallbackMissing);
        if(item.SelectionIdentity!=null) return null;
        int error;
        if(Identity(item,out error)!=null) return null;
        return error==5 ? TrayText.TextFor(TextKey.IdentityDenied) : TrayText.TextFor(TextKey.IdentityUnknown);
    }
    public bool SetBoxed(TrayItem item, bool boxed)
    {
        LastOperationError="";
        if (!ContainsItem(item)) { LastOperationError=TrayText.TextFor(TextKey.IdentityChanged); return false; }
        if (IsOwnIcon(item)) { LastOperationError=TrayText.TextFor(TextKey.TrayBoxIcon); return false; }
        if (boxed && item.Callback==0) { LastOperationError=TrayText.TextFor(TextKey.CantCollectMissingCallback); return false; }
        if (boxed && !IsWindow(item.Window)) { LastOperationError=TrayText.TextFor(TextKey.CollectWindowGone); return false; }
        string identity = SelectionKey(item);
        if (boxed && identity == null) { LastOperationError=BoxingIssue(item) ?? TrayText.TextFor(TextKey.IdentityChanged); return false; }
        bool wasSelected = identity != null && selections.Contains(identity);
        ownersChanged = true;
        string previousIdentity = item.SelectionIdentity;
        if (!Hide(item, boxed)) return false;
        if (boxed) { selections.Add(identity); item.SelectionIdentity = identity; }
        else if (identity != null) selections.Remove(identity);
        else if (selectionPath != null && selections.Count > 0 && !unresolvedRemovals.Contains(item)) unresolvedRemovals.Add(item);
        if (selectionPath != null && !TrySaveSelections())
        {
            if (boxed)
            {
                if (!wasSelected) selections.Remove(identity);
                item.SelectionIdentity = previousIdentity;
                Hide(item, false);
                LastOperationError=TrayText.TextFor(TextKey.SelectionSaveFailed);
                return false;
            }
            // Restoring an icon must not be undone just because the selection
            // file is locked. Keep the removal in memory and retry the write.
            selectionDirty = true;
        }
        return true;
    }
    internal bool SelectionPersistencePending { get { return selectionDirty; } }
    private bool TrySaveSelections()
    {
        if (selectionPath == null) { selectionDirty = false; return true; }
        try
        {
            foreach (var item in new List<TrayItem>(unresolvedRemovals))
            {
                string identity = SelectionKey(item);
                if (identity == null) return false;
                selections.Remove(identity); unresolvedRemovals.Remove(item); ownersChanged = true;
            }
            string temp = selectionPath + ".new";
            File.WriteAllLines(temp, selections);
            if (File.Exists(selectionPath)) File.Replace(temp, selectionPath, null); else File.Move(temp, selectionPath);
            selectionDirty = false; return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private bool TryWriteRecovery()
    {
        if (recoveryPath == null) return true;
        try { WriteRecovery(); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private void WriteRecovery()
    {
        var lines = new List<string>();
        foreach (var item in items.Values)
        {
            if (!item.Boxed) continue;
            lines.Add(item.Window.ToInt64() + "|" + item.Id + "|" + item.Guid.ToString("D") + "|" + item.OwnerProcessId);
        }
        string temp = recoveryPath + ".new";
        File.WriteAllLines(temp, lines.ToArray());
        if (File.Exists(recoveryPath)) File.Replace(temp, recoveryPath, null); else File.Move(temp, recoveryPath);
    }

    public static void Watch(int parentId, string file)
    {
        try { using (var parent = Process.GetProcessById(parentId)) parent.WaitForExit(); } catch (ArgumentException) { }
        if (!File.Exists(file)) return;
        try
        {
            bool failed = false;
            foreach (string line in File.ReadAllLines(file))
            {
                var fields = line.Split('|'); long handle; uint id, originalPid; Guid guid;
                if (fields.Length != 4 || !Int64.TryParse(fields[0], out handle) || !UInt32.TryParse(fields[1], out id) ||
                    !Guid.TryParse(fields[2], out guid) || !UInt32.TryParse(fields[3], out originalPid)) continue;
                var hwnd = new IntPtr(handle); uint actualPid; GetWindowThreadProcessId(hwnd, out actualPid);
                if (originalPid == 0 || actualPid != originalPid || !IsWindow(hwnd)) continue;
                var data = new NotifyData { Size = (uint)Marshal.SizeOf(typeof(NotifyData)), Window = hwnd, Id = id,
                    Flags = NIF_STATE, State = 0, StateMask = NIS_HIDDEN, Tip = "", Info = "", InfoTitle = "" };
                if (guid != Guid.Empty) { data.Flags |= NIF_GUID; data.Guid = guid; }
                if (!Shell_NotifyIconW(NIM_MODIFY, ref data)) failed = true;
            }
            if (!failed) File.Delete(file);
        }
        catch { }
    }

    public bool Send(TrayItem item, uint message, Point point)
    {
        LastOperationError="";
        if (!ContainsItem(item)) { LastOperationError=TrayText.TextFor(TextKey.IdentityChanged); return false; }
        uint pid;
        if (item.Callback == 0 || !HasSameOwner(item,out pid)) { LastOperationError=TrayText.TextFor(TextKey.CallbackOrWindowGone); return false; }
        if(item.Boxed && item.Callback==6002 && message>=0x201 && message<=0x206) {
            var cls=new StringBuilder(80);
            GetClassNameW(item.Window,cls,cls.Capacity);
            if(cls.ToString()=="tray_icon_app" && !PrepareClickRectangle(item)) return false;
        }
        AllowSetForegroundWindow(pid);
        long wp = item.Version >= 4 ? (uint)((ushort)point.X | ((uint)(ushort)point.Y << 16)) : item.Id;
        long lp = item.Version >= 4 ? (uint)((ushort)message | ((uint)(ushort)item.Id << 16)) : message;
        bool sent=SendNotifyMessageW(item.Window, item.Callback, new IntPtr(wp), new IntPtr(lp));
        if(!sent) LastOperationError=Marshal.GetLastWin32Error()==5 ? TrayText.TextFor(TextKey.ClickDenied) : TrayText.TextFor(TextKey.ClickFailed);
        return sent;
    }

    private bool SetShellHidden(TrayItem item,bool hidden)
    {
        uint pid;
        if (!ContainsItem(item) || !HasSameOwner(item,out pid)) return false;
        var data = new NotifyData { Size = (uint)Marshal.SizeOf(typeof(NotifyData)), Window = item.Window, Id = item.Id, Flags = NIF_STATE,
            State = hidden ? NIS_HIDDEN : 0, StateMask = NIS_HIDDEN, Tip = "", Info = "", InfoTitle = "" };
        if (item.Guid != Guid.Empty) { data.Flags |= NIF_GUID; data.Guid = item.Guid; }
        return Shell_NotifyIconW(NIM_MODIFY,ref data);
    }

    // tray-icon 0.25 discards both click and context-menu callbacks unless
    // Explorer returns S_OK for Shell_NotifyIconGetRect. Keep the selection and
    // recovery ledger unchanged while the original owner handles the callback.
    private bool PrepareClickRectangle(TrayItem item)
    {
        Rectangle rect;
        if (!clickVisibility.ContainsKey(item) && !GetIconBounds(item,out rect)) {
            if (!SetShellHidden(item,false)) { LastOperationError=TrayText.TextFor(TextKey.IconPositionMissing); return false; }
        } else if (!clickVisibility.ContainsKey(item)) return true;
        clickVisibility[item]=DateTime.UtcNow.AddMilliseconds(400);
        if (GetIconBounds(item,out rect)) return true;
        LastOperationError=TrayText.TextFor(TextKey.TryRestoreIcon);
        return false;
    }
    private void EndClickVisibility(DateTime now)
    {
        if (clickVisibility.Count==0) return;
        foreach (var entry in new List<KeyValuePair<TrayItem,DateTime>>(clickVisibility)) {
            if(now<entry.Value) continue;
            var item=entry.Key; TrayItem current;
            clickVisibility.Remove(item);
            if (item.Boxed && items.TryGetValue(item.Key,out current) && current==item) item.Pending = true;
        }
    }

    public void Dispose()
    {
        disposed = true;
        topTimer.Stop();
        StopCapture();
        if (captureHookThread != null) captureHookThread.Dispose();
        foreach (var item in Snapshot()) if (item.Boxed) Hide(item, false);
        if (selectionDirty) TrySaveSelections();
        if (atom != 0) { UnregisterClassW(className, GetModuleHandleW(null)); atom = 0; }
        foreach (var item in items.Values) if (item.Image != null) item.Image.Dispose();
    }
    internal static bool IsOwnIcon(TrayItem item)
    {
        if (item == null || item.Window == IntPtr.Zero) return false;
        uint pid; GetWindowThreadProcessId(item.Window, out pid);
        return pid == (uint)Process.GetCurrentProcess().Id;
    }
}
