using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Ryzon.Bootstrapper;

internal static class Mica
{
    /// <summary>Windows 11 22H2+ Mica backdrop with dark mode and rounded corners. False means the caller should paint a solid fallback.</summary>
    public static bool Apply(Window window)
    {
        if (Environment.OSVersion.Version.Build < 22000) return false;   // Mica needs Windows 11
        var handle = new WindowInteropHelper(window).Handle;
        HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = Colors.Transparent;
        var m = new Native.MARGINS { l = -1, r = -1, t = -1, b = -1 };
        if (Native.DwmExtendFrameIntoClientArea(handle, ref m) != 0) return false;
        int dark = 1, mica = 2, rounded = 2;
        Native.DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        Native.DwmSetWindowAttribute(handle, 33, ref rounded, sizeof(int));
        if (Native.DwmSetWindowAttribute(handle, 38, ref mica, sizeof(int)) == 0) return true;   // DWMWA_SYSTEMBACKDROP_TYPE = DWMSBT_MAINWINDOW
        int on = 1;                                                                               // Windows 11 21H2: DWMWA_MICA_EFFECT
        return Native.DwmSetWindowAttribute(handle, 1029, ref on, sizeof(int)) == 0;
    }
}
