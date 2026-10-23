using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WinDock.Interop;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace WinDock.Views;

public partial class WindowPreviewFlyout : Window
{
    private IntPtr _sourceHwnd = IntPtr.Zero;
    private IntPtr _thumbnailId = IntPtr.Zero;

    public WindowPreviewFlyout()
    {
        InitializeComponent();
        PreviewArea.SizeChanged += (s, e) => UpdateThumbnailLayout();
    }

    public IntPtr CurrentSourceHwnd => _sourceHwnd;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            // Dark mode nativo do DWM do Windows 11
            int darkMode = 1;
            Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

            // Cantos arredondados nativos do Windows 11 (DWMWCP_ROUND = 2) com sombra oficial
            int cornerPreference = Win32Interop.DWMWCP_ROUND;
            Win32Interop.DwmSetWindowAttribute(hwnd, Win32Interop.DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPreference, sizeof(int));
        }
    }

    public void ShowPreview(IntPtr sourceHwnd, string title, Point screenPosition, Size targetSize)
    {
        if (sourceHwnd == IntPtr.Zero)
        {
            HidePreview();
            return;
        }

        // Se dimensões alvo forem especificadas, aplica; caso contrário usa tamanhos padrão
        if (targetSize.Width > 0)
        {
            Width = targetSize.Width;
        }
        else
        {
            Width = 256;
        }

        if (targetSize.Height > 0)
        {
            Height = targetSize.Height;
        }
        else
        {
            Height = 190;
        }

        // Posicionamento com proteção contra limites da tela
        double screenWidth = SystemParameters.VirtualScreenWidth;
        double screenHeight = SystemParameters.VirtualScreenHeight;
        double left = screenPosition.X;
        double top = screenPosition.Y;

        if (left + Width > screenWidth)
        {
            left = screenWidth - Width - 8;
        }
        if (left < 0)
        {
            left = 8;
        }

        if (top + Height > screenHeight)
        {
            top = screenHeight - Height - 8;
        }
        if (top < 0)
        {
            top = 8;
        }

        Left = left;
        Top = top;

        TitleTextBlock.Text = !string.IsNullOrWhiteSpace(title) ? title : "Janela";

        // Desregistra miniatura anterior se diferente
        if (_thumbnailId != IntPtr.Zero)
        {
            Win32Interop.DwmUnregisterThumbnail(_thumbnailId);
            _thumbnailId = IntPtr.Zero;
        }

        _sourceHwnd = sourceHwnd;

        // Garante criação do HWND da janela de flyout
        var destHwnd = new WindowInteropHelper(this).EnsureHandle();

        if (!IsVisible)
        {
            Show();
        }

        // Registra a nova miniatura DWM
        int hr = Win32Interop.DwmRegisterThumbnail(destHwnd, _sourceHwnd, out _thumbnailId);
        if (hr == 0 && _thumbnailId != IntPtr.Zero)
        {
            UpdateLayout();
            UpdateThumbnailLayout();
        }
    }

    public void HidePreview()
    {
        if (_thumbnailId != IntPtr.Zero)
        {
            Win32Interop.DwmUnregisterThumbnail(_thumbnailId);
            _thumbnailId = IntPtr.Zero;
        }

        _sourceHwnd = IntPtr.Zero;
        Hide();
    }

    private void UpdateThumbnailLayout()
    {
        if (_thumbnailId == IntPtr.Zero || _sourceHwnd == IntPtr.Zero)
        {
            return;
        }

        // Consulta a proporção e resolução original da janela fonte
        int hrSize = Win32Interop.DwmQueryThumbnailSourceSize(_thumbnailId, out Win32Interop.PSIZE sourceSize);
        if (hrSize != 0 || sourceSize.x <= 0 || sourceSize.y <= 0)
        {
            sourceSize = new Win32Interop.PSIZE(1920, 1080);
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        Point origin = PreviewArea.TranslatePoint(new Point(0, 0), this);
        double areaWidth = Math.Max(PreviewArea.ActualWidth, 10);
        double areaHeight = Math.Max(PreviewArea.ActualHeight, 10);

        int availW = (int)Math.Round(areaWidth * scaleX);
        int availH = (int)Math.Round(areaHeight * scaleY);
        int startX = (int)Math.Round(origin.X * scaleX);
        int startY = (int)Math.Round(origin.Y * scaleY);

        double aspectSource = (double)sourceSize.x / sourceSize.y;
        double aspectAvail = (double)availW / availH;

        int renderW, renderH;
        if (aspectSource > aspectAvail)
        {
            renderW = availW;
            renderH = Math.Max(1, (int)Math.Round(availW / aspectSource));
        }
        else
        {
            renderH = availH;
            renderW = Math.Max(1, (int)Math.Round(availH * aspectSource));
        }

        int offsetX = (availW - renderW) / 2;
        int offsetY = (availH - renderH) / 2;

        var props = new Win32Interop.DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = Win32Interop.DWM_TNP_VISIBLE |
                      Win32Interop.DWM_TNP_RECTDESTINATION |
                      Win32Interop.DWM_TNP_OPACITY |
                      Win32Interop.DWM_TNP_SOURCECLIENTAREAONLY,
            fVisible = true,
            opacity = 255,
            fSourceClientAreaOnly = false,
            rcDestination = new Win32Interop.RECT
            {
                left = startX + offsetX,
                top = startY + offsetY,
                right = startX + offsetX + renderW,
                bottom = startY + offsetY + renderH
            }
        };

        Win32Interop.DwmUpdateThumbnailProperties(_thumbnailId, ref props);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_sourceHwnd != IntPtr.Zero)
        {
            Win32Interop.PostMessage(_sourceHwnd, Win32Interop.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
        HidePreview();
    }

    private void PreviewArea_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_sourceHwnd != IntPtr.Zero)
        {
            if (Win32Interop.IsIconic(_sourceHwnd))
            {
                Win32Interop.ShowWindow(_sourceHwnd, Win32Interop.SW_RESTORE);
            }
            Win32Interop.SetForegroundWindow(_sourceHwnd);
        }
        HidePreview();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        HidePreview();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            HidePreview();
        }
    }
}
