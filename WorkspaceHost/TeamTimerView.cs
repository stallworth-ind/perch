using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace WorkspaceHost;

internal sealed class TeamTimerView : UserControl, IDisposable
{
    private readonly TeamTimer settings;
    private readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly CountdownDial dial;
    private readonly Button start;
    private readonly TextBlock name;
    internal event Action? EditRequested;

    internal TeamTimerView(TeamTimer settings)
    {
        this.settings = settings;
        var root = new DockPanel { Margin = new Thickness(8), LastChildFill = true };
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
        var edit = new Button { Content = "Edit", Padding = new Thickness(8, 2, 8, 2), FontSize = 11, Margin = new Thickness(2) };
        edit.Click += (_, _) => EditRequested?.Invoke();
        DockPanel.SetDock(edit, Dock.Right);
        heading.Children.Add(edit);
        name = new TextBlock { Text = settings.Name, FontSize = 14, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.WhiteSmoke, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = settings.Name };
        heading.Children.Add(name);
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 5, 0, 0) };
        start = new Button { MinWidth = 65, Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(3, 0, 3, 0) };
        var reset = new Button { Content = "Reset", Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(3, 0, 3, 0) };
        start.Click += (_, _) =>
        {
            if (settings.DeadlineUtc != null) settings.Pause(DateTimeOffset.UtcNow);
            else settings.Start(DateTimeOffset.UtcNow);
            Refresh();
        };
        reset.Click += (_, _) => { settings.Reset(); Refresh(); };
        actions.Children.Add(start);
        actions.Children.Add(reset);
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);
        dial = new CountdownDial(settings);
        root.Children.Add(dial);
        Content = root;
        tick.Tick += (_, _) => Refresh();
        Refresh();
        tick.Start();
    }

    private void Refresh()
    {
        settings.Complete(DateTimeOffset.UtcNow);
        start.Content = settings.DeadlineUtc != null ? "Pause" : settings.RemainingSeconds <= 0 ? "Restart" : "Start";
        dial.InvalidateVisual();
    }

    internal void RefreshSettings()
    {
        name.Text = settings.Name;
        name.ToolTip = settings.Name;
        Refresh();
    }

    public void Dispose() => tick.Stop();

    internal void VerifyViewport()
    {
        if (dial.ActualWidth < 70 || dial.ActualHeight < 55 || start.ActualHeight < 15)
            throw new Exception("Team timer countdown or controls do not fit the tile.");
    }

    private sealed class CountdownDial(TeamTimer timer) : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            double diameter = Math.Min(ActualWidth, ActualHeight) - 10;
            if (diameter < 10) return;
            double radius = diameter / 2;
            var center = new Point(ActualWidth / 2, ActualHeight / 2);
            double remaining = timer.Remaining(DateTimeOffset.UtcNow);
            double fraction = Math.Clamp(remaining / timer.DurationSeconds, 0, 1);
            var color = new SolidColorBrush(remaining <= 0 ? Color.FromRgb(255, 187, 93) : Color.FromRgb(99, 197, 218));
            double stroke = Math.Clamp(diameter * 0.035, 3, 8);
            drawing.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(42, 58, 78)), stroke), center, radius, radius);
            if (fraction >= 0.99999 || remaining <= 0)
                drawing.DrawEllipse(null, new Pen(color, stroke), center, radius, radius);
            else if (fraction > 0)
            {
                var arc = new StreamGeometry();
                using (var path = arc.Open())
                {
                    path.BeginFigure(new Point(center.X, center.Y - radius), false, false);
                    double angle = fraction * Math.PI * 2 - Math.PI / 2;
                    path.ArcTo(new Point(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle)),
                        new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise, true, false);
                }
                drawing.DrawGeometry(null, new Pen(color, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
            }
            var span = TimeSpan.FromSeconds(Math.Ceiling(remaining));
            string time = span.TotalDays >= 1 ? $"{(int)span.TotalDays}d {span:hh\\:mm\\:ss}" :
                span.TotalHours >= 1 ? $"{(int)span.TotalHours:00}:{span:mm\\:ss}" : $"{span:mm\\:ss}";
            string status = remaining <= 0 ? "TIME'S UP" : timer.DeadlineUtc != null ? "RUNNING" :
                remaining < timer.DurationSeconds ? "PAUSED" : "READY";
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double fontSize = Math.Clamp(diameter * 0.2, 12, 46);
            var text = new FormattedText(time, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), fontSize, Brushes.WhiteSmoke, dpi);
            if (text.Width > diameter * 0.82)
                text.SetFontSize(fontSize * diameter * 0.82 / text.Width);
            drawing.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2 - 5));
            var caption = new FormattedText(status, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), Math.Clamp(diameter * 0.065, 8, 12), color, dpi);
            drawing.DrawText(caption, new Point(center.X - caption.Width / 2, center.Y + text.Height / 2));
        }
    }
}
