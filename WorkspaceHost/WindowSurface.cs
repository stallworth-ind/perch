using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;

namespace WorkspaceHost;
internal sealed class WindowSurface : HwndHost
{
    nint container;
    nint moveHook;
    readonly Native.WinEventProcedure moveCallback;
    bool moveResizePending;
    string? panelClipSignature;
    readonly DispatcherTimer pictureInPictureResize = new() { Interval = TimeSpan.FromMilliseconds(150) };
    Native.Rect? pictureInPictureViewport;
    public string? PlacementError { get; private set; }
    public event Action<string>? PlacementFailed;
    public Func<Native.Rect[]>? PanelOcclusions { get; set; }

    public WindowSurface()
    {
        moveCallback = OnNativeMove;
        pictureInPictureResize.Tick += (_, _) =>
        {
            pictureInPictureResize.Stop();
            ResizeAttachedWindow();
        };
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
        Lease.PanelOcclusions = () => PanelOcclusions?.Invoke() ?? Array.Empty<Native.Rect>();
        pictureInPictureViewport = window.IsPictureInPicture ? ScreenBounds() : null;
        uint thread = Native.GetWindowThreadProcessId(window.Handle, out uint process);
        // Out-of-context and scoped to the hosted app's thread. No injection into
        // the application, and wrapper-window drags are left alone.
        if (process != 0 && thread != 0)
            moveHook = Native.SetWinEventHook(0x000A, 0x000B, 0, moveCallback, process, thread, 0);
    }

    public void Release()
    {
        pictureInPictureResize.Stop();
        pictureInPictureViewport = null;
        if (moveHook != 0) Native.UnhookWinEvent(moveHook);
        moveHook = 0;
        Lease?.Release();
        Lease = null;
        if (panelClipSignature != null && container != 0) Native.SetWindowRgn(container, 0, true);
        panelClipSignature = null;
        PlacementError = null;
    }

    public void Expand(nint owner)
    {
        Lease?.Expand(owner, container);
        // Native transitions may show the window even when a tab keeps this
        // surface hidden, without triggering another IsVisibleChanged event.
        Lease?.SetDockVisible(IsVisible);
    }

    public void ReturnToGrid()
    {
        Lease?.ReturnToGrid(container);
        Lease?.SetDockVisible(IsVisible);
    }

    public void RefreshAttachedWindow()
    {
        if (!IsVisible || Lease == null) return;
        pictureInPictureResize.Stop();
        pictureInPictureViewport = null;
        Lease.RefreshPlacement(container);
        PlacementError = null;
    }

    public void ResizeAttachedWindow()
    {
        if (!IsVisible) return;
        try
        {
            ClipAnchorToPanels();
            if (Lease is { KeepPassive: true })
            {
                var viewport = ScreenBounds();
                if (pictureInPictureViewport is { } previous &&
                    (previous.Right - previous.Left != viewport.Right - viewport.Left ||
                     previous.Bottom - previous.Top != viewport.Bottom - viewport.Top))
                {
                    pictureInPictureResize.Stop();
                    pictureInPictureResize.Start();
                }
                pictureInPictureViewport = viewport;
                Lease.Resize(container, resizePictureInPicture: !pictureInPictureResize.IsEnabled);
            }
            else Lease?.Resize(container);
            PlacementError = null;
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // A foreign app can reject placement while dragging itself. Resize
            // has clipped it to the wrapper; let the next reconciliation retry.
            // Exceptions must never escape HwndHost's asynchronous layout callback.
            if (PlacementError != error.Message)
            {
                PlacementError = error.Message;
                PlacementFailed?.Invoke(error.Message);
            }
        }
    }

    void ClipAnchorToPanels()
    {
        if (container == 0) return;
        var covers = PanelOcclusions?.Invoke() ?? Array.Empty<Native.Rect>();
        if (Lease?.IsExpanded == true) covers = Array.Empty<Native.Rect>();
        if (covers.Length == 0)
        {
            if (panelClipSignature != null) Native.SetWindowRgn(container, 0, true);
            panelClipSignature = null; return;
        }
        Native.Check(Native.GetWindowRect(container, out var actual));
        string signature = actual + "|" + string.Join("|", covers.Select(r => r.ToString()));
        if (signature == panelClipSignature) return;
        nint region = Native.CreateRectRgn(0, 0, actual.Right - actual.Left, actual.Bottom - actual.Top);
        if (region == 0) throw new InvalidOperationException("Could not clip native panel anchor.");
        try
        {
            foreach (var cover in covers)
            {
                nint cut = Native.CreateRectRgn(cover.Left - actual.Left, cover.Top - actual.Top, cover.Right - actual.Left, cover.Bottom - actual.Top);
                if (cut == 0) throw new InvalidOperationException("Could not clip native panel anchor.");
                try { if (Native.CombineRgn(region, region, cut, 4) == 0) throw new InvalidOperationException("Could not clip native panel anchor."); }
                finally { Native.DeleteObject(cut); }
            }
            if (Native.SetWindowRgn(container, region, true) == 0) throw new InvalidOperationException("Could not clip native panel anchor.");
            region = 0; panelClipSignature = signature;
        }
        finally { if (region != 0) Native.DeleteObject(region); }
    }

    void OnNativeMove(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time)
    {
        var lease = Lease;
        if (hook != moveHook || lease == null || window != lease.Window.Handle ||
            (!lease.IsNativeDock && !lease.IsExpanded)) return;
        if (eventType == 0x000A)
            _ = Native.SendMessageTimeout(window, 0x001F, 0, 0, 3, 50, out _); // WM_CANCELMODE
        if (moveResizePending || Dispatcher.HasShutdownStarted) return;
        moveResizePending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            moveResizePending = false;
            if (ReferenceEquals(Lease, lease)) ResizeAttachedWindow();
        }));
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
            if (target != lease.Window.Handle && !Native.IsChild(lease.Window.Handle, target) &&
                !(lease.IsNativeDock && target == container))
                return;
        }

        lease.ActivateForInput();
    }

    public void QueueGameActivation()
    {
        var requestedLease = Lease;
        if (requestedLease is not { KeepIndependentActivation: true }) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!ReferenceEquals(Lease, requestedLease) || !IsVisible) return;
            nint foreground = Native.GetForegroundWindow();
            nint host = Native.GetAncestor(container, 2);
            // Assignment and Return are explicit requests. Do not reclaim focus
            // if the user has switched to another app before the callback runs.
            if (foreground == host || foreground == requestedLease.Window.Handle)
                FocusPlayer();
        }));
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
            if (Lease.IsNativeDock || Lease.IsExpanded)
            {
                // Activate the native app after the click without first activating
                // the WPF anchor and its owner. Preserve the click itself.
                QueueClickFocus();
                handled = true;
                return 3; // MA_NOACTIVATE, not MA_NOACTIVATEANDEAT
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
        ResizeAttachedWindow();
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        Release();
        Native.DestroyWindow(hwnd.Handle);
    }
}
