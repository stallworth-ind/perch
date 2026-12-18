using System.Windows;
using System.Windows.Controls;

namespace WorkspaceHost;

public partial class MainWindow
{
    readonly SemaphoreSlim gitBashLaunchGate = new(1, 1);

    Cell EmptyToolCell()
    {
        var selected = PanelChoice.SelectedIndex >= 0 ? profile.Panels[PanelChoice.SelectedIndex] : null;
        var cell = cells.Where(c => c.Panel.IsSelectedSlot(c.Index) && !IsOccupied(c) && !c.Panel.Assignments.ContainsKey(c.Index) &&
            !c.Panel.Calculators.ContainsKey(c.Index) && !c.Panel.Entertainment.ContainsKey(c.Index) && !c.Panel.Timers.ContainsKey(c.Index) && !c.Panel.Browsers.ContainsKey(c.Index) && !c.Panel.Music.ContainsKey(c.Index) && !c.Panel.Chats.ContainsKey(c.Index) && !c.Panel.Authenticators.ContainsKey(c.Index) && !c.Panel.Movies.ContainsKey(c.Index))
            .OrderByDescending(c => c.Panel == selected).FirstOrDefault();
        if (cell != null) return cell;
        if (profile.Panels.Count >= 6) throw new InvalidOperationException("Add an empty grid tile or release a tile before adding a tool.");
        int previousCount = profile.Panels.Count;
        AddPanel(this, new RoutedEventArgs());
        if (profile.Panels.Count == previousCount) throw new InvalidOperationException(Status.Text);
        return cells.First(c => c.Panel == profile.Panels.Last());
    }

    void AddRoostTool(object sender, RoutedEventArgs e) => Guard(() =>
        AttachRoostTool(EmptyToolCell(), explicitTool: true));

    async void AddGitBashTool(object sender, RoutedEventArgs e)
    {
        try { await LaunchGitBashAsync(EmptyToolCell()); }
        catch (Exception error) { if (!closing) Status.Text = error.Message; }
    }

    async Task LaunchGitBashAsync(Cell cell, Func<List<WindowInfo>>? discover = null, Action? launch = null,
        TimeSpan? timeout = null)
    {
        if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for Git Bash.");
        var request = new object();
        layoutGeneration++; // Cancel an older automatic loader before claiming this tile.
        cell.ToolLaunch = request;
        cell.StartingToolName = "Git Bash";
        UpdateLabel(cell);
        bool Current() => !closing && cells.Contains(cell) && ReferenceEquals(cell.ToolLaunch, request);
        await gitBashLaunchGate.WaitAsync();
        try
        {
            if (!Current()) return;
            discover ??= Native.Windows;
            launch ??= () => DefaultTools.Launch(DefaultToolKind.GitBash);
            // Only adopt a new window observed after this launch, never an existing shell
            // that may be in use. Serialize launches so our requests cannot race.
            var existing = discover().Select(w => w.Handle).ToHashSet();
            launch();
            var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
            while (Current())
            {
                var candidates = discover().Where(w => !existing.Contains(w.Handle) &&
                    DefaultTools.Matches(DefaultToolKind.GitBash, w) &&
                    !HostedWindows().Any(app => app.Handle == w.Handle)).ToList();
                if (candidates.Count > 1)
                    throw new InvalidOperationException("Multiple new Git Bash windows appeared. Assign the intended shell from Available Applications.");
                if (candidates.Count == 1)
                {
                    // Finish layout before constructing the native window lease.
                    cell.Surface.Visibility = Visibility.Visible;
                    cell.Surface.UpdateLayout();
                    AttachDefaultTool(cell, candidates[0], DefaultToolKind.GitBash, explicitTool: true);
                    Refresh();
                    Status.Text = $"Git Bash is docked in {cell.Panel.Name}, tile {cell.Index + 1:00}. Release returns the shell to the desktop.";
                    return;
                }
                if (DateTime.UtcNow >= deadline)
                    throw new InvalidOperationException("Git Bash started but no new window was found. Assign it from Available Applications or retry Git Bash.");
                await Task.Delay(100);
            }
        }
        finally
        {
            if (ReferenceEquals(cell.ToolLaunch, request))
            {
                cell.ToolLaunch = null;
                UpdateLabel(cell);
            }
            gitBashLaunchGate.Release();
        }
    }
}
