using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace WorkspaceHost;

public sealed class MusicTile
{
    public string Folder { get; set; } = "";
    public double Volume { get; set; } = 0.5;
    public void Validate()
    {
        if (Folder is null || !double.IsFinite(Volume) || Volume < 0 || Volume > 1)
            throw new InvalidDataException("Invalid music folder or volume.");
    }
}

internal sealed class MusicTileView : UserControl, IDisposable
{
    readonly MusicTile settings;
    readonly MediaPlayer player = new();
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly TextBox folder = new() { MinWidth = 40, ToolTip = "Local music folder path" };
    readonly TextBlock title = new() { Text = "Choose your music", FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock status = new() { Text = "READY", Foreground = new SolidColorBrush(Color.FromRgb(99, 197, 218)), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 10 };
    readonly TextBlock time = new() { Text = "0:00 / 0:00", HorizontalAlignment = HorizontalAlignment.Center };
    readonly ComboBox tracks = new() { DisplayMemberPath = "Name", Height = 24, MaxDropDownHeight = 180, Visibility = Visibility.Collapsed, ToolTip = "Choose a track" };
    readonly Slider seek = new() { Minimum = 0, Maximum = 1, ToolTip = "Seek" };
    readonly Button play;
    bool playing, updating, disposed;
    int generation;
    static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac" };
    sealed record Track(string Path) { public string Name => System.IO.Path.GetFileNameWithoutExtension(Path); }

    internal MusicTileView(MusicTile settings)
    {
        this.settings = settings;
        Foreground = Brushes.WhiteSmoke;
        player.Volume = settings.Volume;
        var root = new DockPanel { Margin = new Thickness(8) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        var load = Button("Load", "Scan folder and subfolders", async () => await LoadFolder());
        DockPanel.SetDock(load, Dock.Right); top.Children.Add(load);
        folder.Text = settings.Folder; top.Children.Add(folder);
        folder.KeyDown += async (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) await LoadFolder(); };
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var bottom = new StackPanel();
        bottom.Children.Add(seek); bottom.Children.Add(time);
        var volume = new Slider { Minimum = 0, Maximum = 1, Value = settings.Volume, Width = 85, ToolTip = "Volume" };
        volume.ValueChanged += (_, _) => player.Volume = settings.Volume = volume.Value;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(new TextBlock { Text = "Volume", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) }); row.Children.Add(volume);
        bottom.Children.Add(row); DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var body = new StackPanel();
        var trackHeader = new Grid { Height = 24 };
        trackHeader.Children.Add(title); trackHeader.Children.Add(tracks);
        body.Children.Add(trackHeader); body.Children.Add(status);
        var wheel = new Grid { Width = 124, Height = 124, Margin = new Thickness(0, 6, 0, 4) };
        wheel.Children.Add(new Ellipse { Stroke = new SolidColorBrush(Color.FromRgb(99, 197, 218)), StrokeThickness = 6, Fill = new SolidColorBrush(Color.FromRgb(20, 30, 44)) });
        void Place(Button button, HorizontalAlignment h, VerticalAlignment v) { button.HorizontalAlignment = h; button.VerticalAlignment = v; button.Margin = new Thickness(8); wheel.Children.Add(button); }
        Place(Button("\u226A", "Previous track", () => Step(-1)), HorizontalAlignment.Left, VerticalAlignment.Center);
        Place(Button("\u226B", "Next track", () => Step(1)), HorizontalAlignment.Right, VerticalAlignment.Center);
        play = Button("\u25B6", "Play / pause", Toggle); play.FontSize = 22;
        Place(play, HorizontalAlignment.Center, VerticalAlignment.Center);
        Place(Button("¦", "Stop", Stop), HorizontalAlignment.Center, VerticalAlignment.Bottom);
        Place(Button("\u266B", "Choose a track", () =>
        {
            title.Visibility = Visibility.Collapsed;
            tracks.Visibility = Visibility.Visible;
            tracks.Focus();
            tracks.IsDropDownOpen = true;
        }), HorizontalAlignment.Center, VerticalAlignment.Top);
        wheel.MouseWheel += (_, e) => { player.Volume = settings.Volume = volume.Value = Math.Clamp(volume.Value + Math.Sign(e.Delta) * 0.05, 0, 1); e.Handled = true; };
        body.Children.Add(wheel); scroll.Content = body; root.Children.Add(scroll); Content = root;
        tracks.SelectionChanged += (_, _) => { if (tracks.SelectedItem is Track track) Open(track); };
        seek.ValueChanged += (_, _) => { if (!updating && player.NaturalDuration.HasTimeSpan) player.Position = TimeSpan.FromSeconds(seek.Value); };
        player.MediaOpened += (_, _) => { seek.Maximum = Math.Max(1, player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan.TotalSeconds : 1); Refresh(); };
        player.MediaEnded += (_, _) => { if (tracks.SelectedIndex + 1 < tracks.Items.Count) Step(1); else Stop(); };
        player.MediaFailed += (_, e) => { playing = false; player.Close(); play.Content = "\u25B6"; status.Text = "Cannot play this file. Try another track."; status.ToolTip = e.ErrorException.Message; };
        tick.Tick += (_, _) => Refresh(); tick.Start();
        Loaded += async (_, _) => { if (tracks.ItemsSource == null && !string.IsNullOrWhiteSpace(folder.Text)) await LoadFolder(); };
    }
    static Button Button(string text, string tip, Action action)
    {
        var button = new Button { Content = text, ToolTip = tip, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(2) };
        System.Windows.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => action(); return button;
    }
    async Task LoadFolder()
    {
        int request = ++generation;
        string path = Environment.ExpandEnvironmentVariables(folder.Text.Trim().Trim('"'));
        Stop(); status.Text = "SCANNING…";
        try
        {
            if (!Directory.Exists(path)) throw new IOException("Enter an existing music folder.");
            var files = await Task.Run(() => Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Where(p => Extensions.Contains(System.IO.Path.GetExtension(p))).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Select(p => new Track(p)).ToArray());
            if (disposed || request != generation) return;
            settings.Folder = path;
            tracks.ItemsSource = files;
            title.Text = "Choose a track";
            status.Text = files.Length == 0 ? "No supported music files found." : $"{files.Length} TRACKS · READY";
        }
        catch (Exception error) { if (!disposed && request == generation) status.Text = error.Message; }
    }
    void Open(Track track)
    {
        player.Close(); title.Text = track.Name; title.ToolTip = track.Path;
        player.Open(new Uri(track.Path)); player.Play(); playing = true; play.Content = "\u2161"; status.Text = "PLAYING";
    }
    void Toggle()
    {
        if (tracks.SelectedIndex < 0) { if (tracks.Items.Count > 0) tracks.SelectedIndex = 0; return; }
        if (playing) player.Pause(); else player.Play();
        playing = !playing; play.Content = playing ? "\u2161" : "\u25B6"; status.Text = playing ? "PLAYING" : "PAUSED";
    }
    void Step(int delta)
    {
        if (tracks.Items.Count == 0) return;
        int next = (tracks.SelectedIndex + delta + tracks.Items.Count) % tracks.Items.Count;
        if (next == tracks.SelectedIndex && tracks.SelectedItem is Track track) Open(track); else tracks.SelectedIndex = next;
    }
    void Stop() { player.Stop(); playing = false; play.Content = "\u25B6"; status.Text = "STOPPED"; Refresh(); }
    void Refresh()
    {
        updating = true; seek.Value = Math.Min(seek.Maximum, player.Position.TotalSeconds); updating = false;
        static string Format(TimeSpan value) => value.TotalHours >= 1 ? value.ToString(@"h\:mm\:ss") : value.ToString(@"m\:ss");
        time.Text = $"{Format(player.Position)} / {Format(player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan : TimeSpan.Zero)}";
    }
    public void Dispose() { disposed = true; generation++; tick.Stop(); player.Close(); }
}
