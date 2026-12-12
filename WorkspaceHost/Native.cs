using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WorkspaceHost;
public record WindowInfo(nint Handle, string Title, string ProcessName, string? ExecutablePath = null)
{
    public bool IsBorderlands2 => ProcessName.Equals("Borderlands2", StringComparison.OrdinalIgnoreCase);

    public bool IsPictureInPicture =>
        new[] { "firefox", "chrome", "msedge", "brave", "opera", "vivaldi" }
            .Contains(ProcessName, StringComparer.OrdinalIgnoreCase) &&
        (Title.Contains("Picture-in-Picture", StringComparison.OrdinalIgnoreCase) ||
         Title.Contains("Picture in Picture", StringComparison.OrdinalIgnoreCase));

    public bool IsAuthenticator => ProcessName.Equals("open_authenticator", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => $"{Title}\n{ProcessName}";
}

internal static class Native
{
    public const long Child = 0x40000000, Popup = 0x80000000, Caption = 0x00C00000, ThickFrame = 0x00040000;
    public const long ExTopmost = 0x00000008, ExNoActivate = 0x08000000;
    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Placement
    {
        public int Length, Flags, ShowCommand;
        public Point Minimum, Maximum;
        public Rect Normal;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowPlacement(nint h, ref Placement placement);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPlacement(nint h, ref Placement placement);
    public delegate bool EnumProc(nint h, nint p);

    public delegate nint WindowProcedure(nint window, uint message, nint wParam, nint lParam);
    public delegate void WinEventProcedure(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint module, WinEventProcedure callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")]
    public static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")]
    public static extern void NotifyWinEvent(uint eventType, nint window, int objectId, int childId);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    public static extern nint CallWindowProc(nint procedure, nint window, uint message, nint wParam, nint lParam);
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;

        public override readonly string ToString() => $"({Left}, {Top}) {Right - Left} x {Bottom - Top}";
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowPosition
    {
        public nint Window, InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumProc callback, nint p);

    [DllImport("user32.dll")]
    public static extern bool EnumChildWindows(nint parent, EnumProc callback, nint p);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(nint h, StringBuilder text, int maximum);
    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")]
    public static extern bool IsWindow(nint h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(nint h, StringBuilder text, int max);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(nint h, out uint pid);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SetParent(nint h, nint parent);
    [DllImport("user32.dll")]
    public static extern nint GetParent(nint h);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern nint GetStyle(nint h, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    public static extern nint SetStyle(nint h, int index, nint value);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(nint h, out Rect r);
    [DllImport("user32.dll")]
    public static extern bool GetClientRect(nint h, out Rect r);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(nint h, int command);
    [DllImport("user32.dll")]
    public static extern bool IsZoomed(nint h);

    [DllImport("user32.dll")]
    public static extern nint GetWindow(nint h, uint command);

    [DllImport("user32.dll")]
    public static extern nint GetAncestor(nint h, uint flags);

    [DllImport("gdi32.dll")]
    public static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(nint handle);

    [DllImport("gdi32.dll")]
    public static extern int CombineRgn(nint destination, nint first, nint second, int mode);

    [DllImport("gdi32.dll")]
    public static extern bool EqualRgn(nint first, nint second);

    [DllImport("user32.dll")]
    public static extern int GetWindowRgn(nint h, nint region);

    [DllImport("gdi32.dll")]
    public static extern int GetRgnBox(nint region, out Rect bounds);
    [DllImport("gdi32.dll")]
    public static extern bool PtInRegion(nint region, int x, int y);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(nint h);

    [DllImport("user32.dll")]
    public static extern int SetWindowRgn(nint h, nint region, bool redraw);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern nint CreateWindowEx(int ex, string cls, string title, long style, int x, int y, int w, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")]
    public static extern bool DestroyWindow(nint h);

    [DllImport("user32.dll")]
    public static extern nint SetFocus(nint h);

    [DllImport("user32.dll")]
    public static extern nint GetFocus();

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(nint h);

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool IsChild(nint parent, nint child);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    public static extern nint WindowFromPoint(Point point);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool AttachThreadInput(uint first, uint second, bool attach);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SendMessageTimeout(nint h, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    [StructLayout(LayoutKind.Sequential)]
    public struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public Rect CaretBounds;
    }

    [DllImport("user32.dll")]
    public static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    public static GuiThreadInfo InputState(nint window)
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        uint thread = GetWindowThreadProcessId(window, out _);
        if (thread != 0) GetGUIThreadInfo(thread, ref info);
        return info;
    }

    public static void FocusWindow(nint window, bool nativeTopLevel = false)
    {
        if (!IsWindow(window))
            return;

        if (nativeTopLevel)
        {
            // Games acquire their own keyboard devices on native activation.
            // SetFocus via a temporarily shared input queue is only appropriate
            // for embedded controls; leave a native game's queue independent.
            SetForegroundWindow(window);
            return;
        }

        var currentThread = GetCurrentThreadId();
        var targetThread = GetWindowThreadProcessId(window, out _);
        bool attached = currentThread != targetThread && AttachThreadInput(currentThread, targetThread, true);

        try
        {
            // Keep focus on the actual native control under the mouse when possible.
            var target = window;
            if (GetCursorPos(out var point))
            {
                var underMouse = WindowFromPoint(point);
                if (underMouse == window || IsChild(window, underMouse))
                    target = underMouse;
            }

            SetFocus(target);
        }
        finally
        {
            if (attached)
                AttachThreadInput(currentThread, targetThread, false);
        }
    }
    public static void Check(bool ok)
    {
        if (!ok)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    public static void Parent(nint h, nint parent)
    {
        Marshal.SetLastPInvokeError(0);
        var previous = SetParent(h, parent);
        if (previous == 0 && Marshal.GetLastPInvokeError() != 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    public static void Style(nint h, long value)
    {
        WindowValue(h, -16, (nint)value);
    }

    public static void WindowValue(nint h, int index, nint value)
    {
        Marshal.SetLastPInvokeError(0);
        var old = SetStyle(h, index, value);
        if (old == 0 && Marshal.GetLastPInvokeError() != 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"Window setting failed: handle={h}, index={index}, value={value}.");
    }

    public static List<WindowInfo> Windows()
    {
        var result = new List<WindowInfo>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h))
                return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == Environment.ProcessId)
                return true;
            var title = new StringBuilder(1024);
            GetWindowText(h, title, title.Capacity);
            if (title.Length == 0)
                return true;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                string? executable = null;
                try
                {
                    executable = p.MainModule?.FileName;
                }
                catch (Win32Exception)
                {
                    // Elevated/protected apps may deny access to their image path.
                }
                catch (InvalidOperationException)
                {
                    // The process may exit between enumeration and inspection.
                }
                result.Add(new(h, title.ToString(), p.ProcessName, executable));
            }
            catch (ArgumentException)
            {
            }
            catch (Win32Exception)
            {
            }

            return true;
        }, 0);
        return result.OrderByDescending(w => w.ProcessName.Equals("HD-Player", StringComparison.OrdinalIgnoreCase)).ThenBy(w => w.Title).ToList();
    }
}

internal sealed class WindowLease
{
    public WindowInfo Window
    {
        get;
    }

    readonly nint parent;
    readonly long style;
    readonly long originalExtendedStyle;
    readonly Native.Rect rect;
    Native.Placement placement;
    readonly bool visible;
    readonly nint originalOwner;
    nint originalRegion;
    bool regionApplied;
    bool released;
    bool releasing;
    bool resizing;
    bool? dockVisible;
    readonly Func<Native.Rect>? screenBounds;
    Native.Rect? lastRequestedBounds;
    Native.Rect? lastActualBounds;
    int lastHeaderInset = -1;
    int lastLeftInset = -1;
    public int DockCropTop { get; set; }
    public int DockCropLeft { get; set; }
    double pictureInPictureAspect;
    Native.Rect? pictureInPictureClip;
    public Func<Native.Rect[]>? PanelOcclusions { get; set; }
    string? occlusionSignature;
    nint childContainer;
    int childWidth;
    int childHeight;

    public string PlacementDiagnostics { get; private set; } = "No native placement recorded.";

    public bool KeepPassive => Window.IsPictureInPicture;
    public bool KeepIndependentActivation => Window.IsBorderlands2;

    public bool IsNativeDock
    {
        get;
    }
    public bool IsExpanded
    {
        get; private set;
    }
    public WindowLease(WindowInfo window, nint container, Func<Native.Rect>? screenBounds = null)
    {
        Window = window;
        this.screenBounds = screenBounds;
        // Browser PiP must retain its native top-level activation/hover
        // behavior instead of inheriting focus state from a foreign parent.
        // Borderlands 2 uses screen coordinates for its window placement. A
        // foreign child parent makes those coordinates relative to the tile,
        // so retain its top-level window just as we do for GPU-backed players.
        IsNativeDock = window.ProcessName.Equals("HD-Player", StringComparison.OrdinalIgnoreCase) ||
            window.IsBorderlands2 || window.IsPictureInPicture || window.IsAuthenticator;
        if (!Native.IsWindow(window.Handle))
            throw new InvalidOperationException("This window has closed. Refresh the window list.");
        visible = Native.IsWindowVisible(window.Handle);
        parent = Native.GetParent(window.Handle);
        originalOwner = Native.GetStyle(window.Handle, -8);
        style = (long)Native.GetStyle(window.Handle, -16);
        originalExtendedStyle = (long)Native.GetStyle(window.Handle, -20);
        Native.GetWindowRect(window.Handle, out rect);
        pictureInPictureAspect = Math.Max(1, rect.Right - rect.Left) / (double)Math.Max(1, rect.Bottom - rect.Top);
        placement = new Native.Placement
        {
            Length = Marshal.SizeOf<Native.Placement>()
        };
        Native.Check(Native.GetWindowPlacement(window.Handle, ref placement));
        try
        {
            // Remove PiP's always-on-top behavior before it becomes a child, so
            // it cannot promote the host or take activation during assignment.
            MaintainPassivePolicy();
            Native.ShowWindow(window.Handle, KeepPassive ? 4 : 9);
            originalRegion = Native.CreateRectRgn(0, 0, 0, 0);
            if (originalRegion == 0)
                throw new InvalidOperationException("Could not save the player's window region.");
            if (Native.GetWindowRgn(window.Handle, originalRegion) == 0)
            {
                Native.DeleteObject(originalRegion);
                originalRegion = 0;
            }
            if (IsNativeDock)
            {
                // GPU-backed emulator windows retain their original native hierarchy,
                // styles and DPI context. Ownership groups them with the workspace
                // without turning the player into a foreign child window.
                if ((style & Native.Child) != 0)
                    throw new InvalidOperationException("Release this player from the previous host before assigning it.");

                if (!KeepIndependentActivation)
                    Native.WindowValue(window.Handle, -8, Native.GetAncestor(container, 2));
            }
            else
            {
                Native.Style(window.Handle, (style & ~(Native.Popup | Native.Caption | Native.ThickFrame)) | Native.Child);
                Native.Parent(window.Handle, container);
            }
            Resize(container);
            if (IsNativeDock)
                Native.ShowWindow(window.Handle, 8); // Show above the owner without taking focus.
        }
        catch
        {
            Release();
            throw;
        }
    }

    public void RefreshPlacement(nint container)
    {
        // Explicit recovery after a foreign app changes its video/layout during
        // an ad. Keep the lease and expansion state, but force a fresh fit/crop.
        // Retain lastActualBounds so PiP can detect a newly negotiated aspect.
        lastRequestedBounds = null;
        lastHeaderInset = -1;
        pictureInPictureClip = null;
        childContainer = 0;
        Resize(container);
    }

    public void Resize(nint container, bool resizePictureInPicture = true)
    {
        // Native placement sends synchronous notifications that can reenter WPF
        // layout. Finish the current placement before accepting another pass.
        if (resizing || released || releasing || !Native.IsWindow(Window.Handle)) return;
        resizing = true;
        try
        {
            var occlusions = IsExpanded ? Array.Empty<Native.Rect>() : PanelOcclusions?.Invoke() ?? Array.Empty<Native.Rect>();
            if (!Window.IsAuthenticator && occlusions.Length == 0 && occlusionSignature != null)
            {
                // Rebuild the normal tile crop after a covering panel moves away.
                RestoreOriginalRegion();
                lastRequestedBounds = null; pictureInPictureClip = null;
                childContainer = 0; occlusionSignature = null;
            }
            ResizeCore(container, resizePictureInPicture);
            if (!released && !releasing && (occlusions.Length > 0 || Window.IsAuthenticator)) ApplyPanelOcclusions(container, occlusions);
        }
        finally { resizing = false; }
    }

    void ApplyPanelOcclusions(nint container, Native.Rect[] occlusions)
    {
        if (!Native.GetWindowRect(Window.Handle, out var actual)) return;
        var viewport = screenBounds != null ? screenBounds() : ContainerBounds(container);
        var visible = new Native.Rect { Left = Math.Max(actual.Left, viewport.Left) - actual.Left,
            Top = Math.Max(actual.Top, viewport.Top) - actual.Top,
            Right = Math.Min(actual.Right, viewport.Right) - actual.Left,
            Bottom = Math.Min(actual.Bottom, viewport.Bottom) - actual.Top };
        string signature = $"{actual}|{visible}|" + string.Join("|", occlusions.Select(r => r.ToString()));
        if (!Window.IsAuthenticator && signature == occlusionSignature) return;
        nint region = Native.CreateRectRgn(visible.Left, visible.Top, Math.Max(visible.Left, visible.Right), Math.Max(visible.Top, visible.Bottom));
        if (region == 0) throw new InvalidOperationException("Could not create panel clipping region.");
        try
        {
            foreach (var cover in occlusions)
            {
                nint cut = Native.CreateRectRgn(cover.Left - actual.Left, cover.Top - actual.Top, cover.Right - actual.Left, cover.Bottom - actual.Top);
                if (cut == 0) throw new InvalidOperationException("Could not create overlapping panel region.");
                try { if (Native.CombineRgn(region, region, cut, 4) == 0) throw new InvalidOperationException("Could not clip overlapping panels."); }
                finally { Native.DeleteObject(cut); }
            }
            if (Window.IsAuthenticator)
            {
                // Flutter/window-manager may rebuild its region after layout. Check
                // the actual region even when the requested geometry is unchanged.
                nint existing = Native.CreateRectRgn(0, 0, 0, 0);
                if (existing == 0) throw new InvalidOperationException("Could not inspect authenticator clipping.");
                try
                {
                    if (Native.GetWindowRgn(Window.Handle, existing) != 0 && Native.EqualRgn(existing, region))
                    { occlusionSignature = signature; return; }
                }
                finally { Native.DeleteObject(existing); }
            }
            if (Native.SetWindowRgn(Window.Handle, region, true) == 0) throw new InvalidOperationException("Could not apply panel clipping.");
            region = 0; regionApplied = true; occlusionSignature = signature;
        }
        finally { if (region != 0) Native.DeleteObject(region); }
    }

    void ResizeCore(nint container, bool resizePictureInPicture)
    {
        if (released || releasing || !Native.IsWindow(Window.Handle))
            return;
        MaintainPassivePolicy();
        MaintainGameZOrder(container);
        if (IsExpanded || IsNativeDock)
        {
            // HwndHost moves its anchor asynchronously. Its current HWND rectangle
            // can still describe the previous layout, so use the visual's current
            // physical screen bounds when hosting through WPF.
            var screen = screenBounds != null ? screenBounds() : ContainerBounds(container);
            if (KeepPassive)
            {
                ResizePictureInPicture(screen, resizePictureInPicture);
                return;
            }
            int headerInset = Window.ProcessName.Equals("HD-Player", StringComparison.OrdinalIgnoreCase) && !IsExpanded ? (int)Math.Round(32 * Math.Max(96u, Native.GetDpiForWindow(Native.GetAncestor(container, 2))) / 96d) : 0;
            double scale = Math.Max(96u, Native.GetDpiForWindow(Native.GetAncestor(container, 2))) / 96d;
            if (Window.IsAuthenticator && !IsExpanded) headerInset = (int)Math.Round(DockCropTop * scale);
            int leftInset = Window.IsAuthenticator && !IsExpanded ? (int)Math.Round(DockCropLeft * scale) : 0;
            if (Window.IsAuthenticator)
            {
                ResizeAuthenticator(screen, headerInset, leftInset);
                return;
            }
            Native.GetWindowRect(Window.Handle, out var current);
            if (lastRequestedBounds is { } requested && lastActualBounds is { } actual &&
                SameBounds(screen, requested) && SameBounds(current, actual) && lastHeaderInset == headerInset && lastLeftInset == leftInset &&
                (!IsNativeDock || (current.Left == screen.Left - leftInset && current.Top == screen.Top - headerInset)))
                return;

            if (IsNativeDock)
            {
                // Some emulators enforce minimum sizes. Clip any overflow so the
                // native window cannot cover adjacent tiles or the Return button.
                // Exclude BlueStacks' draggable title bar. The host provides the
                // tile header, and the player cannot be dragged out by its chrome.
                var clip = Native.CreateRectRgn(leftInset, headerInset, Math.Max(1, screen.Right - screen.Left) + leftInset,
                    Math.Max(1, screen.Bottom - screen.Top) + headerInset);
                if (clip == 0)
                    throw new InvalidOperationException("Could not create the player's clipping region.");
                if (Native.SetWindowRgn(Window.Handle, clip, true) == 0)
                {
                    Native.DeleteObject(clip);
                    throw new InvalidOperationException("Could not clip the player to its tile.");
                }
                // Windows owns clip after a successful SetWindowRgn call.
                regionApplied = true;
                occlusionSignature = null;
            }

            // SetWindowRgn itself sends placement notifications. Apply the final
            // move AFTER clipping, and suppress WM_WINDOWPOSCHANGING so a foreign
            // window cannot rewrite these exact docking coordinates.
            uint flags = IsNativeDock ? (lastRequestedBounds == null ? 0x0410u : 0x0414u) : (lastRequestedBounds == null ? 0x0034u : 0x0014u);
            Native.Check(Native.SetWindowPos(Window.Handle, 0, screen.Left - leftInset, screen.Top - headerInset,
                Math.Max(1, screen.Right - screen.Left) + leftInset, Math.Max(1, screen.Bottom - screen.Top) + headerInset, flags));

            if (IsNativeDock)
            {
                Native.GetWindowRect(Window.Handle, out var applied);
                PlacementDiagnostics = $"Tile: {screen}; inset: {headerInset}; actual window: {applied}; flags: 0x{flags:X}.";
                if (applied.Left != screen.Left - leftInset || applied.Top != screen.Top - headerInset)
                {
                    lastRequestedBounds = null;
                    lastActualBounds = null;
                    // Never leave an incorrectly placed native window covering
                    // the toolbar or another tile while reporting success.
                    var safeClip = Native.CreateRectRgn(screen.Left - applied.Left, screen.Top - applied.Top,
                        screen.Right - applied.Left, screen.Bottom - applied.Top);
                    if (safeClip != 0 && Native.SetWindowRgn(Window.Handle, safeClip, true) == 0)
                        Native.DeleteObject(safeClip);
                    throw new InvalidOperationException("Player placement was rejected. " + PlacementDiagnostics);
                }
            }
            // Expanded browser PiP also needs an idle fast path. Repeated
            // FRAMECHANGED requests can restart its video layout negotiation.
            Native.GetWindowRect(Window.Handle, out var settled);
            lastRequestedBounds = screen;
            lastActualBounds = settled;
            lastHeaderInset = headerInset;
            lastLeftInset = leftInset;
        }
        else
        {
            Native.GetClientRect(container, out var r);
            int width = Math.Max(1, r.Right);
            int height = Math.Max(1, r.Bottom);
            // PiP negotiates its own aspect ratio. Reissuing FRAMECHANGED every
            // timer tick needlessly recreates/reflows its video surface.
            if (childContainer == container && childWidth == width && childHeight == height)
                return;
            uint flags = childContainer == container ? 0x0014u : 0x0034u;
            Native.Check(Native.SetWindowPos(Window.Handle, 0, 0, 0, width, height, flags));
            childContainer = container;
            childWidth = width;
            childHeight = height;
        }
    }

    void ResizeAuthenticator(Native.Rect viewport, int topInset, int leftInset)
    {
        Native.Check(Native.GetWindowRect(Window.Handle, out var actual));
        int left = viewport.Left - leftInset, top = viewport.Top - topInset;
        int width = Math.Max(1, viewport.Right - viewport.Left) + leftInset;
        int height = Math.Max(1, viewport.Bottom - viewport.Top) + topInset;
        bool newRequest = lastRequestedBounds is not { } previous || !SameBounds(viewport, previous) ||
            lastHeaderInset != topInset || lastLeftInset != leftInset;
        bool resize = newRequest && (actual.Right - actual.Left != width || actual.Bottom - actual.Top != height);
        bool move = actual.Left != left || actual.Top != top;
        if (move || resize)
        {
            // No FRAMECHANGED: Flutter's custom titlebar can recreate its region
            // and geometry in response. Size once per viewport/crop change; accept
            // a later minimum-size adjustment and clip overflow after placement.
            uint flags = 0x0614u | (resize ? 0u : 0x0001u) | (move ? 0u : 0x0002u);
            Native.Check(Native.SetWindowPos(Window.Handle, 0, left, top, width, height, flags));
        }
        Native.Check(Native.GetWindowRect(Window.Handle, out actual));
        lastRequestedBounds = viewport; lastActualBounds = actual;
        lastHeaderInset = topInset; lastLeftInset = leftInset;
        PlacementDiagnostics = $"Authenticator tile: {viewport}; crop: left={leftInset}, top={topInset}; actual window: {actual}.";
    }

    void ResizePictureInPicture(Native.Rect viewport, bool allowSizeChange)
    {
        Native.Check(Native.GetWindowRect(Window.Handle, out var current));
        int width = Math.Max(1, current.Right - current.Left), height = Math.Max(1, current.Bottom - current.Top);
        // Browsers can finish their aspect/minimum-size negotiation asynchronously,
        // or change video shape. Accept that result instead of resubmitting the
        // previous size every reconciliation tick.
        if (lastActualBounds is { } last &&
            (last.Right - last.Left != width || last.Bottom - last.Top != height))
            pictureInPictureAspect = width / (double)height;
        bool newViewport = lastRequestedBounds is not { } requested || !SameBounds(viewport, requested);
        bool requestSize = allowSizeChange && newViewport;
        var fit = PictureInPictureLayout.Fit(viewport, pictureInPictureAspect);
        if (requestSize)
        {
            width = fit.Right - fit.Left;
            height = fit.Bottom - fit.Top;
        }
        int left = viewport.Left + ((viewport.Right - viewport.Left) - width) / 2;
        int top = viewport.Top + ((viewport.Bottom - viewport.Top) - height) / 2;
        bool move = current.Left != left || current.Top != top;
        bool size = requestSize && (current.Right - current.Left != width || current.Bottom - current.Top != height);
        if (move || size)
        {
            // Let the browser negotiate its size; don't suppress WINDOWPOSCHANGING
            // or force FRAMECHANGED. Moving alone must not restart video layout.
            uint flags = 0x0214u | (size ? 0u : 0x0001u) | (move ? 0u : 0x0002u);
            Native.Check(Native.SetWindowPos(Window.Handle, 0, left, top, width, height, flags));
            Native.Check(Native.GetWindowRect(Window.Handle, out current));
        }
        // Apply a crop only when the visible intersection changes. A browser's
        // minimum window size may exceed a tiny tile even after aspect fitting.
        width = Math.Max(1, current.Right - current.Left); height = Math.Max(1, current.Bottom - current.Top);
        var crop = new Native.Rect
        {
            Left = Math.Clamp(viewport.Left - current.Left, 0, width),
            Top = Math.Clamp(viewport.Top - current.Top, 0, height),
            Right = Math.Clamp(viewport.Right - current.Left, 0, width),
            Bottom = Math.Clamp(viewport.Bottom - current.Top, 0, height)
        };
        if (pictureInPictureClip is not { } previousClip || !SameBounds(crop, previousClip))
        {
            nint clip = Native.CreateRectRgn(crop.Left, crop.Top, crop.Right, crop.Bottom);
            if (clip == 0) throw new InvalidOperationException("Could not create the PiP clipping region.");
            if (Native.SetWindowRgn(Window.Handle, clip, true) == 0)
            {
                Native.DeleteObject(clip);
                throw new InvalidOperationException("Could not clip PiP to its panel.");
            }
            regionApplied = true;
            occlusionSignature = null;
            pictureInPictureClip = crop;
        }
        if (allowSizeChange) lastRequestedBounds = viewport;
        Native.GetWindowRect(Window.Handle, out var settled);
        lastActualBounds = settled;
        PlacementDiagnostics = $"PiP viewport: {viewport}; aspect: {pictureInPictureAspect:F4}; actual window: {settled}; resize deferred: {!allowSizeChange}.";
    }

    void MaintainGameZOrder(nint container)
    {
        if (!KeepIndependentActivation) return;
        nint host = Native.GetAncestor(container, 2);
        // An independent game has no Perch owner to keep it above the workspace.
        // Raise it without activation only when its wrapper is foreground and
        // actually obscures it. Never raise over an unrelated foreground app.
        if (Native.GetForegroundWindow() != host) return;
        for (nint above = Native.GetWindow(host, 3); above != 0; above = Native.GetWindow(above, 3))
            if (above == Window.Handle) return; // GW_HWNDPREV
        Native.Check(Native.SetWindowPos(Window.Handle, 0, 0, 0, 0, 0, 0x0213));
    }

    public void ActivateForInput()
    {
        if (released || releasing || KeepPassive || !Native.IsWindow(Window.Handle)) return;
        Native.FocusWindow(Window.Handle, nativeTopLevel: IsNativeDock || IsExpanded);
    }

    static Native.Rect ContainerBounds(nint container)
    {
        if (!Native.GetWindowRect(container, out var bounds))
            throw new InvalidOperationException("Could not determine the tile's screen bounds.");
        return bounds;
    }

    static bool SameBounds(Native.Rect first, Native.Rect second) =>
        first.Left == second.Left && first.Top == second.Top && first.Right == second.Right && first.Bottom == second.Bottom;

    public void Expand(nint owner, nint container)
    {
        if (released || releasing || IsExpanded || !Native.IsWindow(Window.Handle))
            return;

        if (IsNativeDock)
        {
            if (!KeepIndependentActivation) Native.WindowValue(Window.Handle, -8, owner);
            lastRequestedBounds = null;
            IsExpanded = true;
            Resize(container);
            ActivateForInput();
            Resize(container);
            return;
        }

        // Keep the emulator a top-level window while interacting with it. Its native
        // input system can then use normal activation and foreground-window checks.
        Native.Parent(Window.Handle, 0);
        lastRequestedBounds = null;
        lastActualBounds = null;
        IsExpanded = true;
        try
        {
            Native.Style(Window.Handle, style & ~(Native.Child | Native.Caption | Native.ThickFrame));
            Native.WindowValue(Window.Handle, -8, owner);
            Resize(container);
            Native.ShowWindow(Window.Handle, KeepPassive ? 8 : 5);
            if (!KeepPassive)
            {
                Native.SetForegroundWindow(Window.Handle);
                Native.FocusWindow(Window.Handle);
            }
        }
        catch
        {
            ReturnToGrid(container);
            throw;
        }
    }

    public void ReturnToGrid(nint container)
    {
        if (released || releasing || !IsExpanded || !Native.IsWindow(Window.Handle))
            return;

        if (IsNativeDock)
        {
            if (!KeepIndependentActivation) Native.WindowValue(Window.Handle, -8, Native.GetAncestor(container, 2));
            lastRequestedBounds = null;
            IsExpanded = false;
            Resize(container);
            Native.ShowWindow(Window.Handle, 8);
            Resize(container);
            return;
        }

        Native.WindowValue(Window.Handle, -8, originalOwner);
        Native.Style(Window.Handle, (style & ~(Native.Popup | Native.Caption | Native.ThickFrame)) | Native.Child);
        Native.Parent(Window.Handle, container);
        IsExpanded = false;
        lastRequestedBounds = null;
        lastActualBounds = null;
        childContainer = 0;
        Resize(container);
        Native.ShowWindow(Window.Handle, KeepPassive ? 8 : 5);
    }

    public void Release()
    {
        if (released || releasing)
            return;
        releasing = true;
        try
        {
            if (!Native.IsWindow(Window.Handle))
            {
                if (originalRegion != 0)
                    Native.DeleteObject(originalRegion);
                originalRegion = 0;
                released = true;
                return;
            }
            bool originallyChild = (style & Native.Child) != 0;
            if (!IsNativeDock)
            {
                Native.Parent(Window.Handle, originallyChild ? parent : 0);
            }
            if (!originallyChild && Native.GetStyle(Window.Handle, -8) != originalOwner)
                Native.WindowValue(Window.Handle, -8, originalOwner);
            // Remove the tile crop before restoring desktop geometry. Native apps
            // can rebuild custom title bars in response to placement notifications.
            if (regionApplied)
                RestoreOriginalRegion();
            // Native apps can change their own frame styles while expanded too.
            // Restore the snapshot for both hosting modes, not just child windows.
            Native.Style(Window.Handle, style);
            Native.WindowValue(Window.Handle, -20, (nint)originalExtendedStyle);
            Native.Check(Native.SetWindowPos(Window.Handle, 0, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, 0x0034));
            Native.Check(Native.SetWindowPlacement(Window.Handle, ref placement));
            if (regionApplied)
            {
                // Frame/size notifications can rebuild an app's region. Finish
                // with the saved desktop region, including no region at all.
                RestoreOriginalRegion();
                regionApplied = false;
            }
            if (!visible)
                Native.ShowWindow(Window.Handle, 0);

            Native.Check(Native.SetWindowPos(Window.Handle,
                (originalExtendedStyle & Native.ExTopmost) != 0 ? -1 : -2,
                0, 0, 0, 0, 0x0213)); // No move/size/activation or owner reordering.

            if (originalRegion != 0)
                Native.DeleteObject(originalRegion);
            originalRegion = 0;
            IsExpanded = false;
            released = true;
        }
        finally { releasing = false; }
    }

    void RestoreOriginalRegion()
    {
        nint restored = 0;
        if (originalRegion != 0)
        {
            restored = Native.CreateRectRgn(0, 0, 0, 0);
            if (restored == 0 || Native.CombineRgn(restored, originalRegion, 0, 5) == 0)
            {
                if (restored != 0) Native.DeleteObject(restored);
                throw new InvalidOperationException("Could not restore the player's original window region.");
            }
        }
        if (Native.SetWindowRgn(Window.Handle, restored, true) == 0)
        {
            if (restored != 0) Native.DeleteObject(restored);
            throw new InvalidOperationException("Could not restore the player's original window region.");
        }
    }

    public void SetDockVisible(bool show)
    {
        if (!IsNativeDock || released || releasing || !Native.IsWindow(Window.Handle)) return;
        if (dockVisible == show && Native.IsWindowVisible(Window.Handle) == show) return;
        Native.ShowWindow(Window.Handle, show ? 8 : 0); // SW_SHOWNA / SW_HIDE
        dockVisible = show;
    }

    public void MaintainPassivePolicy()
    {
        if (!KeepPassive || released || releasing || !Native.IsWindow(Window.Handle))
            return;

        long current = (long)Native.GetStyle(Window.Handle, -20);
        long desired = (current & ~Native.ExTopmost) | Native.ExNoActivate;
        if (current == desired)
            return;

        Native.Check(Native.SetWindowPos(Window.Handle, -2, 0, 0, 0, 0, 0x0213));
        Native.WindowValue(Window.Handle, -20, (nint)desired);
    }
}
