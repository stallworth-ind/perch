using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace WorkspaceHost;

public partial class MainWindow
{
    internal void RunToolLaunchSmokeTest(WindowInfo fixture)
    {
        _ = AuthenticatorTool.IsInstalled(); // Read-only Store registration discovery; never launch the real authenticator.
        void Complete(Task task)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!task.IsCompleted && DateTime.UtcNow < deadline)
            {
                Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                Thread.Sleep(10);
            }
            if (!task.IsCompleted) throw new Exception("Tool launch fixture timed out.");
            task.GetAwaiter().GetResult();
        }

        NewLayout(this, new RoutedEventArgs());
        var savedPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        Native.GetWindowRect(fixture.Handle, out var originalBounds);
        var originalOwner = Native.GetStyle(fixture.Handle, -8);
        try
        {
            AddOmniTool(this, new RoutedEventArgs());
            var omni = cells.Single(c => c.OmniView != null);
            var dashboard = omni.OmniView;
            var git = EmptyToolCell();
            bool launched = false;
            int scans = 0;
            var existing = new WindowInfo((nint)0x7654321, "Git Bash existing session", "mintty");
            var shell = fixture with { Title = "Git Bash fixture", ProcessName = "mintty" };
            List<WindowInfo> Discover()
            {
                scans++;
                return launched && scans >= 3 ? new() { existing, shell } : new() { existing };
            }
            Complete(LaunchGitBashAsync(git, Discover, () => launched = true));
            if (!launched || git.Surface.Lease?.Window.Handle != fixture.Handle ||
                profile.Panels.Count != 1 || profile.Panels[0].Name == "Tools")
                throw new Exception("Explicit tools did not launch into an arbitrary panel without adopting an existing shell.");
            var lease = git.Surface.Lease;
            DefaultOmni.IsChecked = false;
            DefaultGitBash.IsChecked = false;
            if (omni.OmniView != dashboard || git.Surface.Lease != lease)
                throw new Exception("Legacy defaults disabled explicitly launched tools.");
            Profiles.Save(savedPath, profile);
            var saved = Profiles.Load(savedPath);
            if (!saved.Panels[0].Assignments[omni.Index].ExplicitTool || !saved.Panels[0].Assignments[git.Index].ExplicitTool)
                throw new Exception("Explicit tool placement did not round trip.");
            TogglePlayer(git); ReturnPlayer(git);
            if (git.Surface.Lease != lease) throw new Exception("Expanding Git Bash replaced the shell.");
            Release(git, false);
            Native.GetWindowRect(fixture.Handle, out var releasedBounds);
            if (!Native.IsWindow(fixture.Handle) || Native.GetStyle(fixture.Handle, -8) != originalOwner || !releasedBounds.Equals(originalBounds))
                throw new Exception("Releasing Git Bash did not preserve and restore its desktop window.");
            git.Panel.Assignments.Remove(git.Index); // Do not launch a real shell from a fixture restore.
            Release(omni, false);
            Complete(RestoreAssignmentsAsync());
            if (omni.OmniView == null || !omni.Panel.Assignments[omni.Index].ExplicitTool)
                throw new Exception("An explicit Omni could not restore with legacy defaults off.");

            Complete(LaunchGitBashAsync(git, () => new() { existing }, () => Release(git, true)));
            if (IsOccupied(git)) throw new Exception("Cancelled launch reclaimed its tile.");
            Complete(LaunchGitBashAsync(git, () => new() { existing }, () => Attach(git, fixture)));
            if (git.Surface.Lease?.Window.Handle != fixture.Handle || git.Panel.Assignments[git.Index].DefaultTool != null)
                throw new Exception("Pending launch overwrote a replacement assignment.");
            Release(git, true);
            bool failed = false;
            try { Complete(LaunchGitBashAsync(git, () => new(), () => throw new InvalidOperationException("fixture launch failure"))); }
            catch (InvalidOperationException) { failed = true; }
            if (!failed || IsOccupied(git)) throw new Exception("Failed launch left a tile reserved.");
            bool timedOut = false;
            try { Complete(LaunchGitBashAsync(git, () => new() { existing }, () => { }, TimeSpan.Zero)); }
            catch (InvalidOperationException) { timedOut = true; }
            if (!timedOut || IsOccupied(git)) throw new Exception("Launch timeout attached an old shell or left a reservation.");
            var auth = fixture with { ProcessName = "open_authenticator", Title = "Open Authenticator fixture" };
            if (!DefaultTools.Matches(DefaultToolKind.Authenticator, auth) || DefaultTools.Matches(DefaultToolKind.Authenticator, shell))
                throw new Exception("Authenticator discovery matched the wrong app.");
            Complete(LaunchAuthenticatorAsync(git, () => new() { auth }, () => throw new Exception("Should adopt the existing authenticator.")));
            var authLease = git.Surface.Lease ?? throw new Exception("Authenticator did not attach.");
            var assignment = git.Panel.Assignments[git.Index];
            assignment.AuthenticatorCropTop = 80; assignment.AuthenticatorCropLeft = 32;
            ApplyAuthenticatorView(git);
            Native.GetWindowRect(fixture.Handle, out var cropped);
            var viewport = git.Surface.ScreenBounds();
            if (!authLease.IsNativeDock || cropped.Top >= viewport.Top || cropped.Left >= viewport.Left || CellTitle(git) != "Open Authenticator")
                throw new Exception("Authenticator crop or label failed.");
            void VerifyAuthenticatorClip()
            {
                Native.GetWindowRect(fixture.Handle, out var actual);
                var visible = git.Surface.ScreenBounds();
                nint region = Native.CreateRectRgn(0, 0, 0, 0);
                try
                {
                    if (Native.GetWindowRgn(fixture.Handle, region) == 0) throw new Exception("Authenticator lost its tile crop.");
                    Native.GetRgnBox(region, out var clip);
                    if (actual.Left + clip.Left < visible.Left || actual.Top + clip.Top < visible.Top ||
                        actual.Left + clip.Right > visible.Right || actual.Top + clip.Bottom > visible.Bottom)
                        throw new Exception("Authenticator escaped its tile boundary.");
                }
                finally { Native.DeleteObject(region); }
            }
            // Model the app asynchronously enforcing a minimum size and clearing
            // the host's region after the initial placement callback has returned.
            Native.Check(Native.SetWindowPos(fixture.Handle, 0, cropped.Left, cropped.Top,
                Math.Max(900, cropped.Right - cropped.Left), Math.Max(800, cropped.Bottom - cropped.Top), 0x0614));
            Native.SetWindowRgn(fixture.Handle, 0, true);
            git.Surface.ResizeAttachedWindow(); VerifyAuthenticatorClip();
            Native.GetWindowRect(fixture.Handle, out var minimumSized);
            git.Surface.ResizeAttachedWindow();
            Native.GetWindowRect(fixture.Handle, out var idleSized);
            if (!idleSized.Equals(minimumSized)) throw new Exception("Authenticator idle tick fought its minimum size.");
            Native.SetWindowRgn(fixture.Handle, Native.CreateRectRgn(0, 0, 900, 800), true);
            git.Surface.ResizeAttachedWindow(); VerifyAuthenticatorClip();
            Profiles.Save(savedPath, profile);
            var savedAuth = Profiles.Load(savedPath).Panels[0].Assignments[git.Index];
            if (savedAuth.DefaultTool != DefaultToolKind.Authenticator || !savedAuth.ExplicitTool || savedAuth.AuthenticatorCropTop != 80 || savedAuth.AuthenticatorCropLeft != 32)
                throw new Exception("Authenticator view settings did not round trip.");
            TogglePlayer(git); UpdateLayout(); git.Surface.ResizeAttachedWindow();
            Native.GetWindowRect(fixture.Handle, out var expandedAuth);
            var expandedViewport = git.Surface.ScreenBounds();
            if (expandedAuth.Top != expandedViewport.Top || expandedAuth.Left != expandedViewport.Left)
                throw new Exception("Expanded authenticator retained its crop.");
            ReturnPlayer(git); UpdateLayout(); git.Surface.ResizeAttachedWindow();
            if (git.Surface.Lease != authLease) throw new Exception("Authenticator Expand/Return replaced its lease.");
            assignment.AuthenticatorCodesOnly = false; ApplyAuthenticatorView(git);
            Native.GetWindowRect(fixture.Handle, out var fullAuth); viewport = git.Surface.ScreenBounds();
            if (fullAuth.Top != viewport.Top || fullAuth.Left != viewport.Left) throw new Exception("Full authenticator view remained cropped.");
            Release(git, true);
            Native.GetWindowRect(fixture.Handle, out releasedBounds);
            if (!releasedBounds.Equals(originalBounds) || Native.GetStyle(fixture.Handle, -8) != originalOwner)
                throw new Exception("Authenticator release did not restore its desktop window.");
            bool authLaunched = false;
            Complete(LaunchAuthenticatorAsync(git, () => authLaunched ? new() { auth } : new(), () => authLaunched = true));
            if (git.Surface.Lease?.Window.Handle != fixture.Handle) throw new Exception("New authenticator launch did not dock.");
            Release(git, true);
            bool authMissing = false;
            try { Complete(LaunchAuthenticatorAsync(git, () => new(), () => throw new FileNotFoundException("Open Authenticator not installed."))); }
            catch (FileNotFoundException) { authMissing = true; }
            if (!authMissing || IsOccupied(git)) throw new Exception("Missing authenticator left tile reserved.");
            Complete(LaunchAuthenticatorAsync(git, () => new(), () => Release(git, true)));
            if (IsOccupied(git)) throw new Exception("Cancelled authenticator launch reclaimed the tile.");
            Complete(LaunchGitBashAsync(git, () => new(), () => NewLayout(this, new RoutedEventArgs())));
            if (cells.Count != 0) throw new Exception("A launch attached after the layout closed.");
        }
        finally
        {
            File.Delete(savedPath);
            ScreenshotLayout(this, new RoutedEventArgs());
            UpdateLayout();
        }
    }
}
