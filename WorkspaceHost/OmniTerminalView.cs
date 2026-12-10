using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WorkspaceHost;

internal sealed class OmniTerminalView : UserControl, IDisposable
{
    internal WindowSurface Surface { get; } = new();
    private readonly TextBlock message;
    private readonly Button open;
    private readonly Button release;
    private bool disposed;
    internal bool AutoPaused { get; private set; }
    internal bool ManuallyOpened { get; set; }
    internal WindowInfo? Window => Surface.Lease?.Window;
    internal event Action? OpenRequested;
    internal event Action? Changed;

    internal OmniTerminalView()
    {
        var root = new DockPanel();
        var toolbar = new WrapPanel { Margin = new Thickness(2) };
        open = new Button { Content = "Open Git Bash", Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(2) };
        release = new Button { Content = "Release", Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(2), IsEnabled = false,
            ToolTip = "Return Git Bash to the desktop. The shell stays open." };
        toolbar.Children.Add(open);
        toolbar.Children.Add(release);
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        message = new TextBlock { Text = "Open Git Bash to use it here.", TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.LightSteelBlue, Margin = new Thickness(7, 3, 7, 5) };
        DockPanel.SetDock(message, Dock.Top);
        root.Children.Add(message);
        root.Children.Add(new Border
        {
            Child = Surface,
            BorderBrush = new SolidColorBrush(Color.FromRgb(66, 84, 109)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(3, 0, 3, 3)
        });
        Content = root;
        open.Click += (_, _) => { AutoPaused = false; OpenRequested?.Invoke(); };
        release.Click += (_, _) => Release();
    }

    internal void Attach(WindowInfo window)
    {
        if (disposed) throw new ObjectDisposedException(nameof(OmniTerminalView));
        Surface.UpdateLayout();
        Surface.Attach(window);
        // Show after reparenting in case the shell's saved styles were hidden.
        Native.ShowWindow(window.Handle, 8);
        AutoPaused = false;
        message.Text = "";
        message.Visibility = Visibility.Collapsed;
        release.IsEnabled = true;
        open.IsEnabled = false;
        Changed?.Invoke();
    }

    internal void SetBusy(bool busy)
    {
        open.IsEnabled = !busy && Window == null;
        if (busy)
        {
            message.Text = "Opening Git Bash...";
            message.Visibility = Visibility.Visible;
        }
    }

    internal void ShowError(string error)
    {
        message.Text = error;
        message.Visibility = Visibility.Visible;
        open.IsEnabled = Window == null;
    }

    internal void ResumeAutomaticLoading() => AutoPaused = false;

    internal void Release()
    {
        Surface.Release();
        AutoPaused = true;
        message.Text = "Git Bash released to the desktop. Open Git Bash to dock it again.";
        message.Visibility = Visibility.Visible;
        release.IsEnabled = false;
        open.IsEnabled = !disposed;
        Changed?.Invoke();
    }

    internal void Reconcile()
    {
        if (Window is { } window && !Native.IsWindow(window.Handle)) Release();
        Surface.ResizeAttachedWindow();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Release();
        Surface.Dispose();
    }

    internal void VerifyViewport()
    {
        if (Surface.ActualHeight < 70 || Surface.ActualWidth < 120 ||
            release.TranslatePoint(new Point(release.ActualWidth, 0), this).X > ActualWidth + 1)
            throw new Exception("Terminal viewport or controls do not fit the Omni panel.");
    }
}
