using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace WorkspaceHost;

public partial class MainWindow
{
    internal void RunToolLaunchSmokeTest(WindowInfo fixture)
    {
        var legacy = Profile.Classic();
        legacy.Panels[0].Assignments[0] = new Assignment
        {
            ProcessName = "legacy-external-app", Title = "Legacy external tool",
            DefaultTool = (DefaultToolKind)3, ExplicitTool = true
        };
        legacy.Validate();
        var migrated = legacy.Panels[0].Assignments[0];
        if (migrated.DefaultTool != null || migrated.ExplicitTool || migrated.Title != "Legacy external tool")
            throw new Exception("Removed external-tool marker did not migrate to an ordinary window assignment.");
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
        AddPanel(this, new RoutedEventArgs());
        ColumnsChoice.SelectedItem = 1; RowsChoice.SelectedItem = 2;
        ApplyGrid(this, new RoutedEventArgs());
        var savedPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        Native.GetWindowRect(fixture.Handle, out var originalBounds);
        var originalOwner = Native.GetStyle(fixture.Handle, -8);
        try
        {
            AddRoostTool(this, new RoutedEventArgs());
            var roost = cells.Single(c => c.RoostView != null);
            var dashboard = roost.RoostView;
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
            DefaultRoost.IsChecked = false;
            DefaultGitBash.IsChecked = false;
            if (roost.RoostView != dashboard || git.Surface.Lease != lease)
                throw new Exception("Legacy defaults disabled explicitly launched tools.");
            Profiles.Save(savedPath, profile);
            var saved = Profiles.Load(savedPath);
            if (!saved.Panels[0].Assignments[roost.Index].ExplicitTool || !saved.Panels[0].Assignments[git.Index].ExplicitTool)
                throw new Exception("Explicit tool placement did not round trip.");
            TogglePlayer(git); ReturnPlayer(git);
            if (git.Surface.Lease != lease) throw new Exception("Expanding Git Bash replaced the shell.");
            Release(git, false);
            Native.GetWindowRect(fixture.Handle, out var releasedBounds);
            if (!Native.IsWindow(fixture.Handle) || Native.GetStyle(fixture.Handle, -8) != originalOwner || !releasedBounds.Equals(originalBounds))
                throw new Exception("Releasing Git Bash did not preserve and restore its desktop window.");
            git.Panel.Assignments.Remove(git.Index); // Do not launch a real shell from a fixture restore.
            Release(roost, false);
            Complete(RestoreAssignmentsAsync());
            if (roost.RoostView == null || !roost.Panel.Assignments[roost.Index].ExplicitTool)
                throw new Exception("An explicit Roost could not restore with legacy defaults off.");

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
