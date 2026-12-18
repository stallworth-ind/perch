using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Roost.Interop;

namespace WorkspaceHost;

internal sealed class RoostDashboardView : UserControl, IDisposable
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly string? image;
    private readonly Func<IReadOnlyDictionary<uint, string>> assignedApplications;
    private readonly ComboBox scope;
    private readonly TextBox search;
    private readonly TabControl tabs = new();
    private readonly Grid authenticatorPane = new();
    internal AuthenticatorTileView? Authenticator { get; private set; }
    internal RoostTerminalView Terminal { get; } = new();
    private readonly ComboBox selector;
    private bool syncingSelector;
    private readonly HashSet<(uint, ulong)> watched = new();
    private readonly NetworkDiagnosticsView network = new();
    private IReadOnlyList<NetworkConnection>? networkSample;
    private string? networkError;
    private Snapshot? snapshot;
    private readonly TextBlock summary;
    private readonly TextBlock detail;
    private readonly DataGrid table;
    private RoostBackend? backend;
    private bool busy;
    private bool disposed;
    private int generation;

    public bool IsRunning { get; private set; }
    internal bool HasSnapshot { get; private set; }
    public event Action? StateChanged;

    private sealed class Row
    {
        private readonly RoostDashboardView owner;
        public ProcessSample Sample { get; }
        public string Name { get; }
        public string Process => Path.GetFileName(Sample.ImagePath);
        public uint Pid => Sample.Identity.Pid;
        public bool Watch
        {
            get => owner.watched.Contains((Pid, Sample.Identity.CreatedFileTime));
            set
            {
                if (value) owner.watched.Add((Pid, Sample.Identity.CreatedFileTime));
                else owner.watched.Remove((Pid, Sample.Identity.CreatedFileTime));
                if (owner.scope.SelectedIndex == 2)
                    owner.Dispatcher.BeginInvoke(new Action(owner.ApplyFilter));
            }
        }
        public Row(RoostDashboardView owner, ProcessSample sample, string? assignedTitle)
        {
            this.owner = owner; Sample = sample;
            Name = assignedTitle ?? (string.IsNullOrWhiteSpace(sample.WindowTitle) ? Process : sample.WindowTitle);
        }
        public override string ToString() => Name;
        public string Ram => MiB(Sample.PrivateWorkingSetBytes);
        public string Commit => MiB(Sample.PrivateCommitBytes);
        public string Cpu => Sample.CpuPercentOneCore?.ToString("F1") ?? "\u2014";
        public string Health => !Sample.Flags.HasFlag(SampleFlags.MemoryValid) ? "Unavailable" :
            Sample.Flags.HasFlag(SampleFlags.WindowTimeout) ? "Not responding" :
            Sample.Flags.HasFlag(SampleFlags.WindowResponsive) ? "Responsive" : "No main window";
    }

    public RoostDashboardView(string? image = null, Func<IReadOnlyDictionary<uint, string>>? assignedApplications = null,
        Roost.Authenticator.AuthenticatorVault? testVault = null)
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/WorkspaceHost;component/RoostTheme.xaml", UriKind.Relative) });
        this.image = image;
        this.assignedApplications = assignedApplications ?? (() => new Dictionary<uint, string>());
        var root = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(16, 23, 34)) };
        summary = new TextBlock { Text = "ROOST \u00b7 Ready", Foreground = Brushes.LightSteelBlue, Margin = new Thickness(7, 5, 7, 5), TextTrimming = TextTrimming.CharacterEllipsis };
        var summaryBorder = new Border { Child = summary, BorderBrush = (Brush)FindResource("RoostBorder"),
            BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(summaryBorder, Dock.Top);
        root.Children.Add(summaryBorder);
        var filters = new DockPanel { Margin = new Thickness(3) };
        scope = new ComboBox { ItemsSource = new[] { "All processes", "Assigned applications", "Selected processes" }, SelectedIndex = 0, MinWidth = 135 };
        DockPanel.SetDock(scope, Dock.Left); filters.Children.Add(scope);
        search = new TextBox { ToolTip = "Filter by application, process name, or PID", MinWidth = 60 };
        filters.Children.Add(search);
        DockPanel.SetDock(filters, Dock.Top);
        detail = new TextBlock { Text = "Select a process \u00b7 RAM and commit in MiB", Foreground = Brushes.LightSteelBlue, FontSize = 10, Margin = new Thickness(7, 4, 7, 4), TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(detail, Dock.Bottom);

        table = new DataGrid
        {
            IsReadOnly = false, AutoGenerateColumns = false, CanUserAddRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.None,
            SelectionMode = DataGridSelectionMode.Single, Background = root.Background,
            RowBackground = root.Background, Foreground = Brushes.WhiteSmoke, BorderThickness = new Thickness(0), FontSize = 11
        };
        var headers = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        headers.Setters.Add(new Setter(BackgroundProperty, new SolidColorBrush(Color.FromRgb(36, 50, 73))));
        headers.Setters.Add(new Setter(ForegroundProperty, Brushes.WhiteSmoke));
        headers.Setters.Add(new Setter(PaddingProperty, new Thickness(5)));
        table.ColumnHeaderStyle = headers;
        table.Columns.Add(new DataGridCheckBoxColumn { Header = "Watch", Binding = new Binding("Watch") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 40 });
        table.Columns.Add(new DataGridTextColumn { Header = "PID", Binding = new Binding("Pid"), IsReadOnly = true, Width = 50 });
        table.Columns.Add(new DataGridTextColumn { Header = "Application", IsReadOnly = true, Binding = new Binding("Name"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 70 });
        foreach (var column in new[] { ("RAM", "Ram", 53d), ("Commit", "Commit", 55d), ("CPU %", "Cpu", 48d), ("Health", "Health", 85d) })
            table.Columns.Add(new DataGridTextColumn { IsReadOnly = true, Header = column.Item1, Binding = new Binding(column.Item2), Width = column.Item3 });
        table.SelectionChanged += (_, _) => UpdateDetails();

        var processPanel = new DockPanel();
        processPanel.Children.Add(filters);
        processPanel.Children.Add(detail);
        processPanel.Children.Add(table);
        tabs.Items.Add(new TabItem { Header = "Processes" });
        var networkPanel = new DockPanel();
        selector = new ComboBox { DisplayMemberPath = "Name", Margin = new Thickness(3), ToolTip = "Select a process in the Processes tab or here" };
        DockPanel.SetDock(selector, Dock.Top); networkPanel.Children.Add(selector);
        networkPanel.Children.Add(network);
        selector.SelectionChanged += (_, _) => { if (!syncingSelector && selector.SelectedItem is Row row) table.SelectedItem = table.Items.Cast<Row>().FirstOrDefault(r => r.Pid == row.Pid && r.Sample.Identity.CreatedFileTime == row.Sample.Identity.CreatedFileTime); };
        tabs.Items.Add(new TabItem { Header = "Network / ads" });
        tabs.Items.Add(new TabItem { Header = "Authenticator" });
        tabs.Items.Add(new TabItem { Header = "Terminal" });
        // Keep every pane in the visual tree. Replacing TabControl.Content can
        // destroy an HwndHost's native anchor and release the live shell.
        tabs.Height = 28;
        var tabsBorder = new Border { Child = tabs, BorderBrush = (Brush)FindResource("RoostBorder"),
            BorderThickness = new Thickness(0, 0, 0, 1) };
        DockPanel.SetDock(tabsBorder, Dock.Top);
        root.Children.Add(tabsBorder);
        var panes = new Grid();
        panes.Children.Add(processPanel);
        panes.Children.Add(networkPanel);
        panes.Children.Add(authenticatorPane);
        panes.Children.Add(Terminal);
        void SelectPane()
        {
            if (tabs.SelectedIndex == 2 && Authenticator == null)
            {
                Authenticator = new AuthenticatorTileView(testVault);
                authenticatorPane.Children.Add(Authenticator);
            }
            for (int i = 0; i < panes.Children.Count; i++)
                ((UIElement)panes.Children[i]).Visibility = i == tabs.SelectedIndex ? Visibility.Visible : Visibility.Hidden;
        }
        tabs.SelectionChanged += (_, e) => { if (e.Source == tabs) SelectPane(); };
        tabs.SelectedIndex = 0;
        SelectPane();
        root.Children.Add(panes);
        Content = root;
        scope.SelectionChanged += (_, _) => ApplyFilter();
        search.TextChanged += (_, _) => ApplyFilter();
        timer.Tick += async (_, _) => await RefreshAsync();
    }

    public void Start()
    {
        if (disposed || IsRunning)
            return;
        IsRunning = true;
        generation++;
        timer.Start();
        StateChanged?.Invoke();
        _ = RefreshAsync();
    }

    internal void SelectTerminal() { tabs.SelectedIndex = 3; UpdateLayout(); }
    internal void SelectProcesses() { tabs.SelectedIndex = 0; UpdateLayout(); }
    internal void SelectAuthenticator() { tabs.SelectedIndex = 2; UpdateLayout(); }

    public void Pause()
    {
        IsRunning = false;
        generation++;
        timer.Stop();
        summary.Text = "ROOST \u00b7 Paused \u00b7 Last sample retained";
        StateChanged?.Invoke();
    }

    private async Task RefreshAsync()
    {
        if (busy || disposed || !IsRunning)
            return;
        busy = true;
        int session = generation;
        try
        {
            var sample = await Task.Run(() =>
            {
                if (backend == null)
                {
                    var config = RoostBackend.DefaultConfiguration();
                    if (image != null)
                        config.ImageName = image;
                    backend = new RoostBackend(config);
                }
                var result = backend.Poll(allProcesses: image == null);
                try { networkSample = NetworkProbe.Read(); networkError = null; }
                catch (Exception e) { networkSample = null; networkError = e.Message; }
                return result;
            });
            if (disposed || !IsRunning || session != generation)
                return;
            snapshot = sample;
            if (table.SelectedItem is Row selectedRow)
                network.Update(networkSample, networkError, sample.Processes.Any(p => p.Identity.Pid == selectedRow.Pid && p.Identity.CreatedFileTime == selectedRow.Sample.Identity.CreatedFileTime));
            ApplyFilter();
            HasSnapshot = true;
            UpdateDetails();
        }
        catch (Exception error)
        {
            if (!disposed)
                summary.Text = "ROOST \u00b7 " + error.Message;
        }
        finally
        {
            busy = false;
            if (disposed && backend != null)
            {
                var owned = backend;
                backend = null;
                await Task.Run(owned.Dispose);
            }
        }
    }

    private void ApplyFilter()
    {
        if (snapshot == null || disposed) return;
        var selected = (table.SelectedItem as Row)?.Sample.Identity;
        var assigned = assignedApplications();
        string query = search.Text.Trim();
        var rows = snapshot.Processes.Select(p => new Row(this, p, assigned.GetValueOrDefault(p.Identity.Pid)))
            .Where(r => scope.SelectedIndex != 1 || assigned.ContainsKey(r.Pid))
            .Where(r => scope.SelectedIndex != 2 || r.Watch)
            .Where(r => query.Length == 0 || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                r.Process.Contains(query, StringComparison.OrdinalIgnoreCase) || r.Pid.ToString().Contains(query))
            .OrderByDescending(r => r.Sample.PrivateWorkingSetBytes ?? 0).ThenBy(r => r.Pid).ToArray();
        table.ItemsSource = rows;
        table.SelectedItem = rows.FirstOrDefault(r => selected is { } id && r.Sample.Identity.Pid == id.Pid && r.Sample.Identity.CreatedFileTime == id.CreatedFileTime);
        syncingSelector = true;
        selector.ItemsSource = rows;
        selector.SelectedItem = table.SelectedItem;
        syncingSelector = false;
        summary.Text = $"ROOST{(IsRunning ? "" : " (paused)")} \u00b7 {rows.Length}/{snapshot.Processes.Count} processes \u00b7 System RAM {snapshot.System.PhysicalUsedPercent}% \u00b7 available {MiB(snapshot.System.PhysicalAvailableBytes)} MiB";
        summary.ToolTip = summary.Text;
        UpdateDetails();
    }

    internal void PrepareLayoutPreview(int tab, bool showHistory)
    {
        var processes = Enumerable.Range(0, 8).Select(i => new ProcessSample(new Identity { Pid = (uint)(32872 + i), CreatedFileTime = 1 }, DateTime.UtcNow,
            SampleFlags.MemoryValid | SampleFlags.WindowResponsive, 0, 3187000000, 0, 6486000000, 54.7, 0, "HD-Player.exe", $"[{16 + i}] Safari Chickens", 0, 0)).ToArray();
        snapshot = new Snapshot(new SystemSample { PhysicalUsedPercent = 74, PhysicalAvailableBytes = 12838000000 }, processes, Array.Empty<BackendEvent>());
        networkSample = Enumerable.Range(0, 7).Select(i => new NetworkConnection(32872, $"172.16.2.62:{52670 + i}", $"142.251.163.{95 + i}:443", i == 6 ? "CLOSE_WAIT" : "ESTABLISHED")).ToArray();
        network.VerifyTimeline();
        ApplyFilter();
        table.SelectedItem = table.Items[0];
        network.Select(32872, 1, "[16] Safari Chickens");
        network.Update(networkSample, null, true);
        tabs.SelectedIndex = tab;
        network.ShowHistory(showHistory);
    }

    internal void VerifyLayoutViewport(int tab)
    {
        if (tab == 3) Terminal.VerifyViewport();
        else if (tab == 1) network.VerifyViewport();
        else if (table.ActualHeight < 90 || table.Columns.Sum(c => c.ActualWidth) > table.ActualWidth + 1)
            throw new Exception("Compact process layout hides rows or requires horizontal scrolling.");
    }

    internal int VisibleProcessCount => table.Items.Count;
    internal void VerifyFilters(uint pid)
    {
        if (snapshot == null || !snapshot.Processes.Any(p => p.Identity.Pid == pid))
            throw new Exception("All-process snapshot omitted the fixture process.");
        scope.SelectedIndex = 1;
        if (table.Items.Count != assignedApplications().Count) throw new Exception("Assigned application filter included unrelated processes.");
        scope.SelectedIndex = 0;
        var row = table.Items.Cast<Row>().Single(r => r.Pid == pid);
        row.Watch = true;
        scope.SelectedIndex = 2;
        if (table.Items.Count != 1 || ((Row)table.Items[0]).Pid != pid) throw new Exception("Selected-process filter failed.");
        search.Text = "no-such-roost-process-123456";
        if (table.Items.Count != 0) throw new Exception("Process text filter failed.");
        search.Text = ""; scope.SelectedIndex = 0;
    }

    private void UpdateDetails()
    {
        if (table.SelectedItem is Row selected)
        {
            if (selector != null && !syncingSelector)
            {
                syncingSelector = true;
                selector.SelectedItem = selected;
                syncingSelector = false;
            }
            network.Select(selected.Pid, selected.Sample.Identity.CreatedFileTime, selected.Name);
            network.Update(networkSample, networkError, true);
        }
        detail.ToolTip = table.SelectedItem is Row selectedDetail ? $"{selectedDetail.Name} | PID {selectedDetail.Pid} | RAM {selectedDetail.Ram} | Commit {selectedDetail.Commit} MiB | {selectedDetail.Health}" : "RAM = private resident memory | CPU 100% = one core | Watch selects processes";
        detail.Text = table.SelectedItem is Row row ?
            $"{row.Name} \u00b7 PID {row.Sample.Identity.Pid} \u00b7 process RAM {row.Ram} \u00b7 commit {row.Commit} MiB \u00b7 {row.Health}" :
            "Select a process \u00b7 RAM = private resident memory \u00b7 CPU 100% = one core \u00b7 Watch selects processes";
    }

    private static string MiB(ulong? bytes) => bytes is { } value ? (value / 1048576d).ToString("N1") : "\u2014";

    public void Dispose()
    {
        if (disposed) return;
        Terminal.Dispose();
        Authenticator?.Dispose();
        disposed = true;
        IsRunning = false;
        generation++;
        timer.Stop();
        if (!busy)
        {
            backend?.Dispose();
            backend = null;
        }
    }
}
