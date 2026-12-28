using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace WfToolbox.App.Views;

/// <summary>
/// 调用 Windows 11 原生 DWM 桌面窗口管理器启用硬件级云母 (Mica) / 瞬态亚克力 (Transient Acrylic)、深浅色边框与原生圆角
/// </summary>
public static class Win11BackdropHelper
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    private const int DWMWCP_ROUND = 2;
    private const int DWMWCP_ROUNDSMALL = 3;

    // 2 = Mica (主窗口原生云母), 3 = Desktop Acrylic (瞬态浮窗亚克力), 4 = Mica Alt (Tabbed)
    public const int DWMSBT_MAINWINDOW_MICA = 2;
    public const int DWMSBT_TRANSIENT_ACRYLIC = 3;
    public const int DWMSBT_TABBED_MICA_ALT = 4;

    public static void ApplyMicaWindow(Window window, int backdropType = DWMSBT_MAINWINDOW_MICA, bool smallCorners = false, bool isLight = false)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        try
        {
            int dark = isLight ? 0 : 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            int corner = smallCorners ? DWMWCP_ROUNDSMALL : DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            // COLORREF is 0x00BBGGRR
            int borderColor = isLight ? 0x00D8D1C8 : 0x00322C28;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

            if (backdropType == DWMSBT_MAINWINDOW_MICA)
            {
                // 主窗口使用实色表面以保证 WPF 硬件 ClearType 文本 100% 锐利不降级，仅保留 Win11 原生圆角与边框。
                int captionColor = isLight ? 0x00F3EDE9 : 0x0014100E;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
                var solidBg = isLight
                    ? System.Windows.Media.Color.FromRgb(243, 245, 248)
                    : System.Windows.Media.Color.FromRgb(11, 12, 15);
                var src = HwndSource.FromHwnd(hwnd);
                if (src?.CompositionTarget != null)
                    src.CompositionTarget.BackgroundColor = solidBg;
                return;
            }

            var acrylicSrc = HwndSource.FromHwnd(hwnd);
            if (acrylicSrc?.CompositionTarget != null)
                acrylicSrc.CompositionTarget.BackgroundColor = Colors.Transparent;

            var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            int backdrop = backdropType;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
        catch
        {
            window.Background = new SolidColorBrush(isLight
                ? System.Windows.Media.Color.FromRgb(243, 245, 248)
                : System.Windows.Media.Color.FromRgb(11, 12, 15));
        }
    }
}
