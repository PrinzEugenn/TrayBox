using System;
using static TrayText;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace TrayBoxFluent;

public sealed partial class MainWindow : Microsoft.UI.Xaml.Window, IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct MouseData { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeMouseInput { public int X, Y; public uint Data, Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeKeyboardInput { public ushort Key, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] private struct NativeInputUnion { [FieldOffset(0)] public NativeMouseInput Mouse; [FieldOffset(0)] public NativeKeyboardInput Keyboard; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeInput { public uint Type; public NativeInputUnion Data; }

    private static readonly IntPtr CancelDragMarker = new IntPtr(0x54524258);

    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hwnd, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, NativeInput[] inputs, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint load);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SendMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW", SetLastError = true)] private static extern IntPtr SetClassLongPtrW(IntPtr hwnd, int index, IntPtr newLong);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
    private const int SW_RESTORE = 9;
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_SHOWWINDOW = 0x0040;

    private readonly TrayEngine engine;
    private readonly string appearancePath;
    private readonly AppearanceSettings appearance;
    private readonly string sizesPath;
    private readonly WindowSizes sizes;
    private readonly BoxLayout layout;
    private enum PanelView { Box, Menu, Manage, Icons, Appearance }
    private PanelView view;

    private readonly Dictionary<string, Rectangle> sourceBounds = new Dictionary<string, Rectangle>();
    private readonly Dictionary<string, Rectangle> accessibleBounds = new Dictionary<string, Rectangle>();
    private DateTime accessibleBoundsAt, nextBoundsInspection;
    private readonly Dictionary<string, string> discoveryNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private bool boundsInspectionRunning;
    private int boundsGeneration;
    private List<VisibleTrayIcon> visibleTrayIcons;
    private bool inspectionRunning;
    private bool inspectionFailed;
    private int inspectionGeneration;
    private int diagnosticRevision;
    private bool targetedRecoveryRunning;
    private const int MaxTargetedAttempts = 2;
    private readonly Dictionary<string, int> targetedAttempts = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> targetedNameRetry = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

    private readonly GlobalMouseHookLoop mouseHook;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer openDeferTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer boundsTimer;
    private readonly DragPreviewWindow dragPreview = new DragPreviewWindow();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer previewTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer windowDragTimer;
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer appearanceSaveTimer;
    private bool appearanceSavePending;
    private bool? cachedStartupEnabled;
    private DateTime lastDeactivatedAt;
    private bool showing, tracking, dragCancelled, navigating, managing, itemPressed, windowDragging, disposed;
    private int activeWindowDragSeq;
    private int lastEndedWindowDragSeq;
    private Point windowDragAnchorCursor;
    private Point windowDragAnchorPos;
    private Point windowDragLastPos;
    private TrayItem dragSource;
    private TrayItem dragVisualItem;
    private Point? paintedDragPoint;
    private bool paintedDragInside;
    private bool previewShown;
    private string statusBeforeDrag;
    private bool engineRefreshPending, engineRefreshQueued;
    private Point dragStart;
    private TrayItem pressedItem;
    private bool pressedRight;
    private bool itemDragging;
    private Point itemPressPoint;
    private Point? itemReleasePoint;
    private TrayItem lastClickItem;
    private DateTime lastClickTime;
    private readonly IntPtr hwnd;
    private IntPtr windowIconBig;
    private IntPtr windowIconSmall;

    [System.Diagnostics.Conditional("TRAYBOX_TEST")]
    private static void Trace(string line) { }

    internal MainWindow(TrayEngine value, Action quitAction, string settingsPath, AppearanceSettings settings = null)
    {
        InitializeComponent();
        engine = value;
        appearancePath = settingsPath;
        appearance = settings ?? AppearanceSettings.LoadFrom(settingsPath);
        TrayText.Use(appearance.Language);
        WindowSurface.Language = TrayText.LanguageTag;
        sizesPath = Path.Combine(Path.GetDirectoryName(settingsPath), "window-sizes.ini");
        sizes = WindowSizes.Load(sizesPath);
        layout = BoxLayout.Load(Path.Combine(Path.GetDirectoryName(settingsPath), "box-layout.ini"));
        hwnd = WindowNative.GetWindowHandle(this);

        if (File.Exists(App.IconPath)) ApplyWindowIcons(App.IconPath);
        var presenter = AppWindow.Presenter as OverlappedPresenter;
        if (presenter != null)
        {
            presenter.SetBorderAndTitleBar(true, false);
            presenter.IsResizable = true;
            presenter.IsMinimizable = true;
            presenter.IsMaximizable = false;
            presenter.IsAlwaysOnTop = false;
            try { presenter.PreferredMinimumWidth = 320; presenter.PreferredMinimumHeight = 260; } catch (NotImplementedException) { }
        }

        SetUpTitleBar();
        AppWindow.Closing += delegate (AppWindow sender, AppWindowClosingEventArgs args)
        {
            if (!disposed) { args.Cancel = true; Hide(); }
        };

        previewTimer = DispatcherQueue.CreateTimer();
        previewTimer.Interval = TimeSpan.FromMilliseconds(16);
        previewTimer.Tick += delegate { DrawDragFrame(); };

        windowDragTimer = DispatcherQueue.CreateTimer();
        windowDragTimer.Interval = TimeSpan.FromMilliseconds(8);
        windowDragTimer.Tick += delegate { UpdateWindowDrag(); };

        appearanceSaveTimer = DispatcherQueue.CreateTimer();
        appearanceSaveTimer.Interval = TimeSpan.FromMilliseconds(250);
        appearanceSaveTimer.IsRepeating = false;
        appearanceSaveTimer.Tick += delegate
        {
            appearanceSaveTimer.Stop();
            FlushPendingAppearanceSave();
        };

        Activated += delegate (object sender, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) lastDeactivatedAt = DateTime.UtcNow;
        };

        suspendTimer = DispatcherQueue.CreateTimer();
        suspendTimer.Interval = TimeSpan.FromMinutes(5);
        suspendTimer.IsRepeating = false;
        suspendTimer.Tick += delegate
        {
            suspendTimer.Stop();
            if (!showing && !disposed) _ = TrySuspendWebViewAsync();
        };

        mouseHook = new GlobalMouseHookLoop(OnMouse, () => DispatcherQueue.TryEnqueue(() => SetStatus(TextFor(TextKey.DragUnavailable))));
        openDeferTimer = DispatcherQueue.CreateTimer();
        openDeferTimer.Interval = TimeSpan.FromMilliseconds(150);
        openDeferTimer.IsRepeating = false;
        openDeferTimer.Tick += delegate
        {
            openDeferTimer.Stop();
            if (disposed || !showing) return;
            mouseHook.Install();
            RefreshBounds();
            StartBoundsInspection();
            boundsTimer.Start();
        };
        boundsTimer = DispatcherQueue.CreateTimer();
        boundsTimer.Interval = TimeSpan.FromMilliseconds(500);
        boundsTimer.Tick += delegate
        {
            if (!showing || IsMinimized() || tracking || itemPressed || navigating || groupDragActive || windowDragging) return;
            RefreshBounds();
            if (DateTime.UtcNow >= nextBoundsInspection) StartBoundsInspection();
        };

        engine.Changed += EngineChanged;
        Root.ActualThemeChanged += delegate { ApplyAppearance(); PushUiState(); };
        ApplyAppearance();

        Root.PreviewKeyDown += delegate (object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Escape) return;
            if (e.KeyStatus.WasKeyDown) { e.Handled = true; return; }
            if (HandleEscape()) e.Handled = true;
        };

        InitializeWebUi();
    }

    internal bool AcrylicEnabled => appearance.Acrylic;
    internal int BackdropOpacity => appearance.Opacity;
    internal bool HighContrastEnabled => accessibility.HighContrast;
    internal bool AnimationsEnabled => systemUi.AnimationsEnabled;
    internal ElementTheme CurrentTheme => Root.ActualTheme;

    internal void WarmUpDragPreview()
    {
        if (disposed) return;
        mouseHook.WarmUp();
        dragPreview.WarmUp(Root.ActualTheme == ElementTheme.Dark);
    }

    private static string LayoutKey(TrayItem item) => item.SelectionIdentity ?? item.Key;

    private Dictionary<string, TrayItem> BoxItems()
    {
        var result = new Dictionary<string, TrayItem>(StringComparer.Ordinal);
        foreach (var item in engine.Snapshot())
            if (item.Boxed) result[LayoutKey(item)] = item;
        return result;
    }

    private bool HandleEscape()
    {
        if (windowDragging)
        {
            EndWindowDrag(activeWindowDragSeq, true);
            return true;
        }
        if (CancelIconDrag()) return true;
        if (organizing)
        {
            organizing = false;
            lastClickItem = null;
            currentStatus = "";
            Render();
            return true;
        }
        if (view != PanelView.Box)
        {
            NavigateBack();
            return true;
        }
        return false;
    }

    private void EngineChanged()
    {
        if (disposed || !showing) return;
        engineRefreshPending = true;
        QueueEngineRefresh();
    }

    private void QueueEngineRefresh()
    {
        if (!engineRefreshPending || engineRefreshQueued || !showing || tracking || itemPressed || groupDragActive || windowDragging) return;
        engineRefreshQueued = true;
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            engineRefreshQueued = false;
            if (!engineRefreshPending || !showing || tracking || itemPressed || groupDragActive || windowDragging) return;
            engineRefreshPending = false;
            if (managing) RenderIconSettings();
            else if (!navigating) PushUiState();
        })) engineRefreshQueued = false;
    }

    internal void ShowBox(Point point) => OpenPanel(point, false);
    internal void ToggleBox(Point point)
    {
        if (showing && !IsMinimized() &&
            (GetForegroundWindow() == hwnd || (DateTime.UtcNow - lastDeactivatedAt).TotalMilliseconds <= 350))
        {
            Hide();
            return;
        }
        OpenPanel(point, false);
    }
    internal void OpenSettings(Point point) => OpenPanel(point, true);

    private void ResumeWebViewIfNeeded()
    {
        try
        {
            var core = UiWebView.CoreWebView2;
            if (core != null && core.IsSuspended) core.Resume();
        }
        catch { }
    }

    private void OpenPanel(Point point, bool settings)
    {
        suspendTimer.Stop();
        ResumeWebViewIfNeeded();
        cachedStartupEnabled = null;
        _ = EnsureWebViewInitializedAsync();
        navigating = false;
        managing = false;
        currentStatus = "";

        if (showing)
        {
            EnsureRestoredBeforeMove();
            if (settings) ManageClicked(this, null); else Render();
            BringPanelToFront();
            return;
        }

        showing = true;
        view = PanelView.Box;
        boundsGeneration++;
        if (settings) ManageClicked(this, null); else Render();

        EnsureRestoredBeforeMove();
        int dpi = (int)GetDpiForWindow(hwnd); if (dpi < 96) dpi = 96;
        int width = sizes.BoxWidth * dpi / 96, height = sizes.BoxHeight * dpi / 96;
        var target = sizes.HasPosition ? new Point(sizes.X, sizes.Y) : point;
        var area = System.Windows.Forms.Screen.FromPoint(target).WorkingArea;
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        var position = WindowSizes.Place(area, width, height, sizes.HasPosition ? new Point?(new Point(sizes.X, sizes.Y)) : null);
        AppWindow.MoveAndResize(new RectInt32(position.X, position.Y, width, height));
        BringPanelToFront();
        // Defer WH_MOUSE_LL install, Shell_NotifyIconGetRect RPCs, and Shell_TrayWnd UIA
        // until after the window-show and DWM composition frame settles, preventing cursor stutter.
        openDeferTimer.Stop();
        openDeferTimer.Start();
        dragPreview.WarmUp(Root.ActualTheme == ElementTheme.Dark);
    }

    private void EnsureRestoredBeforeMove()
    {
        var presenter = AppWindow.Presenter as OverlappedPresenter;
        if (IsIconic(hwnd) || (presenter != null && presenter.State == OverlappedPresenterState.Minimized))
        {
            ShowWindow(hwnd, SW_RESTORE);
            if (presenter != null && presenter.State == OverlappedPresenterState.Minimized)
                presenter.Restore();
        }
    }

    private void BringPanelToFront()
    {
        EnsureRestoredBeforeMove();
        AppWindow.Show();
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        BringWindowToTop(hwnd);
        if (!SetForegroundWindow(hwnd))
        {
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
            SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
            SetForegroundWindow(hwnd);
        }
        Activate();
    }


    private void Hide()
    {
        FlushPendingAppearanceSave();
        if (!showing) return;
        if (windowDragging)
        {
            windowDragging = false;
            windowDragTimer.Stop();
        }
        SaveViewSize();
        showing = false;
        tracking = false;
        dragCancelled = false;
        dragSource = lastClickItem = null;
        engineRefreshPending = false;
        groupDragActive = false;
        boundsGeneration++;
        engine.DragInProgress = false;
        EndDragVisual();
        accessibleBounds.Clear();
        accessibleBoundsAt = DateTime.MinValue;
        itemPressed = false;
        itemDragging = false;
        pressedItem = null;
        itemReleasePoint = null;
        openDeferTimer.Stop();
        boundsTimer.Stop();
        mouseHook.Uninstall();
        AppWindow.Hide();
        suspendTimer.Stop();
        suspendTimer.Start();
    }

    private void RefreshBounds()
    {
        if (engine.IsCapturing) { sourceBounds.Clear(); return; }
        sourceBounds.Clear();
        foreach (var item in engine.Snapshot())
        {
            if (!item.Boxed && item.Callback != 0 && !TrayEngine.IsOwnIcon(item))
            {
                bool found = engine.TryGetBounds(item, out Rectangle rect);
                if (!found && (DateTime.UtcNow - accessibleBoundsAt).TotalSeconds < 5 &&
                    accessibleBounds.TryGetValue(item.Key, out Rectangle accessible))
                {
                    rect = accessible;
                    found = true;
                }
                if (found) sourceBounds[item.Key] = rect;
            }
        }
    }

    private void StartBoundsInspection()
    {
        nextBoundsInspection = DateTime.UtcNow.AddSeconds(4);
        if (boundsInspectionRunning) return;
        boundsInspectionRunning = true;
        IntPtr trayWindow = engine.NativeTrayWindow;
        int generation = boundsGeneration;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            List<VisibleTrayIcon> icons;
            try { icons = VisibleTrayInspector.Read(trayWindow); } catch { icons = null; }
            DispatcherQueue.TryEnqueue(delegate
            {
                boundsInspectionRunning = false;
                if (disposed || !showing || navigating || generation != boundsGeneration) return;
                if (icons == null) { accessibleBounds.Clear(); return; }
                Trace("bounds scan count=" + icons.Count);
                var mapped = new Dictionary<string, Rectangle>();
                var ambiguous = new HashSet<string>();
                var captured = engine.Snapshot();
                foreach (var icon in icons)
                {
                    if (icon.Bounds.Width > 80 || icon.Bounds.Height > 80) continue;
                    var match = VisibleTrayInspector.MatchUniqueName(icon, captured);
                    if (match == null || ambiguous.Contains(match.Key)) continue;
                    if (mapped.ContainsKey(match.Key)) { mapped.Remove(match.Key); ambiguous.Add(match.Key); }
                    else mapped[match.Key] = icon.Bounds;
                }
                accessibleBounds.Clear();
                foreach (var entry in mapped) accessibleBounds[entry.Key] = entry.Value;
                accessibleBoundsAt = DateTime.UtcNow;
                if (!tracking && !itemPressed) RefreshBounds();
                StartTargetedRecovery(icons, generation, false, false);
            });
        });
    }

    private TrayItem FindSource(Point p)
    {
        var icons = VisibleTrayInspector.Read(engine.NativeTrayWindow);
        return VisibleTrayInspector.MatchAt(p, icons, engine.Snapshot());
    }

    private bool CancelIconDrag()
    {
        if (!tracking && (!itemPressed || pressedRight)) return false;
        tracking = false;
        dragCancelled = false;
        engine.DragInProgress = false;
        itemPressed = itemDragging = false;
        pressedItem = null;
        itemReleasePoint = null;
        dragSource = lastClickItem = null;
        EndDragVisual();
        currentStatus = TextFor(TextKey.MoveCancelled);
        Render();
        return true;
    }

    private TrayItem ResolveSource()
    {
        return engine.ContainsItem(dragSource) && !dragSource.Boxed && dragSource.Callback != 0 && !TrayEngine.IsOwnIcon(dragSource)
            ? dragSource
            : null;
    }

    private bool Inside(Point p)
    {
        return GetWindowRect(hwnd, out NativeRect r) && Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom).Contains(p);
    }

    private bool IsDropTarget(Point p)
    {
        if (!Inside(p)) return false;
        IntPtr hit = WindowFromPoint(p);
        return hit == hwnd || (hit != IntPtr.Zero && GetAncestor(hit, 2) == hwnd);
    }

    private bool IsExplorerTrayAt(Point p)
    {
        IntPtr hit = WindowFromPoint(p);
        if (hit == IntPtr.Zero) return false;
        IntPtr root = GetAncestor(hit, 2);
        if (root == IntPtr.Zero) root = hit;
        GetWindowThreadProcessId(root, out uint pid);
        GetWindowThreadProcessId(engine.NativeTrayWindow, out uint trayPid);
        if (pid == 0 || pid != trayPid) return false;
        var name = new System.Text.StringBuilder(128);
        GetClassNameW(root, name, name.Capacity);
        string cls = name.ToString();
        return cls == "TopLevelWindowForOverflowXamlIsland" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
    }

    private bool EndExplorerPreview()
    {
        if ((GetAsyncKeyState(1) & 0x8000) == 0) return false;
        IntPtr foreground = GetForegroundWindow();
        GetWindowThreadProcessId(foreground, out uint foregroundPid);
        GetWindowThreadProcessId(engine.NativeTrayWindow, out uint trayPid);
        if (foreground == IntPtr.Zero || trayPid == 0 || foregroundPid != trayPid) return false;
        var cls = new System.Text.StringBuilder(128);
        GetClassNameW(foreground, cls, cls.Capacity);
        string name = cls.ToString();
        if (foreground != engine.NativeTrayWindow && name != "Shell_SecondaryTrayWnd" && name != "TopLevelWindowForOverflowXamlIsland")
            return false;
        var input = new NativeInput
        {
            Type = 0,
            Data = new NativeInputUnion { Mouse = new NativeMouseInput { Flags = 0x0004, Extra = CancelDragMarker } }
        };
        return SendInput(1, new[] { input }, Marshal.SizeOf(typeof(NativeInput))) == 1;
    }

    private bool IsMinimized()
    {
        var presenter = AppWindow.Presenter as OverlappedPresenter;
        return IsIconic(hwnd) || (presenter != null && presenter.State == OverlappedPresenterState.Minimized);
    }

    private static int Distance(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    private IntPtr OnMouse(int code, IntPtr wparam, IntPtr lparam)
    {
        uint msg = unchecked((uint)wparam.ToInt64());
        if (code >= 0 && (msg == 0x201 || msg == 0x202 || msg == 0x205))
        {
            var data = Marshal.PtrToStructure<MouseData>(lparam);
            if (msg == 0x202 && (data.Flags & 1) != 0 && data.Extra == CancelDragMarker)
                DispatcherQueue.TryEnqueue(() => Trace("ignored our native-preview release"));
            else
                DispatcherQueue.TryEnqueue(() => ProcessGlobalButton(msg, new Point(data.X, data.Y)));
        }
        return GlobalMouseHookLoop.Next(mouseHook.Handle, code, wparam, lparam);
    }

    private void ProcessGlobalButton(uint message, Point point)
    {
        if (!showing || IsMinimized()) return;
        Trace("global " + message.ToString("X") + " pressed=" + itemPressed);
        if (windowDragging && message == 0x202)
        {
            EndWindowDrag(activeWindowDragSeq, false);
        }
        if (itemPressed && (message == 0x202 && !pressedRight || message == 0x205 && pressedRight))
        {
            itemReleasePoint = point;
            CompleteClick();
        }
        if (message == 0x202 && tracking)
        {
            if ((GetAsyncKeyState(0x1B) & 0x8000) != 0 && CancelIconDrag()) return;
            FinishDrag(IsDropTarget(point), Distance(point, dragStart) >= 12);
            return;
        }
        if (message != 0x201 || navigating || !IsExplorerTrayAt(point)) return;

        tracking = true;
        dragCancelled = false;
        dragStart = point;
        dragSource = engine.FindVisibleIconAt(point, out bool needsAccessibleBounds);
        if (dragSource == null && needsAccessibleBounds) dragSource = FindSource(point);
        var source = ResolveSource();
        Trace("source cached=" + (dragSource?.Key ?? "null") + " point=" + point);
        engine.DragInProgress = source != null;
        StartDragFrames(source);
    }

    private void StartDragFrames(TrayItem item)
    {
        if (item == null) return;
        dragVisualItem = item;
        reportedDropGroupId = null;
        reportedDropBeforeKey = null;
        reportedDropAcceptsBlank = false;
        reportedDropFeedback = null;
        if (!previewTimer.IsRunning) previewTimer.Start();
    }

    private void EndDragVisual()
    {
        previewTimer.Stop();
        dragVisualItem = null;
        paintedDragPoint = null;
        reportedDropGroupId = null;
        reportedDropBeforeKey = null;
        reportedDropAcceptsBlank = false;
        reportedDropFeedback = null;
        QueueEngineRefresh();
        if (!previewShown) return;
        dragPreview.Hide();
        previewShown = false;
        PushDragFrame(false, "collect", 0, 0, false);
        currentStatus = statusBeforeDrag ?? "";
        PushUiState();
    }

    private void DrawDragFrame()
    {
        if (tracking && (GetAsyncKeyState(0x1B) & 0x8000) != 0 && CancelIconDrag()) return;
        var item = dragVisualItem;
        if (item == null || !showing || IsMinimized() || !(itemPressed || tracking))
        {
            EndDragVisual();
            return;
        }
        var point = System.Windows.Forms.Cursor.Position;
        if (itemPressed && !itemDragging)
        {
            if (Distance(point, itemPressPoint) < 12) return;
            itemDragging = true;
        }
        bool target = IsDropTarget(point);
        if (tracking && !dragCancelled)
        {
            if (!target || Distance(point, dragStart) < 12) return;
            dragCancelled = true;
            engine.CancelNativeDrag();
            bool released = EndExplorerPreview();
            Trace("native preview release sent=" + released);
        }
        if (!previewShown)
        {
            statusBeforeDrag = currentStatus;
            dragPreview.Start(item, appearance.BoxIconSize, Root.ActualTheme == ElementTheme.Dark);
            previewShown = true;
        }
        if (paintedDragPoint == point && paintedDragInside == target) return;
        paintedDragPoint = point;
        paintedDragInside = target;
        if (ScreenToWebDip(point, out double dx, out double dy))
        {
            PushDragFrame(true, itemPressed ? "reorder" : "collect", dx, dy, target);
        }
    }

    private void FinishDrag(bool inside, bool moved)
    {
        Trace("finish inside=" + inside + " moved=" + moved + " source=" + (dragSource?.Key ?? "null"));
        string groupId = reportedDropGroupId;
        string before = reportedDropBeforeKey;
        tracking = false;
        dragCancelled = false;
        EndDragVisual();
        try
        {
            if (inside && moved)
            {
                var item = ResolveSource();
                if (item == null) SetStatus(TextFor(TextKey.DragUnknown));
                else if (ChangeIcon(item, true, groupId, before)) Activate();
            }
        }
        finally
        {
            dragSource = null;
            engine.DragInProgress = false;
        }
    }

    private void CompleteClick()
    {
        if (!itemPressed || pressedItem == null) return;
        Trace("tile release right=" + pressedRight + " moved=" + itemDragging + " at=" + System.Windows.Forms.Cursor.Position);
        var point = itemReleasePoint ?? System.Windows.Forms.Cursor.Position;
        var item = pressedItem;
        bool right = pressedRight;
        bool moved = itemDragging || Distance(point, itemPressPoint) >= 12;
        string groupId = reportedDropGroupId;
        string before = reportedDropBeforeKey;
        itemPressed = false;
        itemDragging = false;
        pressedItem = null;
        itemReleasePoint = null;
        EndDragVisual();

        if (organizing)
        {
            lastClickItem = null;
            if (!right && moved)
            {
                if (groupId == null) { currentStatus = TextFor(TextKey.MoveCancelled); Render(); }
                else ChangeIcon(item, true, groupId, before);
            }
            return;
        }
        if (!right && moved)
        {
            lastClickItem = null;
            if (!Inside(point)) ChangeIcon(item, false);
            else if (groupId != null) ChangeIcon(item, true, groupId, before);
            else { currentStatus = TextFor(TextKey.MoveCancelled); Render(); }
            return;
        }

        bool doubleClick = !right && lastClickItem == item && (DateTime.UtcNow - lastClickTime).TotalMilliseconds <= GetDoubleClickTime();
        lastClickItem = right || doubleClick ? null : item;
        lastClickTime = DateTime.UtcNow;
        bool delivered = true;
        string failure = "";
        if (!right && !engine.Send(item, doubleClick ? 0x203u : 0x201u, point)) { delivered = false; failure = engine.LastOperationError; }
        if (!engine.Send(item, right ? 0x205u : 0x202u, point)) { delivered = false; failure = engine.LastOperationError; }
        if (item.Version >= 3 && !engine.Send(item, right ? 0x7bu : 0x400u, point)) { delivered = false; failure = engine.LastOperationError; }
        if (!delivered) SetStatus(failure);
    }

    private void Render()
    {
        SwitchView(PanelView.Box);
        RefreshBounds();
        PushUiState();
    }

    private void ManageClicked(object sender, RoutedEventArgs e)
    {
        navigating = true;
        managing = false;
        inspectionGeneration++;
        SwitchView(PanelView.Manage);
        currentStatus = "";
        PushUiState();
    }

    private void RenderAppearance()
    {
        navigating = true;
        managing = false;
        SwitchView(PanelView.Appearance);
        currentStatus = TextFor(TextKey.SettingsApplyNow);
        PushUiState();
    }

    internal void OpenIconSettings()
    {
        navigating = true;
        managing = true;
        visibleTrayIcons = null;
        inspectionGeneration++;
        SwitchView(PanelView.Icons);
        currentStatus = "";
        RenderIconSettings();
    }

    internal void RefreshTrayIcons()
    {
        visibleTrayIcons = null;
        inspectionGeneration++;
        boundsGeneration++;
        diagnosticRevision++;
        targetedAttempts.Clear();
        targetedNameRetry.Clear();
        discoveryNotes.Clear();
        engine.Refresh();
        if (showing && managing)
        {
            currentStatus = TextFor(TextKey.Refreshing);
            RenderIconSettings();
        }
    }

    private void RenderIconSettings()
    {
        engineRefreshPending = false;
        if (visibleTrayIcons == null) StartVisibleInspection();
        PushUiState();
    }

    private void StartVisibleInspection()
    {
        if (inspectionRunning) return;
        inspectionRunning = true;
        IntPtr trayWindow = engine.NativeTrayWindow;
        int generation = inspectionGeneration;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            List<VisibleTrayIcon> icons;
            try { icons = VisibleTrayInspector.Read(trayWindow); } catch { icons = null; }
            DispatcherQueue.TryEnqueue(delegate
            {
                inspectionRunning = false;
                if (disposed) return;
                if (generation != inspectionGeneration) { if (showing && managing) StartVisibleInspection(); return; }
                inspectionFailed = icons == null;
                visibleTrayIcons = icons ?? new List<VisibleTrayIcon>();
                if (showing && managing)
                {
                    RefreshBounds();
                    RenderIconSettings();
                    if (icons != null) StartTargetedRecovery(icons, generation);
                }
            });
        });
    }

    private void StartTargetedRecovery(List<VisibleTrayIcon> icons, int generation, bool simulateVisibleForTest = false, bool forManagement = true)
    {
        if (targetedRecoveryRunning) return;
        var names = new List<string>();
        var captured = engine.Snapshot();
        foreach (var icon in icons)
        {
            if ((!targetedNameRetry.TryGetValue(icon.Name, out DateTime retry) || DateTime.UtcNow >= retry) &&
                VisibleTrayInspector.MatchUniqueName(icon, captured) == null &&
                !VisibleTrayInspector.IsVisibleCollected(icon, captured, engine.IsCapturing))
                names.Add(icon.Name);
        }
        if (names.Count == 0) return;
        targetedRecoveryRunning = true;
        IntPtr trayWindow = engine.NativeTrayWindow;
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            List<VisibleTrayIcon> current;
            List<TargetedTrayProcess> targets;
            var identityNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                    current = VisibleTrayInspector.Read(trayWindow);
                var stillVisible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (current != null) foreach (var icon in current) stillVisible.Add(icon.Name);
                var namesToResolve = new List<string>();
                foreach (var name in names) if (stillVisible.Contains(name)) namesToResolve.Add(name);
                targets = TargetedTrayDiscovery.Resolve(namesToResolve, identityNotes);
            }
            catch { current = null; targets = new List<TargetedTrayProcess>(); }
            DispatcherQueue.TryEnqueue(delegate
            {
                targetedRecoveryRunning = false;
                if (disposed || !showing) return;
                if (forManagement ? (!managing || generation != inspectionGeneration) : (navigating || generation != boundsGeneration))
                {
                    if (managing && visibleTrayIcons != null) StartTargetedRecovery(visibleTrayIcons, inspectionGeneration);
                    return;
                }
                if (current == null)
                {
                    foreach (var name in names) discoveryNotes[name] = TextFor(TextKey.UnableToRecheck);
                    if (forManagement) RenderIconSettings();
                    return;
                }
                foreach (var name in names) targetedNameRetry[name] = DateTime.UtcNow.AddSeconds(30);
                foreach (var note in identityNotes) discoveryNotes[note.Key] = note.Value;
                if (tracking || itemPressed || windowDragging || IsMinimized() || TrayEngine.AnyMouseButtonDown())
                {
                    foreach (var name in names) targetedNameRetry[name] = DateTime.UtcNow.AddSeconds(1);
                    return;
                }
                var ids = new List<int>();
                var latest = engine.Snapshot();
                foreach (var target in targets)
                {
                    if ((targetedAttempts.TryGetValue(target.Key, out int attempts) && attempts >= MaxTargetedAttempts) ||
                        engine.HasHealthyBoxedOwner((uint)target.Id) ||
                        !TargetedTrayDiscovery.StillMatches(target))
                        continue;
                    bool stillMissing = false;
                    foreach (var icon in current)
                    {
                        if (!target.Names.Exists(name => String.Equals(name, icon.Name, StringComparison.OrdinalIgnoreCase))) continue;
                        if (VisibleTrayInspector.MatchUniqueName(icon, latest) == null &&
                            !VisibleTrayInspector.IsVisibleCollected(icon, latest, engine.IsCapturing))
                        {
                            stillMissing = true;
                            break;
                        }
                    }
                    if (stillMissing) ids.Add(target.Id);
                }
                if (ids.Count > 0)
                {
                    bool sent = engine.RefreshProcesses(ids);
                    foreach (var target in targets)
                    {
                        if (!engine.DiscoveryNotified.Contains(target.Id)) continue;
                        targetedAttempts.TryGetValue(target.Key, out int attempts);
                        targetedAttempts[target.Key] = attempts + 1;
                    }
                    string waiting = TextFor(TextKey.WaitingForRegistration);
                    var pending = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var name in names)
                    {
                        var candidates = targets.FindAll(target => ids.Contains(target.Id) && target.Names.Contains(name));
                        if (candidates.Count == 0) continue;
                        bool accepted = candidates.Exists(target => engine.DiscoveryNotified.Contains(target.Id));
                        bool denied = candidates.Exists(target => engine.DiscoveryDenied.Contains(target.Id));
                        identityNotes.TryGetValue(name, out var identityNote);
                        string context = identityNote != null ? identityNote + "\n" : "";
                        if (denied && accepted) context += TextFor(TextKey.RegistrationPartlyDenied) + "\n";
                        discoveryNotes[name] = context + (accepted ? waiting : denied ? TextFor(TextKey.RegistrationDenied) : TextFor(TextKey.RegistrationNotDelivered));
                        if (accepted)
                        {
                            pending[name] = context;
                            if (candidates.Exists(target => engine.DiscoveryNotified.Contains(target.Id) && targetedAttempts[target.Key] < MaxTargetedAttempts))
                                targetedNameRetry[name] = DateTime.UtcNow.AddSeconds(4);
                        }
                    }
                    if (forManagement && managing) RenderIconSettings();
                    if (sent)
                    {
                        var timer = DispatcherQueue.CreateTimer();
                        timer.Interval = TimeSpan.FromSeconds(5);
                        timer.IsRepeating = false;
                        int attemptRevision = diagnosticRevision;
                        timer.Tick += delegate
                        {
                            timer.Stop();
                            if (disposed || attemptRevision != diagnosticRevision) return;
                            foreach (var pair in pending)
                                if (discoveryNotes.TryGetValue(pair.Key, out var note) && note == pair.Value + waiting)
                                    discoveryNotes[pair.Key] = pair.Value + TextFor(TextKey.RegistrationStillIncomplete);
                            if (showing && managing)
                            {
                                RenderIconSettings();
                                if (forManagement && generation == inspectionGeneration)
                                    StartTargetedRecovery(current, generation, simulateVisibleForTest);
                            }
                        };
                        timer.Start();
                    }
                }
                else if (forManagement && identityNotes.Count > 0) RenderIconSettings();
            });
        });
    }

    private void ApplyAppearance()
    {
        var theme = appearance.Theme == "dark" ? ElementTheme.Dark
            : appearance.Theme == "light" ? ElementTheme.Light
            : ElementTheme.Default;
        if (WindowSurface.RequestedTheme != theme) WindowSurface.RequestedTheme = theme;
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        StyleCaptionButtons(dark);
        if (accessibility.HighContrast)
        {
            SystemBackdrop = null;
            WindowSurface.Background = new SolidColorBrush(systemUi.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background));
        }
        else if (appearance.Acrylic)
        {
            if (!(SystemBackdrop is DesktopAcrylicBackdrop)) SystemBackdrop = new DesktopAcrylicBackdrop();
            byte shade = (byte)(dark ? 0 : 255);
            byte alpha = (byte)((appearance.Opacity - 80) * 4);
            WindowSurface.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(alpha, shade, shade, shade));
        }
        else
        {
            SystemBackdrop = null;
            WindowSurface.Background = new SolidColorBrush(dark
                ? Windows.UI.Color.FromArgb(255, 28, 29, 34)
                : Windows.UI.Color.FromArgb(255, 243, 245, 250));
        }
    }

    private void SaveAppearance()
    {
        appearanceSaveTimer.Stop();
        appearanceSavePending = false;
        ApplyAppearance();
        try
        {
            appearance.SaveTo(appearancePath);
            currentStatus = TextFor(TextKey.SettingsSaved);
        }
        catch
        {
            currentStatus = TextFor(TextKey.SettingsSaveFailed);
        }
        PushUiState();
    }

    private void SaveAppearanceDebounced()
    {
        ApplyAppearance();
        currentStatus = TextFor(TextKey.SettingsSaved);
        PushUiState();
        appearanceSavePending = true;
        appearanceSaveTimer.Stop();
        appearanceSaveTimer.Start();
    }

    private void FlushPendingAppearanceSave()
    {
        appearanceSaveTimer.Stop();
        if (!appearanceSavePending) return;
        appearanceSavePending = false;
        try
        {
            appearance.SaveTo(appearancePath);
        }
        catch
        {
            currentStatus = TextFor(TextKey.SettingsSaveFailed);
            if (!disposed) PushUiState();
        }
    }

    private void NavigateBack()
    {
        if (view == PanelView.Appearance || view == PanelView.Icons) ManageClicked(this, null);
        else
        {
            navigating = false;
            managing = false;
            currentStatus = "";
            Render();
        }
    }

    private void SaveViewSize()
    {
        if (!showing) return;
        var presenter = AppWindow.Presenter as OverlappedPresenter;
        if (presenter != null && presenter.State != OverlappedPresenterState.Restored) return;
        int dpi = (int)GetDpiForWindow(hwnd); if (dpi < 96) dpi = 96;
        var current = AppWindow.Size;
        sizes.Update(false, current.Width * 96 / dpi, current.Height * 96 / dpi);
        var position = AppWindow.Position;
        sizes.X = position.X;
        sizes.Y = position.Y;
        sizes.HasPosition = true;
        try { sizes.Save(sizesPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void SwitchView(PanelView next)
    {
        if (next != PanelView.Box)
        {
            groupDragActive = false;
            organizing = false;
        }
        if (view == next) return;
        SaveViewSize();
        view = next;
    }

    private void ApplyWindowIcons(string iconPath)
    {
        AppWindow.SetIcon(iconPath);

        const uint imageIcon = 1;
        const uint lrLoadFromFile = 0x0010;
        const uint wmSetIcon = 0x0080;
        const int gclpHIcon = -14;
        const int gclpHIconSm = -34;
        const int smCxIcon = 11;
        const int smCyIcon = 12;
        const int smCxSmIcon = 49;
        const int smCySmIcon = 50;

        uint dpi = GetDpiForWindow(hwnd);
        int bigW = dpi >= 96 ? GetSystemMetricsForDpi(smCxIcon, dpi) : GetSystemMetrics(smCxIcon);
        int bigH = dpi >= 96 ? GetSystemMetricsForDpi(smCyIcon, dpi) : GetSystemMetrics(smCyIcon);
        int smallW = dpi >= 96 ? GetSystemMetricsForDpi(smCxSmIcon, dpi) : GetSystemMetrics(smCxSmIcon);
        int smallH = dpi >= 96 ? GetSystemMetricsForDpi(smCySmIcon, dpi) : GetSystemMetrics(smCySmIcon);
        if (bigW <= 0) bigW = 32;
        if (bigH <= 0) bigH = 32;
        if (smallW <= 0) smallW = 16;
        if (smallH <= 0) smallH = 16;

        IntPtr hBig = LoadImageW(IntPtr.Zero, iconPath, imageIcon, bigW, bigH, lrLoadFromFile);
        if (hBig != IntPtr.Zero)
        {
            if (windowIconBig != IntPtr.Zero) DestroyIcon(windowIconBig);
            windowIconBig = hBig;
            SendMessageW(hwnd, wmSetIcon, new IntPtr(1), hBig);
            SetClassLongPtrW(hwnd, gclpHIcon, hBig);
        }

        IntPtr hSmall = LoadImageW(IntPtr.Zero, iconPath, imageIcon, smallW, smallH, lrLoadFromFile);
        if (hSmall != IntPtr.Zero)
        {
            if (windowIconSmall != IntPtr.Zero) DestroyIcon(windowIconSmall);
            windowIconSmall = hSmall;
            SendMessageW(hwnd, wmSetIcon, IntPtr.Zero, hSmall);
            SetClassLongPtrW(hwnd, gclpHIconSm, hSmall);
        }
    }

    private void BeginWindowDrag(int seq)
    {
        if (disposed || !showing || IsMinimized() || tracking || itemPressed || groupDragActive) return;
        if (seq > 0 && seq <= lastEndedWindowDragSeq) return;
        if ((GetAsyncKeyState(0x01) & 0x8000) == 0) return;

        var cursor = System.Windows.Forms.Cursor.Position;
        var pos = AppWindow.Position;
        windowDragging = true;
        activeWindowDragSeq = seq;
        windowDragAnchorCursor = cursor;
        windowDragAnchorPos = new Point(pos.X, pos.Y);
        windowDragLastPos = windowDragAnchorPos;
        if (!windowDragTimer.IsRunning) windowDragTimer.Start();
    }

    private void UpdateWindowDrag()
    {
        if (!windowDragging)
        {
            windowDragTimer.Stop();
            return;
        }
        if (disposed || !showing || IsMinimized() || (GetAsyncKeyState(0x01) & 0x8000) == 0)
        {
            EndWindowDrag(activeWindowDragSeq, false);
            return;
        }
        if ((GetAsyncKeyState(0x1B) & 0x8000) != 0)
        {
            EndWindowDrag(activeWindowDragSeq, true);
            return;
        }

        var cursor = System.Windows.Forms.Cursor.Position;
        int nextX = windowDragAnchorPos.X + (cursor.X - windowDragAnchorCursor.X);
        int nextY = windowDragAnchorPos.Y + (cursor.Y - windowDragAnchorCursor.Y);
        if (nextX != windowDragLastPos.X || nextY != windowDragLastPos.Y)
        {
            windowDragLastPos = new Point(nextX, nextY);
            AppWindow.Move(new PointInt32(nextX, nextY));
        }
    }

    private void EndWindowDrag(int seq, bool cancel)
    {
        if (seq > lastEndedWindowDragSeq) lastEndedWindowDragSeq = seq;
        if (!windowDragging) return;
        if (seq > 0 && activeWindowDragSeq > 0 && seq < activeWindowDragSeq) return;

        windowDragging = false;
        windowDragTimer.Stop();
        if (!disposed && showing)
        {
            if (cancel) AppWindow.Move(new PointInt32(windowDragAnchorPos.X, windowDragAnchorPos.Y));
            else SaveViewSize();
        }
        QueueEngineRefresh();
    }


    private void MinimizeWindow()
    {
        if (disposed) return;
        (AppWindow.Presenter as OverlappedPresenter)?.Minimize();
    }

    private void CloseWindowToTray()
    {
        if (!disposed) Hide();
    }

    public void Dispose()
    {
        if (disposed) return;
        Hide();
        FlushPendingAppearanceSave();
        openDeferTimer.Stop();
        suspendTimer.Stop();
        windowDragTimer.Stop();
        EndDragVisual();
        mouseHook.Dispose();
        dragPreview.Dispose();
        disposed = true;
        engine.Changed -= EngineChanged;
        Close();
        if (windowIconBig != IntPtr.Zero) { DestroyIcon(windowIconBig); windowIconBig = IntPtr.Zero; }
        if (windowIconSmall != IntPtr.Zero) { DestroyIcon(windowIconSmall); windowIconSmall = IntPtr.Zero; }
    }
}
