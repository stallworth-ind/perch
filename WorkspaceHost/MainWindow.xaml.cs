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
    bool confirmingClose;
    internal Func<bool>? ConfirmClose { get; set; }
    int layoutGeneration;
    bool roostAutoPaused;
    string? profilePath;
    bool RoostRunning => cells.Any(c => c.RoostView?.IsRunning == true);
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
        public object? ToolLaunch { get; set; }
        public string StartingToolName { get; set; } = "Git Bash";
        public TeamTimerView? TimerView { get; set; }
        public EntertainmentView? EntertainmentView { get; set; }
        public MusicTileView? MusicView { get; set; }
        public CalculatorTileView? CalculatorView { get; set; }
        public MovieTileView? MovieView { get; set; }
        public ChatTileView? ChatView { get; set; }
        public AuthenticatorTileView? AuthenticatorView { get; set; }
        public BrowserTileView? BrowserView { get; set; }
        public RoostDashboardView? RoostView
        {
            get; set;
        }
    }

    static bool IsOccupied(Cell cell) => cell.CalculatorView != null || cell.EntertainmentView != null || cell.ToolLaunch != null || cell.Surface.Lease != null || cell.RoostView != null || cell.TimerView != null || cell.BrowserView != null || cell.MusicView != null || cell.ChatView != null || cell.AuthenticatorView != null || cell.MovieView != null;
    string CellTitle(Cell cell) => cell.ToolLaunch != null ? $"Starting {cell.StartingToolName}..." : cell.RoostView != null ? (RoostRunning ? "Roost dashboard" : "Roost dashboard Â· stopped") :
        cell.AuthenticatorView != null ? "Roost Authenticator" :
        cell.ChatView != null ? "Chat" :
        cell.EntertainmentView != null ? "Entertainment" :
        cell.CalculatorView != null ? "Calculator" :
        cell.MovieView != null ? cell.MovieView.MovieTitle :
        cell.MusicView != null ? "MyTunes" :
        cell.BrowserView != null ? cell.BrowserView.PageTitle :
        cell.TimerView != null ? cell.Panel.Timers[cell.Index].Name : cell.Surface.Lease?.Window.Title ?? "Empty";

    sealed record ExpandedPlayer(Window Window, Grid Home, Border Placeholder);
    public MainWindow() : this(true)
    {
        ConfirmClose = () => MessageBox.Show(this,
            "Are you sure you want to close Perch?\n\nHosted apps will return to the desktop and built-in playback will stop. Save your profile first to keep your latest changes.",
            "Close Perch?", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    internal MainWindow(bool allowOptionalTools)
    {
        this.allowOptionalTools = allowOptionalTools;
        InitializeComponent();
        BindProfileCommands(this);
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
        KeyDown += (_, e) =>
        {
            // Let focused editors and embedded tools handle their own shortcuts first.
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            MenuItem? menu = e.Key switch
            {
                Key.F => FileMenu,
                Key.L => LayoutMenu,
                Key.V => ViewMenu,
                Key.H => HelpMenu,
                _ => null
            };
            if (menu == null) return;
            foreach (var other in new[] { FileMenu, LayoutMenu, ViewMenu, HelpMenu })
                if (other != menu) other.IsSubmenuOpen = false;
            menu.Focus();
            menu.IsSubmenuOpen = true;
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.A && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                e.Handled = true;
                if (e.IsRepeat) return;
                bool show = ApplicationsSidebar.Visibility != Visibility.Visible;
                SetApplicationsVisible(show);
                if (show) Filter.Focus();
                return;
            }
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

    void CloseApplications(object sender, RoutedEventArgs e) => SetApplicationsVisible(false);
    void ToggleApplicationsMenu(object sender, RoutedEventArgs e) => SetApplicationsVisible(ApplicationsVisibility.IsChecked);
    void SetApplicationsVisible(bool visible)
    {
        ApplicationsSidebar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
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

    void ToggleRoostWatch(object sender, RoutedEventArgs e)
    {
        RoostWatchButton.IsEnabled = false;
        try
        {
            if (RoostRunning)
            {
                roostAutoPaused = true;
                foreach (var c in cells) c.RoostView?.Pause();
            }
            else
            {
                roostAutoPaused = false;
                var cell = cells.FirstOrDefault(c => c.RoostView != null);
                if (cell != null) AttachRoostTool(cell);
                else AttachRoostTool(EmptyToolCell(), explicitTool: true);
            }
            if (!closing)
                Status.Text = RoostRunning ? "Roost watch is running." : "Roost watch stopped. Instances are unchanged.";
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
                RoostWatchButton.IsEnabled = true;
                UpdateWatchButton();
            }
        }
    }

    void UpdateWatchButton()
    {
        if (!closing)
        {
            RoostWatchButton.Header = RoostRunning ? "Stop Roost watch" : "Start Roost watch";
            foreach (var cell in cells.Where(c => c.RoostView != null))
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
        foreach (var cell in cells)
        {
            if (cell.EntertainmentView != null)
                report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: built-in Entertainment; selectedTab={cell.Panel.Entertainment[cell.Index].SelectedTab}; attachedPiP={cell.Surface.Lease != null}");
            if (cell.CalculatorView != null || cell.MovieView != null || cell.AuthenticatorView != null || cell.ChatView != null || cell.MusicView != null)
            {
                report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: built-in {(cell.CalculatorView != null ? "Calculator" : cell.MovieView != null ? "MyMovies" : cell.AuthenticatorView != null ? "authenticator" : cell.ChatView != null ? "chat" : "MyTunes")}");
                continue;
            }
            if (cell.BrowserView != null)
            {
                report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: built-in browser; zoom={cell.Panel.Browsers[cell.Index].Zoom:P0}");
                continue;
            }
            if (cell.TimerView != null)
            {
                report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: timer {cell.Panel.Timers[cell.Index].Name}");
                continue;
            }
            if (cell.RoostView != null)
            {
                report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: Roost dashboard; running={RoostRunning}; source=native Roost DLL");
                continue;
            }
            var lease = cell.Surface.Lease;
            if (lease == null)
            {
                if (cell.ToolLaunch != null)
                    report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: starting {cell.StartingToolName}");
                else if (cell.Panel.Assignments.TryGetValue(cell.Index, out var saved))
                    report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: waiting for saved assignment; process={saved.ProcessName}; title={saved.Title}; tool={saved.DefaultTool}");
                else if (cell.EntertainmentView == null)
                    report.AppendLine($"{cell.Panel.Name}, tile {cell.Index + 1}: no attached window");
                continue;
            }
            var input = Native.InputState(lease.Window.Handle);
            report.AppendLine($"  Native input: active=0x{input.Active:X}; focus=0x{input.Focus:X}; capture=0x{input.Capture:X}; independent activation={lease.KeepIndependentActivation}");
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

    }

    void Release(Cell cell, bool forget)
    {
        cell.ToolLaunch = null;
        if (expandedCells.ContainsKey(cell))
        {
            // Restore the desktop window before dismantling its wrapper. Going
            // through a grid resize can fail while the app is in a native move loop.
            cell.Surface.Release();
            ReturnPlayer(cell);
        }
        if (cell.EntertainmentView != null)
        {
            cell.EntertainmentView.Dispose();
            var parent = (Grid)cell.EntertainmentView.Parent;
            parent.Children.Remove(cell.EntertainmentView);
            parent.RowDefinitions.Clear();
            Grid.SetRow(cell.Surface, 0);
            cell.EntertainmentView = null;
        }
        if (cell.RoostView != null)
        {
            roostAutoPaused = true;
            cell.RoostView.Dispose();
            ((Grid)cell.RoostView.Parent).Children.Remove(cell.RoostView);
            cell.RoostView = null;

        }
        if (cell.BrowserView != null)
        {
            var view = cell.BrowserView;
            cell.BrowserView = null;
            view.Dispose();
            ((Grid)view.Parent).Children.Remove(view);
        }
        if (cell.AuthenticatorView != null)
        {
            cell.AuthenticatorView.Dispose();
            ((Grid)cell.AuthenticatorView.Parent).Children.Remove(cell.AuthenticatorView);
            cell.AuthenticatorView = null;
        }
        if (cell.ChatView != null)
        {
            cell.ChatView.Dispose();
            ((Grid)cell.ChatView.Parent).Children.Remove(cell.ChatView);
            cell.ChatView = null;
        }
        if (cell.CalculatorView != null)
        {
            ((Grid)cell.CalculatorView.Parent).Children.Remove(cell.CalculatorView);
            cell.CalculatorView = null;
        }
        if (cell.MovieView != null)
        {
            cell.MovieView.Dispose();
            ((Grid)cell.MovieView.Parent).Children.Remove(cell.MovieView);
            cell.MovieView = null;
        }
        if (cell.MusicView != null)
        {
            cell.MusicView.Dispose();
            ((Grid)cell.MusicView.Parent).Children.Remove(cell.MusicView);
            cell.MusicView = null;
        }
        if (cell.TimerView != null)
        {
            cell.TimerView.Dispose();
            ((Grid)cell.TimerView.Parent).Children.Remove(cell.TimerView);
            cell.TimerView = null;
        }
        cell.Surface.Release();
        cell.ExpandAction.IsEnabled = false;
        cell.Surface.Visibility = Visibility.Collapsed;
        cell.Hint.Visibility = Visibility.Visible;
        if (forget)
        {
            cell.Panel.Assignments.Remove(cell.Index);
            cell.Panel.Timers.Remove(cell.Index);
            cell.Panel.Browsers.Remove(cell.Index);
            cell.Panel.Music.Remove(cell.Index);
            cell.Panel.Entertainment.Remove(cell.Index);
            cell.Panel.Movies.Remove(cell.Index);
            cell.Panel.Calculators.Remove(cell.Index);
            cell.Panel.Chats.Remove(cell.Index);
            cell.Panel.Authenticators.Remove(cell.Index);
        }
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
            cell.Panel.Entertainment.ContainsKey(cell.Index) ? "Entertainment - saved" :
            cell.Panel.Calculators.ContainsKey(cell.Index) ? "Calculator - saved" :
            cell.Panel.Movies.ContainsKey(cell.Index) ? "MyMovies - saved" :
            cell.Panel.Authenticators.ContainsKey(cell.Index) ? "Roost Authenticator - saved" :
            cell.Panel.Chats.ContainsKey(cell.Index) ? "Chat - saved" :
            cell.Panel.Browsers.ContainsKey(cell.Index) ? "Web browser - saved" :
            cell.Panel.Timers.TryGetValue(cell.Index, out var timer) ? timer.Name + " Â· timer" :
            cell.Panel.Assignments.TryGetValue(cell.Index, out var a) ? a.Title + " Â· waiting" : "Empty");
    }

    void Build()
    {
        pauseOptionalTools = false;
        layoutGeneration++;
        ReleaseEvery(false);
        roostAutoPaused = false;
        foreach (var c in cells)
            c.Surface.Dispose();
        cells.Clear();
        expandedCells.Clear();
        panelLayouts.Clear();
        Workspace.Children.Clear();
        panelFrames.Clear();
        ProfileName.Text = profile.Name;
        ActiveProfile.Text = "Profile: " + profile.Name;
        syncingToolOptions = true;
        DefaultRoost.IsChecked = profile.UseRoost;
        DefaultGitBash.IsChecked = profile.UseGitBash;
        syncingToolOptions = false;
        double totalWeight = profile.Panels.Sum(p => p.Weight);
        double offset = 0;
        foreach (var panel in profile.Panels)
        {
            if (panel.X == null)
            {
                panel.X = offset;
                panel.Y = 0;
                panel.Width = panel.Weight / totalWeight;
                panel.Height = 1;
            }
            offset += panel.Weight / totalWeight;
            CreatePanel(panel);
        }
        UpdateEmptyWorkspace();
        ArrangePanels();

        PanelChoice.ItemsSource = profile.Panels.Select(p => p.Name).ToList();
        PanelChoice.SelectedIndex = 0;
        QueueOptionalTools();
    }

    readonly Dictionary<PanelProfile, Border> panelFrames = new();

    void WorkspaceSizeChanged(object sender, SizeChangedEventArgs e) => ArrangePanels();

    void ArrangePanels()
    {
        foreach (var (panel, frame) in panelFrames)
        {
            frame.Width = Math.Max(1, Workspace.ActualWidth * panel.Width);
            frame.Height = Math.Max(1, Workspace.ActualHeight * panel.Height);
            Canvas.SetLeft(frame, Math.Clamp(panel.X ?? 0, 0, Math.Max(0, 1 - panel.Width)) * Workspace.ActualWidth);
            Canvas.SetTop(frame, Math.Clamp(panel.Y, 0, Math.Max(0, 1 - panel.Height)) * Workspace.ActualHeight);
        }
        ResizeDockedWindows();
    }

    void UpdateEmptyWorkspace() => EmptyWorkspace.Visibility = profile.Panels.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    void SelectPanel(PanelProfile panel)
    {
        PanelChoice.SelectedIndex = profile.Panels.IndexOf(panel);
        // Bring the selected panel above overlapping panels.
        foreach (var frame in panelFrames.Values) Canvas.SetZIndex(frame, 0);
        Canvas.SetZIndex(panelFrames[panel], 1);
        ResizeDockedWindows();
    }

    Native.Rect[] PanelOcclusions(Cell cell, WindowSurface? surface = null)
    {
        if (expandedCells.ContainsKey(cell) || !panelFrames.TryGetValue(cell.Panel, out var own)) return Array.Empty<Native.Rect>();
        var bounds = (surface ?? cell.Surface).ScreenBounds();
        return panelFrames.Values.Where(frame => frame != own && frame.IsVisible &&
                (Canvas.GetZIndex(frame) > Canvas.GetZIndex(own) ||
                 (Canvas.GetZIndex(frame) == Canvas.GetZIndex(own) && Workspace.Children.IndexOf(frame) > Workspace.Children.IndexOf(own))))
            .Select(frame =>
            {
                var top = frame.PointToScreen(new Point());
                var bottom = frame.PointToScreen(new Point(frame.ActualWidth, frame.ActualHeight));
                return new Native.Rect { Left = (int)Math.Floor(top.X), Top = (int)Math.Floor(top.Y),
                    Right = (int)Math.Ceiling(bottom.X), Bottom = (int)Math.Ceiling(bottom.Y) };
            }).Where(r => r.Left < bounds.Right && r.Right > bounds.Left && r.Top < bounds.Bottom && r.Bottom > bounds.Top).ToArray();
    }

    void CreatePanel(PanelProfile panel)
    {
        var frame = new Border { BorderBrush = Brushes.SlateGray, BorderThickness = new Thickness(1), Background = Background };
        panelFrames[panel] = frame;
        Workspace.Children.Add(frame);
        var shell = new Grid();
        frame.Child = shell;
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition());
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
        var header = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(30, 42, 59)) };
        shell.Children.Add(header);
        var close = new Button { Content = "X", ToolTip = "Close panel and release its applications", Padding = new Thickness(6, 0, 6, 0) };
        DockPanel.SetDock(close, Dock.Right); header.Children.Add(close);
        close.Click += (_, _) => { SelectPanel(panel); RemovePanel(this, new RoutedEventArgs()); };
        var configure = new Button { Content = "Configure", Padding = new Thickness(6, 0, 6, 0) };
        DockPanel.SetDock(configure, Dock.Right); header.Children.Add(configure);
        configure.Click += (_, _) => { SelectPanel(panel); ConfigurePanels(this, new RoutedEventArgs()); };
        var title = new TextBlock { Text = $"{panel.Name}  /  {panel.Columns} columns x {panel.Rows} rows", Margin = new Thickness(6), TextTrimming = TextTrimming.CharacterEllipsis };
        var move = new System.Windows.Controls.Primitives.Thumb { Cursor = Cursors.SizeAll, ToolTip = "Drag to move panel" };
        var dragVisual = new FrameworkElementFactory(typeof(Border));
        dragVisual.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        move.Template = new ControlTemplate(typeof(System.Windows.Controls.Primitives.Thumb))
        {
            VisualTree = dragVisual
        };
        var titleArea = new Grid(); titleArea.Children.Add(title); titleArea.Children.Add(move); header.Children.Add(titleArea);
        move.DragStarted += (_, _) => SelectPanel(panel);
        move.DragDelta += (_, e) =>
        {
            if (Workspace.ActualWidth <= 0 || Workspace.ActualHeight <= 0) return;
            panel.X = Math.Clamp((panel.X ?? 0) + e.HorizontalChange / Workspace.ActualWidth, 0, Math.Max(0, 1 - panel.Width));
            panel.Y = Math.Clamp(panel.Y + e.VerticalChange / Workspace.ActualHeight, 0, Math.Max(0, 1 - panel.Height));
            ArrangePanels();
        };
        // A transparent background makes the entire title a drag target.

        panel.EnsurePanes();
        var grid = new Grid(); Grid.SetRow(grid, 2); shell.Children.Add(grid);
        panelLayouts[panel] = (grid, title);
        for (int r = 0; r < panel.Rows; r++) grid.RowDefinitions.Add(new RowDefinition());
        for (int c = 0; c < panel.Columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < panel.Capacity; i++) CreateCell(panel, i, grid);
        ConfigureDividers(panel);
        var resize = new System.Windows.Controls.Primitives.Thumb { Width = 18, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.SizeNWSE, ToolTip = "Drag to resize panel" };
        Grid.SetRow(resize, 3); shell.Children.Add(resize);
        resize.DragStarted += (_, _) => SelectPanel(panel);
        resize.DragDelta += (_, e) =>
        {
            if (Workspace.ActualWidth <= 0 || Workspace.ActualHeight <= 0) return;
            double maxWidth = 1 - (panel.X ?? 0), maxHeight = 1 - panel.Y;
            panel.Width = Math.Clamp(panel.Width + e.HorizontalChange / Workspace.ActualWidth, Math.Min(220 / Workspace.ActualWidth, maxWidth), maxWidth);
            panel.Height = Math.Clamp(panel.Height + e.VerticalChange / Workspace.ActualHeight, Math.Min(150 / Workspace.ActualHeight, maxHeight), maxHeight);
            ArrangePanels();
        };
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
        var timerAction = new MenuItem { Header = "Add _timer...", ToolTip = "Add a named visual countdown in this tile." };
        options.Items.Add(expand);
        options.Items.Add(assign);
        options.Items.Add(timerAction);
        var browserAction = new MenuItem { Header = "Add _web browser", ToolTip = "Browse directly in this tile, with page scrolling and zoom." };
        options.Items.Add(browserAction);
        var entertainmentAction = new MenuItem { Header = "Add _Entertainment (PIP / MyTunes / MyMovies)" };
        options.Items.Add(entertainmentAction);
        var calculatorAction = new MenuItem { Header = "Add _calculator" };
        options.Items.Add(calculatorAction);
        var chatAction = new MenuItem { Header = "Add _chat" };
        options.Items.Add(chatAction);
        var roostAction = new MenuItem { Header = "Launch _Roost dashboard" };
        var gitAction = new MenuItem { Header = "Launch _Git Bash" };
        options.Items.Add(roostAction); options.Items.Add(gitAction);
        options.Items.Add(new Separator { Style = (Style)FindResource("TileMenuSeparator") });
        options.Items.Add(release);
        var closeTabSeparator = new Separator { Style = (Style)FindResource("TileMenuSeparator"), Visibility = Visibility.Collapsed };
        var closeTab = new MenuItem { Header = "Close tab", ToolTip = "Close tab and release its contents", Visibility = Visibility.Collapsed };
        options.Items.Add(closeTabSeparator);
        options.Items.Add(closeTab);
        var optionsButton = new Button
        {
            Content = "\u22EF",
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
        closeTab.Click += (_, _) => Guard(() =>
        {
            int paneIndex = panel.PaneIndex(cell.Index);
            if (paneIndex < 0) return;
            var pane = panel.Panes[paneIndex];
            if (!pane.EnableTabs || pane.TabOrder.Count <= 1) return;
            Release(cell, true);
            pane.TabOrder.Remove(cell.Index);
            if (pane.SelectedTab == cell.Index) pane.SelectedTab = pane.TabOrder[0];
            panel.SyncTabSummary(); ConfigurePanelTabs(panel); UpdateLayout(); ResizeDockedWindows();
        });
        surface.PanelOcclusions = () => PanelOcclusions(cell);
        calculatorAction.Click += (_, _) => Guard(() => AddCalculator(cell));
        chatAction.Click += (_, _) => Guard(() => AddChat(cell));
        entertainmentAction.Click += (_, _) => Guard(() => AddEntertainment(cell));
        browserAction.Click += (_, _) => Guard(() =>
        {
            if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for the browser.");
            cell.Panel.Browsers[cell.Index] = new BrowserTile();
            AttachBrowser(cell);
        });
        roostAction.Click += (_, _) => Guard(() =>
        {
            if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for Roost.");
            AttachRoostTool(cell, explicitTool: true);
        });
        gitAction.Click += async (_, _) =>
        {
            try { await LaunchGitBashAsync(cell); }
            catch (Exception error) { if (!closing) Status.Text = error.Message; }
        };
        surface.PlacementFailed += _ => Status.Text = $"{label.Text}: app movement interrupted; restoring its position. Drag the Perch panel's title bar to move it.";
        cells.Add(cell);
        UpdateLabel(cell);
        if (panel.Entertainment.ContainsKey(i)) AttachEntertainment(cell);
        if (panel.Timers.ContainsKey(i)) AttachTimer(cell);
        if (panel.Browsers.ContainsKey(i)) AttachBrowser(cell);
        if (panel.Music.ContainsKey(i)) AttachMusic(cell);
        if (panel.Calculators.ContainsKey(i)) AttachCalculator(cell);
        if (panel.Movies.ContainsKey(i)) AttachMovie(cell);
        if (panel.Chats.ContainsKey(i)) AttachChat(cell);
        if (panel.Authenticators.ContainsKey(i)) AttachNativeAuthenticator(cell);
        options.Opened += (_, _) =>
        {
            int paneIndex = panel.PaneIndex(cell.Index);
            var pane = paneIndex >= 0 ? panel.Panes[paneIndex] : null;
            closeTab.Visibility = closeTabSeparator.Visibility = pane?.EnableTabs == true ? Visibility.Visible : Visibility.Collapsed;
            closeTab.IsEnabled = pane?.TabOrder.Count > 1;
            release.IsEnabled = IsOccupied(cell) || cell.Panel.Calculators.ContainsKey(cell.Index) || cell.Panel.Entertainment.ContainsKey(cell.Index) || cell.Panel.Movies.ContainsKey(cell.Index) || cell.Panel.Authenticators.ContainsKey(cell.Index) || cell.Panel.Chats.ContainsKey(cell.Index) || cell.Panel.Assignments.ContainsKey(cell.Index) || cell.Panel.Music.ContainsKey(cell.Index) || cell.Panel.Timers.ContainsKey(cell.Index) || cell.Panel.Browsers.ContainsKey(cell.Index);
            browserAction.IsEnabled = !IsOccupied(cell);
            entertainmentAction.IsEnabled = !IsOccupied(cell);
            calculatorAction.IsEnabled = !IsOccupied(cell);
            chatAction.IsEnabled = !IsOccupied(cell);
            roostAction.IsEnabled = !IsOccupied(cell);
            gitAction.IsEnabled = !IsOccupied(cell);
            timerAction.IsEnabled = !IsOccupied(cell) || cell.TimerView != null;
            timerAction.Header = cell.TimerView != null ? "Edit _timer..." : "Add _timer...";
            assign.IsEnabled = WindowList.SelectedItem is WindowInfo;
            expand.ToolTip = expand.IsEnabled ? "Open this tile in its own resizable panel." : "Assign an app or add a tool to this tile first.";
            assign.ToolTip = assign.IsEnabled ? "Assign the selected sidebar application to this tile." : "Select an application in the sidebar first.";
            release.ToolTip = cell.CalculatorView != null ? "Remove Calculator from this tile." : cell.EntertainmentView != null ? "Return PIP to the desktop, stop media playback, and remove Entertainment." : cell.MovieView != null ? "Stop playback and remove MyMovies from the tile." : cell.AuthenticatorView != null ? "Remove this authenticator tile. The encrypted vault and accounts are retained." : cell.ChatView != null ? "Remove this chat tile and its conversations from the layout." : cell.BrowserView != null ? "Close this browser and remove it from the tile." : cell.TimerView != null ? "Remove this timer from the tile." : cell.RoostView != null ? "Stop Roost dashboard and clear this tile." :
                release.IsEnabled ? "Return the app to the desktop and clear this assignment." : "No app is assigned to this tile.";
        };
        expand.Click += (_, _) => Guard(() => TogglePlayer(cell));
        timerAction.Click += (_, _) => Guard(() => ConfigureTeamTimer(cell));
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
        profile.UseRoost = DefaultRoost.IsChecked == true;
        profile.UseGitBash = DefaultGitBash.IsChecked == true;
        roostAutoPaused = false;
        pauseOptionalTools = false;

        foreach (var cell in cells)
        {
            if (cell.Panel.Assignments.TryGetValue(cell.Index, out var assignment) &&
                !assignment.ExplicitTool && assignment.DefaultTool is { } tool && !DefaultTools.Enabled(profile, tool))
                Release(cell, true);
        }
        Refresh();
        QueueOptionalTools();
    });

    void LoadOptionalTools(object sender, RoutedEventArgs e)
    {
        roostAutoPaused = false;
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
        if (loadingOptionalTools || closing || !allowOptionalTools || pauseOptionalTools || cells.Any(c => c.ToolLaunch != null))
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
                // Roost's Terminal is reserved for applications dropped by the user.
                if (tool == DefaultToolKind.GitBash && cells.Any(c => c.RoostView != null))
                    continue;
                var cell = cells.FirstOrDefault(c => c.Panel.Name.Equals("Tools", StringComparison.OrdinalIgnoreCase) &&
                    c.Index == DefaultTools.Slot(tool) && c.Panel.IsSelectedSlot(c.Index));
                if (cell == null)
                    continue;
                if (cell.Panel.Calculators.ContainsKey(cell.Index) || cell.Panel.Movies.ContainsKey(cell.Index) || cell.Panel.Authenticators.ContainsKey(cell.Index) || cell.Panel.Chats.ContainsKey(cell.Index) || cell.Panel.Music.ContainsKey(cell.Index) || cell.Panel.Timers.ContainsKey(cell.Index) || cell.Panel.Browsers.ContainsKey(cell.Index) ||
                    (cell.Panel.Assignments.TryGetValue(cell.Index, out var explicitAssignment) && explicitAssignment.ExplicitTool)) continue;
                if (tool == DefaultToolKind.Roost && cell.RoostView != null)
                {
                    if (!roostAutoPaused)
                        AttachRoostTool(cell);
                    continue;
                }
                // Explicit assignments, including saved ones, always take priority.
                if (IsOccupied(cell) ||
                    (cell.Panel.Assignments.TryGetValue(cell.Index, out var saved) && saved.DefaultTool == null))
                {
                    if (tool == DefaultToolKind.Roost && cell.RoostView == null)
                        messages.Add("Tools 02 has a manual assignment. Release it and click Load optional tools to dock Roost.");
                    continue;
                }

                try
                {
                    if (tool == DefaultToolKind.Roost)
                    {
                        if (!roostAutoPaused)
                            AttachRoostTool(cell);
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

    void AttachDefaultTool(Cell cell, WindowInfo window, DefaultToolKind tool, bool explicitTool = false)
    {
        Attach(cell, window);
        cell.Panel.Assignments[cell.Index].DefaultTool = tool;
        cell.Panel.Assignments[cell.Index].ExplicitTool = explicitTool;
    }

    IEnumerable<WindowInfo> HostedWindows() => cells.Select(c => c.Surface.Lease?.Window)
        .Concat(cells.Select(c => c.RoostView?.Terminal.Window)).OfType<WindowInfo>();

    void AttachRoostTerminal(RoostDashboardView dashboard, WindowInfo window)
    {
        if (dashboard.Terminal.Window != null) return;
        foreach (var view in cells.Select(c => c.RoostView).OfType<RoostDashboardView>())
            if (view.Terminal.Window?.Handle == window.Handle) view.Terminal.Release();
        var previous = cells.FirstOrDefault(c => c.Surface.Lease?.Window.Handle == window.Handle);
        if (previous != null) Release(previous, true);
        dashboard.SelectTerminal();
        dashboard.Terminal.Attach(window);
        Refresh();
        Status.Text = $"Hosted {window.Title} in Roost's Terminal tab.";
    }

    IReadOnlyDictionary<uint, string> AssignedApplications()
    {
        return HostedWindows().Where(app => Native.IsWindow(app.Handle))
            .Select(app => { Native.GetWindowThreadProcessId(app.Handle, out var pid); return (pid, app.Title); })
            .Where(a => a.pid != 0).GroupBy(a => a.pid)
            .ToDictionary(g => g.Key, g => string.Join(" / ", g.Select(a => a.Title).Distinct()));
    }

    void AttachRoostTool(Cell cell, string? image = null, bool explicitTool = false)
    {
        if (cell.RoostView != null)
        {
            cell.RoostView!.Start();
            UpdateWatchButton();
            Status.Text = $"Roost dashboard is running in {cell.Panel.Name}, tile {cell.Index + 1:00}.";
            return;
        }
        Release(cell, true);
        var view = new RoostDashboardView(image, AssignedApplications);
        cell.RoostView = view;
        view.Terminal.Surface.PanelOcclusions = () => PanelOcclusions(cell, view.Terminal.Surface);
        view.Terminal.AttachRequested += window => Guard(() => AttachRoostTerminal(view, window));
        view.Terminal.Changed += () => FilterChanged(this, null!);
        view.StateChanged += UpdateWatchButton;
        ((Grid)cell.Surface.Parent).Children.Add(view);
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.ExpandAction.IsEnabled = true;
        cell.Panel.Assignments[cell.Index] = new Assignment
        {
            ProcessName = "roost-monitor",
            Title = "Roost dashboard",
            DefaultTool = DefaultToolKind.Roost,
            ExplicitTool = explicitTool
        };
        try
        {
            cell.RoostView!.Start();
            UpdateWatchButton();
            Status.Text = $"Roost dashboard is running in {cell.Panel.Name}, tile {cell.Index + 1:00}.";
        }
        catch
        {
            Release(cell, true);
            throw;
        }
    }

    void AddBrowserTool(object sender, RoutedEventArgs e) => Guard(() =>
    {
        var cell = EmptyToolCell();
        cell.Panel.Browsers[cell.Index] = new BrowserTile();
        AttachBrowser(cell);
        Status.Text = "Browser added. Enter an address or search; use zoom for small tiles, or Expand for more room.";
    });

    void AttachBrowser(Cell cell, string? userDataFolder = null)
    {
        var settings = cell.Panel.Browsers[cell.Index];
        Release(cell, true);
        cell.Panel.Browsers[cell.Index] = settings;
        var view = new BrowserTileView(settings, userDataFolder);
        cell.BrowserView = view;
        view.TitleChanged += () => { if (cell.BrowserView == view) UpdateLabel(cell); };
        ((Grid)cell.Surface.Parent).Children.Add(view);
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.ExpandAction.IsEnabled = true;
        UpdateLabel(cell);
    }

    void AddNativeAuthenticator(Cell cell)
    {
        if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for Roost Authenticator.");
        cell.Panel.Authenticators[cell.Index] = new AuthenticatorTile();
        AttachNativeAuthenticator(cell);
    }

    void AttachNativeAuthenticator(Cell cell, Roost.Authenticator.AuthenticatorVault? testVault = null)
    {
        var settings = cell.Panel.Authenticators[cell.Index];
        Release(cell, true);
        cell.Panel.Authenticators[cell.Index] = settings;
        cell.AuthenticatorView = new AuthenticatorTileView(testVault);
        ((Grid)cell.Surface.Parent).Children.Add(cell.AuthenticatorView);
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.ExpandAction.IsEnabled = true;
        UpdateLabel(cell);
    }

    void AddChatTool(object sender, RoutedEventArgs e) => Guard(() => AddChat(EmptyToolCell()));

    void AddChat(Cell cell)
    {
        if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for chat.");
        cell.Panel.Chats[cell.Index] = new ChatTile();
        AttachChat(cell);
    }

    void AttachChat(Cell cell)
    {
        var settings = cell.Panel.Chats[cell.Index];
        Release(cell, true);
        cell.Panel.Chats[cell.Index] = settings;
        cell.ChatView = new ChatTileView(settings);
        ((Grid)cell.Surface.Parent).Children.Add(cell.ChatView);
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.ExpandAction.IsEnabled = true;
        UpdateLabel(cell);
    }

    void AddMovieTool(object sender, RoutedEventArgs e) => Guard(() => OpenEntertainment(2));

    void AddMovie(Cell cell)
    {
        if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for MyMovies.");
        cell.Panel.Movies[cell.Index] = new MovieTile();
        AttachMovie(cell);
    }

    void AttachMovie(Cell cell)
    {
        var settings = cell.Panel.Movies[cell.Index];
        Release(cell, true);
        cell.Panel.Movies[cell.Index] = settings;
        var view = new MovieTileView(settings);
        cell.MovieView = view;
        view.TitleChanged += () => { if (cell.MovieView == view) UpdateLabel(cell); };
        ((Grid)cell.Surface.Parent).Children.Add(view);
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.ExpandAction.IsEnabled = true;
        UpdateLabel(cell);
    }

    void AddMusicTool(object sender, RoutedEventArgs e) => Guard(() => OpenEntertainment(1));

    void AddMusic(Cell cell)
    {
        if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for music.");
        cell.Panel.Music[cell.Index] = new MusicTile();
        AttachMusic(cell);
    }

    void AttachMusic(Cell cell)
    {
        var settings = cell.Panel.Music[cell.Index];
        Release(cell, true);
        cell.Panel.Music[cell.Index] = settings;
        cell.MusicView = new MusicTileView(settings);
        ((Grid)cell.Surface.Parent).Children.Add(cell.MusicView);
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.ExpandAction.IsEnabled = true;
        UpdateLabel(cell);
    }

    void AttachTimer(Cell cell)
    {
        var settings = cell.Panel.Timers[cell.Index];
        Release(cell, true);
        cell.Panel.Timers[cell.Index] = settings;
        var view = new TeamTimerView(settings);
        cell.TimerView = view;
        view.EditRequested += () => Guard(() => ConfigureTeamTimer(cell));
        ((Grid)cell.Surface.Parent).Children.Add(view);
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.ExpandAction.IsEnabled = true;
        UpdateLabel(cell);
    }

    void ConfigureTeamTimer(Cell cell)
    {
        if (IsOccupied(cell) && cell.TimerView == null)
            throw new InvalidOperationException("Choose an empty tile for the timer.");
        var settings = cell.Panel.Timers.GetValueOrDefault(cell.Index) ?? new TeamTimer();
        var body = new StackPanel { Margin = new Thickness(15) };
        body.Children.Add(new TextBlock { Text = "Timer name" });
        var name = new TextBox { Text = settings.Name };
        body.Children.Add(name);
        body.Children.Add(new TextBlock { Text = "Duration (hours:minutes:seconds)", Margin = new Thickness(0, 10, 0, 0) });
        var duration = new TextBox { Text = $"{settings.DurationSeconds / 3600:00}:{settings.DurationSeconds / 60 % 60:00}:{settings.DurationSeconds % 60:00}" };
        body.Children.Add(duration);
        var presets = new WrapPanel();
        foreach (int minutes in new[] { 5, 15, 30, 60 })
        {
            int value = minutes;
            var preset = new Button { Content = $"{minutes} min", Padding = new Thickness(7, 3, 7, 3) };
            preset.Click += (_, _) => duration.Text = $"{value / 60:00}:{value % 60:00}:00";
            presets.Children.Add(preset);
        }
        body.Children.Add(presets);
        var error = new TextBlock { Foreground = Brushes.LightSalmon, TextWrapping = TextWrapping.Wrap };
        body.Children.Add(error);
        var dialog = OptionsDialog("Timer", body);
        DarkTitleBar.Attach(dialog);
        var save = new Button { Content = "Save timer", IsDefault = true };
        save.Click += (_, _) =>
        {
            var parts = duration.Text.Trim().Split(':');
            if (string.IsNullOrWhiteSpace(name.Text) || name.Text.Trim().Length > 100 || parts.Length != 3 ||
                !int.TryParse(parts[0], out int hours) || hours is < 0 or > 168 ||
                !int.TryParse(parts[1], out int minutes) || minutes is < 0 or > 59 ||
                !int.TryParse(parts[2], out int seconds) || seconds is < 0 or > 59 ||
                hours * 3600 + minutes * 60 + seconds is < 1 or > 604800)
            {
                error.Text = "Enter a timer name (up to 100 characters) and a duration from 00:00:01 to 168:00:00.";
                return;
            }
            int total = hours * 3600 + minutes * 60 + seconds;
            settings.Name = name.Text.Trim();
            if (settings.DurationSeconds != total) { settings.DurationSeconds = total; settings.Reset(); }
            cell.Panel.Timers[cell.Index] = settings;
            if (cell.TimerView != null) { cell.TimerView.RefreshSettings(); UpdateLabel(cell); }
            else AttachTimer(cell);
            dialog.DialogResult = true;
        };
        body.Children.Add(save);
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        body.Children.Add(cancel);
        dialog.ShowDialog();
    }

    void Attach(Cell cell, WindowInfo window)
    {
        if (cell.EntertainmentView != null)
        {
            if (!window.IsPictureInPicture) throw new InvalidOperationException("Assign a browser Picture-in-Picture window to Entertainment.");
            var previous = cells.FirstOrDefault(c => c != cell && c.Surface.Lease?.Window.Handle == window.Handle);
            if (previous != null) Release(previous, true);
            cell.EntertainmentView.Select(0);
            cell.Surface.Visibility = Visibility.Visible;
            cell.Surface.UpdateLayout();
            cell.Surface.Attach(window);
            cell.Panel.Entertainment[cell.Index].PictureInPicture = new Assignment { ProcessName = window.ProcessName, Title = window.Title };
            cell.EntertainmentView.RefreshPane();
            FilterChanged(this, null!);
            return;
        }
        foreach (var view in cells.Select(c => c.RoostView).OfType<RoostDashboardView>())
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
            cell.Surface.QueueGameActivation();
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
        if (cell.ToolLaunch != null) return;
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
        int paneIndex = Math.Max(0, cell.Panel.PaneIndex(cell.Index));
        Grid.SetRow(placeholder, paneIndex / cell.Panel.Columns);
        Grid.SetColumn(placeholder, paneIndex % cell.Panel.Columns);
        placeholder.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
                Guard(() => ReturnPlayer(cell));
        };

        var panelWindow = new Window
        {
            Title = CellTitle(cell) + " Â· Panel",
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
        var popoutContent = new DockPanel();
        var returnButton = new Button
        {
            Content = "Return to grid",
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(4),
            Padding = new Thickness(10, 3, 10, 3),
            ToolTip = "Return this panel to its tile while keeping the app or browser session open."
        };
        System.Windows.Automation.AutomationProperties.SetName(returnButton, "Return to grid");
        returnButton.Click += (_, _) => Guard(() => ReturnPlayer(cell));
        DockPanel.SetDock(returnButton, Dock.Top);
        popoutContent.Children.Add(returnButton);
        expandedCells[cell] = new ExpandedPlayer(panelWindow, home, placeholder);
        BindProfileCommands(panelWindow);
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
            cell.Tile.Margin = new Thickness(1);
            popoutContent.Children.Add(cell.Tile);
            panelWindow.Content = popoutContent;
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

        // Detach from the popout's toolbar container before reusing the live tile.
        if (cell.Tile.Parent is DockPanel popoutContent)
            popoutContent.Children.Remove(cell.Tile);
        expanded.Window.Content = null;
        expanded.Home.Children.Remove(expanded.Placeholder);
        cell.Header.Visibility = Visibility.Visible;
        int paneIndex = Math.Max(0, cell.Panel.PaneIndex(cell.Index));
        Grid.SetRow(cell.Tile, paneIndex / cell.Panel.Columns);
        Grid.SetColumn(cell.Tile, paneIndex % cell.Panel.Columns);
        if (!expanded.Home.Children.Contains(cell.Tile))
            expanded.Home.Children.Add(cell.Tile);
        UpdateLayout();
        cell.Surface.ReturnToGrid();
        expandedCells.Remove(cell);
        ConfigurePanelTabs(cell.Panel);
        cell.ExpandAction.Header = "_Expand";
        expanded.Window.Close();
        cell.Surface.QueueGameActivation();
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

    void RefreshPanelsClick(object sender, RoutedEventArgs e) => Guard(RefreshPanelScreens);

    void RefreshPanelScreens()
    {
        UpdateLayout();
        int refreshed = 0;
        var errors = new List<string>();
        foreach (var cell in cells.Where(c => c.Surface.Lease != null && c.Surface.IsVisible &&
            Window.GetWindow(c.Tile)?.WindowState != WindowState.Minimized))
        {
            try
            {
                cell.Surface.RefreshAttachedWindow();
                refreshed++;
            }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception)
            {
                errors.Add($"{CellTitle(cell)}: {error.Message}");
            }
        }
        Status.Text = errors.Count > 0
            ? $"Refreshed {refreshed} panel screens. " + string.Join("; ", errors)
            : $"Refreshed {refreshed} panel screens.";
    }

    void ResizeDockedWindows()
    {
        // Independent games do not inherit minimize/restore from a Perch owner.
        foreach (var cell in cells.Where(c => c.Surface.Lease is { KeepIndependentActivation: true }))
        {
            var wrapper = Window.GetWindow(cell.Tile);
            cell.Surface.Lease!.SetDockVisible(cell.Surface.IsVisible && wrapper is { IsVisible: true } &&
                wrapper.WindowState != WindowState.Minimized && WindowState != WindowState.Minimized);
        }
        if (WindowState == WindowState.Minimized)
            return;

        Guard(() =>
        {
            foreach (var view in cells.Select(c => c.RoostView).OfType<RoostDashboardView>())
                view.Terminal.Reconcile();
            foreach (var cell in cells.Where(c => c.Surface.Lease != null))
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
        if (panelFrames.TryGetValue(profile.Panels[i], out var selected))
        {
            foreach (var frame in panelFrames.Values) Canvas.SetZIndex(frame, 0);
            Canvas.SetZIndex(selected, 1);
            ResizeDockedWindows();
        }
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
        panel.EnsurePanes();
        var removedSlots = panel.Panes.Skip(columns * rows).SelectMany(pane => pane.TabOrder).ToHashSet();
        int released = 0;
        // Keep surviving cells, their HWND anchors, leases, dashboards and popouts.
        foreach (var cell in cells.Where(c => c.Panel == panel && removedSlots.Contains(c.Index)).ToList())
        {
            if (IsOccupied(cell)) released++;
            Release(cell, true);
            layout.Grid.Children.Remove(cell.Tile);
            cell.Surface.Dispose();
            cells.Remove(cell);
        }
        panel.Columns = columns;
        panel.Rows = rows;
        while (panel.Panes.Count > columns * rows) panel.Panes.RemoveAt(panel.Panes.Count - 1);
        while (panel.Panes.Count < columns * rows) panel.AddPane();
        panel.SyncTabSummary();
        int capacity = panel.Capacity;
        foreach (var cell in cells.Where(c => c.Panel == panel && c.Index >= capacity).ToList())
        {
            Release(cell, true); layout.Grid.Children.Remove(cell.Tile); cell.Surface.Dispose(); cells.Remove(cell);
        }
        panel.ColumnProportions.Clear(); panel.RowProportions.Clear();
        foreach (int key in panel.Assignments.Keys.Where(k => k >= capacity).ToList()) panel.Assignments.Remove(key);
        foreach (int key in panel.Timers.Keys.Where(k => k >= capacity).ToList()) panel.Timers.Remove(key);
        foreach (int key in panel.Authenticators.Keys.Where(k => k >= capacity).ToList()) panel.Authenticators.Remove(key);
        foreach (int key in panel.Chats.Keys.Where(k => k >= capacity).ToList()) panel.Chats.Remove(key);
        foreach (int key in panel.Calculators.Keys.Where(k => k >= capacity).ToList()) panel.Calculators.Remove(key);
        foreach (int key in panel.Movies.Keys.Where(k => k >= capacity).ToList()) panel.Movies.Remove(key);
        foreach (int key in panel.Entertainment.Keys.Where(k => k >= capacity).ToList()) panel.Entertainment.Remove(key);
        foreach (int key in panel.Music.Keys.Where(k => k >= capacity).ToList()) panel.Music.Remove(key);
        foreach (int key in panel.Browsers.Keys.Where(k => k >= capacity).ToList()) panel.Browsers.Remove(key);
        while (layout.Grid.RowDefinitions.Count > rows) layout.Grid.RowDefinitions.RemoveAt(layout.Grid.RowDefinitions.Count - 1);
        while (layout.Grid.RowDefinitions.Count < rows) layout.Grid.RowDefinitions.Add(new RowDefinition());
        while (layout.Grid.ColumnDefinitions.Count > columns) layout.Grid.ColumnDefinitions.RemoveAt(layout.Grid.ColumnDefinitions.Count - 1);
        while (layout.Grid.ColumnDefinitions.Count < columns) layout.Grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int index = 0; index < capacity; index++)
        {
            var cell = cells.FirstOrDefault(c => c.Panel == panel && c.Index == index);
            if (cell == null) { CreateCell(panel, index, layout.Grid); continue; }
            UIElement tile = expandedCells.TryGetValue(cell, out var expanded) ? expanded.Placeholder : cell.Tile;
            int paneIndex = panel.PaneIndex(index);
            Grid.SetRow(tile, Math.Max(0, paneIndex) / columns);
            Grid.SetColumn(tile, Math.Max(0, paneIndex) % columns);
        }
        cells.Sort((a, b) => a.Panel == b.Panel ? a.Index.CompareTo(b.Index) : profile.Panels.IndexOf(a.Panel).CompareTo(profile.Panels.IndexOf(b.Panel)));
        ConfigureDividers(panel);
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
        int number = 1;
        while (profile.Panels.Any(p => p.Name == $"Panel {number}")) number++;
        var panel = new PanelProfile
        {
            Name = $"Panel {number}", Columns = 1, Rows = 1, Weight = 1,
            X = Math.Min(0.4, profile.Panels.Count * 0.04), Y = Math.Min(0.3, profile.Panels.Count * 0.04)
        };
        profile.Panels.Add(panel);
        CreatePanel(panel);
        PanelChoice.ItemsSource = profile.Panels.Select(p => p.Name).ToList();
        SelectPanel(panel);
        UpdateEmptyWorkspace();
        ArrangePanels();
        Status.Text = "Panel added. Drag its title to move, use the lower-right grip to resize, or Configure to change its name and grid.";
    });
    void RemovePanel(object s, RoutedEventArgs e) => Guard(() =>
    {
        var i = PanelChoice.SelectedIndex;
        if (i < 0 || i >= profile.Panels.Count) return;
        var panel = profile.Panels[i];
        layoutGeneration++;
        foreach (var cell in cells.Where(c => c.Panel == panel).ToList())
        {
            Release(cell, true);
            cell.Surface.Dispose();
            cells.Remove(cell);
        }
        Workspace.Children.Remove(panelFrames[panel]);
        panelFrames.Remove(panel);
        panelLayouts.Remove(panel);
        profile.Panels.RemoveAt(i);
        PanelChoice.ItemsSource = profile.Panels.Select(p => p.Name).ToList();
        PanelChoice.SelectedIndex = Math.Min(i, profile.Panels.Count - 1);
        UpdateEmptyWorkspace();
        Refresh();
        Status.Text = "Panel closed. Its applications were released to the desktop.";
    });
    void NewLayout(object s, RoutedEventArgs e) => Guard(() =>
    {
        profile = new();
        profilePath = null;
        Build();
        Refresh();
        Status.Text = "Empty workspace. Add a panel to create a new layout.";
    });
    void ScreenshotLayout(object s, RoutedEventArgs e) => Guard(() =>
    {
        ReleaseEvery(false);
        profile = Profile.Classic();
        profilePath = null;
        Build();
        Refresh();
    });
    void LargeLayout(object s, RoutedEventArgs e) => Guard(() =>
    {
        ReleaseEvery(false);
        profile = new()
        {
            Name = "Players 2Ã—6 + Tools 1Ã—4",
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
    void BindProfileCommands(Window window)
    {
        window.CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, SaveProfile));
        window.CommandBindings.Add(new CommandBinding(ApplicationCommands.Open, OpenProfile));
        window.CommandBindings.Add(new CommandBinding(RestoreAssignmentsCommand, RestoreAssignments));
        window.CommandBindings.Add(new CommandBinding(ApplicationCommands.Help, OpenShortcutHelp));
        window.InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.S, ModifierKeys.Control));
        window.InputBindings.Add(new KeyBinding(ApplicationCommands.Open, Key.O, ModifierKeys.Control));
        window.InputBindings.Add(new KeyBinding(RestoreAssignmentsCommand, Key.R, ModifierKeys.Control | ModifierKeys.Shift));
        window.InputBindings.Add(new KeyBinding(ApplicationCommands.Help, Key.F1, ModifierKeys.None));
    }

    void SaveProfileCore(bool saveAs)
    {
        var owner = OwnedWindows.Cast<Window>().FirstOrDefault(window => window.IsActive) ?? this;
        string? destination = profilePath;
        Directory.CreateDirectory(Profiles.Folder);
        if (saveAs || profilePath == null)
        {
            var dialog = new SaveFileDialog { InitialDirectory = Profiles.Folder,
                Filter = "Workspace profile (*.json)|*.json", OverwritePrompt = false,
                FileName = profilePath == null ? "workspace.json" : Path.GetFileName(profilePath) };
            if (dialog.ShowDialog(owner) != true) return;
            destination = dialog.FileName;
        }
        var body = new StackPanel { Margin = new Thickness(15) };
        body.Children.Add(new TextBlock { Text = File.Exists(destination) ? "Save changes and replace this profile?" : "Save this profile?", TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = destination, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) });
        var confirmation = OptionsDialog("Save profile", body);
        confirmation.Owner = owner;
        var save = new Button { Content = "Save", IsDefault = true };
        save.Click += (_, _) => confirmation.DialogResult = true;
        body.Children.Add(save);
        body.Children.Add(new Button { Content = "Cancel", IsCancel = true });
        if (confirmation.ShowDialog() != true) return;
        CaptureWeights();
        Profiles.Save(destination!, profile);
        profilePath = destination;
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
        if (profile.Panels.Count == 0) { Status.Text = "Add a panel first."; return; }
        var body = new StackPanel { Margin = new Thickness(15) };
        var choose = new ComboBox { ItemsSource = profile.Panels.Select(p => p.Name).ToList() };
        var name = new TextBox();
        body.Children.Add(new TextBlock { Text = "Panel name" }); body.Children.Add(name);
        var columns = new ComboBox { ItemsSource = Enumerable.Range(1, 6) };
        var rows = new ComboBox { ItemsSource = Enumerable.Range(1, 6) };
        var dividers = new CheckBox { Content = "Enable resize dividers", Foreground = Foreground, IsChecked = false, Margin = new Thickness(3, 8, 3, 3) };
        var paneChoice = new ComboBox();
        var tabOption = new CheckBox { Content = "Enable tabs in selected pane", Foreground = Foreground, Margin = new Thickness(3, 8, 3, 3),
            ToolTip = "Each pane can have its own tabs. Turning tabs off keeps its selected content visible and retains the other tabs for when you turn them on again." };
        foreach (var pair in new[] { ("Panel", choose), ("Columns", columns), ("Rows", rows) })
        { body.Children.Add(new TextBlock { Text = pair.Item1 }); body.Children.Add(pair.Item2); }
        body.Children.Add(dividers);
        body.Children.Add(new TextBlock { Text = "Pane (row, column)" }); body.Children.Add(paneChoice);
        body.Children.Add(tabOption);
        void RefreshPaneOption()
        {
            int selectedPanel = choose.SelectedIndex;
            int paneIndex = paneChoice.SelectedIndex;
            tabOption.IsChecked = selectedPanel >= 0 && paneIndex >= 0 &&
                paneIndex < profile.Panels[selectedPanel].Panes.Count && profile.Panels[selectedPanel].Panes[paneIndex].EnableTabs;
        }
        void RefreshPaneChoices()
        {
            if (columns.SelectedItem is not int columnCount || rows.SelectedItem is not int rowCount) return;
            int selectedPane = Math.Max(0, paneChoice.SelectedIndex);
            paneChoice.ItemsSource = Enumerable.Range(0, columnCount * rowCount)
                .Select(index => $"Pane {index + 1} (row {index / columnCount + 1}, column {index % columnCount + 1})").ToList();
            paneChoice.SelectedIndex = Math.Min(selectedPane, columnCount * rowCount - 1);
            RefreshPaneOption();
        }
        paneChoice.SelectionChanged += (_, _) => RefreshPaneOption();
        columns.SelectionChanged += (_, _) => RefreshPaneChoices();
        rows.SelectionChanged += (_, _) => RefreshPaneChoices();
        choose.SelectionChanged += (_, _) => { int i = choose.SelectedIndex; if (i < 0) return;
            name.Text = profile.Panels[i].Name; PanelChoice.SelectedIndex = i; columns.SelectedItem = profile.Panels[i].Columns; rows.SelectedItem = profile.Panels[i].Rows;
            dividers.IsChecked = profile.Panels[i].EnableResizeDividers;
            RefreshPaneChoices(); };
        choose.SelectedIndex = Math.Max(0, PanelChoice.SelectedIndex);
        var dialog = OptionsDialog("Configure panels", body);
        var apply = new Button { Content = "Apply grid", IsDefault = true };
        apply.Click += (_, _) => { if (string.IsNullOrWhiteSpace(name.Text) || choose.SelectedIndex < 0) return;
            var panel = profile.Panels[choose.SelectedIndex];
            int selectedPane = Math.Max(0, paneChoice.SelectedIndex);
            bool enablePaneTabs = tabOption.IsChecked == true;
            panel.Name = name.Text.Trim();
            panel.EnableResizeDividers = dividers.IsChecked == true;
            PanelChoice.ItemsSource = profile.Panels.Select(p => p.Name).ToList();
            PanelChoice.SelectedIndex = choose.SelectedIndex;
            ColumnsChoice.SelectedItem = columns.SelectedItem; RowsChoice.SelectedItem = rows.SelectedItem;
            ApplyGrid(this, new RoutedEventArgs());
            SetPaneTabMode(panel, selectedPane, enablePaneTabs);
            ConfigureDividers(panel); UpdateLayout(); ResizeDockedWindows();
            panelLayouts[panel].Title.Text = $"{panel.Name}  /  {panel.Columns} columns x {panel.Rows} rows";
            foreach (var cell in cells.Where(c => c.Panel == panel)) UpdateLabel(cell);
            int selected = choose.SelectedIndex; choose.ItemsSource = profile.Panels.Select(p => p.Name).ToList(); choose.SelectedIndex = selected;
            paneChoice.SelectedIndex = selectedPane;
        };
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
        var owner = OwnedWindows.Cast<Window>().FirstOrDefault(window => window.IsActive) ?? this;
        if (dialog.ShowDialog(owner) != true)
            return;
        var loaded = Profiles.Load(dialog.FileName);
        ReleaseEvery(false);
        profile = loaded;
        profilePath = dialog.FileName;
        Build();
        Refresh();
        Status.Text = "Profile loaded. Press Ctrl+Shift+R or choose File > Profiles > Restore assignments to attach matching running applications.";
    });
    async void RestoreAssignments(object s, RoutedEventArgs e)
    {
        try { await RestoreAssignmentsAsync(); }
        catch (Exception error) { if (!closing) Status.Text = error.Message; }
    }

    async Task RestoreAssignmentsAsync()
    {
        var restoringProfile = profile;
        Refresh();
        int attached = 0, missing = 0;
        var errors = new List<string>();
        foreach (var c in cells.ToList())
        {
            if (closing || profile != restoringProfile) return;
            if (!cells.Contains(c)) continue;
            if (!IsOccupied(c) && c.Panel.Entertainment.ContainsKey(c.Index)) AttachEntertainment(c);
            if (c.EntertainmentView != null && c.Surface.Lease == null && c.Panel.Entertainment[c.Index].PictureInPicture is { } pip)
            {
                var match = windows.FirstOrDefault(w => w.IsPictureInPicture && w.ProcessName == pip.ProcessName && w.Title == pip.Title && !HostedWindows().Any(h => h.Handle == w.Handle));
                if (match != null)
                {
                    int selectedTab = c.Panel.Entertainment[c.Index].SelectedTab;
                    Attach(c, match);
                    c.EntertainmentView.Select(selectedTab);
                }
            }
            if (!IsOccupied(c) && c.Panel.Authenticators.ContainsKey(c.Index)) AttachNativeAuthenticator(c);
            if (!IsOccupied(c) && c.Panel.Chats.ContainsKey(c.Index)) AttachChat(c);
            if (!IsOccupied(c) && c.Panel.Calculators.ContainsKey(c.Index)) AttachCalculator(c);
            if (!IsOccupied(c) && c.Panel.Movies.ContainsKey(c.Index)) AttachMovie(c);
            if (!IsOccupied(c) && c.Panel.Music.ContainsKey(c.Index)) AttachMusic(c);
            if (!IsOccupied(c) && c.Panel.Browsers.ContainsKey(c.Index))
            {
                AttachBrowser(c);
                attached++;
                continue;
            }
            if (!IsOccupied(c) && c.Panel.Timers.ContainsKey(c.Index))
            {
                AttachTimer(c);
                attached++;
                continue;
            }
            if (IsOccupied(c) || !c.Panel.Assignments.TryGetValue(c.Index, out var a))
                continue;
            if (!a.ExplicitTool && a.DefaultTool is { } disabledTool && !DefaultTools.Enabled(profile, disabledTool))
                continue;
            if (a.DefaultTool == DefaultToolKind.Roost)
            {
                try
                {
                    AttachRoostTool(c, explicitTool: a.ExplicitTool);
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
                (a.DefaultTool is { } tool ? DefaultTools.Matches(tool, w) && (!a.ExplicitTool || w.Title == a.Title) :
                    w.ProcessName.Equals(a.ProcessName, StringComparison.OrdinalIgnoreCase) && w.Title == a.Title) &&
                !HostedWindows().Any(app => app.Handle == w.Handle)).ToList();
            if (matches.Count == 0 && a.ExplicitTool && a.DefaultTool == DefaultToolKind.GitBash)
            {
                try
                {
                    await LaunchGitBashAsync(c);
                    if (profile != restoringProfile || closing) return;
                    if (c.Surface.Lease != null) attached++; else missing++;
                }
                catch (Exception error) { errors.Add(error.Message); }
                continue;
            }
            if (matches.Count != 1)
            {
                missing++;
                continue;
            }

            try
            {
                if (a.DefaultTool is { } tool)
                    AttachDefaultTool(c, matches[0], tool, explicitTool: a.ExplicitTool);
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
        roostAutoPaused = false;
        QueueOptionalTools();
    }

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

    internal void RunNativeAuthenticatorSmokeTest(Roost.Authenticator.AuthenticatorVault vault)
    {
        AddPanel(this, new RoutedEventArgs()); var cell = cells.First();
        cell.Panel.Authenticators[cell.Index] = new AuthenticatorTile();
        AttachNativeAuthenticator(cell, vault);
        var view = cell.AuthenticatorView;
        UpdateLayout(); TogglePlayer(cell); ReturnPlayer(cell);
        if (cell.AuthenticatorView != view) throw new Exception("Native authenticator Expand/Return replaced the view.");
        vault.Lock();
        if (view == null || !view.IsLocked) throw new Exception("Native authenticator retained an unlocked view.");
        Release(cell, true);
        if (cell.Panel.Authenticators.ContainsKey(cell.Index) || IsOccupied(cell)) throw new Exception("Native authenticator release retained its tile.");
        if (!vault.Exists) throw new Exception("Removing a tile deleted the vault.");
    }

    internal void RunPanelOverlapSmokeTest()
    {
        AddPanel(this, new RoutedEventArgs());
        var back = profile.Panels[0]; back.X = 0; back.Y = 0; back.Width = 1; back.Height = 1;
        PanelChoice.SelectedIndex = 0; ColumnsChoice.SelectedItem = 1; RowsChoice.SelectedItem = 1;
        ApplyGrid(this, new RoutedEventArgs());
        var cell = cells.First();
        foreach (var process in new[] { "HD-Player", "fixture", "firefox", "roost-terminal" })
        {
            nint fixture = Native.CreateWindowEx(0, "button", "Panel overlap fixture", 0x10CF0000, 30, 40, 300, 240, 0, 0, 0, 0);
            if (fixture == 0) throw new Exception("Could not create panel overlap fixture.");
            nint region = Native.CreateRectRgn(0, 0, 0, 0);
            try
            {
                var window = new WindowInfo(fixture, process == "firefox" ? "Picture-in-Picture" : "Panel fixture", process);
                var surface = cell.Surface;
                if (process == "roost-terminal")
                {
                    AttachRoostTool(cell, "overlap-fixture-no-such-process.exe");
                    cell.RoostView!.SelectTerminal(); UpdateLayout();
                    surface = cell.RoostView.Terminal.Surface;
                    cell.RoostView.Terminal.Attach(window);
                }
                else Attach(cell, window);
                AddPanel(this, new RoutedEventArgs());
                var front = profile.Panels.Last(); front.X = 0.2; front.Y = 0.2; front.Width = 0.5; front.Height = 0.65;
                ArrangePanels(); UpdateLayout(); ResizeDockedWindows();
                var point = process == "roost-terminal"
                    ? surface.PointToScreen(new Point(surface.ActualWidth * 0.4, surface.ActualHeight * 0.4))
                    : panelFrames[front].PointToScreen(new Point(40, 12));
                void ExpectCut(bool cut)
                {
                    Native.GetWindowRect(fixture, out var actual);
                    int kind = Native.GetWindowRgn(fixture, region);
                    bool visible = kind == 0 || Native.PtInRegion(region, (int)point.X - actual.Left, (int)point.Y - actual.Top);
                    if (visible == cut) throw new Exception($"{process}: overlap clipping was incorrect (cut={cut}).");
                }
                ExpectCut(true);
                Native.GetWindowRect(surface.Handle, out var anchor);
                if (Native.GetWindowRgn(surface.Handle, region) == 0 ||
                    Native.PtInRegion(region, (int)point.X - anchor.Left, (int)point.Y - anchor.Top))
                    throw new Exception("Native anchor still blocks the foreground panel header.");
                // Selecting a covered panel must recover it without moving others.
                PanelChoice.SelectedIndex = 0; UpdateLayout(); ResizeDockedWindows(); ExpectCut(false);
                SelectPanel(front); UpdateLayout(); ResizeDockedWindows(); ExpectCut(true);
                front.X = 0.7; front.Width = 0.3;
                ArrangePanels(); UpdateLayout(); ResizeDockedWindows(); ExpectCut(false);
                front.X = 0.2; front.Width = 0.5;
                ArrangePanels(); UpdateLayout(); ResizeDockedWindows(); ExpectCut(true);
                RemovePanel(this, new RoutedEventArgs()); UpdateLayout(); ResizeDockedWindows(); ExpectCut(false);
                Release(cell, true);
                if (Native.GetWindowRgn(fixture, region) != 0) throw new Exception("Release retained overlap clipping.");
            }
            finally
            {
                Release(cell, true); Native.DeleteObject(region); Native.DestroyWindow(fixture);
            }
        }
    }

    internal void RunLayoutEditingSmokeTest()
    {
        if (profile.Panels.Count != 0 || cells.Count != 0 || EmptyWorkspace.Visibility != Visibility.Visible)
            throw new Exception("Startup must have an empty workspace.");
        profile.Validate();
        AddPanel(this, new RoutedEventArgs());
        var first = profile.Panels.Single();
        if (cells.Count == 0) throw new Exception("Adding first panel failed: " + Status.Text);
        var anchor = cells[0].Surface;
        first.X = 0.2; first.Y = 0.15; first.Width = 0.6; first.Height = 0.7;
        ArrangePanels(); UpdateLayout();
        if (Math.Abs(Canvas.GetLeft(panelFrames[first]) - Workspace.ActualWidth * 0.2) > 1 ||
            Math.Abs(Canvas.GetTop(panelFrames[first]) - Workspace.ActualHeight * 0.15) > 1)
            throw new Exception("Panel positioning failed.");
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Profiles.Save(path, profile);
            var saved = Profiles.Load(path).Panels.Single();
            if (saved.X != first.X || saved.Y != first.Y || saved.Width != first.Width || saved.Height != first.Height)
                throw new Exception("Panel position did not round trip.");
            AddPanel(this, new RoutedEventArgs());
            if (cells.First().Surface != anchor) throw new Exception("Adding a panel recreated another panel.");
            RemovePanel(this, new RoutedEventArgs());
            if (cells.First().Surface != anchor) throw new Exception("Closing a panel recreated another panel.");
            PanelChoice.SelectedIndex = 0;
            RemovePanel(this, new RoutedEventArgs());
            if (cells.Count != 0 || profile.Panels.Count != 0) throw new Exception("Cannot close final panel.");
            Profiles.Save(path, profile);
            if (Profiles.Load(path).Panels.Count != 0) throw new Exception("Empty profile did not round trip.");
        }
        finally { File.Delete(path); }
        ScreenshotLayout(this, new RoutedEventArgs());
        UpdateLayout();
        var legacy = profile.Panels[0];
        if (legacy.X != 0 || Math.Abs(legacy.Width - 2.0 / 3) > 0.001 || legacy.Height != 1)
            throw new Exception("Legacy weighted columns were not imported.");
        var preview = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        double opacity = Opacity; Opacity = 1; preview.Render(this); Opacity = opacity;
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(preview));
        using var stream = File.Create(Path.Combine(Path.GetTempPath(), "perch-layout-panels-preview.png"));
        png.Save(stream);
    }

    internal void RunChatSmokeTest()
    {
        AddPanel(this, new RoutedEventArgs());
        var cell = cells.First();
        AddChat(cell);
        var settings = cell.Panel.Chats[cell.Index];
        var view = cell.ChatView;
        UpdateLayout();
        TogglePlayer(cell); ReturnPlayer(cell);
        if (cell.ChatView != view) throw new Exception("Expand/Return replaced chat view.");
        _ = BuildWindowDiagnostics();
        Release(cell, false);
        RestoreAssignments(this, new RoutedEventArgs());
        if (cell.ChatView == null || cell.Panel.Chats[cell.Index] != settings) throw new Exception("Chat restore lost conversations.");
        Build();
        cell = cells.First();
        if (cell.ChatView == null || cell.Panel.Chats[cell.Index] != settings) throw new Exception("Layout rebuild lost chat.");
        Release(cell, true);
        if (IsOccupied(cell) || cell.Panel.Chats.ContainsKey(cell.Index)) throw new Exception("Chat release did not clear tile.");
    }

    internal void RunTeamTimerSmokeTest()
    {
        var cell = cells.First(c => c.Panel.Name == "Players");
        var settings = new TeamTimer { Name = "Desert Chickens", DurationSeconds = 600 };
        settings.Reset();
        settings.Start(DateTimeOffset.UtcNow);
        var deadline = settings.DeadlineUtc;
        cell.Panel.Timers[cell.Index] = settings;
        try
        {
            AttachTimer(cell);
            var view = cell.TimerView;
            UpdateLayout();
            view!.VerifyViewport();
            TogglePlayer(cell);
            ReturnPlayer(cell);
            if (cell.TimerView != view || settings.DeadlineUtc != deadline)
                throw new Exception("Timer expand/return replaced or reset its countdown.");
            Release(cell, false);
            RestoreAssignments(this, new RoutedEventArgs());
            if (cell.TimerView == null || cell.Panel.Timers[cell.Index] != settings || settings.DeadlineUtc != deadline)
                throw new Exception("Restore assignments lost a timer or reset its deadline.");
            Build();
            cell = cells.First(c => c.Panel.Name == "Players");
            if (cell.TimerView == null || cell.Panel.Timers[cell.Index] != settings || settings.DeadlineUtc != deadline)
                throw new Exception("Rebuilding the layout lost its timer state.");
            Release(cell, true);
            if (cell.Panel.Timers.ContainsKey(cell.Index) || IsOccupied(cell))
                throw new Exception("Releasing a timer did not clear its tile and settings.");
        }
        finally { Release(cell, true); }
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
            var settleDeadline = DateTime.UtcNow.AddMilliseconds(250);
            while (DateTime.UtcNow < settleDeadline)
            {
                Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                Thread.Sleep(10);
            }
            ResizeDockedWindows();
            Native.GetWindowRect(fixture.Handle, out var moved);
            var target = cell.Surface.ScreenBounds();
            if (moved.Left < target.Left || moved.Top < target.Top || moved.Right > target.Right || moved.Bottom > target.Bottom ||
                Math.Abs((moved.Left + moved.Right) - (target.Left + target.Right)) > 2 ||
                Math.Abs((moved.Top + moved.Bottom) - (target.Top + target.Bottom)) > 2)
                throw new Exception("Expanded PiP did not fit and center in its resized panel.");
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
        var roost = cells.Single(c => c.Panel == tools && c.Index == 1);
        nint extra = Native.CreateWindowEx(0, "button", "Panel resize fixture", 0x00CF0000, 20, 20, 320, 240, 0, 0, 0, 0);
        try
        {
            Attach(player, fixture);
            var lease = player.Surface.Lease;
            var anchor = player.Surface.Handle;
            AttachRoostTool(roost, "roost-resize-no-such-process.exe");
            var dashboard = roost.RoostView!;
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
                    expandedCells[player].Window != popout || !popout.IsVisible || roost.RoostView != dashboard || dashboard.IsRunning)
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
            Release(roost, true);
            foreach (var cell in cells.Where(c => c.Surface.Lease?.Window.Handle == extra).ToList()) Release(cell, true);
            Native.DestroyWindow(extra);
        }
    }

    internal void RunOptionalToolsSmokeTest(WindowInfo fixture)
    {
        var taskCell = cells.Single(c => c.Panel.Name == "Tools" && c.Index == 1);
        var gitCell = cells.Single(c => c.Panel.Name == "Tools" && c.Index == 2);
        if (!profile.UseRoost || !profile.UseGitBash)
            throw new Exception("Optional tools are not enabled in the default profile.");

        AttachDefaultTool(taskCell, fixture, DefaultToolKind.Roost);
        DefaultRoost.IsChecked = false;
        if (taskCell.Surface.Lease != null || taskCell.Panel.Assignments.ContainsKey(1) || !Native.IsWindow(fixture.Handle))
            throw new Exception("Disabling optional Roost did not release its window safely.");

        Attach(taskCell, fixture);
        DefaultRoost.IsChecked = true;
        DefaultRoost.IsChecked = false;
        if (taskCell.Surface.Lease == null)
            throw new Exception("Disabling an optional tool removed a manual assignment.");
        Release(taskCell, true);

        AttachDefaultTool(gitCell, fixture, DefaultToolKind.GitBash);
        DefaultGitBash.IsChecked = false;
        if (gitCell.Surface.Lease != null || gitCell.Panel.Assignments.ContainsKey(2) || !Native.IsWindow(fixture.Handle))
            throw new Exception("Disabling optional Git Bash did not release its window safely.");

        DefaultRoost.IsChecked = true;
        DefaultGitBash.IsChecked = true;
        ReleaseAll(this, new RoutedEventArgs());
        if (!pauseOptionalTools)
            throw new Exception("Release all did not pause optional default loading.");
        pauseOptionalTools = false;
    }

    internal void RunRoostDockSmokeTest(WindowInfo fixture)
    {
        var cell = cells.Single(c => c.Panel.Name == "Tools" && c.Index == 1);
        AttachRoostTool(cell);
        try
        {
            var view = cell.RoostView!;
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!view.HasSnapshot && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(20);
                Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            }
            if (!view.HasSnapshot || cell.Surface.Lease != null || cell.Panel.Assignments[cell.Index].DefaultTool != DefaultToolKind.Roost)
                throw new Exception("Roost dashboard did not sample the native backend.");
            var assignedCell = cells.First(c => c.Panel.Name == "Players");
            Attach(assignedCell, fixture);
            Native.GetWindowThreadProcessId(fixture.Handle, out var fixturePid);
            view.VerifyFilters(fixturePid);
            UpdateLayout();
            var dashboardPreview = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth), (int)Math.Ceiling(view.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            dashboardPreview.Render(view);
            var dashboardPng = new System.Windows.Media.Imaging.PngBitmapEncoder();
            dashboardPng.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(dashboardPreview));
            using (var file = File.Create(Path.Combine(Path.GetTempPath(), "stallworth-roost-process-preview.png"))) dashboardPng.Save(file);
            Release(assignedCell, true);
            view.VerifyFilters(fixturePid);
            TogglePlayer(cell);
            if (!expandedCells.ContainsKey(cell) || cell.RoostView != view || !view.IsRunning)
                throw new Exception("Expanding Roost replaced the dashboard.");
            ReturnPlayer(cell);
            view.Pause();
            if (view.IsRunning || !view.HasSnapshot) throw new Exception("Pause did not retain the sample.");
            AttachRoostTool(cell);
            if (cell.RoostView != view || !view.IsRunning) throw new Exception("Resume replaced the dashboard.");
            DefaultRoost.IsChecked = false;
            if (cell.RoostView != null || view.IsRunning) throw new Exception("Opt-out did not stop the dashboard.");
        }
        finally { Release(cell, true); DefaultRoost.IsChecked = true; }
    }
    internal void RunRoostTerminalSmokeTest(WindowInfo fixture)
    {
        var roost = cells.First(c => c.Panel.Name == "Tools" && c.Index == 1);
        var git = cells.First(c => c.Panel.Name == "Tools" && c.Index == 2);
        var originalStyle = Native.GetStyle(fixture.Handle, -16);
        var originalOwner = Native.GetStyle(fixture.Handle, -8);
        pauseOptionalTools = false;
        DefaultGitBash.IsChecked = true;
        try
        {
            AttachRoostTool(roost, "roost-terminal-no-such-process.exe");
            var view = roost.RoostView!;
            AttachDefaultTool(git, fixture, DefaultToolKind.GitBash);
            if (view.Terminal.Window != null) throw new Exception("Terminal did not start empty.");
            ApplyOptionalToolsAsync().GetAwaiter().GetResult();
            if (view.Terminal.Window != null || git.Surface.Lease?.Window.Handle != fixture.Handle)
                throw new Exception("Optional tools populated Terminal or moved an existing application.");
            AttachRoostTerminal(view, fixture);
            var terminal = view.Terminal;
            var lease = terminal.Surface.Lease;
            var anchor = terminal.Surface.Handle;
            if (terminal.Window?.Handle != fixture.Handle || git.Surface.Lease != null || git.Panel.Assignments.ContainsKey(git.Index))
                throw new Exception("Dropped application did not move into Roost's Terminal tab.");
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
            TogglePlayer(roost);
            ReturnPlayer(roost);
            if (terminal.Surface.Lease != lease || terminal.Window?.Handle != fixture.Handle)
                throw new Exception("Expanding Roost lost its terminal session.");
            DefaultGitBash.IsChecked = false;
            if (terminal.Window?.Handle != fixture.Handle)
                throw new Exception("Git Bash defaults changed a manually dropped application.");
            terminal.Release();
            if (Native.GetStyle(fixture.Handle, -16) != originalStyle || Native.GetStyle(fixture.Handle, -8) != originalOwner)
                throw new Exception("Terminal Release did not restore the application to the desktop.");
            DefaultGitBash.IsChecked = true;
            view.SelectTerminal();
            terminal.Attach(fixture);
            terminal.Release();
            if (terminal.Window != null || !Native.IsWindow(fixture.Handle) || Native.GetParent(fixture.Handle) != originalOwner)
                throw new Exception("Terminal Release did not clear the pane and preserve the application.");
            terminal.Attach(fixture);
            ReleaseAll(this, new RoutedEventArgs());
            if (!Native.IsWindow(fixture.Handle) || Native.GetStyle(fixture.Handle, -16) != originalStyle || Native.GetStyle(fixture.Handle, -8) != originalOwner)
                throw new Exception("Release all did not safely restore the nested terminal.");
        }
        finally
        {
            Release(roost, true);
            Release(git, true);
            pauseOptionalTools = false;
        }
    }

    internal bool RunBorderlandsFocusSmokeTest(WindowInfo fixture)
    {
        var cell = cells[0];
        Native.GetWindowRect(fixture.Handle, out var originalBounds);
        var originalStyle = Native.GetStyle(fixture.Handle, -16);
        var originalOwner = Native.GetStyle(fixture.Handle, -8);
        var host = new WindowInteropHelper(this).Handle;
        WindowLease? lease = null;
        double opacity = Opacity;
        try
        {
            Opacity = 1;
            Activate();
            Native.SetForegroundWindow(host);
            bool foregroundAvailable = Native.GetForegroundWindow() == host;
            Attach(cell, fixture with { ProcessName = "Borderlands2" });
            UpdateLayout();
            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            lease = cell.Surface.Lease ?? throw new Exception("Game assignment failed.");
            void CheckNativeGame()
            {
                if (!lease.IsNativeDock || Native.GetAncestor(fixture.Handle, 2) != fixture.Handle ||
                    Native.GetStyle(fixture.Handle, -8) != originalOwner)
                    throw new Exception("Hosting changed the game's native parent or owner.");
                Native.GetWindowRect(fixture.Handle, out var actual);
                var target = cell.Surface.ScreenBounds();
                if (actual.Left != target.Left || actual.Top != target.Top)
                    throw new Exception("Independent game escaped its panel.");
            }
            void CheckInput()
            {
                Native.SendMessageTimeout(fixture.Handle, 0, 0, 0, 2, 1000, out _);
                var input = Native.InputState(fixture.Handle);
                if ((foregroundAvailable && Native.GetForegroundWindow() != fixture.Handle) || input.Active != fixture.Handle ||
                    (input.Focus != fixture.Handle && !Native.IsChild(fixture.Handle, input.Focus)))
                    throw new Exception($"Native game did not receive foreground activation and keyboard focus: game={fixture.Handle:X}; foreground={Native.GetForegroundWindow():X}; active={input.Active:X}; focus={input.Focus:X}; host={host:X}; visible={cell.Surface.IsVisible}.");
            }
            CheckNativeGame();
            if (!foregroundAvailable) ((IKeyboardInputSink)cell.Surface).TabInto(new TraversalRequest(FocusNavigationDirection.Next));
            CheckInput();
            // Switching back to Perch must not trigger a focus-stealing timer.
            Native.SetForegroundWindow(host);
            nint beforeIdle = Native.GetForegroundWindow();
            for (int tick = 0; tick < 10; tick++) ResizeDockedWindows();
            if (Native.GetForegroundWindow() != beforeIdle)
                throw new Exception("Idle game reconciliation stole focus from Perch.");
            // Re-entering a native tile must activate the game, not just share
            // the host's input queue and SetFocus on a foreign control.
            if (!((IKeyboardInputSink)cell.Surface).TabInto(new TraversalRequest(FocusNavigationDirection.Next)))
                throw new Exception("Native game rejected keyboard entry.");
            CheckInput();
            for (int tick = 0; tick < 10; tick++) ResizeDockedWindows();
            CheckInput();
            TogglePlayer(cell);
            UpdateLayout();
            CheckNativeGame(); CheckInput();
            ReturnPlayer(cell);
            UpdateLayout();
            Native.SetForegroundWindow(host);
            cell.Surface.QueueGameActivation();
            Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
            if (!foregroundAvailable) ((IKeyboardInputSink)cell.Surface).TabInto(new TraversalRequest(FocusNavigationDirection.Next));
            CheckNativeGame(); CheckInput();
            WindowState = WindowState.Minimized;
            ResizeDockedWindows();
            if (Native.IsWindowVisible(fixture.Handle)) throw new Exception("Independent game stayed visible when Perch minimized.");
            WindowState = WindowState.Normal;
            UpdateLayout(); ResizeDockedWindows();
            if (!Native.IsWindowVisible(fixture.Handle)) throw new Exception("Independent game did not restore with Perch.");
            Release(cell, true);
            Native.SetForegroundWindow(host);
            nint beforeReleasedActivation = Native.GetForegroundWindow();
            lease.ActivateForInput();
            if (Native.GetForegroundWindow() != beforeReleasedActivation)
                throw new Exception("Released game retained an activation request.");
            Native.GetWindowRect(fixture.Handle, out var restored);
            if (Native.GetStyle(fixture.Handle, -8) != originalOwner || Native.GetStyle(fixture.Handle, -16) != originalStyle ||
                !restored.Equals(originalBounds))
                throw new Exception("Game release failed to restore its original desktop state.");
            return foregroundAvailable;
        }
        finally { Release(cell, true); Opacity = opacity; }
    }

    internal void RunNativeDockSmokeTest(WindowInfo fixture, string processName = "HD-Player")
    {
        var dockFixture = fixture with
        {
            ProcessName = processName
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
                if (processName == "HD-Player" && !lease.IsExpanded ? visible.Top <= 0 : visible.Top != 0)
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
            host.ScreenshotLayout(this, new RoutedEventArgs());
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
        if (confirmingClose) { e.Cancel = true; return; }
        if (!closing && ConfirmClose != null)
        {
            confirmingClose = true;
            try
            {
                if (!ConfirmClose()) { e.Cancel = true; return; }
            }
            finally { confirmingClose = false; }
        }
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




