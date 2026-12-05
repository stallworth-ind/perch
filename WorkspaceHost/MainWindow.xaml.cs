using Microsoft.Win32;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Text;

namespace WorkspaceHost;
public partial class MainWindow : Window
{
    Profile profile = new();
    List<WindowInfo> windows = new();
    readonly List<Cell> cells = new();
    readonly Dictionary<PanelProfile, (Grid Grid, TextBlock Title)> panelLayouts = new();
    Point dragOrigin;
    readonly Dictionary<Cell, ExpandedPlayer> expandedCells = new();
    readonly DispatcherTimer dockSyncTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly bool allowOptionalTools;
    bool syncingToolOptions;
    bool loadingOptionalTools;
    bool optionalToolsPending;
    bool pauseOptionalTools;
    bool closing;
    int layoutGeneration;
    bool omniAutoPaused;
    readonly HashSet<OmniDashboardView> openingTerminals = new();
    string? profilePath;
    bool OmniRunning => cells.Any(c => c.OmniView?.IsRunning == true);
    HealthWindow? healthWindow;
    DiagnosticsWindow? diagnosticsWindow;

    sealed record Cell(
        PanelProfile Panel,
        int Index,
        WindowSurface Surface,
        TextBlock Label,
        TextBlock Hint,
        Border Tile,
        MenuItem ExpandAction,
        DockPanel Header)
    {
        public OmniDashboardView? OmniView
        {
            get; set;
        }
    }

    static bool IsOccupied(Cell cell) => cell.Surface.Lease != null || cell.OmniView != null;
    string CellTitle(Cell cell) => cell.OmniView != null ? (OmniRunning ? "Omni dashboard" : "Omni dashboard · stopped") :
        cell.Surface.Lease?.Window.Title ?? "Empty";

    sealed record ExpandedPlayer(Window Window, Grid Home, Border Placeholder);
    public MainWindow() : this(true)
    {
    }

    internal MainWindow(bool allowOptionalTools)
    {
        this.allowOptionalTools = allowOptionalTools;
        InitializeComponent();
        DarkTitleBar.Attach(this);
        ColumnsChoice.ItemsSource = Enumerable.Range(1, 6);
        RowsChoice.ItemsSource = Enumerable.Range(1, 6);
        Build();
        Refresh();
        Closing += OnClosing;
        LocationChanged += (_, _) => ResizeDockedWindows();
        SizeChanged += (_, _) => ResizeDockedWindows();
        StateChanged += (_, _) => Dispatcher.BeginInvoke(new Action(ResizeDockedWindows));
        dockSyncTimer.Tick += (_, _) => ResizeDockedWindows();
        Loaded += (_, _) => dockSyncTimer.Start();
        Loaded += (_, _) => QueueOptionalTools();
        Closed += (_, _) => dockSyncTimer.Stop();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && expandedCells.Count > 0)
            {
                Guard(ReturnAllPlayers);
                e.Handled = true;
            }
        };
        Status.Text = "Create a layout, assign running applications, then save a profile. Closing this host releases its applications.";
    }

    void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Status.Text = e.Message;
        }
    }

    void Refresh()
    {
        windows = Native.Windows();
        FilterChanged(this, null!);
    }

    void ToggleApplications(object sender, RoutedEventArgs e) => SetApplicationsVisible(ApplicationsBody.Visibility != Visibility.Visible);
    void ToggleApplicationsMenu(object sender, RoutedEventArgs e) => SetApplicationsVisible(ApplicationsVisibility.IsChecked);
    void SetApplicationsVisible(bool visible)
    {
        ApplicationsBody.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        RestoreApplications.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        ApplicationsSidebar.Width = visible ? 255 : 28;
        ApplicationsSidebar.Padding = new Thickness(visible ? 8 : 0);
        ApplicationsSidebar.Margin = new Thickness(0, 0, visible ? 10 : 6, 0);
        ApplicationsVisibility.IsChecked = visible;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ResizeDockedWindows));
    }

    void RefreshClick(object s, RoutedEventArgs e) => Guard(Refresh);

    void OpenHealthDiagnostics(object sender, RoutedEventArgs e) => ShowDiagnostics(true);
    void OpenWindowDiagnostics(object sender, RoutedEventArgs e) => ShowDiagnostics(false);
    void ShowDiagnostics(bool health) => Guard(() =>
    {
        if (health)
        {
            if (healthWindow == null)
            {
                healthWindow = new HealthWindow { Owner = this };
                healthWindow.Closed += (_, _) => healthWindow = null;
                healthWindow.Show();
            }
            else
            {
                healthWindow.WindowState = WindowState.Normal;
                healthWindow.Activate();
            }
        }
        else
        {
            if (diagnosticsWindow == null)
            {
                diagnosticsWindow = new DiagnosticsWindow(BuildWindowDiagnostics) { Owner = this };
                diagnosticsWindow.Closed += (_, _) => diagnosticsWindow = null;
                diagnosticsWindow.Show();
            }
            else
            {
                diagnosticsWindow.WindowState = WindowState.Normal;
                diagnosticsWindow.Activate();
            }
        }
    });

    void ToggleOmniWatch(object sender, RoutedEventArgs e)
    {
        OmniWatchButton.IsEnabled = false;
        try
        {
            if (OmniRunning)
            {
                omniAutoPaused = true;
                foreach (var c in cells) c.OmniView?.Pause();
            }
            else
            {
                omniAutoPaused = false;
                var cell = cells.FirstOrDefault(c => c.Panel.Name.Equals("Tools", StringComparison.OrdinalIgnoreCase) && c.Index == 1);
                if (cell == null)
                    throw new InvalidOperationException("Add a Tools panel with a second tile to dock Omni.");
                if (IsOccupied(cell) && cell.OmniView == null)
                    throw new InvalidOperationException("Tools 02 is occupied. Release its app before docking Omni.");
                AttachOmniTool(cell);
            }
            if (!closing)
                Status.Text = OmniRunning ? "Omni watch is running in Tools 02." : "Omni watch stopped. Instances are unchanged.";
        }
        catch (Exception error)
        {
            if (!closing)
                Status.Text = error.Message;
        }
        finally
        {
            if (!closing)
            {
                OmniWatchButton.IsEnabled = true;
                UpdateWatchButton();
            }
        }
    }

    void UpdateWatchButton()
    {
        if (!closing)
        {
            OmniWatchButton.Header = OmniRunning ? "Stop Omni watch" : "Start Omni watch";
            foreach (var cell in cells.Where(c => c.OmniView != null))
                UpdateLabel(cell);
        }
    }

    string BuildWindowDiagnostics()
    {
        var report = new StringBuilder();
        report.AppendLine(Title);
        report.AppendLine($"Time: {DateTimeOffset.Now:O}");
        report.AppendLine($"Host: ({Left}, {Top}) {ActualWidth} x {ActualHeight}; state: {WindowState}");
        report.AppendLine($"Status: {Status.Text}");
        report.AppendLine($"Foreground window: 0x{Native.GetForegroundWindow():X}; host input-queue focus: 0x{Native.GetFocus():X}");

        void DescribeWindow(nint handle, string label)
        {
            Native.GetWindowRect(handle, out var bounds);
            var className = new StringBuilder(256);
            Native.GetClassName(handle, className, className.Capacity);
            report.AppendLine($"  {label}: hwnd=0x{handle:X}; class={className}; bounds={bounds}; " +
                $"parent/owner=0x{Native.GetParent(handle):X}; style=0x{(long)Native.GetStyle(handle, -16):X}; extendedStyle=0x{(long)Native.GetStyle(handle, -20):X}; dpi={Native.GetDpiForWindow(handle)}");
        }

        DescribeWindow(new WindowInteropHelper(this).Handle, "Host native window");
        foreach (var cell in cells.Where(IsOccupied))
        {
            if (cell.OmniView != null)
            {
                report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: Omni dashboard; running={OmniRunning}; source=native Omni DLL");
                continue;
            }
            var lease = cell.Surface.Lease!;
            report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: {lease.Window.Title}; native={lease.IsNativeDock}; expanded={lease.IsExpanded}; passivePiP={lease.KeepPassive}");
            report.AppendLine($"  WPF tile screen bounds: {cell.Surface.ScreenBounds()}; visible={cell.Surface.IsVisible}");
            DescribeWindow(cell.Surface.Handle, "Native layout anchor");
            DescribeWindow(lease.Window.Handle, "Assigned window");
            report.AppendLine("  " + lease.PlacementDiagnostics);
            Native.EnumChildWindows(lease.Window.Handle, (child, _) =>
            {
                DescribeWindow(child, "Descendant");
                return true;
            }, 0);
        }

        return report.ToString();
    }
    void FilterChanged(object s, TextChangedEventArgs e)
    {
        if (WindowList is null || Filter is null)
            return;
        var query = Filter.Text;
        WindowList.ItemsSource = windows.Where(w => !HostedWindows().Any(app => app.Handle == w.Handle) && (w.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || w.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    void DragStart(object s, MouseButtonEventArgs e) => dragOrigin = e.GetPosition(WindowList);
    void DragMove(object s, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || WindowList.SelectedItem is not WindowInfo window)
            return;
        var delta = e.GetPosition(WindowList) - dragOrigin;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        DragDrop.DoDragDrop(WindowList, new DataObject(typeof(WindowInfo), window), DragDropEffects.Move);
    }

    void CaptureWeights()
    {
        profile.Name = ProfileName.Text.Trim();
        for (int i = 0; i < profile.Panels.Count; i++)
            if (Workspace.ColumnDefinitions.Count > i * 2)
                profile.Panels[i].Weight = Math.Max(0.1, Workspace.ColumnDefinitions[i * 2].Width.Value);
    }

    void Release(Cell cell, bool forget)
    {
        if (expandedCells.ContainsKey(cell))
        {
            // Restore the desktop window before dismantling its wrapper. Going
            // through a grid resize can fail while the app is in a native move loop.
            cell.Surface.Release();
            ReturnPlayer(cell);
        }
        if (cell.OmniView != null)
        {
            omniAutoPaused = true;
            cell.OmniView.Dispose();
            ((Grid)cell.OmniView.Parent).Children.Remove(cell.OmniView);
            cell.OmniView = null;
            
        }
        cell.Surface.Release();
        cell.ExpandAction.IsEnabled = false;
        cell.Surface.Visibility = Visibility.Collapsed;
        cell.Hint.Visibility = Visibility.Visible;
        if (forget)
            cell.Panel.Assignments.Remove(cell.Index);
        UpdateLabel(cell);
    }

    void ReleaseEvery(bool forget)
    {
        var errors = new List<Exception>();
        foreach (var c in cells)
        {
            try { Release(c, forget); }
            catch (Exception error) { errors.Add(new InvalidOperationException($"{c.Label.Text}: {error.Message}", error)); }
        }
        if (errors.Count > 0)
            throw new AggregateException("Some apps could not be restored. " + string.Join(" ", errors.Select(e => e.Message)), errors);
    }

    void ReleaseAll(object s, RoutedEventArgs e) => Guard(() =>
    {
        pauseOptionalTools = true;
        optionalToolsPending = false;
        layoutGeneration++;
        ReleaseEvery(false);
        Refresh();
        Status.Text = "All applications returned to the desktop. Saved assignments retained.";
    });
    void UpdateLabel(Cell cell)
    {
        cell.Label.Text = $"{cell.Index + 1:00}  " + (IsOccupied(cell) ? CellTitle(cell) :
            cell.Panel.Assignments.TryGetValue(cell.Index, out var a) ? a.Title + " · waiting" : "Empty");
    }

    void Build()
    {
        pauseOptionalTools = false;
        layoutGeneration++;
        ReleaseEvery(false);
        omniAutoPaused = false;
        foreach (var c in cells)
            c.Surface.Dispose();
        cells.Clear();
        expandedCells.Clear();
        panelLayouts.Clear();
        Workspace.Children.Clear();
        Workspace.ColumnDefinitions.Clear();
        ProfileName.Text = profile.Name;
        ActiveProfile.Text = "Profile: " + profile.Name;
        syncingToolOptions = true;
        DefaultOmni.IsChecked = profile.UseOmni;
        DefaultGitBash.IsChecked = profile.UseGitBash;
        syncingToolOptions = false;
        for (int p = 0; p < profile.Panels.Count; p++)
        {
            var panel = profile.Panels[p];
            Workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(panel.Weight, GridUnitType.Star), MinWidth = 120 });
            var outer = new DockPanel();
            Grid.SetColumn(outer, p * 2);
            Workspace.Children.Add(outer);
            var title = new TextBlock
            {
                Text = $"{panel.Name}  /  {panel.Columns} columns × {panel.Rows} rows",
                Margin = new Thickness(5, 0, 5, 8),
                Foreground = Brushes.LightSteelBlue
            };
            var panelMenu = new ContextMenu();
            var configure = new MenuItem { Header = "Configure panel..." };
            configure.Click += (_, _) => { PanelChoice.SelectedIndex = profile.Panels.IndexOf(panel); ConfigurePanels(this, new RoutedEventArgs()); };
            panelMenu.Items.Add(configure);
            var removePanel = new MenuItem { Header = "Remove panel" };
            removePanel.Click += (_, _) => { PanelChoice.SelectedIndex = profile.Panels.IndexOf(panel); RemovePanel(this, new RoutedEventArgs()); };
            panelMenu.Items.Add(removePanel);
            title.ContextMenu = panelMenu;
            DockPanel.SetDock(title, Dock.Top);
            outer.Children.Add(title);
            var grid = new Grid();
            panelLayouts[panel] = (grid, title);
            outer.Children.Add(grid);
            for (int r = 0; r < panel.Rows; r++)
                grid.RowDefinitions.Add(new RowDefinition());
            for (int col = 0; col < panel.Columns; col++)
                grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < panel.Rows * panel.Columns; i++)
                CreateCell(panel, i, grid);

            if (p < profile.Panels.Count - 1)
            {
                Workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                var splitter = new GridSplitter
                {
                    Width = 6,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Background = new SolidColorBrush(Color.FromRgb(51, 66, 86)),
                    ResizeDirection = GridResizeDirection.Columns,
                    ResizeBehavior = GridResizeBehavior.PreviousAndNext
                };
                Grid.SetColumn(splitter, p * 2 + 1);
                Workspace.Children.Add(splitter);
            }
        }

        PanelChoice.ItemsSource = profile.Panels.Select(p => p.Name).ToList();
        PanelChoice.SelectedIndex = 0;
        QueueOptionalTools();
    }

    void CreateCell(PanelProfile panel, int i, Grid grid)
    {
        var border = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(51, 66, 86)),
            BorderThickness = new Thickness(0.5),
            Margin = new Thickness(1),
            AllowDrop = true,
            Background = new SolidColorBrush(Color.FromRgb(20, 30, 44))
        };
        Grid.SetRow(border, i / panel.Columns);
        Grid.SetColumn(border, i % panel.Columns);
        grid.Children.Add(border);
        var dock = new DockPanel();
        border.Child = dock;
        var header = new DockPanel
        {
            Background = new SolidColorBrush(Color.FromRgb(30, 42, 59)),
            Height = 20
        };
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        var release = new MenuItem
        {
            Header = "_Release",
            ToolTip = "Return this app to the desktop."
        };
        var assign = new MenuItem
        {
            Header = "_Assign selected application",
            ToolTip = "Select an application in the sidebar, then assign it to this tile."
        };
        var expand = new MenuItem
        {
            Header = "_Expand",
            ToolTip = "Open this player in its own popout panel.",
            IsEnabled = false
        };
        var options = new ContextMenu();
        options.Items.Add(expand);
        options.Items.Add(assign);
        options.Items.Add(new Separator { Style = (Style)FindResource("TileMenuSeparator") });
        options.Items.Add(release);
        var optionsButton = new Button
        {
            Content = "⋯",
            ToolTip = "Tile options: Expand, Assign, Release. You can also right-click the title.",
            Width = 24,
            Height = 18,
            Margin = new Thickness(0, 1, 2, 1),
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 16,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(optionsButton, "Tile options");
        DockPanel.SetDock(optionsButton, Dock.Right);
        header.Children.Add(optionsButton);
        header.ContextMenu = options;
        optionsButton.Click += (_, _) =>
        {
            options.PlacementTarget = optionsButton;
            options.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            options.IsOpen = true;
        };
        var label = new TextBlock
        {
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(4, 0, 4, 0),
            FontSize = 10
        };
        header.Children.Add(label);
        var content = new Grid();
        dock.Children.Add(content);
        var hint = new TextBlock
        {
            Text = "Drop a running application here",
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(125, 147, 174)),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        content.Children.Add(hint);
        var surface = new WindowSurface
        {
            Visibility = Visibility.Collapsed
        };
        content.Children.Add(surface);
        var cell = new Cell(panel, i, surface, label, hint, border, expand, header);
        surface.PlacementFailed += _ => Status.Text = $"{label.Text}: app movement interrupted; restoring its position. Drag the Perch panel's title bar to move it.";
        cells.Add(cell);
        UpdateLabel(cell);
        options.Opened += (_, _) =>
        {
            release.IsEnabled = IsOccupied(cell) || cell.Panel.Assignments.ContainsKey(cell.Index);
            assign.IsEnabled = WindowList.SelectedItem is WindowInfo;
            expand.ToolTip = expand.IsEnabled ? "Open this player in its own popout panel." : "Assign an app to this tile first.";
            assign.ToolTip = assign.IsEnabled ? "Assign the selected sidebar application to this tile." : "Select an application in the sidebar first.";
            release.ToolTip = cell.OmniView != null ? "Stop Omni dashboard and clear this tile." :
                release.IsEnabled ? "Return the app to the desktop and clear this assignment." : "No app is assigned to this tile.";
        };
        expand.Click += (_, _) => Guard(() => TogglePlayer(cell));
        label.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                Guard(() => TogglePlayer(cell));
                e.Handled = true;
            }
        };
        release.Click += (_, _) => Guard(() =>
        {
            Release(cell, true);
            Refresh();
        });
        assign.Click += (_, _) => Guard(() =>
        {
            if (WindowList.SelectedItem is WindowInfo w)
                Attach(cell, w);
            else
                Status.Text = "Select an application in the list first.";
        });
        border.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(typeof(WindowInfo)) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        border.Drop += (_, e) => Guard(() =>
        {
            if (e.Data.GetData(typeof(WindowInfo)) is WindowInfo w)
                Attach(cell, w);
            e.Handled = true;
        });
    }

    void OptionalToolsChanged(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (syncingToolOptions)
            return;
        profile.UseOmni = DefaultOmni.IsChecked == true;
        profile.UseGitBash = DefaultGitBash.IsChecked == true;
        foreach (var view in cells.Select(c => c.OmniView).OfType<OmniDashboardView>())
        {
            if (!profile.UseGitBash) view.Terminal.Release();
            else view.Terminal.ResumeAutomaticLoading();
        }
        omniAutoPaused = false;
        pauseOptionalTools = false;

        foreach (var cell in cells)
        {
            if (cell.Panel.Assignments.TryGetValue(cell.Index, out var assignment) &&
                assignment.DefaultTool is { } tool && !DefaultTools.Enabled(profile, tool))
                Release(cell, true);
        }
        Refresh();
        QueueOptionalTools();
    });

    void LoadOptionalTools(object sender, RoutedEventArgs e)
    {
        foreach (var view in cells.Select(c => c.OmniView).OfType<OmniDashboardView>())
            view.Terminal.ResumeAutomaticLoading();
        omniAutoPaused = false;
        pauseOptionalTools = false;
        QueueOptionalTools();
    }

    void QueueOptionalTools()
    {
        if (!allowOptionalTools || !IsLoaded || closing || pauseOptionalTools)
            return;
        if (loadingOptionalTools)
        {
            optionalToolsPending = true;
            return;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(async () => await ApplyOptionalToolsAsync()));
    }

    async Task ApplyOptionalToolsAsync()
    {
        if (loadingOptionalTools || closing || !allowOptionalTools || pauseOptionalTools)
            return;
        loadingOptionalTools = true;
        int generation = layoutGeneration;
        var messages = new List<string>();

        try
        {
            foreach (var tool in DefaultTools.AutomaticKinds)
            {
                if (closing || generation != layoutGeneration)
                    return;
                if (!DefaultTools.Enabled(profile, tool))
                    continue;
                if (tool == DefaultToolKind.GitBash && cells.Select(c => c.OmniView).OfType<OmniDashboardView>().FirstOrDefault() is { } dashboard)
                {
                    if (!dashboard.Terminal.AutoPaused)
                        await OpenOmniTerminalAsync(dashboard);
                    continue;
                }
                var cell = cells.FirstOrDefault(c => c.Panel.Name.Equals("Tools", StringComparison.OrdinalIgnoreCase) &&
                    c.Index == DefaultTools.Slot(tool));
                if (cell == null)
                    continue;
                if (tool == DefaultToolKind.Omni && cell.OmniView != null)
                {
                    if (!omniAutoPaused)
                        AttachOmniTool(cell);
                    continue;
                }
                // Explicit assignments, including saved ones, always take priority.
                if (IsOccupied(cell) ||
                    (cell.Panel.Assignments.TryGetValue(cell.Index, out var saved) && saved.DefaultTool == null))
                {
                    if (tool == DefaultToolKind.Omni && cell.OmniView == null)
                        messages.Add("Tools 02 has a manual assignment. Release it and click Load optional tools to dock Omni.");
                    continue;
                }

                try
                {
                    if (tool == DefaultToolKind.Omni)
                    {
                        if (!omniAutoPaused)
                            AttachOmniTool(cell);
                        continue;
                    }
                    List<WindowInfo> Candidates() => Native.Windows()
                        .Where(w => DefaultTools.Matches(tool, w) && !HostedWindows().Any(app => app.Handle == w.Handle))
                        .ToList();

                    var candidates = Candidates();
                    if (candidates.Count == 0)
                    {
                        Status.Text = $"Opening {DefaultTools.Name(tool)} for Tools {cell.Index + 1:00}...";
                        DefaultTools.Launch(tool);
                        var deadline = DateTime.UtcNow.AddSeconds(10);
                        while (candidates.Count == 0 && DateTime.UtcNow < deadline)
                        {
                            await Task.Delay(200);
                            if (closing || generation != layoutGeneration || !DefaultTools.Enabled(profile, tool))
                                return;
                            candidates = Candidates();
                        }
                    }

                    if (closing || generation != layoutGeneration || !DefaultTools.Enabled(profile, tool))
                        return;
                    if (candidates.Count != 1)
                    {
                        messages.Add(candidates.Count == 0 ? $"{DefaultTools.Name(tool)} has no available application yet; retry Load optional tools." :
                            $"Multiple {DefaultTools.Name(tool)} applications found; assign one manually to Tools {cell.Index + 1:00}.");
                        continue;
                    }
                    if (cell.Surface.Lease != null ||
                        (cell.Panel.Assignments.TryGetValue(cell.Index, out saved) && saved.DefaultTool == null))
                        continue;

                    AttachDefaultTool(cell, candidates[0], tool);
                }
                catch (Exception ex)
                {
                    messages.Add($"{DefaultTools.Name(tool)}: {ex.Message}");
                }
            }

            if (!closing && generation == layoutGeneration)
            {
                Refresh();
                if (messages.Count > 0)
                    Status.Text = string.Join(" ", messages);
            }
        }
        finally
        {
            loadingOptionalTools = false;
            if (optionalToolsPending)
            {
                optionalToolsPending = false;
                QueueOptionalTools();
            }
        }
    }

    void AttachDefaultTool(Cell cell, WindowInfo window, DefaultToolKind tool)
    {
        Attach(cell, window);
        cell.Panel.Assignments[cell.Index].DefaultTool = tool;
    }

    IEnumerable<WindowInfo> HostedWindows() => cells.Select(c => c.Surface.Lease?.Window)
        .Concat(cells.Select(c => c.OmniView?.Terminal.Window)).OfType<WindowInfo>();

    async Task OpenOmniTerminalAsync(OmniDashboardView dashboard)
    {
        if (dashboard.Terminal.Window != null || !openingTerminals.Add(dashboard)) return;
        int generation = layoutGeneration;
        bool Current() => !closing && generation == layoutGeneration && profile.UseGitBash &&
            !pauseOptionalTools && cells.Any(c => c.OmniView == dashboard);
        dashboard.Terminal.SetBusy(true);
        try
        {
            if (!Current()) return;
            // Move only an automatic Git Bash assignment. Manual tiles remain owned
            // by their user even when the optional tools are reloaded.
            var previous = cells.FirstOrDefault(c => c.Surface.Lease != null &&
                c.Panel.Assignments.TryGetValue(c.Index, out var a) && a.DefaultTool == DefaultToolKind.GitBash);
            List<WindowInfo> Candidates() => Native.Windows().Where(w => DefaultTools.Matches(DefaultToolKind.GitBash, w) &&
                !HostedWindows().Any(app => app.Handle == w.Handle)).ToList();
            WindowInfo? window = previous?.Surface.Lease?.Window;
            if (window == null)
            {
                var candidates = Candidates();
                if (candidates.Count == 0)
                {
                    DefaultTools.Launch(DefaultToolKind.GitBash);
                    var deadline = DateTime.UtcNow.AddSeconds(10);
                    while (candidates.Count == 0 && DateTime.UtcNow < deadline)
                    {
                        await Task.Delay(200);
                        if (!Current()) return;
                        candidates = Candidates();
                    }
                }
                if (candidates.Count != 1)
                    throw new InvalidOperationException(candidates.Count == 0 ? "Git Bash is not available yet. Retry Open Git Bash." :
                        "Multiple Git Bash windows found. Leave one unassigned Git Bash window open, then retry.");
                window = candidates[0];
            }
            if (!Current()) return;
            dashboard.SelectTerminal();
            if (previous != null) Release(previous, true);
            dashboard.Terminal.Attach(window);
            Refresh();
            Status.Text = "Git Bash is docked in Omni's Terminal tab.";
        }
        catch (Exception error)
        {
            if (Current()) dashboard.Terminal.ShowError(error.Message);
        }
        finally
        {
            openingTerminals.Remove(dashboard);
            if (cells.Any(c => c.OmniView == dashboard)) dashboard.Terminal.SetBusy(false);
        }
    }

    IReadOnlyDictionary<uint, string> AssignedApplications()
    {
        return HostedWindows().Where(app => Native.IsWindow(app.Handle))
            .Select(app => { Native.GetWindowThreadProcessId(app.Handle, out var pid); return (pid, app.Title); })
            .Where(a => a.pid != 0).GroupBy(a => a.pid)
            .ToDictionary(g => g.Key, g => string.Join(" / ", g.Select(a => a.Title).Distinct()));
    }

    void AttachOmniTool(Cell cell, string? image = null)
    {
        if (cell.OmniView != null)
        {
            cell.OmniView!.Start();
            UpdateWatchButton();
            Status.Text = "Omni dashboard is running in Tools 02.";
            return;
        }
        Release(cell, true);
        var view = new OmniDashboardView(image, AssignedApplications);
        cell.OmniView = view;
        view.Terminal.OpenRequested += async () =>
        {
            pauseOptionalTools = false;
            DefaultGitBash.IsChecked = true;
            await OpenOmniTerminalAsync(view);
        };
        view.Terminal.Changed += () => FilterChanged(this, null!);
        view.StateChanged += UpdateWatchButton;
        ((Grid)cell.Surface.Parent).Children.Add(view);
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.ExpandAction.IsEnabled = true;
        cell.Panel.Assignments[cell.Index] = new Assignment
        {
            ProcessName = "omni-monitor",
            Title = "Omni dashboard",
            DefaultTool = DefaultToolKind.Omni
        };
        try
        {
            cell.OmniView!.Start();
            UpdateWatchButton();
            Status.Text = "Omni dashboard is running in Tools 02.";
        }
        catch
        {
            Release(cell, true);
            throw;
        }
    }

    void Attach(Cell cell, WindowInfo window)
    {
        foreach (var view in cells.Select(c => c.OmniView).OfType<OmniDashboardView>())
            if (view.Terminal.Window?.Handle == window.Handle) view.Terminal.Release();
        var other = cells.FirstOrDefault(c => c.Surface.Lease?.Window.Handle == window.Handle);
        if (other == cell)
            return;
        if (other != null)
            Release(other, true);
        Release(cell, true);
        cell.Surface.Visibility = Visibility.Visible;
        cell.Surface.UpdateLayout();
        try
        {
            cell.Surface.Attach(window);
            cell.Panel.Assignments[cell.Index] = new()
            {
                ProcessName = window.ProcessName,
                Title = window.Title
            };
            cell.Hint.Visibility = Visibility.Collapsed;
            cell.ExpandAction.IsEnabled = true;
            UpdateLabel(cell);
            Status.Text = $"Hosted {window.Title}. Use Release to return it to the desktop.";
        }
        catch
        {
            cell.Surface.Visibility = Visibility.Collapsed;
            throw;
        }

        FilterChanged(this, null!);
    }

    void TogglePlayer(Cell cell)
    {
        if (!IsOccupied(cell))
            return;

        if (expandedCells.ContainsKey(cell))
        {
            ReturnPlayer(cell);
            return;
        }

        var home = (Grid)cell.Tile.Parent;
        var placeholder = new Border
        {
            BorderBrush = cell.Tile.BorderBrush,
            BorderThickness = cell.Tile.BorderThickness,
            Margin = cell.Tile.Margin,
            Background = new SolidColorBrush(Color.FromRgb(20, 30, 44)),
            ToolTip = "Double-click to return this player to its tile.",
            Child = new TextBlock
            {
                Text = $"{CellTitle(cell)}\nOpen in a separate panel\nDouble-click to return",
                Foreground = Brushes.LightSteelBlue,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12),
                HorizontalAlignment = HorizontalAlignment.Center
            }
        };
        Grid.SetRow(placeholder, cell.Index / cell.Panel.Columns);
        Grid.SetColumn(placeholder, cell.Index % cell.Panel.Columns);
        placeholder.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
                Guard(() => ReturnPlayer(cell));
        };

        var panelWindow = new Window
        {
            Title = CellTitle(cell) + " · Panel",
            Owner = this,
            Width = Math.Clamp(ActualWidth * 0.75, 640, 1400),
            Height = Math.Clamp(ActualHeight * 0.8, 420, 1000),
            MinWidth = 400,
            MinHeight = 280,
            Background = Background,
            Foreground = Foreground,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        expandedCells[cell] = new ExpandedPlayer(panelWindow, home, placeholder);
        DarkTitleBar.Attach(panelWindow);
        panelWindow.Closing += (_, e) =>
        {
            if (expandedCells.ContainsKey(cell))
            {
                // Cancel this close, return the live window first, then close the
                // empty panel. This prevents Windows destroying an owned player.
                e.Cancel = true;
                Dispatcher.BeginInvoke(new Action(() => Guard(() => ReturnPlayer(cell))));
            }
        };
        panelWindow.LocationChanged += (_, _) => ResizeDockedWindows();
        panelWindow.SizeChanged += (_, _) => ResizeDockedWindows();
        panelWindow.StateChanged += (_, _) => Dispatcher.BeginInvoke(new Action(ResizeDockedWindows));
        panelWindow.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Guard(() => ReturnPlayer(cell));
                e.Handled = true;
            }
        };

        try
        {
            home.Children.Remove(cell.Tile);
            home.Children.Add(placeholder);
            Grid.SetRow(cell.Tile, 0);
            Grid.SetColumn(cell.Tile, 0);
            cell.Header.Visibility = Visibility.Collapsed;
            panelWindow.Content = cell.Tile;
            cell.ExpandAction.Header = "_Return to grid";
            panelWindow.Show();
            panelWindow.UpdateLayout();
            cell.Surface.Expand(new WindowInteropHelper(panelWindow).Handle);
        }
        catch
        {
            ReturnPlayer(cell);
            throw;
        }

        Status.Text = $"Opened {CellTitle(cell)} in its own panel. Close the panel to return it to the grid.";
    }

    void ReturnPlayer(Cell cell)
    {
        if (!expandedCells.TryGetValue(cell, out var expanded))
            return;

        if (expanded.Window.Content == cell.Tile)
            expanded.Window.Content = null;
        expanded.Home.Children.Remove(expanded.Placeholder);
        cell.Header.Visibility = Visibility.Visible;
        Grid.SetRow(cell.Tile, cell.Index / cell.Panel.Columns);
        Grid.SetColumn(cell.Tile, cell.Index % cell.Panel.Columns);
        if (!expanded.Home.Children.Contains(cell.Tile))
            expanded.Home.Children.Add(cell.Tile);
        UpdateLayout();
        cell.Surface.ReturnToGrid();
        expandedCells.Remove(cell);
        cell.ExpandAction.Header = "_Expand";
        expanded.Window.Close();
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.Surface.ResizeAttachedWindow();
        Status.Text = "Returned to the grid. Assignments and panel sizes are unchanged.";
    }

    void ReturnAllPlayers()
    {
        foreach (var cell in expandedCells.Keys.ToList())
            ReturnPlayer(cell);
    }

    void ReturnPlayersClick(object sender, RoutedEventArgs e) => Guard(ReturnAllPlayers);

    void ResizeDockedWindows()
    {
        if (WindowState == WindowState.Minimized)
            return;

        Guard(() =>
        {
            foreach (var view in cells.Select(c => c.OmniView).OfType<OmniDashboardView>())
                view.Terminal.Reconcile();
            foreach (var cell in cells.Where(c => c.Surface.Lease is { IsNativeDock: true } or { KeepPassive: true } || expandedCells.ContainsKey(c)))
            {
                if (Window.GetWindow(cell.Tile)?.WindowState != WindowState.Minimized)
                    cell.Surface.ResizeAttachedWindow();
            }
        });
    }

    void PanelSelected(object s, SelectionChangedEventArgs e)
    {
        var i = PanelChoice.SelectedIndex;
        if (i < 0 || i >= profile.Panels.Count)
            return;
        ColumnsChoice.SelectedItem = profile.Panels[i].Columns;
        RowsChoice.SelectedItem = profile.Panels[i].Rows;
    }

    void ApplyGrid(object s, RoutedEventArgs e) => Guard(() =>
    {
        var i = PanelChoice.SelectedIndex;
        if (i < 0) return;
        int columns = (int)ColumnsChoice.SelectedItem;
        int rows = (int)RowsChoice.SelectedItem;
        var panel = profile.Panels[i];
        if (panel.Columns == columns && panel.Rows == rows) return;
        CaptureWeights();
        layoutGeneration++;
        var layout = panelLayouts[panel];
        int capacity = columns * rows;
        int released = 0;
        // Keep surviving cells, their HWND anchors, leases, dashboards and popouts.
        foreach (var cell in cells.Where(c => c.Panel == panel && c.Index >= capacity).ToList())
        {
            if (IsOccupied(cell)) released++;
            Release(cell, true);
            layout.Grid.Children.Remove(cell.Tile);
            cell.Surface.Dispose();
            cells.Remove(cell);
        }
        panel.Columns = columns;
        panel.Rows = rows;
        foreach (int key in panel.Assignments.Keys.Where(k => k >= capacity).ToList()) panel.Assignments.Remove(key);
        while (layout.Grid.RowDefinitions.Count > rows) layout.Grid.RowDefinitions.RemoveAt(layout.Grid.RowDefinitions.Count - 1);
        while (layout.Grid.RowDefinitions.Count < rows) layout.Grid.RowDefinitions.Add(new RowDefinition());
        while (layout.Grid.ColumnDefinitions.Count > columns) layout.Grid.ColumnDefinitions.RemoveAt(layout.Grid.ColumnDefinitions.Count - 1);
        while (layout.Grid.ColumnDefinitions.Count < columns) layout.Grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int index = 0; index < capacity; index++)
        {
            var cell = cells.FirstOrDefault(c => c.Panel == panel && c.Index == index);
            if (cell == null) { CreateCell(panel, index, layout.Grid); continue; }
            UIElement tile = expandedCells.TryGetValue(cell, out var expanded) ? expanded.Placeholder : cell.Tile;
            Grid.SetRow(tile, index / columns);
            Grid.SetColumn(tile, index % columns);
        }
        cells.Sort((a, b) => a.Panel == b.Panel ? a.Index.CompareTo(b.Index) : profile.Panels.IndexOf(a.Panel).CompareTo(profile.Panels.IndexOf(b.Panel)));
        layout.Title.Text = $"{panel.Name}  /  {columns} columns \u00d7 {rows} rows";
        UpdateLayout();
        ResizeDockedWindows();
        Refresh();
        QueueOptionalTools();
        Status.Text = released == 0 ? "Grid updated. Attached applications and popouts preserved." :
            $"Grid updated. Released {released} application(s) from removed slots; other assignments preserved.";
    });
    void AddPanel(object s, RoutedEventArgs e) => Guard(() =>
    {
        if (profile.Panels.Count >= 6)
            throw new InvalidOperationException("Maximum six panels.");
        CaptureWeights();
        profile.Panels.Add(new()
        {
            Name = $"Panel {profile.Panels.Count + 1}",
            Columns = 1,
            Rows = 2,
            Weight = 1
        });
        Build();
        Refresh();
    });
    void RemovePanel(object s, RoutedEventArgs e) => Guard(() =>
    {
        if (profile.Panels.Count == 1)
            return;
        var i = PanelChoice.SelectedIndex;
        if (i < 0)
            return;
        CaptureWeights();
        ReleaseEvery(false);
        profile.Panels.RemoveAt(i);
        Build();
        Refresh();
    });
    void ScreenshotLayout(object s, RoutedEventArgs e) => Guard(() =>
    {
        ReleaseEvery(false);
        profile = new();
        profilePath = null;
        Build();
        Refresh();
    });
    void LargeLayout(object s, RoutedEventArgs e) => Guard(() =>
    {
        ReleaseEvery(false);
        profile = new()
        {
            Name = "Players 2×6 + Tools 1×4",
            Panels = new()
            {
                new()
                {
                    Name = "Players",
                    Columns = 2,
                    Rows = 6,
                    Weight = 3
                },
                new()
                {
                    Name = "Tools",
                    Columns = 1,
                    Rows = 4,
                    Weight = 1
                }
            }
        };
        Build();
        Refresh();
    });
    void SaveProfile(object s, RoutedEventArgs e) => Guard(() => SaveProfileCore(false));
    void SaveProfileAs(object s, RoutedEventArgs e) => Guard(() => SaveProfileCore(true));
    void SaveProfileCore(bool saveAs)
    {
        CaptureWeights();
        Directory.CreateDirectory(Profiles.Folder);
        if (saveAs || profilePath == null)
        {
            var dialog = new SaveFileDialog { InitialDirectory = Profiles.Folder,
                Filter = "Workspace profile (*.json)|*.json", FileName = profilePath == null ? "workspace.json" : Path.GetFileName(profilePath) };
            if (dialog.ShowDialog(this) != true) return;
            profilePath = dialog.FileName;
        }
        Profiles.Save(profilePath, profile);
        Status.Text = $"Saved {profilePath}";
    }
    void ExitApp(object s, RoutedEventArgs e) => Close();
    Window OptionsDialog(string title, StackPanel content) => new Window {
        Title = title, Owner = this, Width = 390, SizeToContent = SizeToContent.Height,
        ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Background = Background, Foreground = Foreground, Content = content };
    void RenameProfile(object s, RoutedEventArgs e)
    {
        var body = new StackPanel { Margin = new Thickness(15) };
        body.Children.Add(new TextBlock { Text = "Profile name" });
        var name = new TextBox { Text = profile.Name }; body.Children.Add(name);
        var dialog = OptionsDialog("Rename profile", body);
        var save = new Button { Content = "Rename", IsDefault = true };
        save.Click += (_, _) => { if (string.IsNullOrWhiteSpace(name.Text)) return;
            profile.Name = name.Text.Trim(); ProfileName.Text = profile.Name;
            ActiveProfile.Text = "Profile: " + profile.Name; dialog.Close(); };
        body.Children.Add(save); dialog.ShowDialog();
    }
    void ConfigurePanels(object s, RoutedEventArgs e)
    {
        var body = new StackPanel { Margin = new Thickness(15) };
        var choose = new ComboBox { ItemsSource = profile.Panels.Select(p => p.Name).ToList() };
        var columns = new ComboBox { ItemsSource = Enumerable.Range(1, 6) };
        var rows = new ComboBox { ItemsSource = Enumerable.Range(1, 6) };
        foreach (var pair in new[] { ("Panel", choose), ("Columns", columns), ("Rows", rows) })
        { body.Children.Add(new TextBlock { Text = pair.Item1 }); body.Children.Add(pair.Item2); }
        choose.SelectionChanged += (_, _) => { int i = choose.SelectedIndex; if (i < 0) return;
            PanelChoice.SelectedIndex = i; columns.SelectedItem = profile.Panels[i].Columns; rows.SelectedItem = profile.Panels[i].Rows; };
        choose.SelectedIndex = Math.Max(0, PanelChoice.SelectedIndex);
        var dialog = OptionsDialog("Configure panels", body);
        var apply = new Button { Content = "Apply grid", IsDefault = true };
        apply.Click += (_, _) => { PanelChoice.SelectedIndex = choose.SelectedIndex;
            ColumnsChoice.SelectedItem = columns.SelectedItem; RowsChoice.SelectedItem = rows.SelectedItem;
            ApplyGrid(this, new RoutedEventArgs()); };
        body.Children.Add(apply);
        var done = new Button { Content = "Close", IsCancel = true }; body.Children.Add(done);
        dialog.ShowDialog();
    }
    void OpenProfile(object s, RoutedEventArgs e) => Guard(() =>
    {
        Directory.CreateDirectory(Profiles.Folder);
        var dialog = new OpenFileDialog
        {
            InitialDirectory = Profiles.Folder,
            Filter = "Workspace profile (*.json)|*.json"
        };
        if (dialog.ShowDialog(this) != true)
            return;
        var loaded = Profiles.Load(dialog.FileName);
        ReleaseEvery(false);
        profile = loaded;
        profilePath = dialog.FileName;
        Build();
        Refresh();
        Status.Text = "Profile loaded. Click Restore assignments to attach matching running applications.";
    });
    void RestoreAssignments(object s, RoutedEventArgs e) => Guard(() =>
    {
        Refresh();
        int attached = 0, missing = 0;
        var errors = new List<string>();
        foreach (var c in cells)
        {
            if (IsOccupied(c) || !c.Panel.Assignments.TryGetValue(c.Index, out var a))
                continue;
            if (a.DefaultTool is { } disabledTool && !DefaultTools.Enabled(profile, disabledTool))
                continue;
            if (a.DefaultTool == DefaultToolKind.Omni)
            {
                try
                {
                    AttachOmniTool(c);
                    attached++;
                }
                catch (Exception error)
                {
                    c.Panel.Assignments[c.Index] = a;
                    errors.Add(error.Message);
                }
                continue;
            }
            var matches = windows.Where(w =>
                (a.DefaultTool is { } tool ? DefaultTools.Matches(tool, w) :
                    w.ProcessName.Equals(a.ProcessName, StringComparison.OrdinalIgnoreCase) && w.Title == a.Title) &&
                !cells.Any(x => x.Surface.Lease?.Window.Handle == w.Handle)).ToList();
            if (matches.Count != 1)
            {
                missing++;
                continue;
            }

            try
            {
                if (a.DefaultTool is { } tool)
                    AttachDefaultTool(c, matches[0], tool);
                else
                    Attach(c, matches[0]);
                attached++;
            }
            catch (Exception ex)
            {
                c.Panel.Assignments[c.Index] = a;
                UpdateLabel(c);
                errors.Add(ex.Message);
            }
        }

        Status.Text = $"Restored {attached}; unavailable or ambiguous: {missing}; failed: {errors.Count}. " + string.Join("; ", errors.Distinct());
        pauseOptionalTools = false;
        omniAutoPaused = false;
        foreach (var view in cells.Select(c => c.OmniView).OfType<OmniDashboardView>())
            view.Terminal.ResumeAutomaticLoading();
        QueueOptionalTools();
    });

    internal void CaptureMenuPreview()
    {
        FileMenu.IsSubmenuOpen = true;
        ProfilesMenu.IsSubmenuOpen = true;
        Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Render);
        try
        {
            var popup = (System.Windows.Controls.Primitives.Popup)ProfilesMenu.Template.FindName("PART_Popup", ProfilesMenu);
            var child = (FrameworkElement)popup.Child;
            child.UpdateLayout();
            if (child.ActualWidth < 100 || child.ActualHeight < 80) throw new Exception("Profile submenu did not open.");
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(child.ActualWidth), (int)Math.Ceiling(child.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            image.Render(child);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(Path.GetTempPath(), "stallworth-profile-menu-preview.png"));
            png.Save(file);
        }
        finally { ProfilesMenu.IsSubmenuOpen = false; FileMenu.IsSubmenuOpen = false; }

        var header = (DockPanel)((DockPanel)cells[0].Tile.Child).Children[0];
        var menu = header.ContextMenu;
        menu.PlacementTarget = header;
        menu.IsOpen = true;
        try
        {
            menu.UpdateLayout();
            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Render);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),
                (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(menu);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(Path.GetTempPath(), "stallworth-tile-menu-preview.png"));
            encoder.Save(stream);
        }
        finally
        {
            menu.IsOpen = false;
        }
    }

    internal void RunPictureInPictureSmokeTest(WindowInfo fixture)
    {
        var cell = cells.Single(c => c.Panel.Name == "Tools" && c.Index == 0);
        long originalExtended = (long)Native.GetStyle(fixture.Handle, -20);
        var hostHandle = new WindowInteropHelper(this).Handle;
        long hostExtended = (long)Native.GetStyle(hostHandle, -20);
        Native.Check(Native.SetWindowPos(fixture.Handle, -1, 0, 0, 0, 0, 0x0213));
        long pictureExtended = (long)Native.GetStyle(fixture.Handle, -20);

        nint Message(uint message, nint wParam = 0, nint lParam = 0)
        {
            if (Native.SendMessageTimeout(fixture.Handle, message, wParam, lParam, 2, 1000, out var result) == 0)
                throw new Exception("PiP fixture did not respond to an input message.");
            return result;
        }

        try
        {
            Attach(cell, fixture with
            {
                ProcessName = "firefox",
                Title = "Picture-in-Picture"
            });
            var lease = cell.Surface.Lease ?? throw new Exception("PiP assignment failed.");
            if (!lease.IsNativeDock || Native.GetAncestor(fixture.Handle, 2) != fixture.Handle ||
                Native.GetParent(fixture.Handle) == cell.Surface.Handle)
                throw new Exception("PiP must retain its top-level native window instead of becoming a child.");
            var originalPiPStyle = Native.GetStyle(fixture.Handle, -16);
            long extended = (long)Native.GetStyle(fixture.Handle, -20);
            if (!lease.KeepPassive || (extended & Native.ExTopmost) != 0 || (extended & Native.ExNoActivate) == 0)
                throw new Exception("PiP did not become passive while hosted.");
            if (((long)Native.GetStyle(hostHandle, -20) & Native.ExTopmost) != (hostExtended & Native.ExTopmost))
                throw new Exception("Hosting PiP promoted the workspace's topmost state.");

            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            cell.Surface.ResizeAttachedWindow();
            var beforePlacement = Message(0x8004);
            for (int tick = 0; tick < 20; tick++)
                ResizeDockedWindows();
            if (Message(0x8004) != beforePlacement)
                throw new Exception("Idle PiP ticks still force video placement/frame changes.");

            Native.SetFocus(hostHandle);
            var beforeFocus = Native.GetFocus();
            Native.SendMessageTimeout(cell.Surface.Handle, 0x0021, 0, 0, 2, 1000, out var activation);
            if (activation != 3)
                throw new Exception("PiP mouse activation does not preserve the current active window.");
            Native.SendMessageTimeout(cell.Surface.Handle, 0x0210, 0x0201, 0, 2, 1000, out _);
            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            if (Native.GetFocus() != beforeFocus)
                throw new Exception("A queued PiP focus request stole keyboard focus.");
            if (((IKeyboardInputSink)cell.Surface).TabInto(new TraversalRequest(FocusNavigationDirection.Next)))
                throw new Exception("Keyboard tab navigation was captured by PiP.");

            var clicks = Message(0x8001);
            Message(0x0201, 1, (20 << 16) | 20);
            Message(0x0202, 0, (20 << 16) | 20);
            if (Message(0x8001) != clicks + 1)
                throw new Exception("Passive PiP no longer accepts mouse control messages.");

            // Model a browser reasserting its usual window styles during playback.
            Native.WindowValue(fixture.Handle, -20, (nint)((extended | Native.ExTopmost) & ~Native.ExNoActivate));
            ResizeDockedWindows();
            long reapplied = (long)Native.GetStyle(fixture.Handle, -20);
            if ((reapplied & Native.ExTopmost) != 0 || (reapplied & Native.ExNoActivate) == 0)
                throw new Exception("PiP passive policy was not maintained.");

            TogglePlayer(cell);
            if (Native.GetForegroundWindow() == fixture.Handle || Native.GetStyle(fixture.Handle, -16) != originalPiPStyle)
                throw new Exception("Expanded PiP activated itself or changed its native window style.");
            if ((Native.GetStyle(fixture.Handle, -20).ToInt64() & Native.ExNoActivate) == 0)
                throw new Exception("Expanded PiP lost its passive input policy.");
            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            ResizeDockedWindows();
            var expandedPlacement = Message(0x8004);
            for (int tick = 0; tick < 20; tick++) ResizeDockedWindows();
            if (Message(0x8004) != expandedPlacement)
                throw new Exception("Idle expanded PiP ticks still force video placement/frame changes.");
            var panel = expandedCells[cell].Window;
            panel.Left += 35;
            panel.Width += 60;
            panel.UpdateLayout();
            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            ResizeDockedWindows();
            Native.GetWindowRect(fixture.Handle, out var moved);
            var target = cell.Surface.ScreenBounds();
            if (moved.Left != target.Left || moved.Top != target.Top || moved.Right != target.Right || moved.Bottom != target.Bottom)
                throw new Exception("Expanded PiP did not follow panel movement and resizing.");
            var movedPlacement = Message(0x8004);
            for (int tick = 0; tick < 20; tick++) ResizeDockedWindows();
            if (Message(0x8004) != movedPlacement)
                throw new Exception("Expanded PiP did not settle after resizing.");
            ReturnPlayer(cell);
            Release(cell, true);
            if ((long)Native.GetStyle(fixture.Handle, -20) != pictureExtended)
                throw new Exception("PiP release did not restore its original extended styles and topmost state.");
        }
        finally
        {
            Release(cell, true);
            Native.WindowValue(fixture.Handle, -20, (nint)originalExtended);
            Native.SetWindowPos(fixture.Handle, (originalExtended & Native.ExTopmost) != 0 ? -1 : -2, 0, 0, 0, 0, 0x0213);
        }
    }

    internal void RunPanelResizeSmokeTest(WindowInfo fixture)
    {
        var player = cells.First(c => c.Panel.Name == "Players");
        var tools = profile.Panels.Single(p => p.Name == "Tools");
        var omni = cells.Single(c => c.Panel == tools && c.Index == 1);
        nint extra = Native.CreateWindowEx(0, "button", "Panel resize fixture", 0x00CF0000, 20, 20, 320, 240, 0, 0, 0, 0);
        try
        {
            Attach(player, fixture);
            var lease = player.Surface.Lease;
            var anchor = player.Surface.Handle;
            AttachOmniTool(omni, "omni-resize-no-such-process.exe");
            var dashboard = omni.OmniView!;
            dashboard.Pause();
            TogglePlayer(player);
            var popout = expandedCells[player].Window;
            void ResizeTools(int columns, int rows)
            {
                PanelChoice.SelectedIndex = profile.Panels.IndexOf(tools);
                ColumnsChoice.SelectedItem = columns;
                RowsChoice.SelectedItem = rows;
                ApplyGrid(this, new RoutedEventArgs());
                UpdateLayout();
                if (tools.Columns != columns || tools.Rows != rows || cells.Count(c => c.Panel == tools) != columns * rows)
                    throw new Exception("Tools panel failed to resize.");
                if (!cells.Contains(player) || player.Surface.Lease != lease || player.Surface.Handle != anchor ||
                    expandedCells[player].Window != popout || !popout.IsVisible || omni.OmniView != dashboard || dashboard.IsRunning)
                    throw new Exception("Panel resize changed an application, native anchor, popout or paused dashboard.");
            }
            ResizeTools(1, 4);
            var fourth = cells.Single(c => c.Panel == tools && c.Index == 3);
            Attach(fourth, new(extra, "Panel resize fixture", "fixture"));
            var fourthLease = fourth.Surface.Lease;
            ResizeTools(2, 2);
            if (fourth.Surface.Lease != fourthLease || Grid.GetRow(fourth.Tile) != 1 || Grid.GetColumn(fourth.Tile) != 1)
                throw new Exception("Changing columns lost a surviving Tools application.");
            ResizeTools(1, 3);
            if (fourth.Surface.Lease != null || !Native.IsWindow(extra) || Native.GetParent(extra) != 0 || tools.Assignments.ContainsKey(3))
                throw new Exception("Shrinking Tools did not release only the removed slot.");
            ReturnPlayer(player);
        }
        finally
        {
            Release(player, true);
            Release(omni, true);
            foreach (var cell in cells.Where(c => c.Surface.Lease?.Window.Handle == extra).ToList()) Release(cell, true);
            Native.DestroyWindow(extra);
        }
    }

    internal void RunOptionalToolsSmokeTest(WindowInfo fixture)
    {
        var taskCell = cells.Single(c => c.Panel.Name == "Tools" && c.Index == 1);
        var gitCell = cells.Single(c => c.Panel.Name == "Tools" && c.Index == 2);
        if (!profile.UseOmni || !profile.UseGitBash)
            throw new Exception("Optional tools are not enabled in the default profile.");

        AttachDefaultTool(taskCell, fixture, DefaultToolKind.Omni);
        DefaultOmni.IsChecked = false;
        if (taskCell.Surface.Lease != null || taskCell.Panel.Assignments.ContainsKey(1) || !Native.IsWindow(fixture.Handle))
            throw new Exception("Disabling optional Omni did not release its window safely.");

        Attach(taskCell, fixture);
        DefaultOmni.IsChecked = true;
        DefaultOmni.IsChecked = false;
        if (taskCell.Surface.Lease == null)
            throw new Exception("Disabling an optional tool removed a manual assignment.");
        Release(taskCell, true);

        AttachDefaultTool(gitCell, fixture, DefaultToolKind.GitBash);
        DefaultGitBash.IsChecked = false;
        if (gitCell.Surface.Lease != null || gitCell.Panel.Assignments.ContainsKey(2) || !Native.IsWindow(fixture.Handle))
            throw new Exception("Disabling optional Git Bash did not release its window safely.");

        DefaultOmni.IsChecked = true;
        DefaultGitBash.IsChecked = true;
        ReleaseAll(this, new RoutedEventArgs());
        if (!pauseOptionalTools)
            throw new Exception("Release all did not pause optional default loading.");
        pauseOptionalTools = false;
    }

    internal void RunOmniDockSmokeTest(WindowInfo fixture)
    {
        var cell = cells.Single(c => c.Panel.Name == "Tools" && c.Index == 1);
        AttachOmniTool(cell);
        try
        {
            var view = cell.OmniView!;
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!view.HasSnapshot && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(20);
                Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            }
            if (!view.HasSnapshot || cell.Surface.Lease != null || cell.Panel.Assignments[cell.Index].DefaultTool != DefaultToolKind.Omni)
                throw new Exception("Omni dashboard did not sample the native backend.");
            var assignedCell = cells.First(c => c.Panel.Name == "Players");
            Attach(assignedCell, fixture);
            Native.GetWindowThreadProcessId(fixture.Handle, out var fixturePid);
            view.VerifyFilters(fixturePid);
            UpdateLayout();
            var dashboardPreview = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth), (int)Math.Ceiling(view.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            dashboardPreview.Render(view);
            var dashboardPng = new System.Windows.Media.Imaging.PngBitmapEncoder();
            dashboardPng.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(dashboardPreview));
            using (var file = File.Create(Path.Combine(Path.GetTempPath(), "stallworth-omni-process-preview.png"))) dashboardPng.Save(file);
            Release(assignedCell, true);
            view.VerifyFilters(fixturePid);
            TogglePlayer(cell);
            if (!expandedCells.ContainsKey(cell) || cell.OmniView != view || !view.IsRunning)
                throw new Exception("Expanding Omni replaced the dashboard.");
            ReturnPlayer(cell);
            view.Pause();
            if (view.IsRunning || !view.HasSnapshot) throw new Exception("Pause did not retain the sample.");
            AttachOmniTool(cell);
            if (cell.OmniView != view || !view.IsRunning) throw new Exception("Resume replaced the dashboard.");
            DefaultOmni.IsChecked = false;
            if (cell.OmniView != null || view.IsRunning) throw new Exception("Opt-out did not stop the dashboard.");
        }
        finally { Release(cell, true); DefaultOmni.IsChecked = true; }
    }
    internal void RunOmniTerminalSmokeTest(WindowInfo fixture)
    {
        var omni = cells.First(c => c.Panel.Name == "Tools" && c.Index == 1);
        var git = cells.First(c => c.Panel.Name == "Tools" && c.Index == 2);
        var originalStyle = Native.GetStyle(fixture.Handle, -16);
        var originalOwner = Native.GetStyle(fixture.Handle, -8);
        pauseOptionalTools = false;
        DefaultGitBash.IsChecked = true;
        try
        {
            AttachOmniTool(omni, "omni-terminal-no-such-process.exe");
            var view = omni.OmniView!;
            AttachDefaultTool(git, fixture, DefaultToolKind.GitBash);
            OpenOmniTerminalAsync(view).GetAwaiter().GetResult(); // Existing fixture: no asynchronous launch.
            var terminal = view.Terminal;
            var lease = terminal.Surface.Lease;
            var anchor = terminal.Surface.Handle;
            if (terminal.Window?.Handle != fixture.Handle || git.Surface.Lease != null || git.Panel.Assignments.ContainsKey(git.Index))
                throw new Exception("Automatic Git Bash assignment did not move into Omni's Terminal tab.");
            if (Native.GetParent(fixture.Handle) != anchor || !terminal.IsVisible)
                throw new Exception("Terminal shell is not hosted in its visible native surface.");
            Native.GetWindowThreadProcessId(fixture.Handle, out var pid);
            if (!AssignedApplications().ContainsKey(pid))
                throw new Exception("Nested terminal was omitted from assigned application monitoring.");
            for (int i = 0; i < 3; i++)
            {
                view.SelectProcesses();
                Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                if (Native.IsWindowVisible(fixture.Handle))
                    throw new Exception("Terminal shell covers the Processes tab.");
                view.SelectTerminal();
                Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                if (terminal.Surface.Lease != lease || terminal.Surface.Handle != anchor || !Native.IsWindowVisible(fixture.Handle))
                    throw new Exception($"Tab switching recreated or lost the shell session: same lease={terminal.Surface.Lease == lease}, same anchor={terminal.Surface.Handle == anchor}, visible={Native.IsWindowVisible(fixture.Handle)}, surface visible={terminal.Surface.IsVisible}, terminal visible={terminal.IsVisible}, anchor style=0x{(long)Native.GetStyle(anchor, -16):X}, shell style=0x{(long)Native.GetStyle(fixture.Handle, -16):X}, parent=0x{Native.GetParent(fixture.Handle):X}, size={terminal.Surface.ActualWidth}x{terminal.Surface.ActualHeight}.");
            }
            TogglePlayer(omni);
            ReturnPlayer(omni);
            if (terminal.Surface.Lease != lease || terminal.Window?.Handle != fixture.Handle)
                throw new Exception("Expanding Omni lost its terminal session.");
            DefaultGitBash.IsChecked = false;
            if (terminal.Window != null || Native.GetStyle(fixture.Handle, -16) != originalStyle || Native.GetStyle(fixture.Handle, -8) != originalOwner)
                throw new Exception("Disabling Git Bash did not restore the nested shell to the desktop.");
            DefaultGitBash.IsChecked = true;
            view.SelectTerminal();
            terminal.Attach(fixture);
            terminal.Release();
            if (!terminal.AutoPaused || !Native.IsWindow(fixture.Handle) || Native.GetParent(fixture.Handle) != originalOwner)
                throw new Exception("Terminal Release did not pause redocking and preserve the shell.");
            terminal.Attach(fixture);
            ReleaseAll(this, new RoutedEventArgs());
            if (!Native.IsWindow(fixture.Handle) || Native.GetStyle(fixture.Handle, -16) != originalStyle || Native.GetStyle(fixture.Handle, -8) != originalOwner)
                throw new Exception("Release all did not safely restore the nested terminal.");
        }
        finally
        {
            Release(omni, true);
            Release(git, true);
            pauseOptionalTools = false;
        }
    }

    internal void RunNativeDockSmokeTest(WindowInfo fixture)
    {
        var dockFixture = fixture with
        {
            ProcessName = "HD-Player"
        };
        Native.GetWindowRect(fixture.Handle, out var originalBounds);
        var originalStyle = Native.GetStyle(fixture.Handle, -16);
        var originalOwner = Native.GetStyle(fixture.Handle, -8);

        Attach(cells[0], dockFixture);
        UpdateLayout();
        var lease = cells[0].Surface.Lease ?? throw new Exception("Native dock assignment failed.");
        if (!lease.IsNativeDock || Native.GetAncestor(fixture.Handle, 2) != fixture.Handle)
            throw new Exception("BlueStacks compatibility path reparented the player.");
        if (((long)Native.GetStyle(fixture.Handle, -16) & ~0x10000000L) != ((long)originalStyle & ~0x10000000L))
            throw new Exception("BlueStacks compatibility path changed window styles.");

        void CheckPosition()
        {
            // Compare with the WPF visual itself, not the native anchor that may
            // still be waiting for its asynchronous HwndHost move.
            var topLeft = cells[0].Surface.PointToScreen(new Point(0, 0));
            var bottomRight = cells[0].Surface.PointToScreen(new Point(cells[0].Surface.ActualWidth, cells[0].Surface.ActualHeight));
            Native.GetWindowRect(fixture.Handle, out var actual);
            var clip = Native.CreateRectRgn(0, 0, 0, 0);
            try
            {
                if (Native.GetWindowRgn(fixture.Handle, clip) == 0 || Native.GetRgnBox(clip, out var visible) == 0)
                    throw new Exception("Native player has no tile clipping region.");
                if (actual.Left + visible.Left != (int)Math.Round(topLeft.X) ||
                    actual.Top + visible.Top != (int)Math.Round(topLeft.Y) ||
                    actual.Left + visible.Right != (int)Math.Round(bottomRight.X) ||
                    actual.Top + visible.Bottom != (int)Math.Round(bottomRight.Y))
                    throw new Exception("Native player's visible rectangle does not match the WPF tile.");
                if (lease.IsExpanded ? visible.Top != 0 : visible.Top <= 0)
                    throw new Exception("BlueStacks controls must be visible in popouts and hidden in the grid.");
            }
            finally
            {
                Native.DeleteObject(clip);
            }
        }

        CheckPosition();
        TogglePlayer(cells[0]);
        CheckPosition();
        if (!Native.IsWindow(fixture.Handle) || cells[0].Surface.Lease != lease)
            throw new Exception("Expanding emulator controls replaced or closed the player.");
        ReturnPlayer(cells[0]);
        CheckPosition();
        SetApplicationsVisible(false);
        UpdateLayout();
        ResizeDockedWindows();
        CheckPosition();
        if (cells[0].Surface.Lease != lease)
            throw new Exception("Collapsing Available Applications changed the native assignment.");
        SetApplicationsVisible(true);
        UpdateLayout();
        ResizeDockedWindows();
        CheckPosition();
        Left += 30;
        UpdateLayout();
        ResizeDockedWindows();
        CheckPosition();

        // Simulate an app moving itself after the host's layout pass. The same
        // reconciliation used by the dispatcher timer must put it back.
        Native.GetWindowRect(fixture.Handle, out var docked);
        Native.Check(Native.SetWindowPos(fixture.Handle, 0, docked.Left + 80, docked.Top + 45, 0, 0, 0x0015));
        ResizeDockedWindows();
        CheckPosition();

        Width += 120;
        Height += 40;
        UpdateLayout();
        ResizeDockedWindows();
        CheckPosition();

        lease.SetDockVisible(false);
        if (Native.IsWindowVisible(fixture.Handle))
            throw new Exception("Hidden native tile left its player visible.");
        lease.SetDockVisible(true);

        TogglePlayer(cells[0]);
        CheckPosition();
        var nativePanel = expandedCells[cells[0]].Window;
        nint FixtureMessage(uint message, nint parameter = 0)
        {
            if (Native.SendMessageTimeout(fixture.Handle, message, parameter, 0, 2, 1000, out var result) == 0)
                throw new Exception($"Native movement fixture message {message:X} timed out.");
            return result;
        }
        var cancelCount = FixtureMessage(0x8006);
        FixtureMessage(0x8007, 0x000A);
        Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
        if (FixtureMessage(0x8006) <= cancelCount)
            throw new Exception("Dragging the expanded app did not cancel its independent move loop.");

        FixtureMessage(0x8005, 1);
        try
        {
            // Force the same asynchronous HwndHost layout path from the crash log.
            nativePanel.Width += 25;
            nativePanel.UpdateLayout();
            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            cells[0].Surface.ResizeAttachedWindow();
            if (cells[0].Surface.PlacementError == null || cells[0].Surface.Lease != lease || !nativePanel.IsVisible)
                throw new Exception("Rejected expanded placement did not preserve the running panel and its lease.");
            Native.GetWindowRect(fixture.Handle, out var rejected);
            var clip = Native.CreateRectRgn(0, 0, 0, 0);
            try
            {
                var target = cells[0].Surface.ScreenBounds();
                if (Native.GetWindowRgn(fixture.Handle, clip) == 0 || Native.GetRgnBox(clip, out var visible) == 0 ||
                    rejected.Left + visible.Left < target.Left || rejected.Top + visible.Top < target.Top ||
                    rejected.Left + visible.Right > target.Right || rejected.Top + visible.Bottom > target.Bottom)
                    throw new Exception("Rejected player placement escaped the wrapper's clipping bounds.");
            }
            finally { Native.DeleteObject(clip); }
        }
        finally { FixtureMessage(0x8005, 0); }
        ResizeDockedWindows();
        CheckPosition();
        if (cells[0].Surface.PlacementError != null)
            throw new Exception("Player did not recover after its independent drag ended.");
        nativePanel.Left += 45;
        nativePanel.Top += 20;
        nativePanel.Width += 100;
        nativePanel.UpdateLayout();
        ResizeDockedWindows();
        CheckPosition();
        nativePanel.Close();
        Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
        CheckPosition();
        if (expandedCells.ContainsKey(cells[0]) || !Native.IsWindow(fixture.Handle))
            throw new Exception("Closing the separate native player panel did not safely return the player.");
        if (Native.GetAncestor(fixture.Handle, 2) != fixture.Handle)
            throw new Exception("Return to grid reparented a native player.");

        Release(cells[0], true);
        // Delayed reconciliation/expand/visibility callbacks cannot reclaim a
        // released native player or crop its restored desktop title bar.
        cancelCount = FixtureMessage(0x8006);
        FixtureMessage(0x8007, 0x000A);
        Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
        if (FixtureMessage(0x8006) != cancelCount)
            throw new Exception("Released app is still having its movement cancelled by Perch.");
        lease.Resize(cells[0].Surface.Handle);
        lease.Expand(cells[0].Surface.Handle, cells[0].Surface.Handle);
        lease.ReturnToGrid(cells[0].Surface.Handle);
        lease.SetDockVisible(false);
        Native.GetWindowRect(fixture.Handle, out var restored);
        if (Native.GetStyle(fixture.Handle, -8) != originalOwner || Native.GetStyle(fixture.Handle, -16) != originalStyle)
            throw new Exception("Native dock release did not restore owner and styles.");
        if (restored.Left != originalBounds.Left || restored.Top != originalBounds.Top || restored.Right != originalBounds.Right || restored.Bottom != originalBounds.Bottom)
            throw new Exception("Native dock release did not restore original bounds.");

        var region = Native.CreateRectRgn(0, 0, 0, 0);
        try
        {
            if (Native.GetWindowRgn(fixture.Handle, region) != 0)
                throw new Exception("Native dock release left a clipping region behind.");
        }
        finally
        {
            Native.DeleteObject(region);
        }
    }

    internal void RunCloseRestorationSmokeTest(WindowInfo fixture)
    {
        var extra = Native.CreateWindowEx(0, "button", "Shutdown restoration fixture", 0x00CF0000, 65, 85, 300, 200, 0, 0, 0, 0);
        if (extra == 0) throw new Exception("Shutdown fixture creation failed.");
        var host = new MainWindow(false) { ShowInTaskbar = false, Opacity = 0 };
        try
        {
            var shape = Native.CreateRectRgn(5, 7, 210, 170);
            if (Native.SetWindowRgn(extra, shape, true) == 0)
            {
                Native.DeleteObject(shape);
                throw new Exception("Shutdown fixture custom region failed.");
            }
            var apps = new[] { fixture with { ProcessName = "HD-Player" }, new WindowInfo(extra, "Shutdown fixture", "HD-Player") };
            var originals = apps.Select(app =>
            {
                Native.GetWindowRect(app.Handle, out var bounds);
                return (Style: Native.GetStyle(app.Handle, -16), Extended: Native.GetStyle(app.Handle, -20),
                    Owner: Native.GetStyle(app.Handle, -8), Visible: Native.IsWindowVisible(app.Handle), Bounds: bounds);
            }).ToArray();
            host.Show();
            host.UpdateLayout();
            host.Attach(host.cells[0], apps[0]);
            host.Attach(host.cells[1], apps[1]);
            host.TogglePlayer(host.cells[0]);
            // An expanded app can alter its own chrome, then refuse grid placement.
            // Closing must release it directly and still restore the second app.
            Native.Style(fixture.Handle, (long)originals[0].Style & ~(Native.Caption | Native.ThickFrame));
            Native.WindowValue(fixture.Handle, -20, (nint)((long)originals[0].Extended | Native.ExNoActivate));
            if (Native.SendMessageTimeout(fixture.Handle, 0x8005, 1, 0, 2, 1000, out _) == 0)
                throw new Exception("Enable shutdown placement rejection failed.");
            host.Close();
            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            if (host.IsVisible || host.expandedCells.Count != 0)
                throw new Exception("Host close did not detach its expanded app: " + host.Status.Text);
            for (int i = 0; i < apps.Length; i++)
            {
                var app = apps[i];
                var original = originals[i];
                Native.GetWindowRect(app.Handle, out var bounds);
                if (!Native.IsWindow(app.Handle) || Native.GetStyle(app.Handle, -16) != original.Style ||
                    Native.GetStyle(app.Handle, -20) != original.Extended || Native.GetStyle(app.Handle, -8) != original.Owner ||
                    Native.IsWindowVisible(app.Handle) != original.Visible || !bounds.Equals(original.Bounds))
                    throw new Exception("Host close did not restore original app frame, ownership, bounds, and visibility.");
                var region = Native.CreateRectRgn(0, 0, 0, 0);
                var expected = Native.CreateRectRgn(5, 7, 210, 170);
                try
                {
                    int kind = Native.GetWindowRgn(app.Handle, region);
                    if (i == 0 ? kind != 0 : kind == 0 || !Native.EqualRgn(region, expected))
                        throw new Exception("Host close left a cropped title bar or lost the original app region.");
                }
                finally { Native.DeleteObject(region); Native.DeleteObject(expected); }
            }
        }
        finally
        {
            Native.SendMessageTimeout(fixture.Handle, 0x8005, 0, 0, 2, 1000, out _);
            if (host.IsVisible) host.Close();
            Native.DestroyWindow(extra);
        }
    }

    internal void RunSmokeTest(WindowInfo fixture)
    {
        Attach(cells[0], fixture);
        UpdateLayout();
        var testLease = cells[0].Surface.Lease ?? throw new Exception("WPF host attach failed.");

        // Exercise native hit testing and first-click activation without moving
        // the user's mouse or sending input to their running applications.
        nint Message(nint target, uint message, nint wParam = 0, nint lParam = 0)
        {
            if (Native.SendMessageTimeout(target, message, wParam, lParam, 2, 1000, out var result) == 0)
                throw new Exception($"Native test message {message:X} timed out or failed.");
            return result;
        }

        if (Message(cells[0].Surface.Handle, 0x0084) != 1)
            throw new Exception("Native surface is mouse-transparent.");
        if (Message(cells[0].Surface.Handle, 0x0021) != 1)
            throw new Exception("First click would not activate the native surface.");

        var movesBefore = Message(fixture.Handle, 0x8002);
        var clicksBefore = Message(fixture.Handle, 0x8001);
        Message(fixture.Handle, 0x0200, 0, (20 << 16) | 20); // WM_MOUSEMOVE
        Message(fixture.Handle, 0x0201, 1, (20 << 16) | 20); // WM_LBUTTONDOWN
        Message(fixture.Handle, 0x0202, 0, (20 << 16) | 20); // WM_LBUTTONUP
        if (Message(fixture.Handle, 0x8001) != clicksBefore + 1 || Message(fixture.Handle, 0x8002) <= movesBefore)
            throw new Exception("Hosted native button did not receive mouse input.");

        var assignments = profile.Panels[0].Assignments.Count;
        var tools = cells.First(c => c.Panel != cells[0].Panel);
        var originalAnchor = cells[0].Surface.Handle;
        TogglePlayer(cells[0]);
        var playerPanel = expandedCells[cells[0]].Window;
        if (cells[0].Header.Visibility != Visibility.Collapsed)
            throw new Exception("Popout still shows the duplicate tile title/menu strip.");
        if (!testLease.IsExpanded || !playerPanel.IsVisible || Window.GetWindow(cells[0].Tile) != playerPanel)
            throw new Exception("Player did not open in its own popout panel.");
        if (cells[0].Surface.Handle != originalAnchor || Grid.GetColumnSpan(cells[0].Tile) != 1 || Grid.GetRowSpan(cells[0].Tile) != 1)
            throw new Exception("Opening a player panel rebuilt its native anchor or changed the grid spans.");
        if (((long)Native.GetStyle(fixture.Handle, -16) & Native.Child) != 0)
            throw new Exception("Expanded player is not a native top-level window.");
        if (Native.GetStyle(fixture.Handle, -8) != new WindowInteropHelper(playerPanel).Handle)
            throw new Exception("Expanded player does not belong to its individual panel.");
        if (tools.Tile.Visibility != Visibility.Visible)
            throw new Exception("Expanding a player hid the tools panel.");

        nint secondPlayer = Native.CreateWindowEx(0, "button", "Second test player", 0x00CF0000, 20, 20, 320, 240, 0, 0, 0, 0);
        if (secondPlayer == 0)
            throw new Exception("Second player fixture creation failed.");
        try
        {
            Attach(cells[1], new(secondPlayer, "Second test player", "fixture"));
            TogglePlayer(cells[1]);
            if (expandedCells.Count != 2 || !testLease.IsExpanded || !expandedCells[cells[1]].Window.IsVisible)
                throw new Exception("Players cannot expand independently.");
            if (cells.Any(c => c.Tile.Visibility != Visibility.Visible))
                throw new Exception("Opening an individual player panel hid another tile.");

            expandedCells[cells[1]].Window.Close();
            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            if (cells[1].Header.Visibility != Visibility.Visible)
                throw new Exception("Closing a popout did not restore the slim grid header.");
            if (expandedCells.ContainsKey(cells[1]) || expandedCells.Count != 1 || !Native.IsWindow(secondPlayer))
                throw new Exception("Closing one panel affected another player or closed its app.");
            if (Native.GetParent(secondPlayer) != cells[1].Surface.Handle || Grid.GetColumn(cells[1].Tile) != 1)
                throw new Exception("The second player did not return to its original tile.");
            Release(cells[1], true);
        }
        finally
        {
            Release(cells[1], true);
            Native.DestroyWindow(secondPlayer);
        }

        var expandedClicksBefore = Message(fixture.Handle, 0x8001);
        Message(fixture.Handle, 0x0201, 1, (20 << 16) | 20);
        Message(fixture.Handle, 0x0202, 0, (20 << 16) | 20);
        if (Message(fixture.Handle, 0x8001) != expandedClicksBefore + 1)
            throw new Exception("Expanded player did not receive mouse input.");

        var expandedWidth = cells[0].Surface.ActualWidth;
        Width += 80;
        Left += 10;
        UpdateLayout();
        ReturnPlayer(cells[0]);
        if (cells[0].Header.Visibility != Visibility.Visible)
            throw new Exception("Return did not restore the slim grid header.");
        if (testLease.IsExpanded || Grid.GetColumnSpan(cells[0].Tile) != 1 || Grid.GetRowSpan(cells[0].Tile) != 1)
            throw new Exception("Return did not restore the tile dimensions.");
        if (cells[0].Surface.Handle != originalAnchor)
            throw new Exception("Return recreated the native anchor.");
        if (cells[0].Surface.ActualWidth >= expandedWidth || profile.Panels[0].Assignments.Count != assignments)
            throw new Exception("Return did not preserve the grid and assignments.");
        if (cells.Any(c => c.Tile.Visibility != Visibility.Visible))
            throw new Exception("Return left a thumbnail hidden.");

        TogglePlayer(cells[0]);
        Release(cells[0], false);
        if (expandedCells.Count != 0 || Native.GetParent(fixture.Handle) != 0)
            throw new Exception("Release from expanded view did not restore the window.");
        LargeLayout(this, new RoutedEventArgs());
        UpdateLayout();
        if (cells.Count != 16)
            throw new Exception("Large preset cell count failed.");
        AddPanel(this, new RoutedEventArgs());
        UpdateLayout();
        if (profile.Panels.Count != 3)
            throw new Exception("Add panel failed.");
        PanelChoice.SelectedIndex = 2;
        RemovePanel(this, new RoutedEventArgs());
        UpdateLayout();
        if (profile.Panels.Count != 2)
            throw new Exception("Remove panel failed.");
        PanelChoice.SelectedIndex = 0;
        ColumnsChoice.SelectedItem = 1;
        RowsChoice.SelectedItem = 4;
        ApplyGrid(this, new RoutedEventArgs());
        UpdateLayout();
        if (cells.Count != 8)
            throw new Exception("Apply grid failed.");
        Attach(cells[0], fixture);
        UpdateLayout();
        TogglePlayer(cells[0]);
        Close();
        if (Native.GetParent(fixture.Handle) != 0)
            throw new Exception("Host close did not restore foreign window.");
    }

    internal void RestoreAppsBeforeExit()
    {
        closing = true;
        pauseOptionalTools = true;
        layoutGeneration++;
        dockSyncTimer.Stop();
        ReleaseEvery(false);
    }

    void OnClosing(object? s, CancelEventArgs e)
    {
        try
        {
            RestoreAppsBeforeExit();
        }
        catch (Exception ex)
        {
            e.Cancel = true;
            closing = false;
            dockSyncTimer.Start();
            Status.Text = "Could not release an application; close cancelled. " + ex.Message;
        }
    }
}




