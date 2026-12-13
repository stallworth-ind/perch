using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WorkspaceHost;

public sealed class MovieTile
{
    public string FilePath { get; set; } = "";
    public double Volume { get; set; } = 0.5;
    public double PositionSeconds { get; set; }
    public bool Muted { get; set; }
    public void Validate()
    {
        if (FilePath is null || !double.IsFinite(Volume) || Volume is < 0 or > 1 ||
            !double.IsFinite(PositionSeconds) || PositionSeconds < 0)
            throw new InvalidDataException("Invalid movie file, volume, or playback position.");
    }
}

internal sealed class MovieTileView : UserControl, IDisposable
{
    readonly MovieTile settings;
    readonly MediaPlayer player = new();
    readonly VideoDrawing drawing;
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly TextBlock title = new() { Text = "Choose a movie", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock status = new() { FontSize = 10, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(3, 0, 3, 2) };
    readonly TextBlock time = new() { Text = "0:00 / 0:00", FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3) };
    readonly Slider seek = new() { Minimum = 0, Maximum = 1, IsEnabled = false, ToolTip = "Seek" };
    readonly Button play, mute;
    bool disposed, initialized, opened, playing, updating, dragging, ended;
    double resumePosition;
    public event Action? TitleChanged;
    internal string MovieTitle => string.IsNullOrWhiteSpace(settings.FilePath) ? "MyMovies" : Path.GetFileName(settings.FilePath);
    internal bool IsPlaying => playing;
    internal bool IsOpened => opened;
    internal bool IsDisposed => disposed;
    internal string PlaybackStatus => status.Text;
    internal double Position => player.Position.TotalSeconds;

    internal MovieTileView(MovieTile settings)
    {
        settings.Validate(); this.settings = settings;
        Foreground = Brushes.WhiteSmoke; Background = Brushes.Black;
        player.Volume = settings.Volume; player.IsMuted = settings.Muted;
        drawing = new VideoDrawing { Player = player, Rect = new Rect(0, 0, 16, 9) };
        var root = new DockPanel();
        var top = new DockPanel { Margin = new Thickness(4) };
        var open = Button("Open…", "Choose a local video file", ChooseFile); DockPanel.SetDock(open, Dock.Left); top.Children.Add(open); top.Children.Add(title);
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var controls = new StackPanel { Margin = new Thickness(4), Background = new SolidColorBrush(Color.FromRgb(20, 30, 44)) };
        controls.Children.Add(seek);
        var row = new DockPanel();
        play = Button("▶", "Play / pause", Toggle); DockPanel.SetDock(play, Dock.Left); row.Children.Add(play);
        var stop = Button("■", "Stop and rewind", Stop); DockPanel.SetDock(stop, Dock.Left); row.Children.Add(stop);
        mute = Button(settings.Muted ? "Unmute" : "Mute", "Mute / unmute", () => { settings.Muted = player.IsMuted = !player.IsMuted; mute!.Content = settings.Muted ? "Unmute" : "Mute"; });
        DockPanel.SetDock(mute, Dock.Right); row.Children.Add(mute);
        var volume = new Slider { Minimum = 0, Maximum = 1, Value = settings.Volume, Width = 65, ToolTip = "Volume", VerticalAlignment = VerticalAlignment.Center };
        volume.ValueChanged += (_, _) => player.Volume = settings.Volume = volume.Value;
        DockPanel.SetDock(volume, Dock.Right); row.Children.Add(volume); row.Children.Add(time);
        controls.Children.Add(row); controls.Children.Add(status); DockPanel.SetDock(controls, Dock.Bottom); root.Children.Add(controls);
        var screen = new Image { Source = new DrawingImage(drawing), Stretch = Stretch.Uniform, MinWidth = 0, MinHeight = 0, ClipToBounds = true };
        var viewport = new Border { Background = Brushes.Black, Child = screen, ClipToBounds = true };
        viewport.MouseLeftButtonDown += (_, e) => { Toggle(); e.Handled = true; };
        root.Children.Add(viewport); Content = root;
        seek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => dragging = true));
        seek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => { dragging = false; Seek(seek.Value); }));
        seek.ValueChanged += (_, _) => { if (!updating && opened) Seek(seek.Value); };
        player.MediaOpened += (_, _) =>
        {
            if (disposed) return;
            opened = true;
            if (player.NaturalVideoWidth <= 0 || player.NaturalVideoHeight <= 0)
            { Fail("This file has no playable video track. Choose a video file."); return; }
            drawing.Rect = new Rect(0, 0, player.NaturalVideoWidth, player.NaturalVideoHeight);
            double duration = player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan.TotalSeconds : 0;
            seek.Maximum = Math.Max(1, duration); seek.IsEnabled = duration > 0;
            player.Position = TimeSpan.FromSeconds(duration > 0 ? Math.Min(resumePosition, Math.Max(0, duration - 0.1)) : 0);
            if (playing) player.Play(); else player.Pause();
            status.Text = playing ? "" : "Paused · Play to continue"; Refresh();
        };
        player.MediaFailed += (_, _) => { if (!disposed) Fail("Cannot play this video. The file may be damaged or its format/codec is unavailable on this Windows installation."); };
        player.MediaEnded += (_, _) => { if (!disposed) { ended = true; playing = false; play.Content = "▶"; status.Text = "Finished"; Refresh(); } };
        tick.Tick += (_, _) => Refresh(); tick.Start();
        Loaded += (_, _) =>
        {
            if (initialized || disposed) return; initialized = true;
            if (!string.IsNullOrWhiteSpace(settings.FilePath)) TryOpen(settings.FilePath, autoPlay: false, settings.PositionSeconds);
        };
    }
    static Button Button(string label, string tip, Action action)
    {
        var button = new Button { Content = label, ToolTip = tip, Margin = new Thickness(2), Padding = new Thickness(5, 2, 5, 2) };
        System.Windows.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => action(); return button;
    }
    void ChooseFile()
    {
        var picker = new OpenFileDialog { Title = "Open movie", Filter = "Video files|*.mp4;*.m4v;*.mov;*.wmv;*.avi;*.mkv;*.webm;*.mpg;*.mpeg|All files|*.*", CheckFileExists = true };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) TryOpen(picker.FileName, autoPlay: true, position: 0);
    }
    void TryOpen(string path, bool autoPlay, double position)
    {
        try { Open(path, autoPlay, position); }
        catch (Exception e) when (e is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException)
        { status.Text = "Cannot open this local video. Check that the file exists and is accessible."; }
    }
    internal void Open(string path, bool autoPlay = true, double position = 0)
    {
        if (disposed) throw new ObjectDisposedException(nameof(MovieTileView));
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException("Video file not found.");
        if (!double.IsFinite(position) || position < 0) throw new ArgumentOutOfRangeException(nameof(position));
        initialized = true; player.Close(); opened = false; ended = false; seek.IsEnabled = false;
        settings.FilePath = full; settings.PositionSeconds = position; resumePosition = position;
        title.Text = Path.GetFileName(full); title.ToolTip = full; TitleChanged?.Invoke();
        playing = autoPlay; play.Content = autoPlay ? "Ⅱ" : "▶"; status.Text = "Opening…";
        player.Open(new Uri(full));
        if (autoPlay) player.Play(); else player.Pause();
    }
    internal void Toggle()
    {
        if (disposed) return;
        if (!opened)
        {
            if (string.IsNullOrWhiteSpace(settings.FilePath)) ChooseFile();
            else TryOpen(settings.FilePath, autoPlay: true, settings.PositionSeconds);
            return;
        }
        if (playing) player.Pause();
        else { if (ended) { player.Position = TimeSpan.Zero; ended = false; } player.Play(); }
        playing = !playing; play.Content = playing ? "Ⅱ" : "▶"; status.Text = playing ? "" : "Paused"; Refresh();
    }
    internal void Stop()
    {
        if (disposed) return;
        player.Stop(); playing = false; ended = false; settings.PositionSeconds = 0; resumePosition = 0;
        play.Content = "▶"; status.Text = "Stopped"; Refresh();
    }
    internal void Seek(double seconds)
    {
        if (!opened || disposed || !player.NaturalDuration.HasTimeSpan) return;
        double value = Math.Clamp(seconds, 0, player.NaturalDuration.TimeSpan.TotalSeconds);
        player.Position = TimeSpan.FromSeconds(value); settings.PositionSeconds = value; ended = false;
    }
    void Fail(string message)
    {
        player.Close(); opened = playing = ended = false; seek.IsEnabled = false;
        play.Content = "▶"; status.Text = message;
    }
    void Refresh()
    {
        if (disposed || !opened) return;
        double duration = player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan.TotalSeconds : 0;
        double seconds = player.Position.TotalSeconds;
        settings.PositionSeconds = seconds;
        updating = true; if (!dragging) seek.Value = Math.Clamp(seconds, 0, seek.Maximum); updating = false;
        static string Format(double value) => TimeSpan.FromSeconds(Math.Max(0, value)).ToString(value >= 3600 ? @"h\:mm\:ss" : @"m\:ss");
        time.Text = Format(seconds) + " / " + Format(duration);
    }
    public void Dispose()
    {
        if (disposed) return;
        if (opened) settings.PositionSeconds = player.Position.TotalSeconds;
        disposed = true; playing = false; tick.Stop(); player.Close(); drawing.Player = null;
    }
}
