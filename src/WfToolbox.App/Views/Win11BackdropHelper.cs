using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace WfToolbox.App.Views;

/// <summary>
/// 调用 Windows 11 原生 DWM 桌面窗口管理器启用硬件级云母 (Mica) / 瞬态亚克力 (Transient Acrylic)、深色边框与原生圆角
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

    public static void ApplyMicaWindow(Window window, int backdropType = DWMSBT_MAINWINDOW_MICA, bool smallCorners = false)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        try
        {
            // 1. 将 WPF HwndSource 合成背景设为透明，让底层 DWM 云母材质透出来
            var src = HwndSource.FromHwnd(hwnd);
            if (src?.CompositionTarget != null)
            {
                src.CompositionTarget.BackgroundColor = Colors.Transparent;
            }

            // 2. 扩展客户区边框以激活 DWM 背景渲染
            var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);

            // 3. 启用沉浸式深色模式
            int dark = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            // 4. 启用 Windows 11 原生圆角裁剪与硬件阴影
            int corner = smallCorners ? DWMWCP_ROUNDSMALL : DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            // 5. 设置细腻的深灰高光窗口描边 (COLORREF BGR: #363B46 -> 0x00463B36)
            int borderColor = 0x00463B36;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));

            if (backdropType == DWMSBT_MAINWINDOW_MICA)
            {
                // Give the native caption the same blue-grey tint as the main window.
                int captionColor = 0x004A3426; // #26344A in COLORREF
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
            }

            // 6. 启用 Windows 11 原生云母 / 亚克力材质
            int backdrop = backdropType;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
        catch
        {
            // 低版本系统安全回退深色纯底
            window.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(32, 32, 32));
        }
    }
}
