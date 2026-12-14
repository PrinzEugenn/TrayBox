using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using static TrayText;
using Wpf = System.Windows;
using WpfControls = System.Windows.Controls;
using WpfInput = System.Windows.Input;
using WpfInterop = System.Windows.Interop;
using WpfMedia = System.Windows.Media;
using WpfAnimation = System.Windows.Media.Animation;
using WpfEffects = System.Windows.Media.Effects;
using WpfImaging = System.Windows.Media.Imaging;
using WpfShapes = System.Windows.Shapes;
using WpfAutomation = System.Windows.Automation;

namespace TrayBoxFluent;

/// <summary>
/// Tray icon context menu implemented strictly to the Liquid Glass GlassMenu specification
/// (SURFACE_CARD): one unified per-pixel transparent rounded-3xl (24 DIP) Liquid Glass surface
/// with a whisper-thin specular hairline, borderless transparent rows at rest, a concentric
/// 18 DIP bg-current/10 hover pill (zero hover swell), and a 1px hairline separator above
/// the destructive exit action. Zero nested glass, zero outer DWM box, zero WebView2 stutter.
/// </summary>
internal sealed class QuickMenu : IDisposable
{
    private const int HaloX = 26;
    private const int HaloTop = 20;
    private const int HaloBottom = 36;
    private const double RowHeight = 40.0;           // h-10
    private const double OuterPadding = 6.0;         // p-1.5
    private const double PillRadius = 18.0;          // concentric with 24 DIP outer (18 + 6 = 24)
    private const double OuterCornerRadius = PillRadius + OuterPadding; // 24.0 (rounded-3xl)
    private const double HorizontalInset = 14.0;     // px-3.5
    private const double SlotGap = 0.0;
    private const double SeparatorMarginV = 4.0;     // my-1
    private const double SeparatorHeight = 1.0;      // h-px
    private const double DestructiveGap = SeparatorMarginV * 2.0 + SeparatorHeight; // 9.0

    private static readonly WpfMedia.FontFamily MenuFont =
        new WpfMedia.FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI");

    private readonly DispatcherQueue hostDispatcher;
    private readonly Action onOpen, onSettings, onRefresh, onQuit;
    private readonly Wpf.Window window;
    private readonly IntPtr handle;
    private readonly WpfControls.Grid rootHost;
    private readonly WpfControls.Border outerShadowHost;
    private readonly WpfControls.Grid outerContainer;
    private readonly WpfControls.Border outerCoreSurface;
    private readonly WpfControls.Border outerTopHighlight;
    private readonly WpfControls.Border outerInnerLip;
    private readonly WpfControls.Border outerSpecularRim;
    private readonly WpfControls.StackPanel stackPanel;
    private readonly WpfControls.Border destructiveSeparator;
    private readonly WpfMedia.ScaleTransform entranceScale;
    private readonly WpfMedia.TranslateTransform entranceTranslate;
    private readonly MenuSlot[] slots;

    private bool visible;
    private bool showing;
    private bool disposed;
    private bool isDark = true;
    private bool isAcrylic = true;
    private bool isHighContrast;
    private bool animationsEnabled = true;
    private int focusedIndex = -1;

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr hwnd, int index, int value);

    private static readonly IntPtr HwndTopMost = new IntPtr(-1);

    private sealed class MenuSlot
    {
        internal readonly Action Callback;
        internal readonly bool Destructive;
        internal readonly WpfControls.Button Button;
        internal readonly WpfControls.Grid RowRoot;
        internal readonly WpfControls.Border HoverPill;
        internal readonly WpfControls.Border FocusRing;
        internal readonly WpfControls.Viewbox IconBox;
        internal readonly WpfShapes.Path[] IconPaths;
        internal readonly WpfControls.TextBlock Label;
        internal bool Hovered;
        internal bool Focused;
        internal bool Pressed;

        internal MenuSlot(
            Action callback,
            bool destructive,
            WpfControls.Button button,
            WpfControls.Grid rowRoot,
            WpfControls.Border hoverPill,
            WpfControls.Border focusRing,
            WpfControls.Viewbox iconBox,
            WpfShapes.Path[] iconPaths,
            WpfControls.TextBlock label)
        {
            Callback = callback;
            Destructive = destructive;
            Button = button;
            RowRoot = rowRoot;
            HoverPill = hoverPill;
            FocusRing = focusRing;
            IconBox = iconBox;
            IconPaths = iconPaths;
            Label = label;
        }
    }

    internal QuickMenu(string profileDirectory, Action open, Action settings, Action refresh, Action quit)
    {
        hostDispatcher = DispatcherQueue.GetForCurrentThread();
        onOpen = open;
        onSettings = settings;
        onRefresh = refresh;
        onQuit = quit;

        entranceScale = new WpfMedia.ScaleTransform(1, 1);
        entranceTranslate = new WpfMedia.TranslateTransform(0, 0);
        var entranceTransforms = new WpfMedia.TransformGroup();
        entranceTransforms.Children.Add(entranceScale);
        entranceTransforms.Children.Add(entranceTranslate);

        stackPanel = new WpfControls.StackPanel
        {
            Orientation = WpfControls.Orientation.Vertical,
            Margin = new Wpf.Thickness(OuterPadding)
        };

        // Exact Lucide 24x24 vector paths matching MainWindow (Home, Settings, RefreshCw, Power).
        var openSlot = CreateSlot(onOpen, false, new[]
        {
            "M15 21v-8a1 1 0 0 0-1-1h-4a1 1 0 0 0-1 1v8",
            "M3 10a2 2 0 0 1 .709-1.528l7-5.999a2 2 0 0 1 2.582 0l7 5.999A2 2 0 0 1 21 10v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"
        });
        var settingsSlot = CreateSlot(onSettings, false, new[]
        {
            "M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z",
            "M15 12 A3 3 0 1 1 9 12 A3 3 0 1 1 15 12"
        });
        var refreshSlot = CreateSlot(onRefresh, false, new[]
        {
            "M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8",
            "M21 3v5h-5",
            "M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16",
            "M8 16H3v5"
        });
        var exitSlot = CreateSlot(onQuit, true, new[]
        {
            "M12 2v10",
            "M18.4 6.6a9 9 0 1 1-12.77.04"
        });
        slots = new[] { openSlot, settingsSlot, refreshSlot, exitSlot };

        destructiveSeparator = new WpfControls.Border
        {
            Height = SeparatorHeight,
            Margin = new Wpf.Thickness(HorizontalInset, SeparatorMarginV, HorizontalInset, SeparatorMarginV),
            SnapsToDevicePixels = true,
            IsHitTestVisible = false
        };

        stackPanel.Children.Add(openSlot.Button);
        stackPanel.Children.Add(settingsSlot.Button);
        stackPanel.Children.Add(refreshSlot.Button);
        stackPanel.Children.Add(destructiveSeparator);
        stackPanel.Children.Add(exitSlot.Button);

        outerCoreSurface = new WpfControls.Border
        {
            CornerRadius = new Wpf.CornerRadius(OuterCornerRadius),
            SnapsToDevicePixels = true
        };
        outerTopHighlight = new WpfControls.Border
        {
            Margin = new Wpf.Thickness(1),
            CornerRadius = new Wpf.CornerRadius(OuterCornerRadius - 1),
            IsHitTestVisible = false
        };
        outerInnerLip = new WpfControls.Border
        {
            Margin = new Wpf.Thickness(1),
            CornerRadius = new Wpf.CornerRadius(OuterCornerRadius - 1),
            BorderThickness = new Wpf.Thickness(1),
            IsHitTestVisible = false
        };
        outerSpecularRim = new WpfControls.Border
        {
            CornerRadius = new Wpf.CornerRadius(OuterCornerRadius),
            BorderThickness = new Wpf.Thickness(1),
            IsHitTestVisible = false
        };

        outerContainer = new WpfControls.Grid();
        outerContainer.Children.Add(outerCoreSurface);
        outerContainer.Children.Add(outerTopHighlight);
        outerContainer.Children.Add(outerInnerLip);
        outerContainer.Children.Add(outerSpecularRim);
        outerContainer.Children.Add(stackPanel);

        outerShadowHost = new WpfControls.Border
        {
            Margin = new Wpf.Thickness(HaloX, HaloTop, HaloX, HaloBottom),
            CornerRadius = new Wpf.CornerRadius(OuterCornerRadius),
            RenderTransformOrigin = new Wpf.Point(0.5, 0.92),
            RenderTransform = entranceTransforms,
            Child = outerContainer
        };

        rootHost = new WpfControls.Grid
        {
            Background = WpfMedia.Brushes.Transparent
        };
        rootHost.Children.Add(outerShadowHost);

        var primaryArea = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea;
        UpdateDynamicMaxWidth(primaryArea.HasValue && primaryArea.Value.Width > 0 ? primaryArea.Value.Width : 1920.0);

        window = new Wpf.Window
        {
            Title = "TrayBox",
            Background = WpfMedia.Brushes.Transparent,
            AllowsTransparency = true,
            WindowStyle = Wpf.WindowStyle.None,
            ResizeMode = Wpf.ResizeMode.NoResize,
            SizeToContent = Wpf.SizeToContent.WidthAndHeight,
            ShowInTaskbar = false,
            Topmost = true,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            Content = rootHost
        };
        WpfMedia.TextOptions.SetTextFormattingMode(window, WpfMedia.TextFormattingMode.Ideal);
        WpfMedia.TextOptions.SetTextRenderingMode(window, WpfMedia.TextRenderingMode.ClearType);
        WpfAutomation.AutomationProperties.SetName(window, "TrayBox");

        handle = new WpfInterop.WindowInteropHelper(window).EnsureHandle();
        const int gwlExStyle = -20;
        const int wsExToolWindow = 0x00000080;
        SetWindowLongW(handle, gwlExStyle, GetWindowLongW(handle, gwlExStyle) | wsExToolWindow);

        window.Deactivated += delegate
        {
            if (visible && !showing && !disposed) HideMenu();
        };
        window.PreviewKeyDown += OnPreviewKeyDown;
        window.Closing += delegate (object sender, System.ComponentModel.CancelEventArgs args)
        {
            if (!disposed)
            {
                args.Cancel = true;
                HideMenu();
            }
        };

        UpdateTexts();
        ApplyTheme();
    }

    internal void WarmUp(ElementTheme theme, bool acrylic, int opacity, bool highContrast, bool animations)
    {
        if (disposed || visible) return;
        isDark = theme == ElementTheme.Dark;
        isAcrylic = acrylic;
        isHighContrast = highContrast;
        animationsEnabled = animations;
        UpdateTexts();
        ApplyTheme();
    }

    internal void ShowAt(System.Drawing.Point point, ElementTheme theme, bool acrylic, int opacity, bool highContrast, bool animations)
    {
        if (disposed) return;

        isDark = theme == ElementTheme.Dark;
        isAcrylic = acrylic;
        isHighContrast = highContrast;
        animationsEnabled = animations;
        focusedIndex = -1;
        ResetSlotStates();
        UpdateTexts();
        ApplyTheme();

        showing = true;
        visible = true;
        try
        {
            PositionAt(point);
            if (!window.IsVisible) window.Show();
            PositionAt(point);
            window.Activate();
            SetForegroundWindow(handle);
            PlayEntrance();
        }
        finally
        {
            showing = false;
        }
    }

    internal void HideMenu()
    {
        if (!visible) return;
        visible = false;
        focusedIndex = -1;
        ResetSlotStates();
        window.Hide();
    }

    private MenuSlot CreateSlot(Action callback, bool destructive, string[] svgPaths)
    {
        var iconCanvas = new WpfControls.Canvas { Width = 24, Height = 24 };
        var paths = new WpfShapes.Path[svgPaths.Length];
        for (int i = 0; i < svgPaths.Length; i++)
        {
            var p = new WpfShapes.Path
            {
                Data = WpfMedia.Geometry.Parse(svgPaths[i]),
                StrokeThickness = 1.85,
                StrokeStartLineCap = WpfMedia.PenLineCap.Round,
                StrokeEndLineCap = WpfMedia.PenLineCap.Round,
                StrokeLineJoin = WpfMedia.PenLineJoin.Round
            };
            paths[i] = p;
            iconCanvas.Children.Add(p);
        }

        var iconBox = new WpfControls.Viewbox
        {
            Width = 16,
            Height = 16,
            Stretch = WpfMedia.Stretch.Uniform,
            Margin = new Wpf.Thickness(0, 0, 10, 0),
            VerticalAlignment = Wpf.VerticalAlignment.Center,
            Child = iconCanvas
        };

        var label = new WpfControls.TextBlock
        {
            FontFamily = MenuFont,
            FontSize = 14.5,
            FontWeight = Wpf.FontWeights.Medium,
            VerticalAlignment = Wpf.VerticalAlignment.Center,
            TextWrapping = Wpf.TextWrapping.NoWrap,
            TextTrimming = Wpf.TextTrimming.None
        };

        var content = new WpfControls.StackPanel
        {
            Orientation = WpfControls.Orientation.Horizontal,
            VerticalAlignment = Wpf.VerticalAlignment.Center,
            HorizontalAlignment = Wpf.HorizontalAlignment.Left,
            Margin = new Wpf.Thickness(HorizontalInset, 0, HorizontalInset, 0)
        };
        content.Children.Add(iconBox);
        content.Children.Add(label);

        var hoverPill = new WpfControls.Border
        {
            CornerRadius = new Wpf.CornerRadius(PillRadius),
            Background = WpfMedia.Brushes.Transparent,
            SnapsToDevicePixels = true
        };
        var focusRing = new WpfControls.Border
        {
            CornerRadius = new Wpf.CornerRadius(PillRadius),
            BorderThickness = new Wpf.Thickness(1.5),
            BorderBrush = WpfMedia.Brushes.Transparent,
            IsHitTestVisible = false
        };

        var rowRoot = new WpfControls.Grid
        {
            Height = RowHeight,
            Background = WpfMedia.Brushes.Transparent
        };
        rowRoot.Children.Add(hoverPill);
        rowRoot.Children.Add(content);
        rowRoot.Children.Add(focusRing);

        var presenterFactory = new Wpf.FrameworkElementFactory(typeof(WpfControls.ContentPresenter));
        var template = new WpfControls.ControlTemplate(typeof(WpfControls.Button))
        {
            VisualTree = presenterFactory
        };
        var button = new WpfControls.Button
        {
            Height = RowHeight,
            Margin = new Wpf.Thickness(0),
            HorizontalContentAlignment = Wpf.HorizontalAlignment.Stretch,
            VerticalContentAlignment = Wpf.VerticalAlignment.Stretch,
            Background = WpfMedia.Brushes.Transparent,
            BorderThickness = new Wpf.Thickness(0),
            Padding = new Wpf.Thickness(0),
            Cursor = WpfInput.Cursors.Hand,
            Focusable = true,
            FocusVisualStyle = null,
            Template = template,
            Content = rowRoot
        };

        var slot = new MenuSlot(
            callback,
            destructive,
            button,
            rowRoot,
            hoverPill,
            focusRing,
            iconBox,
            paths,
            label);

        button.MouseEnter += delegate { slot.Hovered = true; UpdateSlotVisual(slot); };
        button.MouseLeave += delegate { slot.Hovered = false; slot.Pressed = false; UpdateSlotVisual(slot); };
        button.PreviewMouseLeftButtonDown += delegate { slot.Pressed = true; UpdateSlotVisual(slot); };
        button.PreviewMouseLeftButtonUp += delegate { slot.Pressed = false; UpdateSlotVisual(slot); };
        button.Click += delegate { ActivateSlot(slot); };
        return slot;
    }

    private void ActivateSlot(MenuSlot slot)
    {
        HideMenu();
        var action = slot.Callback;
        if (action == null) return;
        if (hostDispatcher != null) hostDispatcher.TryEnqueue(delegate { action(); });
        else action();
    }

    private void OnPreviewKeyDown(object sender, WpfInput.KeyEventArgs e)
    {
        if (e.Key == WpfInput.Key.Escape)
        {
            e.Handled = true;
            HideMenu();
            return;
        }
        if (e.Key == WpfInput.Key.Down || e.Key == WpfInput.Key.Up)
        {
            e.Handled = true;
            int step = e.Key == WpfInput.Key.Down ? 1 : -1;
            int next = focusedIndex < 0
                ? (step > 0 ? 0 : slots.Length - 1)
                : (focusedIndex + step + slots.Length) % slots.Length;
            SetFocusedSlot(next);
            return;
        }
        if (e.Key == WpfInput.Key.Enter || e.Key == WpfInput.Key.Space)
        {
            e.Handled = true;
            int idx = focusedIndex >= 0 ? focusedIndex : 0;
            ActivateSlot(slots[idx]);
        }
    }

    private void SetFocusedSlot(int index)
    {
        focusedIndex = index;
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i].Focused = i == index;
            UpdateSlotVisual(slots[i]);
        }
        if (index >= 0 && index < slots.Length) slots[index].Button.Focus();
    }

    private void ResetSlotStates()
    {
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i].Hovered = false;
            slots[i].Focused = false;
            slots[i].Pressed = false;
            UpdateSlotVisual(slots[i]);
        }
    }

    private void UpdateTexts()
    {
        SetSlotText(slots[0], TextFor(TextKey.OpenTrayBox));
        SetSlotText(slots[1], TextFor(TextKey.Settings));
        SetSlotText(slots[2], TextFor(TextKey.RefreshTrayIcons));
        SetSlotText(slots[3], TextFor(TextKey.ExitAndRestore));
    }

    private static void SetSlotText(MenuSlot slot, string text)
    {
        slot.Label.Text = text;
        WpfAutomation.AutomationProperties.SetName(slot.Button, text);
    }

    private void UpdateDynamicMaxWidth(double workAreaWidthDip)
    {
        double maxSlotWidth = Math.Max(360.0, workAreaWidthDip - HaloX * 2 - OuterPadding * 2 - 12.0);
        foreach (var slot in slots)
        {
            slot.RowRoot.MaxWidth = maxSlotWidth;
        }
    }

    private void ApplyTheme()
    {
        if (isHighContrast)
        {
            byte bg = isDark ? (byte)0 : (byte)255;
            byte fg = isDark ? (byte)255 : (byte)0;
            outerCoreSurface.Background = Solid(255, bg, bg, bg);
            outerCoreSurface.BorderThickness = new Wpf.Thickness(2);
            outerCoreSurface.BorderBrush = Solid(255, fg, fg, fg);
            outerTopHighlight.Visibility = Wpf.Visibility.Collapsed;
            outerInnerLip.Visibility = Wpf.Visibility.Collapsed;
            outerSpecularRim.Visibility = Wpf.Visibility.Collapsed;
            outerShadowHost.Effect = null;
            destructiveSeparator.Background = Solid(255, fg, fg, fg);
        }
        else if (isDark)
        {
            outerCoreSurface.BorderThickness = new Wpf.Thickness(0);
            outerCoreSurface.BorderBrush = null;
            outerTopHighlight.Visibility = Wpf.Visibility.Visible;
            outerInnerLip.Visibility = Wpf.Visibility.Collapsed;
            outerSpecularRim.Visibility = Wpf.Visibility.Visible;
            outerSpecularRim.BorderThickness = new Wpf.Thickness(1.0);

            // Single translucent Liquid Glass menu card (SURFACE_CARD).
            byte topA = isAcrylic ? (byte)222 : (byte)246;
            byte midA = isAcrylic ? (byte)214 : (byte)244;
            byte botA = isAcrylic ? (byte)224 : (byte)248;
            var outerCore = new WpfMedia.LinearGradientBrush
            {
                StartPoint = new Wpf.Point(0, 0),
                EndPoint = new Wpf.Point(0.15, 1)
            };
            outerCore.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(topA, 34, 37, 46), 0.0));
            outerCore.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(midA, 22, 24, 31), 0.50));
            outerCore.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(botA, 18, 20, 26), 1.0));
            outerCore.Freeze();
            outerCoreSurface.Background = outerCore;

            // Whisper-thin ambient glass sheen across the upper quarter (no hard band).
            var topSheen = new WpfMedia.LinearGradientBrush
            {
                StartPoint = new Wpf.Point(0, 0),
                EndPoint = new Wpf.Point(0, 1)
            };
            topSheen.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(18, 255, 255, 255), 0.0));
            topSheen.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(0, 255, 255, 255), 0.28));
            topSheen.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(0, 255, 255, 255), 1.0));
            topSheen.Freeze();
            outerTopHighlight.Background = topSheen;

            // Whisper-thin 135-degree specular hairline edge.
            var outerRim = new WpfMedia.LinearGradientBrush
            {
                StartPoint = new Wpf.Point(0, 0),
                EndPoint = new Wpf.Point(1, 1)
            };
            outerRim.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(72, 255, 255, 255), 0.0));
            outerRim.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(24, 255, 255, 255), 0.34));
            outerRim.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(16, 255, 255, 255), 0.55));
            outerRim.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(24, 255, 255, 255), 0.76));
            outerRim.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(44, 255, 255, 255), 1.0));
            outerRim.Freeze();
            outerSpecularRim.BorderBrush = outerRim;

            destructiveSeparator.Background = Solid(38, 255, 255, 255);

            outerShadowHost.Effect = new WpfEffects.DropShadowEffect
            {
                Color = WpfMedia.Colors.Black,
                Direction = 270,
                ShadowDepth = 8,
                BlurRadius = 24,
                Opacity = 0.42
            };
        }
        else
        {
            outerCoreSurface.BorderThickness = new Wpf.Thickness(0);
            outerCoreSurface.BorderBrush = null;
            outerTopHighlight.Visibility = Wpf.Visibility.Visible;
            outerInnerLip.Visibility = Wpf.Visibility.Visible;
            outerSpecularRim.Visibility = Wpf.Visibility.Visible;
            outerSpecularRim.BorderThickness = new Wpf.Thickness(1.0);

            // Luminous frosted Liquid Glass card (Light mode).
            byte topA = isAcrylic ? (byte)236 : (byte)250;
            byte midA = isAcrylic ? (byte)224 : (byte)246;
            byte botA = isAcrylic ? (byte)232 : (byte)248;
            var outerCore = new WpfMedia.LinearGradientBrush
            {
                StartPoint = new Wpf.Point(0, 0),
                EndPoint = new Wpf.Point(0.15, 1)
            };
            outerCore.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(topA, 255, 255, 255), 0.0));
            outerCore.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(midA, 246, 248, 253), 0.52));
            outerCore.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(botA, 242, 245, 252), 1.0));
            outerCore.Freeze();
            outerCoreSurface.Background = outerCore;

            var topSheen = new WpfMedia.LinearGradientBrush
            {
                StartPoint = new Wpf.Point(0, 0),
                EndPoint = new Wpf.Point(0, 1)
            };
            topSheen.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(115, 255, 255, 255), 0.0));
            topSheen.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(0, 255, 255, 255), 0.30));
            topSheen.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(0, 255, 255, 255), 1.0));
            topSheen.Freeze();
            outerTopHighlight.Background = topSheen;

            var innerLip = new WpfMedia.LinearGradientBrush
            {
                StartPoint = new Wpf.Point(0, 0),
                EndPoint = new Wpf.Point(0, 1)
            };
            innerLip.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(185, 255, 255, 255), 0.0));
            innerLip.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(55, 255, 255, 255), 0.5));
            innerLip.GradientStops.Add(new WpfMedia.GradientStop(WpfMedia.Color.FromArgb(110, 255, 255, 255), 1.0));
            innerLip.Freeze();
            outerInnerLip.BorderBrush = innerLip;

            outerSpecularRim.BorderBrush = Solid(26, 15, 23, 42);
            destructiveSeparator.Background = Solid(32, 0, 0, 0);

            outerShadowHost.Effect = new WpfEffects.DropShadowEffect
            {
                Color = WpfMedia.Colors.Black,
                Direction = 270,
                ShadowDepth = 7,
                BlurRadius = 22,
                Opacity = 0.14
            };
        }

        foreach (var slot in slots) UpdateSlotVisual(slot);
    }

    private void UpdateSlotVisual(MenuSlot slot)
    {
        bool lit = slot.Hovered || slot.Focused;
        bool active = slot.Pressed;

        if (isHighContrast)
        {
            byte fg = isDark ? (byte)255 : (byte)0;
            byte hovBg = isDark ? (byte)38 : (byte)229;
            slot.HoverPill.Background = lit ? Solid(255, hovBg, hovBg, hovBg) : WpfMedia.Brushes.Transparent;
            slot.HoverPill.BorderThickness = lit ? new Wpf.Thickness(1.5) : new Wpf.Thickness(0);
            slot.HoverPill.BorderBrush = lit ? Solid(255, fg, fg, fg) : null;
            slot.FocusRing.BorderBrush = WpfMedia.Brushes.Transparent;
            var hcFg = Solid(255, fg, fg, fg);
            slot.Label.Foreground = hcFg;
            foreach (var p in slot.IconPaths) p.Stroke = hcFg;
            return;
        }

        slot.HoverPill.BorderThickness = new Wpf.Thickness(0);
        slot.HoverPill.BorderBrush = null;

        if (isDark)
        {
            var fgBrush = slot.Destructive
                ? Solid(255, 248, 113, 113)
                : Solid(245, 255, 255, 255);
            slot.Label.Foreground = fgBrush;
            foreach (var p in slot.IconPaths) p.Stroke = fgBrush;

            if (active)
            {
                slot.HoverPill.Background = slot.Destructive
                    ? Solid(56, 248, 113, 113)
                    : Solid(44, 255, 255, 255);
            }
            else if (lit)
            {
                slot.HoverPill.Background = slot.Destructive
                    ? Solid(38, 248, 113, 113)
                    : Solid(28, 255, 255, 255);
            }
            else
            {
                slot.HoverPill.Background = WpfMedia.Brushes.Transparent;
            }
        }
        else
        {
            var fgBrush = slot.Destructive
                ? Solid(255, 220, 38, 38)
                : Solid(242, 23, 23, 23);
            slot.Label.Foreground = fgBrush;
            foreach (var p in slot.IconPaths) p.Stroke = fgBrush;

            if (active)
            {
                slot.HoverPill.Background = slot.Destructive
                    ? Solid(42, 220, 38, 38)
                    : Solid(32, 15, 23, 42);
            }
            else if (lit)
            {
                slot.HoverPill.Background = slot.Destructive
                    ? Solid(26, 220, 38, 38)
                    : Solid(18, 15, 23, 42);
            }
            else
            {
                slot.HoverPill.Background = WpfMedia.Brushes.Transparent;
            }
        }

        slot.FocusRing.BorderBrush = slot.Focused
            ? Solid(190, 50, 145, 255)
            : WpfMedia.Brushes.Transparent;
    }

    private void PositionAt(System.Drawing.Point point)
    {
        var area = System.Windows.Forms.Screen.FromPoint(point).WorkingArea;
        IntPtr monitor = MonitorFromPoint(point, 2);
        int dpi = (monitor != IntPtr.Zero && GetDpiForMonitor(monitor, 0, out uint dx, out _) == 0 && dx >= 96)
            ? (int)dx
            : (int)GetDpiForWindow(handle);
        if (dpi <= 0) dpi = 96;
        double scale = dpi / 96.0;

        UpdateDynamicMaxWidth(area.Width / scale);
        rootHost.Measure(new Wpf.Size(double.PositiveInfinity, double.PositiveInfinity));
        double totalDipW = Math.Ceiling(rootHost.DesiredSize.Width);
        double totalDipH = Math.Ceiling(rootHost.DesiredSize.Height);
        double contentDipW = Math.Max(1.0, totalDipW - HaloX * 2);
        double contentDipH = Math.Max(1.0, totalDipH - HaloTop - HaloBottom);

        int winW = (int)Math.Ceiling(totalDipW * scale);
        int winH = (int)Math.Ceiling(totalDipH * scale);
        int padX = (int)Math.Round(HaloX * scale);
        int padTop = (int)Math.Round(HaloTop * scale);
        int contentW = (int)Math.Ceiling(contentDipW * scale);
        int contentH = (int)Math.Ceiling(contentDipH * scale);
        int margin = (int)Math.Round(6 * scale);

        int contentLeft = point.X - contentW / 2;
        contentLeft = Math.Max(area.Left + margin, Math.Min(area.Right - margin - contentW, contentLeft));
        int contentTop = point.Y - contentH - margin;
        if (contentTop < area.Top + margin)
        {
            contentTop = Math.Min(area.Bottom - margin - contentH, point.Y + margin);
        }
        contentTop = Math.Max(area.Top + margin, Math.Min(area.Bottom - margin - contentH, contentTop));

        int winX = contentLeft - padX;
        int winY = contentTop - padTop;

        const uint swpNoActivate = 0x0010;
        SetWindowPos(handle, HwndTopMost, winX, winY, winW, winH, swpNoActivate);
    }

    private void PlayEntrance()
    {
        rootHost.BeginAnimation(Wpf.UIElement.OpacityProperty, null);
        entranceScale.BeginAnimation(WpfMedia.ScaleTransform.ScaleXProperty, null);
        entranceScale.BeginAnimation(WpfMedia.ScaleTransform.ScaleYProperty, null);
        entranceTranslate.BeginAnimation(WpfMedia.TranslateTransform.YProperty, null);

        if (!animationsEnabled || isHighContrast)
        {
            rootHost.Opacity = 1;
            entranceScale.ScaleX = 1;
            entranceScale.ScaleY = 1;
            entranceTranslate.Y = 0;
            return;
        }

        var duration = new Wpf.Duration(TimeSpan.FromMilliseconds(150));
        var ease = new WpfAnimation.CubicEase { EasingMode = WpfAnimation.EasingMode.EaseOut };

        rootHost.BeginAnimation(Wpf.UIElement.OpacityProperty,
            new WpfAnimation.DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease });
        entranceScale.BeginAnimation(WpfMedia.ScaleTransform.ScaleXProperty,
            new WpfAnimation.DoubleAnimation(0.97, 1.0, duration) { EasingFunction = ease });
        entranceScale.BeginAnimation(WpfMedia.ScaleTransform.ScaleYProperty,
            new WpfAnimation.DoubleAnimation(0.97, 1.0, duration) { EasingFunction = ease });
        entranceTranslate.BeginAnimation(WpfMedia.TranslateTransform.YProperty,
            new WpfAnimation.DoubleAnimation(5.0, 0.0, duration) { EasingFunction = ease });
    }

    private static WpfMedia.SolidColorBrush Solid(byte a, byte r, byte g, byte b)
    {
        var brush = new WpfMedia.SolidColorBrush(WpfMedia.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }


    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { window.Close(); } catch { }
    }
}
