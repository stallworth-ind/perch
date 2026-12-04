using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;

namespace WorkspaceHost;
internal sealed class WindowSurface : HwndHost
{
    nint container;

    public WindowSurface()
    {
        IsVisibleChanged += (_, _) => Lease?.SetDockVisible(IsVisible);
    }
    public WindowLease? Lease
    {
        get; private set;
    }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        // SS_NOTIFY (0x100) prevents a static control from reporting HTTRANSPARENT.
        // SS_BLACKRECT (0x4) keeps any exposed area black instead of system white.
        container = Native.CreateWindowEx(0, "static", "", Native.Child | 0x10000000 | 0x02000000 | 0x04000000 | 0x100 | 0x4, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (container == 0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return new HandleRef(this, container);
    }

    public void Attach(WindowInfo window)
    {
        if (container == 0)
            throw new InvalidOperationException("Cell is not ready.");
        Release();
        Lease = new WindowLease(window, container, ScreenBounds);
    }

    public void Release()
    {
        Lease?.Release();
        Lease = null;
    }

    public void Expand(nint owner) => Lease?.Expand(owner, container);

    public void ReturnToGrid() => Lease?.ReturnToGrid(container);

    public void ResizeAttachedWindow()
    {
        if (IsVisible)
            Lease?.Resize(container);
    }

    internal Native.Rect ScreenBounds()
    {
        var topLeft = PointToScreen(new System.Windows.Point(0, 0));
        var bottomRight = PointToScreen(new System.Windows.Point(ActualWidth, ActualHeight));
        return new Native.Rect
        {
            Left = (int)Math.Round(topLeft.X),
            Top = (int)Math.Round(topLeft.Y),
            Right = (int)Math.Round(bottomRight.X),
            Bottom = (int)Math.Round(bottomRight.Y)
        };
    }

    void FocusPlayer(bool requirePointer = false)
    {
        if (Lease is not { KeepPassive: false } lease)
            return;

        if (requirePointer)
        {
            if (!Native.GetCursorPos(out var point))
                return;
            var target = Native.WindowFromPoint(point);
            if (target != lease.Window.Handle && !Native.IsChild(lease.Window.Handle, target))
                return;
        }

        Native.FocusWindow(lease.Window.Handle);
    }

    void QueueClickFocus()
    {
        var requestedLease = Lease;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            // A delayed request must not target a replacement window or take
            // focus back after the pointer has moved to another tile.
            if (ReferenceEquals(Lease, requestedLease))
                FocusPlayer(requirePointer: true);
        }));
    }

    protected override bool TabIntoCore(TraversalRequest request)
    {
        if (Lease is not { KeepPassive: false })
            return false;
        FocusPlayer();
        return Lease != null;
    }

    protected override nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0084) // WM_NCHITTEST
        {
            handled = true;
            return 1; // HTCLIENT: the native surface must receive mouse input.
        }

        if (message == 0x0021 && Lease != null) // WM_MOUSEACTIVATE
        {
            if (Lease.KeepPassive)
            {
                handled = true;
                return 3; // MA_NOACTIVATE: retain the click without taking focus.
            }
            // Let Windows activate the host without eating the first click, then
            // move keyboard focus into the external application's input queue.
            QueueClickFocus();
            handled = true;
            return 1; // MA_ACTIVATE
        }

        if (message == 0x0210 && Lease is { KeepPassive: false } && ((long)wParam & 0xffff) is 0x0201 or 0x0204 or 0x0207)
            QueueClickFocus();

        return base.WndProc(hwnd, message, wParam, lParam, ref handled);
    }

    protected override void OnWindowPositionChanged(System.Windows.Rect bounds)
    {
        base.OnWindowPositionChanged(bounds);
        Lease?.Resize(container);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        Release();
        Native.DestroyWindow(hwnd.Handle);
    }
}
