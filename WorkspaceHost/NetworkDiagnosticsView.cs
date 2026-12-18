using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Collections.ObjectModel;
using Microsoft.Win32;

namespace WorkspaceHost;

internal sealed class NetworkDiagnosticsView : DockPanel
{
    private readonly TextBlock status = new() { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(5, 2, 5, 2) };
    private readonly DataGrid connections = new() { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false };
    private readonly ObservableCollection<Entry> recent = new();
    private readonly DataGrid history = new() { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false };
    private readonly TabControl dataTabs = new();
    private readonly Queue<Entry> entries = new();
    private readonly HashSet<NetworkConnection> previous = new();
    private (uint Pid, ulong Created)? identity;
    private string application = "";
    private bool sampled;
    private int attempt;
    private sealed record Entry(DateTimeOffset Time, uint Pid, ulong Created, string Application, int Attempt, string Event, string Local, string Remote, string State)
    {
        public string Clock => Time.ToString("HH:mm:ss");
        public string Description => Event switch { "Observed connection/state" => "Changed", "Baseline connection" => "Baseline", "No longer observed" => "Gone", _ => Event };
        public string Details => $"{Time:O} | {Application} | PID {Pid} | attempt {Attempt} | {Event} | {Local} | {Remote} | {State}";
    }

    internal NetworkDiagnosticsView()
    {
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/WorkspaceHost;component/RoostTheme.xaml", UriKind.Relative) });
        LastChildFill = true;
        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 23, 34));
        status.Foreground = System.Windows.Media.Brushes.LightSteelBlue;
        status.Text = "Select a process to view TCP connections";
        status.ToolTip = "TCP snapshots every second. Mark each ad click and its outcome manually. Short connections may be missed. No UDP/QUIC, byte counts, HTTP errors, TLS contents, or guest attribution.";
        var help = status.ToolTip;
        status.ToolTipOpening += (_, _) => status.ToolTip = status.Text + "\n" + help;
        var buttons = new WrapPanel();
        foreach (string label in new[] { "Mark ad click", "Ad started", "Ad failed", "Export CSV" })
        {
            var button = new Button { Content = label, Margin = new Thickness(2), Padding = new Thickness(4, 2, 4, 2) };
            button.Click += (_, _) =>
            {
                if (label == "Export CSV") { Export(); return; }
                if (identity == null) { status.Text = "Select a process first."; return; }
                if (label == "Mark ad click") attempt++;
                Add(label, null);
            };
            buttons.Children.Add(button);
        }
        SetDock(buttons, Dock.Top); Children.Add(buttons);
        SetDock(status, Dock.Top); Children.Add(status);
        void Column(DataGrid grid, string header, string path, double width)
        {
            grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(path), Width = new DataGridLength(width, DataGridLengthUnitType.Star) });
        }
        Column(connections, "Remote endpoint", "Remote", 1.2);
        Column(connections, "State", "State", 1);
        Column(connections, "Local endpoint", "Local", 1.2);
        Column(history, "Time", "Clock", .7);
        Column(history, "#", "Attempt", .25);
        Column(history, "Event", "Description", 1);
        Column(history, "Remote endpoint", "Remote", 1.4);
        Column(history, "State", "State", 1);
        history.ItemsSource = recent;
        var rowStyle = new Style(typeof(DataGridRow));
        rowStyle.Setters.Add(new Setter(ToolTipProperty, new Binding("Details")));
        history.RowStyle = rowStyle;
        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        textStyle.Setters.Add(new Setter(ToolTipProperty, new Binding("Text") { RelativeSource = new RelativeSource(RelativeSourceMode.Self) }));
        foreach (var column in connections.Columns.Concat(history.Columns).OfType<DataGridTextColumn>()) column.ElementStyle = textStyle;
        dataTabs.Items.Add(new TabItem { Header = "Connections", Content = connections });
        dataTabs.Items.Add(new TabItem { Header = "History", Content = history });
        Children.Add(dataTabs);
    }

    internal void Select(uint? pid, ulong created = 0, string name = "")
    {
        (uint Pid, ulong Created)? next = pid is { } value ? (value, created) : null;
        if (identity == next) return;
        identity = next; application = name; previous.Clear(); sampled = false;
        connections.ItemsSource = null;
        status.Text = $"PID {pid} | waiting for sample";
    }

    internal void Update(IReadOnlyList<NetworkConnection>? sample, string? error, bool alive)
    {
        if (identity is not { } id) return;
        if (!alive) { status.Text = "Selected process exited; select its replacement to resume network tracking."; connections.ItemsSource = null; return; }
        if (error != null) { status.Text = "Network unavailable: " + error; return; }
        var current = (sample ?? Array.Empty<NetworkConnection>()).Where(c => c.Pid == id.Pid).ToHashSet();
        foreach (var connection in current.Except(previous)) Add(sampled ? "Observed connection/state" : "Baseline connection", connection);
        foreach (var connection in previous.Except(current)) Add("No longer observed", connection);
        previous.Clear(); previous.UnionWith(current); sampled = true;
        connections.ItemsSource = current.OrderBy(c => c.Remote).ToArray();
        status.Text = $"PID {id.Pid} | {current.Count} TCP connections | {DateTime.Now:T} | attempt {attempt}";
    }

    private void Add(string kind, NetworkConnection? connection)
    {
        if (identity is not { } id) return;
        var entry = new Entry(DateTimeOffset.Now, id.Pid, id.Created, application, attempt, kind, connection?.Local ?? "", connection?.Remote ?? "", connection?.State ?? "");
        entries.Enqueue(entry);
        while (entries.Count > 5000) entries.Dequeue();
        recent.Insert(0, entry);
        while (recent.Count > 100) recent.RemoveAt(recent.Count - 1);
        if (connection == null) status.Text = $"PID {id.Pid} | attempt {attempt} | {kind}";
    }

    internal void VerifyTimeline()
    {
        Select((uint)Environment.ProcessId, 1, "Network fixture");
        var connection = new NetworkConnection((uint)Environment.ProcessId, "127.0.0.1:1234", "127.0.0.1:5678", "ESTABLISHED");
        Update(new[] { connection }, null, true);
        Update(new[] { connection }, null, true);
        if (entries.Count != 1) throw new Exception("Unchanged TCP snapshots duplicated events.");
        var buttons = Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ToArray();
        buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        buttons[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (entries.Last().Attempt != 2 || entries.Last().Event != "Ad started") throw new Exception("Ad retry markers were not correlated.");
        Update(Array.Empty<NetworkConnection>(), null, true);
        if (entries.Last().Event != "No longer observed") throw new Exception("Connection disappearance was not recorded.");
        Update(null, "fixture unavailable", true);
        if (!status.Text.Contains("fixture unavailable")) throw new Exception("Network failure was hidden.");
        Update(new[] { connection }, null, true);
    }

    internal void ShowHistory(bool value) => dataTabs.SelectedIndex = value ? 1 : 0;

    internal void VerifyViewport()
    {
        var grid = dataTabs.SelectedIndex == 0 ? connections : history;
        if (grid.ActualHeight < 90 || grid.Columns.Sum(c => c.ActualWidth) > grid.ActualWidth + 1 || grid.Columns[0].ActualWidth < 50)
            throw new Exception($"Network viewport too small: {grid.ActualWidth} x {grid.ActualHeight}; columns {string.Join(",", grid.Columns.Select(c => c.ActualWidth))}");
    }

    private void Export()
    {
        var dialog = new SaveFileDialog { Filter = "CSV files|*.csv", FileName = $"roost-network-{DateTime.Now:yyyyMMdd-HHmmss}.csv" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            static string Cell(object value) => "\"" + value.ToString()!.Replace("\"", "\"\"") + "\"";
            using var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true));
            writer.WriteLine("Timestamp,PID,CreatedFileTime,Application,Attempt,Event,Local,Remote,State");
            foreach (var e in entries)
                writer.WriteLine(string.Join(",", new object[] { e.Time.ToString("O"), e.Pid, e.Created, e.Application, e.Attempt, e.Event, e.Local, e.Remote, e.State }.Select(Cell)));
            status.Text = $"Exported {entries.Count} retained events to {dialog.FileName}";
        }
        catch (Exception e) { status.Text = "Export failed: " + e.Message; }
    }
}
