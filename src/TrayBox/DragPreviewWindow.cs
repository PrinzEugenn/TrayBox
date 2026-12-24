using System;
using static TrayText;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Wpf = System.Windows;
using Controls = System.Windows.Controls;
using Media = System.Windows.Media;

namespace TrayBoxFluent;

/// <summary>
/// Dedicated zero-UI Win32 message-pump thread for the global WH_MOUSE_LL hook.
/// Keeping the low-level mouse hook completely isolated from WPF/WinUI rendering
/// prevents cold-start surface creation, font/shader init, or DPI re-layout from
/// ever stalling the OS mouse cursor.
/// </summary>
internal sealed class GlobalMouseHookLoop : IDisposable
{
    internal delegate IntPtr MouseProc(int code, IntPtr message, IntPtr data);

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

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, MouseProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out NativeMsg msg, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern int GetMessageW(out NativeMsg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref NativeMsg msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref NativeMsg msg);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool PostThreadMessageW(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    private readonly object gate = new object();
    private readonly MouseProc callback;
    private readonly Action onFailed;
    private Thread thread;
    private uint nativeThreadId;
    private IntPtr hook;
    private bool disposed;

    internal GlobalMouseHookLoop(MouseProc proc, Action onHookFailed)
    {
        callback = proc ?? throw new ArgumentNullException(nameof(proc));
        onFailed = onHookFailed;
    }

    internal static IntPtr Next(IntPtr currentHook, int code, IntPtr wParam, IntPtr lParam)
        => CallNextHookEx(currentHook, code, wParam, lParam);

    internal IntPtr Handle => hook;

    internal void WarmUp()
    {
        lock (gate)
        {
            if (disposed) return;
            EnsureThreadStarted();
        }
    }

    internal void Install()
    {
        lock (gate)
        {
            if (disposed) return;
            EnsureThreadStarted();
            if (nativeThreadId != 0) PostThreadMessageW(nativeThreadId, MsgInstall, IntPtr.Zero, IntPtr.Zero);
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

    private void EnsureThreadStarted()
    {
        if (thread != null) return;
        // Pre-JIT the hook callback so the first OS mouse event never stalls on JIT compilation.
        System.Runtime.CompilerServices.RuntimeHelpers.PrepareDelegate(callback);
        using var ready = new ManualResetEventSlim(false);
        thread = new Thread(() => Run(ready))
        {
            IsBackground = true,
            Priority = ThreadPriority.Highest,
            Name = "TrayBox mouse hook"
        };
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
    }

    private void Run(ManualResetEventSlim ready)
    {
        // Force creation of this thread's Win32 message queue before publishing thread ID.
        PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);
        nativeThreadId = GetCurrentThreadId();
        ready.Set();

        try
        {
            while (GetMessageW(out NativeMsg msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.Hwnd == IntPtr.Zero && msg.Message == MsgInstall)
                {
                    if (hook == IntPtr.Zero)
                    {
                        hook = SetWindowsHookEx(14, callback, IntPtr.Zero, 0);
                        if (hook == IntPtr.Zero) onFailed?.Invoke();
                    }
                    continue;
                }
                if (msg.Hwnd == IntPtr.Zero && msg.Message == MsgUninstall)
                {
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
            if (hook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }
        }
    }

    public void Dispose()
    {
        Thread toJoin;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            if (nativeThreadId != 0)
            {
                PostThreadMessageW(nativeThreadId, MsgUninstall, IntPtr.Zero, IntPtr.Zero);
                PostThreadMessageW(nativeThreadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
            }
            toJoin = thread;
        }
        toJoin?.Join(TimeSpan.FromSeconds(1));
    }
}

internal sealed class DragPreviewWindow : IDisposable
{
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32")] private static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32")] private static extern int SetWindowLongW(IntPtr window, int index, int value);
    [DllImport("user32")] private static extern IntPtr MonitorFromPoint(Point point, uint fallback);
    [DllImport("user32")] private static extern IntPtr CopyIcon(IntPtr hIcon);
    [DllImport("user32")] private static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);

    private static readonly Media.SolidColorBrush DarkBackground = Solid(0xCC, 0x1C, 0x1E, 0x26);
    private static readonly Media.SolidColorBrush DarkBorder = Solid(0x38, 0xFF, 0xFF, 0xFF);
    private static readonly Media.SolidColorBrush DarkForeground = Solid(0xFF, 0xF5, 0xF5, 0xF7);
    private static readonly Media.SolidColorBrush LightBackground = Solid(0xDC, 0xFF, 0xFF, 0xFF);
    private static readonly Media.SolidColorBrush LightBorder = Solid(0x28, 0x00, 0x00, 0x00);
    private static readonly Media.SolidColorBrush LightForeground = Solid(0xFF, 0x17, 0x17, 0x17);

    private readonly object gate = new object();
    private readonly Queue<Action> startup = new Queue<Action>();
    private Thread thread;
    private Dispatcher dispatcher;
    private DispatcherTimer timer;
    private Wpf.Window surface;
    private IntPtr handle, monitor;
    private Controls.Border capsule;
    private Controls.StackPanel content;
    private Controls.Image image;
    private Controls.TextBlock caption;
    private Point? lastCursor;
    private Rectangle screen;
    private Size size;
    private int offset;
    private bool active;
    private bool warmedUp;
    private bool disposed;

    internal bool IsWarmedUp => warmedUp;

    /// <summary>
    /// Pre-creates the WPF surface, DropShadowEffect shader, DirectWrite font cache,
    /// layered HWND, and WIC HICON conversion pipeline offscreen at zero opacity so
    /// the very first icon drag displays immediately with zero stutter.
    /// </summary>
    internal void WarmUp(bool dark)
    {
        lock (gate)
        {
            if (disposed || warmedUp) return;
        }
        RunOnWindowThread(() =>
        {
            if (disposed || warmedUp || active) return;
            CreateSurface();
            ApplyAppearance(dark);

            // Warm up WIC + WPF CreateBitmapSourceFromHIcon off the main UI thread.
            using (var bmp = new Bitmap(16, 16))
            {
                IntPtr dummyIcon = bmp.GetHicon();
                try
                {
                    var src = Wpf.Interop.Imaging.CreateBitmapSourceFromHIcon(
                        dummyIcon, Wpf.Int32Rect.Empty, Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    image.Source = src;
                }
                finally { DestroyIcon(dummyIcon); }
            }

            caption.Text = "TrayBox";
            content.Measure(new Wpf.Size(double.PositiveInfinity, double.PositiveInfinity));
            capsule.Measure(new Wpf.Size(double.PositiveInfinity, double.PositiveInfinity));

            const uint noActivateOrResize = 0x215;
            surface.Opacity = 0;
            SetWindowPos(handle, IntPtr.Zero, -32000, -32000, 0, 0, noActivateOrResize);
            surface.Show();

            dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (disposed) return;
                if (!active)
                {
                    surface.Hide();
                    image.Source = null;
                }
                surface.Opacity = 1;
                warmedUp = true;
            }));
        });
    }

    internal void Start(TrayItem item, int iconSize)
    {
        Start(item, iconSize, true);
    }

    internal void Start(TrayItem item, int iconSize, bool dark)
    {
        // Copy the GDI HICON in <0.01ms on the UI thread; decode to WPF BitmapSource
        // on the preview STA thread so the main UI thread never blocks on WIC/WPF Imaging.
        IntPtr iconCopy = IntPtr.Zero;
        if (item.Image != null)
        {
            try { iconCopy = CopyIcon(item.Image.Handle); } catch { iconCopy = IntPtr.Zero; }
        }
        var name = item.Label(TextFor(TextKey.Application));

        bool queued = RunOnWindowThread(() =>
        {
            Media.Imaging.BitmapSource bitmap = null;
            if (iconCopy != IntPtr.Zero)
            {
                try
                {
                    bitmap = Wpf.Interop.Imaging.CreateBitmapSourceFromHIcon(
                        iconCopy, Wpf.Int32Rect.Empty, Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                    bitmap.Freeze();
                }
                catch { bitmap = null; }
                finally { DestroyIcon(iconCopy); }
            }
            if (disposed) return;

            active = true;
            CreateSurface();
            ApplyAppearance(dark);
            surface.Opacity = 1;
            image.Source = bitmap;
            image.Width = image.Height = iconSize;
            caption.Text = name;
            lastCursor = null;
            monitor = IntPtr.Zero;
            // Re-measure now so a shorter or longer name cannot reuse the previous capsule size.
            content.Measure(new Wpf.Size(double.PositiveInfinity, double.PositiveInfinity));
            Follow();
            timer.Start();
            warmedUp = true;
        });

        if (!queued && iconCopy != IntPtr.Zero) DestroyIcon(iconCopy);
    }

    internal bool RunOnWindowThread(Action action)
    {
        lock (gate)
        {
            if (disposed) return false;
            if (thread == null)
            {
                thread = new Thread(Run) { IsBackground = true, Name = "TrayBox drag preview" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
            Post(action);
            return true;
        }
    }

    private void Run()
    {
        var owner = Dispatcher.CurrentDispatcher;
        timer = new DispatcherTimer(DispatcherPriority.Input, owner) { Interval = TimeSpan.FromMilliseconds(8) };
        timer.Tick += delegate { Follow(); };
        lock (gate)
        {
            dispatcher = owner;
            while (startup.Count > 0) dispatcher.BeginInvoke(startup.Dequeue());
        }
        Dispatcher.Run();
    }

    // Keep start, hide and shutdown in order even while the thread starts.
    private void Post(Action action)
    {
        if (dispatcher == null) startup.Enqueue(action);
        else dispatcher.BeginInvoke(action);
    }

    private void CreateSurface()
    {
        if (surface != null) return;
        image = new Controls.Image { Width = 24, Height = 24, VerticalAlignment = Wpf.VerticalAlignment.Center };
        Media.RenderOptions.SetBitmapScalingMode(image, Media.BitmapScalingMode.HighQuality);
        caption = new Controls.TextBlock
        {
            FontFamily = new Media.FontFamily("Segoe UI"),
            FontSize = 12,
            FontWeight = Wpf.FontWeights.Medium,
            Margin = new Wpf.Thickness(6, 0, 0, 0),
            MaxWidth = 160,
            TextTrimming = Wpf.TextTrimming.CharacterEllipsis,
            TextWrapping = Wpf.TextWrapping.NoWrap,
            VerticalAlignment = Wpf.VerticalAlignment.Center
        };
        content = new Controls.StackPanel
        {
            Orientation = Controls.Orientation.Horizontal,
            HorizontalAlignment = Wpf.HorizontalAlignment.Center,
            VerticalAlignment = Wpf.VerticalAlignment.Center
        };
        content.Children.Add(image);
        content.Children.Add(caption);
        capsule = new Controls.Border
        {
            CornerRadius = new Wpf.CornerRadius(14),
            BorderThickness = new Wpf.Thickness(1),
            Padding = new Wpf.Thickness(10, 6, 12, 6),
            Margin = new Wpf.Thickness(10, 8, 10, 12),
            HorizontalAlignment = Wpf.HorizontalAlignment.Center,
            VerticalAlignment = Wpf.VerticalAlignment.Center,
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
            Child = content,
            Effect = new Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 4, Opacity = 0.28 }
        };
        surface = new Wpf.Window
        {
            Title = "TrayBox Drag Preview",
            Background = Media.Brushes.Transparent,
            AllowsTransparency = true,
            WindowStyle = Wpf.WindowStyle.None,
            ResizeMode = Wpf.ResizeMode.NoResize,
            SizeToContent = Wpf.SizeToContent.WidthAndHeight,
            WindowStartupLocation = Wpf.WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
            ShowActivated = false,
            ShowInTaskbar = false,
            Topmost = true,
            Focusable = false,
            Content = capsule,
            UseLayoutRounding = true
        };
        handle = new Wpf.Interop.WindowInteropHelper(surface).EnsureHandle();
        const int extendedStyle = -20, transparent = 0x20, noActivate = 0x08000000;
        SetWindowLongW(handle, extendedStyle, GetWindowLongW(handle, extendedStyle) | transparent | noActivate);
    }

    private void ApplyAppearance(bool dark)
    {
        if (dark)
        {
            capsule.Background = DarkBackground;
            capsule.BorderBrush = DarkBorder;
            caption.Foreground = DarkForeground;
        }
        else
        {
            capsule.Background = LightBackground;
            capsule.BorderBrush = LightBorder;
            caption.Foreground = LightForeground;
        }
    }

    private static Media.SolidColorBrush Solid(byte alpha, byte red, byte green, byte blue)
    {
        var brush = new Media.SolidColorBrush(Media.Color.FromArgb(alpha, red, green, blue));
        brush.Freeze();
        return brush;
    }

    private void Follow()
    {
        if (!active) return;
        var cursor = System.Windows.Forms.Cursor.Position;
        if (cursor == lastCursor) return;
        lastCursor = cursor;
        var display = MonitorFromPoint(cursor, 2);
        if (monitor != display)
        {
            monitor = display;
            double scale = GetDpiForMonitor(display, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;
            content.Measure(new Wpf.Size(double.PositiveInfinity, double.PositiveInfinity));
            capsule.Measure(new Wpf.Size(double.PositiveInfinity, double.PositiveInfinity));
            size = new Size(
                (int)Math.Ceiling((capsule.DesiredSize.Width + capsule.Margin.Left + capsule.Margin.Right) * scale),
                (int)Math.Ceiling((capsule.DesiredSize.Height + capsule.Margin.Top + capsule.Margin.Bottom) * scale));
            offset = (int)Math.Round(16 * scale);
            screen = System.Windows.Forms.Screen.FromPoint(cursor).Bounds;
        }
        int x = cursor.X + offset, y = cursor.Y + offset;
        if (x + size.Width > screen.Right) x = cursor.X - offset - size.Width;
        if (y + size.Height > screen.Bottom) y = cursor.Y - offset - size.Height;
        const uint noActivateOrResize = 0x215;
        SetWindowPos(handle, IntPtr.Zero, Math.Max(screen.Left, x), Math.Max(screen.Top, y), 0, 0, noActivateOrResize);
        if (!surface.IsVisible) surface.Show();
    }

    internal void Hide()
    {
        lock (gate)
        {
            if (disposed || thread == null) return;
            Post(() =>
            {
                active = false;
                timer.Stop();
                surface?.Hide();
            });
        }
    }

    public void Dispose()
    {
        Thread toJoin = null;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            if (thread != null)
            {
                Post(() =>
                {
                    active = false;
                    timer.Stop();
                    surface?.Close();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
                });
                toJoin = thread;
            }
        }
        toJoin?.Join(TimeSpan.FromSeconds(1));
    }
}
