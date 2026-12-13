using System.Windows;
using System.Windows.Controls;

namespace WorkspaceHost;

public partial class MainWindow
{
    readonly SemaphoreSlim authenticatorLaunchGate = new(1, 1);
    readonly SemaphoreSlim gitBashLaunchGate = new(1, 1);

    Cell EmptyToolCell()
    {
        var selected = PanelChoice.SelectedIndex >= 0 ? profile.Panels[PanelChoice.SelectedIndex] : null;
        var cell = cells.Where(c => !IsOccupied(c) && !c.Panel.Assignments.ContainsKey(c.Index) &&
            !c.Panel.Entertainment.ContainsKey(c.Index) && !c.Panel.Timers.ContainsKey(c.Index) && !c.Panel.Browsers.ContainsKey(c.Index) && !c.Panel.Music.ContainsKey(c.Index) && !c.Panel.Chats.ContainsKey(c.Index) && !c.Panel.Authenticators.ContainsKey(c.Index) && !c.Panel.Movies.ContainsKey(c.Index))
            .OrderByDescending(c => c.Panel == selected).FirstOrDefault();
        if (cell != null) return cell;
        if (profile.Panels.Count >= 6) throw new InvalidOperationException("Add an empty grid tile or release a tile before adding a tool.");
        int previousCount = profile.Panels.Count;
        AddPanel(this, new RoutedEventArgs());
        if (profile.Panels.Count == previousCount) throw new InvalidOperationException(Status.Text);
        return cells.First(c => c.Panel == profile.Panels.Last());
    }

    void AddOmniTool(object sender, RoutedEventArgs e) => Guard(() =>
        AttachOmniTool(EmptyToolCell(), explicitTool: true));

    async void AddGitBashTool(object sender, RoutedEventArgs e)
    {
        try { await LaunchGitBashAsync(EmptyToolCell()); }
        catch (Exception error) { if (!closing) Status.Text = error.Message; }
    }

    async void AddAuthenticatorTool(object sender, RoutedEventArgs e)
    {
        try { await LaunchAuthenticatorAsync(EmptyToolCell()); }
        catch (Exception error) { if (!closing) Status.Text = error.Message; }
    }

    async Task LaunchAuthenticatorAsync(Cell cell, Func<List<WindowInfo>>? discover = null, Action? launch = null, TimeSpan? timeout = null)
    {
        if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for Open Authenticator.");
        var request = new object(); layoutGeneration++;
        cell.ToolLaunch = request; cell.StartingToolName = "Open Authenticator"; UpdateLabel(cell);
        bool Current() => !closing && cells.Contains(cell) && ReferenceEquals(cell.ToolLaunch, request);
        await authenticatorLaunchGate.WaitAsync();
        try
        {
            if (!Current()) return;
            discover ??= Native.Windows; launch ??= AuthenticatorTool.Launch;
            List<WindowInfo> Candidates() => discover().Where(w => DefaultTools.Matches(DefaultToolKind.Authenticator, w) &&
                !HostedWindows().Any(app => app.Handle == w.Handle)).ToList();
            var matches = Candidates();
            if (matches.Count == 0 && HostedWindows().Any(w => w.IsAuthenticator))
                throw new InvalidOperationException("Open Authenticator is already docked. Use its current tile, or Release it before assigning it elsewhere.");
            if (matches.Count == 0) launch();
            var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
            while (Current())
            {
                matches = Candidates();
                if (matches.Count > 1) throw new InvalidOperationException("Multiple Open Authenticator windows found. Assign the intended window from Available Applications.");
                if (matches.Count == 1)
                {
                    cell.Surface.Visibility = Visibility.Visible; cell.Surface.UpdateLayout();
                    AttachDefaultTool(cell, matches[0], DefaultToolKind.Authenticator, explicitTool: true);
                    Refresh(); Status.Text = "Open Authenticator docked. Use Codes only / Adjust authenticator view for a compact tile; Expand opens the full app. Release returns it to the desktop.";
                    return;
                }
                if (DateTime.UtcNow >= deadline) throw new InvalidOperationException("Open Authenticator has no available window yet. Unlock or open the app, then retry or assign it from Available Applications.");
                await Task.Delay(100);
            }
        }
        finally
        {
            if (ReferenceEquals(cell.ToolLaunch, request)) { cell.ToolLaunch = null; UpdateLabel(cell); }
            authenticatorLaunchGate.Release();
        }
    }

    void ApplyAuthenticatorView(Cell cell)
    {
        if (cell.Surface.Lease is not { } lease || !lease.Window.IsAuthenticator || !cell.Panel.Assignments.TryGetValue(cell.Index, out var assignment)) return;
        lease.DockCropTop = assignment.AuthenticatorCodesOnly ? assignment.AuthenticatorCropTop : 0;
        lease.DockCropLeft = assignment.AuthenticatorCodesOnly ? assignment.AuthenticatorCropLeft : 0;
        cell.Surface.RefreshAttachedWindow();
    }

    void ConfigureAuthenticatorView(Cell cell)
    {
        if (!cell.Panel.Assignments.TryGetValue(cell.Index, out var assignment)) return;
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = "Hide toolbar / sidebar while docked. Expand always shows the full app.", TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = "Top crop (0–400, logical pixels)" });
        var top = new TextBox { Text = assignment.AuthenticatorCropTop.ToString() }; body.Children.Add(top);
        body.Children.Add(new TextBlock { Text = "Left crop (0–600, logical pixels)" });
        var left = new TextBox { Text = assignment.AuthenticatorCropLeft.ToString() }; body.Children.Add(left);
        var dialog = OptionsDialog("Open Authenticator view", body);
        var save = new Button { Content = "Apply", Margin = new Thickness(4), IsDefault = true }; body.Children.Add(save);
        save.Click += (_, _) =>
        {
            if (!int.TryParse(top.Text, out int t) || t is < 0 or > 400 || !int.TryParse(left.Text, out int l) || l is < 0 or > 600)
            { MessageBox.Show(dialog, "Enter top crop 0–400 and left crop 0–600."); return; }
            assignment.AuthenticatorCropTop = t; assignment.AuthenticatorCropLeft = l; assignment.AuthenticatorCodesOnly = true;
            ApplyAuthenticatorView(cell); dialog.Close();
        };
        dialog.ShowDialog();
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
