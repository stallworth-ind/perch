using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace WorkspaceHost;

internal static class DarkTitleBar
{
    private const int UseImmersiveDarkMode = 20, CaptionColor = 35, TextColor = 36;
    // DWM uses COLORREF (0x00BBGGRR), matching the workspace's #101722 / #E8EEF7.
    private const int Background = 0x00221710, Foreground = 0x00F7EEE8;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    internal static void Attach(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var source = (HwndSource)PresentationSource.FromVisual(window);
            Apply(source.Handle);
            source.AddHook((nint hwnd, int message, nint wParam, nint lParam, ref bool handled) =>
            {
                // Refresh after Windows changes its theme or composition settings.
                if (message is 0x001A or 0x031A or 0x031E)
                    Apply(hwnd);
                return 0;
            });
        };
    }

    private static void Apply(nint window)
    {
        int dark = 1, background = Background, foreground = Foreground;
        _ = DwmSetWindowAttribute(window, UseImmersiveDarkMode, ref dark, sizeof(int));
        // Explicit colors keep inactive captions dark when a hosted app has focus.
        // Older Windows versions can reject these attributes and retain their frame.
        _ = DwmSetWindowAttribute(window, CaptionColor, ref background, sizeof(int));
        _ = DwmSetWindowAttribute(window, TextColor, ref foreground, sizeof(int));
    }

}
