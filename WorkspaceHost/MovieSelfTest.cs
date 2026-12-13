using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WorkspaceHost;

internal static class MovieSelfTest
{
    internal static void VerifyProfiles()
    {
        var profile = Profile.Classic();
        profile.Panels[0].Movies[0] = new MovieTile { FilePath = @"C:\Movies\fixture.avi", Volume = 0.4, PositionSeconds = 35, Muted = true };
        var restored = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(profile))!; restored.Validate();
        var saved = restored.Panels[0].Movies[0];
        if (saved.Volume != 0.4 || saved.PositionSeconds != 35 || !saved.Muted || saved.FilePath != profile.Panels[0].Movies[0].FilePath)
            throw new Exception("Movie settings did not round trip.");
        profile.Panels[0].Timers[0] = new TeamTimer();
        Reject(profile); profile.Panels[0].Timers.Clear();
        profile.Panels[0].Movies[0].PositionSeconds = double.NaN; Reject(profile);
        var legacy = JsonSerializer.Deserialize<Profile>("{\"Name\":\"Legacy\",\"Panels\":[{\"Name\":\"Tools\"}]}")!;
        legacy.Validate(); if (legacy.Panels[0].Movies.Count != 0) throw new Exception("Legacy profile acquired a movie.");
        static void Reject(Profile profile) { try { profile.Validate(); } catch (InvalidDataException) { return; } throw new Exception("Invalid movie tile was accepted."); }
    }

    // Silent, uncompressed AVI: no downloaded media and no third-party encoder.
    internal static void WriteFixture(string path)
    {
        const int width = 160, height = 90, fps = 10, frames = 60, frameBytes = width * height * 3;
        using var file = File.Create(path); using var writer = new BinaryWriter(file, Encoding.ASCII);
        void Four(string value) => writer.Write(Encoding.ASCII.GetBytes(value));
        void Chunk(string tag, Action content)
        {
            Four(tag); long sizeAt = file.Position; writer.Write(0); long start = file.Position;
            content(); long end = file.Position; file.Position = sizeAt; writer.Write(checked((int)(end - start))); file.Position = end;
            if ((end - start) % 2 != 0) writer.Write((byte)0);
        }
        Chunk("RIFF", () =>
        {
            Four("AVI ");
            Chunk("LIST", () =>
            {
                Four("hdrl");
                Chunk("avih", () =>
                {
                    writer.Write(1000000 / fps); writer.Write(frameBytes * fps); writer.Write(0); writer.Write(0x10);
                    writer.Write(frames); writer.Write(0); writer.Write(1); writer.Write(frameBytes); writer.Write(width); writer.Write(height);
                    for (int i = 0; i < 4; i++) writer.Write(0);
                });
                Chunk("LIST", () =>
                {
                    Four("strl");
                    Chunk("strh", () =>
                    {
                        Four("vids"); Four("DIB "); writer.Write(0); writer.Write((short)0); writer.Write((short)0);
                        writer.Write(0); writer.Write(1); writer.Write(fps); writer.Write(0); writer.Write(frames); writer.Write(frameBytes);
                        writer.Write(-1); writer.Write(0); writer.Write((short)0); writer.Write((short)0); writer.Write((short)width); writer.Write((short)height);
                    });
                    Chunk("strf", () =>
                    {
                        writer.Write(40); writer.Write(width); writer.Write(height); writer.Write((short)1); writer.Write((short)24);
                        writer.Write(0); writer.Write(frameBytes); for (int i = 0; i < 4; i++) writer.Write(0);
                    });
                });
            });
            var offsets = new List<int>();
            Chunk("LIST", () =>
            {
                long origin = file.Position; Four("movi");
                for (int frame = 0; frame < frames; frame++)
                {
                    offsets.Add((int)(file.Position - origin));
                    Chunk("00db", () =>
                    {
                        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                        { writer.Write((byte)(80 + frame)); writer.Write((byte)(50 + y)); writer.Write((byte)(x + frame)); }
                    });
                }
            });
            Chunk("idx1", () => { foreach (int offset in offsets) { Four("00db"); writer.Write(0x10); writer.Write(offset); writer.Write(frameBytes); } });
        });
    }

    internal static async Task WaitAsync(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline) { if (condition()) return; await Task.Delay(50); }
        throw new Exception(message);
    }
}

public partial class MainWindow
{
    internal async Task RunMovieSmokeTestAsync(string fixture)
    {
        AddPanel(this, new RoutedEventArgs());
        var cell = cells.First(); var settings = new MovieTile { FilePath = fixture, Volume = 0, PositionSeconds = 0.5 };
        cell.Panel.Movies[cell.Index] = settings; AttachMovie(cell); UpdateLayout();
        var view = cell.MovieView!;
        await MovieSelfTest.WaitAsync(() => view.IsOpened, "Generated AVI did not open as video.");
        if (view.IsPlaying) throw new Exception("Restored movie started automatically.");
        await MovieSelfTest.WaitAsync(() => view.Position >= 0.4, "Saved playback position was not restored.");
        view.Toggle(); await MovieSelfTest.WaitAsync(() => view.Position > 0.8, "Movie playback did not advance.");
        view.Toggle(); await Task.Delay(150); double paused = view.Position; await Task.Delay(250);
        if (view.IsPlaying || Math.Abs(view.Position - paused) > 0.15) throw new Exception("Pause did not hold playback position.");
        view.Seek(1.5); await MovieSelfTest.WaitAsync(() => Math.Abs(view.Position - 1.5) < 0.2, "Movie seek failed.");
        view.Toggle(); TogglePlayer(cell); ReturnPlayer(cell);
        if (cell.MovieView != view || !view.IsPlaying) throw new Exception("Expand/Return replaced or stopped movie playback.");
        view.Toggle();
        foreach (var size in new[] { (260, 200), (540, 330) })
        {
            var parent = (System.Windows.Controls.Grid)view.Parent; parent.Children.Remove(view);
            var preview = new Window { Content = view, Width = size.Item1, Height = size.Item2, WindowStyle = WindowStyle.None,
                Background = Brushes.Black, ShowInTaskbar = false, Left = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
            try
            {
                preview.Show(); preview.UpdateLayout(); await Task.Delay(100);
                if (view.DesiredSize.Width > size.Item1 + 1 || view.DesiredSize.Height > size.Item2 + 1) throw new Exception("Movie controls overflow the compact viewport.");
                var image = new RenderTargetBitmap(size.Item1, size.Item2, 96, 96, PixelFormats.Pbgra32); image.Render(preview);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
                using var output = File.Create(Path.Combine(Path.GetTempPath(), $"perch-movie-{size.Item1}.png")); png.Save(output);
            }
            finally { preview.Content = null; preview.Close(); parent.Children.Add(view); }
        }
        view.Stop(); if (view.IsPlaying || settings.PositionSeconds > 0.1) throw new Exception("Stop did not rewind.");
        view.Seek(2); Release(cell, false);
        if (!view.IsDisposed || view.IsPlaying) throw new Exception("Movie release did not dispose playback.");
        await RestoreAssignmentsAsync();
        var restored = cell.MovieView ?? throw new Exception("Movie restore did not recreate its view.");
        await MovieSelfTest.WaitAsync(() => restored.IsOpened, "Saved movie did not reopen.");
        if (restored.IsPlaying) throw new Exception("Movie restore auto-played.");
        _ = BuildWindowDiagnostics(); Release(cell, true);
        if (IsOccupied(cell) || cell.Panel.Movies.ContainsKey(cell.Index) || !restored.IsDisposed) throw new Exception("Movie removal retained its tile or player.");
        string broken = fixture + ".broken.avi";
        try
        {
            File.WriteAllText(broken, "This is an intentionally invalid video fixture.");
            AddMovie(cell); var failed = cell.MovieView!; failed.Open(broken);
            await MovieSelfTest.WaitAsync(() => failed.PlaybackStatus.StartsWith("Cannot play this video"), "Unsupported/corrupt movie did not show a playback error.");
            if (failed.IsPlaying || failed.IsOpened) throw new Exception("Failed movie retained active playback.");
        }
        finally { Release(cell, true); File.Delete(broken); }
    }
}
