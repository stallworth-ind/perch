using System.Windows;
using System.Windows.Threading;
using System.Runtime.InteropServices;

namespace WorkspaceHost;
public partial class App : Application
{
    // Root the callback for the lifetime of the isolated input-test process.
    Native.WindowProcedure? fixtureProcedure;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, _) =>
        {
            // Last chance to detach native apps before a managed UI failure exits
            // Perch. Do not mark the error handled or continue with damaged state.
            try { (MainWindow as WorkspaceHost.MainWindow)?.RestoreAppsBeforeExit(); }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
        };
        if (e.Args.Contains("--split-pane-self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int result = 0;
            var host = new MainWindow(false) { ShowInTaskbar = false };
            string log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-split-pane-self-test.txt");
            try { host.Show(); host.UpdateLayout(); host.RunSplitPaneSmokeTest(); System.IO.File.WriteAllText(log, "PASS: actual Configure/Apply creates mixed tabbed/plain split panes; row and column divider drag; independent tab selection and five-tab limits; disable/re-enable retains contents; Expand/Return; grid growth/shrink preserves surviving tab contents; profile save/restore and legacy import; invalid pane profiles rejected. Isolated local fixtures only."); }
            catch (Exception error) { result = 1; System.IO.File.WriteAllText(log, error.ToString()); }
            finally { host.Close(); }
            Shutdown(result); return;
        }
        if (e.Args.Contains("--entertainment-self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int result = 0;
            var host = new MainWindow(false) { ShowInTaskbar = false };
            string log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-entertainment-self-test.txt");
            try { host.Show(); host.UpdateLayout(); host.RunEntertainmentSmokeTest(); System.IO.File.WriteAllText(log, "PASS: entertainment tabs, retained views, native PiP visibility and lease retention, desktop restoration, Expand/Return, profile round trip, restore, and release."); }
            catch (Exception error) { result = 1; System.IO.File.WriteAllText(log, error.ToString()); }
            finally { host.Close(); }
            Shutdown(result); return;
        }
        if (e.Args.Contains("--movie-self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown; RunMovieSelfTest(); return;
        }
        if (e.Args.Contains("--native-auth-self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int result = 0;
            string log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-native-auth-self-test.txt");
            try { NativeAuthenticatorSelfTest.Run(); System.IO.File.WriteAllText(log, "PASS: native authenticator compact rendering at 240/298/520px, RFC-fixture QR decoding, profile markers without secrets, legacy compatibility, overlap validation, Expand/Return, lock, and release preserving vault. Synthetic temporary vaults only."); }
            catch (Exception error) { result = 1; System.IO.File.WriteAllText(log, error.ToString()); }
            Shutdown(result); return;
        }
        if (e.Args.Contains("--panel-self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int result = 0;
            var host = new MainWindow(false) { ShowInTaskbar = false };
            try
            {
                host.Show(); host.UpdateLayout(); host.RunPanelOverlapSmokeTest();
                System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-panel-self-test.txt"), "PASS: new panels cover native game, child, PiP, and nested Roost terminal fixtures; native anchors are clipped; panel selector restores covered panels; closing panels restores clipping; release restores desktop regions.");
            }
            catch (Exception error) { result = 1; System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-panel-self-test.txt"), error.ToString()); }
            finally { host.Close(); }
            Shutdown(result); return;
        }
        if (e.Args.Contains("--chat-self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RunChatSelfTest();
            return;
        }
        if (e.Args.Contains("--browser-self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RunBrowserSelfTest();
            return;
        }
        if (e.Args.Contains("--music-layout-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                foreach (var size in new[] { (298, 280), (520, 440) })
                {
                    using var view = new MusicTileView(new MusicTile());
                    view.VerifyDirectorySearch();
                    var window = new Window { Content = view, Width = size.Item1, Height = size.Item2,
                        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(20, 30, 44)),
                        WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                        Left = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
                    window.Show(); window.UpdateLayout();
                    var sampleArt = new System.Windows.Media.DrawingImage(new System.Windows.Media.GeometryDrawing(
                        System.Windows.Media.Brushes.Coral, null, new System.Windows.Media.RectangleGeometry(new Rect(0, 0, 1000, 1000))));
                    view.SetArtwork(sampleArt);
                    foreach (var dimensions in new[] { (298, 280), (870, 290), (520, 440), size })
                    {
                        window.Width = dimensions.Item1; window.Height = dimensions.Item2;
                        window.UpdateLayout(); view.VerifyArtworkLayout();
                    }
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(size.Item1, size.Item2, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(window);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using (var file = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"perch-music-{size.Item1}.png"))) encoder.Save(file);
                    window.Close();
                }
                var profile = Profile.Classic();
                profile.Panels[0].Music[0] = new MusicTile { Folder = @"C:\Music", Volume = 0.7 };
                profile.Validate();
                var json = System.Text.Json.JsonSerializer.Serialize(profile);
                var restored = System.Text.Json.JsonSerializer.Deserialize<Profile>(json)!;
                restored.Validate();
                if (restored.Panels[0].Music[0].Volume != 0.7 || restored.Panels[0].Music[0].Folder != @"C:\Music")
                    throw new Exception("Music profile did not round-trip.");
                Shutdown(0);
            }
            catch (Exception error)
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-music-test.txt"), error.ToString());
                Shutdown(1);
            }
            return;
        }
        if (e.Args.Contains("--timer-layout-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                foreach (var size in new[] { (300, 220), (520, 340) })
                foreach (string state in new[] { "ready", "running", "paused", "done" })
                {
                    var settings = new TeamTimer { Name = "Desert Chickens", DurationSeconds = 1800, RemainingSeconds = 1800 };
                    if (state == "running") { settings.RemainingSeconds = 1243; settings.Start(DateTimeOffset.UtcNow); }
                    if (state == "paused") settings.RemainingSeconds = 1243;
                    if (state == "done") settings.RemainingSeconds = 0;
                    using var view = new TeamTimerView(settings);
                    var preview = new Window { Content = view, Width = size.Item1, Height = size.Item2,
                        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(20, 30, 44)),
                        WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                        Left = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
                    try
                    {
                        preview.Show(); preview.UpdateLayout();
                        view.VerifyViewport();
                        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(size.Item1, size.Item2, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                        bitmap.Render(preview);
                        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                        using var file = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"perch-timer-{state}-{size.Item1}.png"));
                        encoder.Save(file);
                    }
                    finally { preview.Close(); }
                }
                Shutdown(0);
            }
            catch (Exception error)
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-timer-layout-test.txt"), error.ToString());
                Shutdown(1);
            }
            return;
        }
        if (e.Args.Contains("--menu-preview"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var preview = new MainWindow(false) { ShowInTaskbar = false, Opacity = 0 };
            try
            {
                preview.Show();
                preview.UpdateLayout();
                preview.CaptureMenuPreview();
            }
            finally
            {
                preview.Close();
            }
            Shutdown();
            return;
        }
        if (e.Args.Contains("--dashboard-layout-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                foreach (var size in new[] { (520, 260), (1380, 840) })
                foreach (var page in new[] { (0, false, "processes"), (1, false, "connections"), (1, true, "history"), (3, false, "terminal") })
                {
                    using var dashboard = new RoostDashboardView();
                    dashboard.PrepareLayoutPreview(page.Item1, page.Item2);
                    var window = new Window { Content = dashboard, Width = size.Item1, Height = size.Item2, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Left = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
                    window.Show(); window.UpdateLayout();
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    dashboard.VerifyLayoutViewport(page.Item1);
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(size.Item1, size.Item2, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(dashboard);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using (var file = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"roost-{page.Item3}-{size.Item1}.png"))) encoder.Save(file);
                    window.Close();
                }
                Shutdown(0);
            }
            catch (Exception error) { System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "roost-layout-test.txt"), error.ToString()); Shutdown(1); }
            return;
        }
        if (e.Args.Contains("--network-self-test"))
        {
            try
            {
                NetworkProbe.VerifyLoopback();
                var view = new NetworkDiagnosticsView();
                view.VerifyTimeline();
                var window = new Window { Content = view, Width = 800, Height = 400, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000 };
                window.Show(); window.UpdateLayout();
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(800, 400, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(view);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                using (var file = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "roost-network-preview.png"))) encoder.Save(file);
                window.Close(); Shutdown(0);
            }
            catch (Exception error) { System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "roost-network-test.txt"), error.ToString()); Shutdown(1); }
            return;
        }
        if (e.Args.Contains("--health-self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RunHealthVerification();
            return;
        }
        if (e.Args.Contains("--self-test"))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var result = SelfTest.Run();
            Shutdown(result);
            return;
        }

        if (e.Args.Length == 2 && e.Args[0] == "--fixture")
        {
            var h = Native.CreateWindowEx(0, "button", "Workspace test fixture", 0x00CF0000, 50, 60, 320, 240, 0, 0, 0, 0);
            var previousProcedure = Native.GetStyle(h, -4);
            int mouseDownCount = 0;
            int mouseMoveCount = 0;
            int placementCount = 0;
            bool redirectPlacement = false;
            bool rejectPlacement = false;
            bool adjustingPlacement = false;
            int cancelMoveCount = 0;
            Native.Rect rejectedBounds = default;
            fixtureProcedure = (window, message, wParam, lParam) =>
            {
                if (message == 0x8003)
                {
                    redirectPlacement = wParam != 0;
                    return 1;
                }
                if (message == 0x0046 && redirectPlacement && Native.GetStyle(window, -8) != 0)
                {
                    // Model a foreign app rewriting the placement notification,
                    // including the notifications generated by SetWindowRgn.
                    var position = Marshal.PtrToStructure<Native.WindowPosition>(lParam);
                    position.X -= 187;
                    position.Y -= 169;
                    position.Flags &= ~0x0002u;
                    Marshal.StructureToPtr(position, lParam, false);
                }
                if (message == 0x8004)
                    return placementCount;
                if (message == 0x8005)
                {
                    rejectPlacement = wParam != 0;
                    Native.GetWindowRect(window, out rejectedBounds);
                    rejectedBounds.Left += 80;
                    rejectedBounds.Top += 45;
                    return 1;
                }
                if (message == 0x8006) return cancelMoveCount;
                if (message == 0x001F) cancelMoveCount++;
                if (message == 0x8007)
                {
                    Native.NotifyWinEvent((uint)wParam, window, 0, 0);
                    return 1;
                }
                if (message == 0x0047)
                {
                    placementCount++;
                    if (rejectPlacement && !adjustingPlacement && Native.GetStyle(window, -8) != 0)
                    {
                        // Model a native move loop that reapplies its drag position
                        // after the host's SetWindowPos, even with NOSENDCHANGING.
                        adjustingPlacement = true;
                        try { Native.SetWindowPos(window, 0, rejectedBounds.Left, rejectedBounds.Top, 0, 0, 0x0415); }
                        finally { adjustingPlacement = false; }
                    }
                }
                if (message == 0x0201)
                    mouseDownCount++;
                if (message == 0x0200)
                    mouseMoveCount++;
                if (message == 0x8001)
                    return mouseDownCount;
                if (message == 0x8002)
                    return mouseMoveCount;
                return Native.CallWindowProc(previousProcedure, window, message, wParam, lParam);
            };
            Native.WindowValue(h, -4, Marshal.GetFunctionPointerForDelegate(fixtureProcedure));
            System.IO.File.WriteAllText(e.Args[1], h.ToString());
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(30)
            };
            timer.Tick += (_, _) =>
            {
                Native.DestroyWindow(h);
                Shutdown();
            };
            timer.Start();
            return;
        }

        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    private async void RunHealthVerification()
    {
        var health = new HealthWindow(false) { ShowInTaskbar = false, Opacity = 0 };
        int result = 0;
        try
        {
            health.Show();
            await health.VerifyLiveAsync();
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stallworth-roost-health-self-test.txt"),
                "PASS: live read-only Roost snapshots rendered through the WPF health view and background polling; no instance control operations.");
        }
        catch (Exception error)
        {
            result = 1;
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stallworth-roost-health-self-test.txt"), error.ToString());
        }
        finally
        {
            health.Close();
        }
        Shutdown(result);
    }
    async void RunMovieSelfTest()
    {
        int result = 0;
        string fixture = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-movie-" + Guid.NewGuid().ToString("N") + ".avi");
        string log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-movie-self-test.txt");
        var host = new MainWindow(false) { ShowInTaskbar = false, Opacity = 0 };
        try
        {
            MovieSelfTest.VerifyProfiles(); MovieSelfTest.WriteFixture(fixture);
            host.Show(); host.UpdateLayout(); await host.RunMovieSmokeTestAsync(fixture);
            System.IO.File.WriteAllText(log, "PASS: silent generated AVI opens, plays, pauses, seeks and stops; saved position and paused restore; Expand/Return retains playback; compact rendering; profile validation/legacy compatibility; release disposes playback. Synthetic local media only.");
        }
        catch (Exception error) { result = 1; System.IO.File.WriteAllText(log, error.ToString()); }
        finally { host.Close(); if (System.IO.File.Exists(fixture)) System.IO.File.Delete(fixture); }
        Shutdown(result);
    }

    async void RunChatSelfTest()
    {
        int result = 0;
        string log = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-chat-self-test.txt");
        try { await ChatSelfTest.RunAsync(); System.IO.File.WriteAllText(log, "PASS: provider requests and SSE, interrupted streams, cancellation, HTTP errors, credential isolation, profile validation, compact layouts, tile expand/return/restore/rebuild/release. No external API calls."); }
        catch (Exception error) { result = 1; System.IO.File.WriteAllText(log, error.ToString()); }
        Shutdown(result);
    }
    async void RunBrowserSelfTest()
    {
        var window = new MainWindow(false) { ShowInTaskbar = false };
        int result = 0;
        try
        {
            MainWindow = window;
            window.Show(); window.UpdateLayout();
            await window.RunBrowserSmokeTestAsync();
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-browser-self-test.txt"),
                "PASS: WebView2 local-page scrolling; zoom changes viewport; compact rendering; first expansion updates native host and bounds; address-bar Enter navigation, popout move/resize, caption close, maximized close and Return button preserve session; back/forward history; popup links stay in tile; URL/zoom profile round trip; grid growth preserves browser and shrink disposes only removed view; disposal and removal. Local fixtures only; Firefox and other live apps untouched.");
        }
        catch (Exception error)
        {
            result = 1;
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perch-browser-self-test.txt"), error.ToString());
        }
        finally { window.Close(); }
        Shutdown(result);
    }


}
