using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Collections.Concurrent;

namespace WorkspaceHost;

/// <summary>Dockable output from the real native roost-monitor --watch process.</summary>
internal sealed class RoostMonitorView : UserControl, IDisposable
{
    private readonly RoostWatchController controller;
    private readonly Queue<string> lines = new();
    private readonly ConcurrentQueue<string> pending = new();
    private int flushScheduled;
    private readonly TextBox output;
    private bool disposed;

    internal string OutputText => output.Text;

    public RoostMonitorView(RoostWatchController controller)
    {
        this.controller = controller;
        output = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11,
            Background = new SolidColorBrush(Color.FromRgb(8, 13, 19)),
            Foreground = new SolidColorBrush(Color.FromRgb(219, 232, 247)),
            BorderThickness = new System.Windows.Thickness(0),
            Margin = new System.Windows.Thickness(0),
            VerticalContentAlignment = System.Windows.VerticalAlignment.Top,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = "Starting Roost monitor…\n"
        };
        Content = output;
        controller.OutputLine += OnLine;
    }

    private void OnLine(string line)
    {
        if (Dispatcher.HasShutdownStarted)
            return;
        pending.Enqueue(line);
        while (pending.Count > 1000)
            pending.TryDequeue(out _);
        ScheduleFlush();
    }

    private void ScheduleFlush()
    {
        if (Interlocked.Exchange(ref flushScheduled, 1) != 0 || Dispatcher.HasShutdownStarted)
            return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Flush));
    }

    private void Flush()
    {
        try
        {
            if (disposed)
                return;
            bool follow = output.VerticalOffset >= output.ExtentHeight - output.ViewportHeight - 2;
            while (pending.TryDequeue(out var line))
                lines.Enqueue(line);
            while (lines.Count > 500)
                lines.Dequeue();
            output.Text = string.Join(Environment.NewLine, lines) + Environment.NewLine;
            if (follow)
                output.ScrollToEnd();
        }
        finally
        {
            Interlocked.Exchange(ref flushScheduled, 0);
            if (!pending.IsEmpty && !disposed)
                ScheduleFlush();
        }
    }

    public void Dispose()
    {
        disposed = true;
        controller.OutputLine -= OnLine;
        while (pending.TryDequeue(out _))
        {
        }
    }
}
