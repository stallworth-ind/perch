using System.Diagnostics;
using System.IO;
using System.Windows;

namespace WorkspaceHost;
internal static class SelfTest
{
    public static int Run()
    {
        var log = Path.Combine(Path.GetTempPath(), "stallworth-workspace-self-test.txt");
        nint parent = 0, child = 0;
        Process? fixture = null;
        MainWindow? ui = null;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var handlePath = path + ".handle";
        try
        {
            VerifyTeamTimer();
            BrowserSelfTest.VerifyModel();
            using (var watch = new RoostWatchController())
            {
                string monitor = Path.Combine(AppContext.BaseDirectory, "roost-monitor.exe");
                watch.Start(monitor, hidden: true, image: "roost-self-test-no-such-process.exe");
                int pid = watch.ProcessId ?? throw new Exception("Roost watch did not start.");
                using var monitored = Process.GetProcessById(pid);
                _ = monitored.Handle;
                watch.Start(monitor, hidden: true, image: "roost-self-test-no-such-process.exe");
                Require(watch.ProcessId == pid, "Watch toggle must not start duplicate monitors");
                watch.StopAsync().GetAwaiter().GetResult();
                Require(!watch.IsRunning && monitored.WaitForExit(3000) && monitored.ExitCode == 0, "Graceful watch toggle stop");
                watch.Start(monitor, hidden: true, image: "roost-self-test-no-such-process.exe");
                using var restarted = Process.GetProcessById(watch.ProcessId!.Value);
                _ = restarted.Handle;
                watch.Dispose();
                Require(restarted.WaitForExit(3000) && restarted.ExitCode == 0, "Watch stops gracefully on host disposal");
            }
            var health = new HealthWindow(false) { Opacity = 0, ShowInTaskbar = false };
            try
            {
                health.Show();
                health.RunSmokeTest();
            }
            finally
            {
                health.Close();
            }
            var p = Profile.Classic();
            p.Panels[0].Assignments[0] = new()
            {
                ProcessName = "fixture",
                Title = "Fixture"
            };
            Profiles.Save(path, p);
            var loaded = Profiles.Load(path);
            Require(loaded.Panels.Count == 2 && loaded.Panels[0].Assignments[0].Title == "Fixture", "Profile round trip");
            Require(loaded.UseRoost && loaded.UseGitBash, "Optional tools enabled by default");
            p.UseRoost = false;
            p.UseGitBash = false;
            p.Panels[1].Assignments[2] = new()
            {
                ProcessName = "mintty",
                Title = "Git Bash",
                DefaultTool = DefaultToolKind.GitBash
            };
            Profiles.Save(path, p);
            var optionalProfile = Profiles.Load(path);
            Require(!optionalProfile.UseRoost && !optionalProfile.UseGitBash &&
                optionalProfile.Panels[1].Assignments[2].DefaultTool == DefaultToolKind.GitBash, "Optional tool settings and tags round trip");
            File.WriteAllText(path, "{\"Name\":\"Legacy profile\"}");
            Require(Profiles.Load(path).UseRoost && Profiles.Load(path).UseGitBash, "Legacy profile defaults");
            var migration = Profile.Classic();
            migration.UseTaskManager = true;
            migration.Panels[1].Assignments[1] = new Assignment { ProcessName = "Taskmgr", Title = "Task Manager", DefaultTool = DefaultToolKind.TaskManager };
            Profiles.Save(path, migration);
            var migrated = Profiles.Load(path);
            Require(migrated.UseRoost && !migrated.Panels[1].Assignments.ContainsKey(1), "Legacy automatic Task Manager slot migrates to Roost");
            migration.Panels[1].Assignments[1].DefaultTool = null;
            Profiles.Save(path, migration);
            Require(Profiles.Load(path).Panels[1].Assignments.ContainsKey(1), "Manual Tools 02 assignment survives profile migration");
            Require(DefaultTools.Slot(DefaultToolKind.Roost) == 1 && DefaultTools.Slot(DefaultToolKind.GitBash) == 2, "Default tool slots");
            Require(DefaultTools.Matches(DefaultToolKind.Roost, new(0, "Roost monitor", "roost-monitor")), "Roost process matching");
            Require(DefaultTools.Matches(DefaultToolKind.GitBash, new(0, "Git Bash", "mintty")), "Git Bash matching");
            Require(!DefaultTools.Matches(DefaultToolKind.GitBash, new(0, "Other terminal", "mintty")), "Unidentified mintty is not mistaken for Git Bash");
            Require(new WindowInfo(0, "Borderlands 2", "borderlands2").IsBorderlands2 &&
                !new WindowInfo(0, "Borderlands 2", "fixture").IsBorderlands2,
                "Borderlands compatibility uses process identity rather than a title match");
            Require(new WindowInfo(0, "Picture-in-Picture", "firefox").IsPictureInPicture, "Firefox PiP detection");
            Require(new WindowInfo(0, "Editor", "code").IsVisualStudioCode &&
                new WindowInfo(0, "Editor", "Code - Insiders").IsVisualStudioCode &&
                !new WindowInfo(0, "Visual Studio Code", "fixture").IsVisualStudioCode,
                "VS Code compatibility uses process identity");
            Require(new WindowInfo(0, "Picture in Picture", "chrome").IsPictureInPicture, "Chromium PiP detection");
            Require(!new WindowInfo(0, "Picture-in-Picture", "fixture").IsPictureInPicture &&
                !new WindowInfo(0, "Normal browser window", "firefox").IsPictureInPicture, "PiP policy is limited to browser PiP windows");
            loaded.Panels[0].Rows = 0;
            try
            {
                loaded.Validate();
                throw new Exception("Invalid layout accepted");
            }
            catch (InvalidDataException)
            {
            }

            parent = Native.CreateWindowEx(0, "static", "Container", 0, 0, 0, 640, 480, 0, 0, 0, 0);
            child = Native.CreateWindowEx(0, "static", "Fixture", 0x00CF0000, 50, 60, 320, 240, 0, 0, 0, 0);
            Require(parent != 0 && child != 0, "Native fixture creation");
            var style = Native.GetStyle(child, -16);
            Native.GetWindowRect(child, out var before);
            var lease = new WindowLease(new(child, "Fixture", "fixture"), parent);
            Require(Native.GetParent(child) == parent, "Attach parent");
            Require(((long)Native.GetStyle(child, -16) & Native.Child) != 0, "Child style");
            lease.Resize(parent);
            lease.Release();
            Require(Native.GetParent(child) == 0, "Release parent");
            Require(Native.GetStyle(child, -16) == style, "Style restoration");
            Native.GetWindowRect(child, out var after);
            Require(before.Left == after.Left && before.Top == after.Top && before.Right == after.Right && before.Bottom == after.Bottom, "Bounds restoration");
            lease.Release();
            Native.DestroyWindow(child);
            child = 0;
            lease.Release();
            fixture = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--fixture", handlePath } })!;
            Require(SpinWait.SpinUntil(() => File.Exists(handlePath) && new FileInfo(handlePath).Length > 0, 10000), "Cross-process fixture start");
            var foreign = (nint)long.Parse(File.ReadAllText(handlePath));
            var foreignStyle = Native.GetStyle(foreign, -16);
            var foreignLease = new WindowLease(new(foreign, "Workspace test fixture", "WorkspaceHost"), parent);
            Require(Native.GetParent(foreign) == parent, "Cross-process attach");
            foreignLease.Release();
            Require(Native.GetParent(foreign) == 0 && Native.GetStyle(foreign, -16) == foreignStyle, "Cross-process release");
            var expandedLease = new WindowLease(new(foreign, "Workspace test fixture", "WorkspaceHost"), parent);
            expandedLease.Expand(parent, parent);
            expandedLease.Release();
            Require(Native.GetParent(foreign) == 0 && Native.GetStyle(foreign, -16) == foreignStyle,
                "Direct expanded release restores original owner and styles");

            var shapedRegion = Native.CreateRectRgn(5, 7, 210, 170);
            Require(shapedRegion != 0, "Original region fixture creation");
            if (Native.SetWindowRgn(foreign, shapedRegion, true) == 0)
            {
                Native.DeleteObject(shapedRegion);
                throw new Exception("Could not configure shaped window fixture.");
            }
            var beforeRegion = Native.CreateRectRgn(0, 0, 0, 0);
            var afterRegion = Native.CreateRectRgn(0, 0, 0, 0);
            try
            {
                Require(beforeRegion != 0 && afterRegion != 0, "Region snapshot creation");
                Require(Native.GetWindowRgn(foreign, beforeRegion) != 0, "Region snapshot");
                var dockLease = new WindowLease(new(foreign, "Workspace test fixture", "HD-Player"), parent);
                try
                {
                    Require(dockLease.IsNativeDock && Native.GetAncestor(foreign, 2) == foreign,
                        "Native compatibility mode preserves root window");
                    dockLease.Expand(parent, parent);
                    dockLease.ReturnToGrid(parent);
                }
                finally
                {
                    dockLease.Release();
                    // A queued layout/reconciliation callback must never reapply
                    // the title-bar crop after returning the player to desktop.
                    dockLease.Resize(parent);
                    dockLease.SetDockVisible(false);
                    dockLease.Release();
                }
                Require(Native.GetWindowRgn(foreign, afterRegion) != 0 && Native.EqualRgn(beforeRegion, afterRegion),
                    "Original custom window region restoration");
            }
            finally
            {
                Native.DeleteObject(beforeRegion);
                Native.DeleteObject(afterRegion);
                Native.SetWindowRgn(foreign, 0, true);
            }
            ui = new MainWindow(false)
            {
                ShowInTaskbar = false,
                Opacity = 0
            };
            ui.Show();
            ui.UpdateLayout();
            ui.Opacity = 1;
            var preview = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ui.ActualWidth, (int)ui.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            preview.Render(ui);
            ui.Opacity = 0;
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(preview));
            using (var stream = File.Create(Path.Combine(Path.GetTempPath(), "stallworth-workspace-preview.png")))
                png.Save(stream);
            ui.RunLayoutEditingSmokeTest();
            ui.RunProfileShortcutSmokeTest();
            ui.RunToolLaunchSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
            ui.RunCalculatorSmokeTest();
            ui.RunDividerSmokeTest(new(foreign, "Divider fixture", "WorkspaceHost"));
            ui.RunTeamTimerSmokeTest();
            ui.RunPictureInPictureSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
            ui.RunPictureInPictureResizeSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
            ui.RunPanelResizeSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
            ui.RunOptionalToolsSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
            ui.RunRoostDockSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
            ui.RunRoostTerminalSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
            Require(Native.SendMessageTimeout(foreign, 0x8003, 1, 0, 2, 1000, out _) != 0,
                "Enable foreign-window placement rewrite fixture");
            try
            {
                ui.RunNativeDockSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
                ui.RunNativeDockSmokeTest(new(foreign, "VS Code fixture", "WorkspaceHost"), "Code");

            }
            finally
            {
                Native.SendMessageTimeout(foreign, 0x8003, 0, 0, 2, 1000, out _);
            }
            bool gameForegroundVerified = ui.RunBorderlandsFocusSmokeTest(new(foreign, "Borderlands 2 fixture", "WorkspaceHost"));
            ui.RunCloseRestorationSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
            ui.RunSmokeTest(new(foreign, "Workspace test fixture", "WorkspaceHost"));
            ui.Close();
            ui = null;
            File.WriteAllText(log, (gameForegroundVerified ? "Foreground activation verified. " : "SKIP: foreground assertions; Windows denied background test process activation. ") + "PASS: opt-in panel tabs, five-tab limit, add/close controls, native retention, Expand/Return, tab profile round trip and grid restoration; opt-in row/column dividers, native lease retention, Expand/Return, equal-cell reset and profile proportions; calculator arithmetic, invalid input, keypad, Expand/Return, profile restoration, overlap validation and release; PiP aspect containment, resize debounce, asynchronous browser-size acceptance, minimum-size clipping and stable idle placement; explicit Roost/Git Bash tool placement without Tools panel; independent defaults; fresh-shell discovery; expand/release; explicit profile round trip and Roost restore; cancellation, timeout and failed-launch cleanup; Borderlands 2 retains independent ownership and native thread keyboard activation across keyboard entry, idle ticks, expand and return; no idle focus stealing; released game activation is inert; emulator placement rewrite resistance and desktop restoration; empty startup and saved empty profiles; adding/closing panels preserves other anchors; final panel can close; free panel positioning and size round trip; legacy weighted layout import; all-process Roost dashboard sampling; assigned/selected/text filters; dynamic release filtering; default Tools 02 tag; expand/return preserves dashboard; pause retains sample; resume reuses dashboard; opt-out disposes dashboard; legacy automatic Task Manager migration preserves manual assignments; Git Bash slot/default unchanged; idle grid and expanded PiP ticks issue no redundant placement/frame messages; expanded PiP follows movement/resize and settles; monitor disposal; scoped health diagnostics; PID isolation; passive PiP policy; native hosting and independent panels; panel resizing retains leases/anchors/popouts/paused Roost and releases only removed slots; BlueStacks toolbar visible on expand and slim on return; same native player retained; positioning and restoration regressions. Tests use isolated fixtures and read-only process samples; they do not manipulate live games, browsers or tools.");
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(log, ex.ToString());
            return 1;
        }
        finally
        {
            ui?.Close();
            if (fixture is { HasExited: false })
                fixture.Kill();
            fixture?.Dispose();
            if (child != 0)
                Native.DestroyWindow(child);
            if (parent != 0)
                Native.DestroyWindow(parent);
            if (File.Exists(path))
                File.Delete(path);
            if (File.Exists(handlePath))
                File.Delete(handlePath);
        }
    }

    static void VerifyTeamTimer()
    {
        var now = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
        var timer = new TeamTimer { Name = "Sea Chickens", DurationSeconds = 300 };
        timer.Reset();
        timer.Start(now);
        Require(timer.Remaining(now.AddSeconds(37)) == 263, "Timer elapsed time");
        timer.Pause(now.AddSeconds(37));
        Require(timer.Remaining(now.AddHours(1)) == 263, "Paused timer does not advance");
        timer.Start(now.AddHours(1));
        Require(timer.Remaining(now.AddHours(1).AddSeconds(64)) == 199, "Timer resumes remaining duration");
        Require(timer.Complete(now.AddHours(2)) && !timer.Complete(now.AddHours(3)) && timer.RemainingSeconds == 0,
            "Delayed tick completes once without a negative countdown");
        timer.Start(now.AddHours(3));
        Require(timer.Remaining(now.AddHours(3)) == 300, "Completed timer restarts full duration");
        var profile = Profile.Classic();
        profile.Panels[0].Timers[0] = timer;
        var saved = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Profiles.Save(saved, profile);
            var restored = Profiles.Load(saved).Panels[0].Timers[0];
            Require(restored.Name == timer.Name && restored.Remaining(now.AddHours(3).AddSeconds(120)) == 180,
                "Profile preserves timer name and absolute running deadline");
            profile.Panels[0].Assignments[0] = new Assignment { ProcessName = "fixture", Title = "fixture" };
            bool rejected = false;
            try { profile.Validate(); } catch (InvalidDataException) { rejected = true; }
            Require(rejected, "Profile rejects overlapping app and timer tiles");
        }
        finally { if (File.Exists(saved)) File.Delete(saved); }
    }

    static void Require(bool condition, string name)
    {
        if (!condition)
            throw new Exception(name + " failed");
    }
}

