using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Roost.Interop;

namespace WorkspaceHost;

public partial class HealthWindow : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<HealthEvent> history = new();
    private RoostBackend? backend;
    private Snapshot? snapshot;
    private bool polling;
    private bool closed;
    private bool updatingScope;

    private sealed record ScopeItem(string Label, uint Pid = 0, ulong Created = 0);
    private sealed record HealthEvent(uint Pid, ulong Created, string Text);
    private sealed record HealthRow(ProcessSample Raw)
    {
        public uint Pid => Raw.Identity.Pid;
        public string Name => string.IsNullOrWhiteSpace(Raw.WindowTitle) ? $"Player {Pid}" : Raw.WindowTitle;
        public string PrivateRam => Mib(Raw.PrivateWorkingSetBytes);
        public string WorkingSet => Mib(Raw.WorkingSetBytes);
        public string SharedRam => Mib(Raw.SharedWorkingSetBytes);
        public string Commit => Mib(Raw.PrivateCommitBytes);
        public string Cpu => Raw.CpuPercentOneCore?.ToString("F1", CultureInfo.InvariantCulture) ?? "—";
        public string Status => !Raw.Flags.HasFlag(SampleFlags.MemoryValid) ? $"Metrics unavailable ({Raw.Win32Error})" :
            Raw.Flags.HasFlag(SampleFlags.WindowTimeout) ? "Window not responding" :
            !Raw.Flags.HasFlag(SampleFlags.WindowPresent) ? "No main window" :
            Raw.Flags.HasFlag(SampleFlags.WindowResponsive) ? "Window responsive" : "Window response unknown";
    }

    public HealthWindow() : this(true)
    {
    }

    internal HealthWindow(bool autoPoll)
    {
        InitializeComponent();
        Scope.ItemsSource = new[] { new ScopeItem("All instances") };
        Scope.SelectedIndex = 0;
        timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) =>
        {
            if (!autoPoll)
                return;
            timer.Start();
            await RefreshAsync();
        };
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            if (!polling)
            {
                backend?.Dispose();
                backend = null;
            }
        };
    }

    private async Task RefreshAsync()
    {
        if (polling || closed)
            return;
        polling = true;
        try
        {
            var result = await Task.Run(() =>
            {
                backend ??= new RoostBackend();
                return (Snapshot: backend.Poll(), Decision: backend.PlanLaunch());
            });
            if (closed)
                return;
            Render(result.Snapshot, result.Decision);
        }
        catch (Exception error)
        {
            if (!closed)
                HealthStatus.Text = "Roost health is unavailable. Rebuild using launch-workspace.cmd. " + error.Message;
        }
        finally
        {
            polling = false;
            if (closed && backend != null)
            {
                var owned = backend;
                backend = null;
                await Task.Run(owned.Dispose);
            }
        }
    }

    private void Render(Snapshot next, LaunchDecision decision)
    {
        snapshot = next;
        var previous = Scope.SelectedItem as ScopeItem;
        var scopes = new List<ScopeItem> { new("All instances") };
        scopes.AddRange(next.Processes.OrderBy(p => p.WindowTitle).Select(p =>
            new ScopeItem($"{(string.IsNullOrWhiteSpace(p.WindowTitle) ? "Player" : p.WindowTitle)} · PID {p.Identity.Pid}", p.Identity.Pid, p.Identity.CreatedFileTime)));
        if (!Scope.Items.OfType<ScopeItem>().SequenceEqual(scopes))
        {
            updatingScope = true;
            Scope.ItemsSource = scopes;
            Scope.SelectedItem = scopes.FirstOrDefault(s => previous != null && s.Pid == previous.Pid && s.Created == previous.Created) ?? scopes[0];
            updatingScope = false;
        }
        var system = next.System;
        Summary.Text = $"{next.Processes.Count} instances · RAM {system.PhysicalUsedPercent}% · available {Mib(system.PhysicalAvailableBytes)} MiB · " +
            $"system commit {Mib(system.CommitTotalBytes)} / {Mib(system.CommitLimitBytes)} MiB";
        foreach (var item in next.Events)
        {
            var time = DateTime.FromFileTimeUtc(checked((long)item.SampledFileTime)).ToString("HH:mm:ss 'UTC'");
            var change = item.BeforeBytes != 0 || item.AfterBytes != 0 ? $" · {Mib(item.BeforeBytes)} → {Mib(item.AfterBytes)} MiB" : "";
            history.Insert(0, new HealthEvent(item.Identity.Pid, item.Identity.CreatedFileTime,
                $"{time} · {(item.Identity.Pid == 0 ? "System" : $"PID {item.Identity.Pid}")} · {item.Kind}{change}"));
        }
        if (history.Count > 200)
            history.RemoveRange(200, history.Count - 200);
        HealthStatus.Text = $"Updated {DateTime.FromFileTimeUtc(checked((long)system.SampledFileTime)):HH:mm:ss} UTC · " +
            (decision.BlockedReasons == LaunchBlock.None ? "New-launch gate ready." : $"New-launch gate: {decision.BlockedReasons}.") +
            " Read-only; responsiveness does not confirm game readiness.";
        ApplyScope();
    }

    private static string Mib(ulong? bytes) => bytes is { } value ? (value / 1048576d).ToString("N1", CultureInfo.InvariantCulture) : "—";

    private void ApplyScope()
    {
        if (snapshot == null || updatingScope)
            return;
        var scope = Scope.SelectedItem as ScopeItem;
        var selected = (Players.SelectedItem as HealthRow)?.Raw.Identity;
        var rows = snapshot.Processes.Where(p => scope == null || scope.Pid == 0 ||
            (p.Identity.Pid == scope.Pid && p.Identity.CreatedFileTime == scope.Created)).Select(p => new HealthRow(p)).ToArray();
        Players.ItemsSource = rows;
        Players.SelectedItem = rows.FirstOrDefault(r => selected is { } identity && r.Pid == identity.Pid && r.Raw.Identity.CreatedFileTime == identity.CreatedFileTime) ??
            (scope?.Pid > 0 ? rows.FirstOrDefault() : null);
        Events.ItemsSource = history.Where(e => scope == null || scope.Pid == 0 || e.Pid == 0 ||
            (e.Pid == scope.Pid && e.Created == scope.Created)).ToArray();
        UpdateDetails();
    }

    private void UpdateDetails()
    {
        if (Players.SelectedItem is not HealthRow row)
        {
            Details.Text = "Select an instance to inspect its health details.\n\nPrivate RAM is resident private memory; commit includes nonresident private allocations. Shared WS is not a measure of unique physical memory savings.";
            return;
        }
        var p = row.Raw;
        string started = p.Identity.CreatedFileTime == 0 ? "Unavailable" : DateTime.FromFileTimeUtc(checked((long)p.Identity.CreatedFileTime)).ToString("u");
        Details.Text = $"{row.Name}\nPID: {row.Pid}\nStarted: {started}\n{row.Status}\n" +
            $"Private RAM: {row.PrivateRam} MiB\nFull working set: {row.WorkingSet} MiB\nShared working set: {row.SharedRam} MiB\nPrivate commit: {row.Commit} MiB\n" +
            $"CPU: {row.Cpu}% of one core\nFlags: {p.Flags}\nMemory error: {p.Win32Error}; window error: {p.WindowError}\nImage: {p.ImagePath}";
    }

    private void ScopeChanged(object sender, SelectionChangedEventArgs e) => ApplyScope();
    private void PlayerSelected(object sender, SelectionChangedEventArgs e) => UpdateDetails();
    private async void RefreshClicked(object sender, RoutedEventArgs e) => await RefreshAsync();

    private string BuildHealthReport()
    {
        var text = new StringBuilder();
        text.AppendLine("Roost health report · " + (Scope.SelectedItem as ScopeItem)?.Label);
        text.AppendLine(Summary.Text);
        text.AppendLine(HealthStatus.Text);
        foreach (var row in Players.Items.OfType<HealthRow>())
            text.AppendLine($"{row.Name} | PID {row.Pid} | private RAM {row.PrivateRam} MiB | full WS {row.WorkingSet} MiB | shared WS {row.SharedRam} MiB | commit {row.Commit} MiB | CPU {row.Cpu}% | {row.Status}");
        if (Players.SelectedItem != null)
            text.AppendLine(Details.Text);
        foreach (var item in Events.Items.OfType<HealthEvent>())
            text.AppendLine(item.Text);
        return text.ToString();
    }

    private void CopyReport(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(BuildHealthReport());
        }
        catch (Exception error) { HealthStatus.Text = "Could not copy the report: " + error.Message; }
    }

    internal void RunSmokeTest()
    {
        var now = (ulong)DateTime.UtcNow.ToFileTimeUtc();
        var system = new SystemSample
        {
            SampledFileTime = now,
            PhysicalUsedPercent = 50,
            PhysicalTotalBytes = 1600ul << 20,
            PhysicalAvailableBytes = 800ul << 20,
            CommitTotalBytes = 900ul << 20,
            CommitLimitBytes = 3200ul << 20
        };
        var first = new ProcessSample(new Identity { Pid = 101, CreatedFileTime = now - 1000000 }, DateTime.UtcNow,
            SampleFlags.IdentityValid | SampleFlags.MemoryValid | SampleFlags.PrivateWorkingSetValid | SampleFlags.WindowPresent | SampleFlags.WindowResponsive,
            15ul << 20, 10ul << 20, 5ul << 20, 50ul << 20, null, 0, "fixture.exe", "Fixture A", 0, 0);
        var second = first with
        {
            Identity = new Identity { Pid = 102, CreatedFileTime = now - 2000000 },
            WindowTitle = "Fixture B",
            Flags = SampleFlags.IdentityValid,
            WorkingSetBytes = null,
            PrivateWorkingSetBytes = null,
            SharedWorkingSetBytes = null,
            PrivateCommitBytes = null,
            Win32Error = 5
        };
        var sample = new Snapshot(system, new[] { first, second }, new[]
        {
            new BackendEvent { Kind = EventKind.Discovered, Identity = first.Identity, SampledFileTime = now },
            new BackendEvent { Kind = EventKind.MetricsUnavailable, Identity = second.Identity, SampledFileTime = now }
        });
        Render(sample, new LaunchDecision());
        if (Players.Items.Count != 2 || Players.Items.OfType<HealthRow>().Last().PrivateRam != "—")
            throw new Exception("Health grid does not preserve unavailable metrics.");
        Scope.SelectedIndex = 1;
        if (Players.Items.Count != 1 || !Details.Text.Contains("Fixture A") || BuildHealthReport().Contains("Fixture B"))
            throw new Exception("Selected-instance health diagnostics are not scoped correctly.");
        var selectedScope = Scope.SelectedItem;
        Render(sample with
        {
            Events = Array.Empty<BackendEvent>()
        }, new LaunchDecision());
        if (!ReferenceEquals(selectedScope, Scope.SelectedItem))
            throw new Exception("Health refresh rebuilt the instance selector unnecessarily.");
        var reused = first with
        {
            Identity = new Identity { Pid = 101, CreatedFileTime = now + 1 }
        };
        Render(sample with
        {
            Processes = new[] { reused, second },
            Events = Array.Empty<BackendEvent>()
        }, new LaunchDecision());
        if ((Scope.SelectedItem as ScopeItem)?.Pid != 0)
            throw new Exception("Health selector matched a reused PID to an old process identity.");
        Scope.SelectedIndex = 1;
        if (Events.Items.Count != 0)
            throw new Exception("Events from the old process identity leaked into new-instance diagnostics.");
        Render(sample with
        {
            Events = Enumerable.Range(0, 250).Select(_ => new BackendEvent
            {
                Kind = EventKind.Discovered,
                Identity = first.Identity,
                SampledFileTime = now
            }).ToArray()
        }, new LaunchDecision());
        if (history.Count != 200)
            throw new Exception("Health event history is not bounded.");
    }

    internal async Task VerifyLiveAsync()
    {
        await RefreshAsync();
        await Task.Delay(150);
        await RefreshAsync();
        if (snapshot == null || snapshot.System.PhysicalTotalBytes == 0 || Players.Items.Count != snapshot.Processes.Count)
            throw new Exception("Live health view did not render a valid Roost snapshot: " + HealthStatus.Text);
        UpdateLayout();
        Opacity = 1;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight,
            96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(this);
        Opacity = 0;
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var output = System.IO.File.Create(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "stallworth-roost-health-preview.png"));
        encoder.Save(output);
    }
}
