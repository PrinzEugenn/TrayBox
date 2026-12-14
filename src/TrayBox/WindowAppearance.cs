using System;
using System.IO;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace TrayBoxFluent;

public sealed partial class MainWindow
{
    private readonly UISettings systemUi = new UISettings();
    private readonly AccessibilitySettings accessibility = new AccessibilitySettings();


    private void SetUpTitleBar()
    {
        // Frameless Liquid Glass chrome: native title bar is disabled via
        // OverlappedPresenter.SetBorderAndTitleBar(true, false) and replaced by
        // unified Minimize/Close Liquid Glass controls inside the WebUI.
        CaptionRegion.Visibility = Visibility.Collapsed;
        ExtendsContentIntoTitleBar = false;
    }

    private void AlignTitleBar()
    {
        var scale = WindowSurface.XamlRoot?.RasterizationScale ?? 1;
        CaptionInset.Width = new GridLength(AppWindow.TitleBar.LeftInset / scale);
        CaptionRegion.Height = Math.Max(32, AppWindow.TitleBar.Height / scale);
    }

    private void StyleCaptionButtons(bool dark)
    {
        if (!ExtendsContentIntoTitleBar) return;
        var titleBar = AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        if (accessibility.HighContrast)
        {
            titleBar.ButtonForegroundColor = null;
            titleBar.ButtonInactiveForegroundColor = null;
            titleBar.ButtonHoverForegroundColor = null;
            titleBar.ButtonPressedForegroundColor = null;
            titleBar.ButtonHoverBackgroundColor = null;
            titleBar.ButtonPressedBackgroundColor = null;
            return;
        }
        byte onGlass = dark ? (byte)255 : (byte)28;
        byte dimmed = dark ? (byte)177 : (byte)105;
        byte highlight = dark ? (byte)255 : (byte)0;
        titleBar.ButtonForegroundColor = Color.FromArgb(255, onGlass, onGlass, onGlass);
        titleBar.ButtonHoverForegroundColor = titleBar.ButtonForegroundColor;
        titleBar.ButtonPressedForegroundColor = titleBar.ButtonForegroundColor;
        titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, dimmed, dimmed, dimmed);
        titleBar.ButtonHoverBackgroundColor = Color.FromArgb(24, highlight, highlight, highlight);
        titleBar.ButtonPressedBackgroundColor = Color.FromArgb(42, highlight, highlight, highlight);
    }
}
