using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WorkspaceHost;

internal sealed class RoostTerminalView : UserControl, IDisposable
{
    internal WindowSurface Surface { get; } = new();
    private readonly TextBlock message;
    private readonly Button release;
    private bool disposed;
    internal WindowInfo? Window => Surface.Lease?.Window;
    internal event Action<WindowInfo>? AttachRequested;
    internal event Action? Changed;

    internal RoostTerminalView()
    {
        var root = new DockPanel { AllowDrop = true, Background = Brushes.Transparent };
        release = new Button { Content = "Release", Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed,
            ToolTip = "Return the application to the desktop. It stays running." };
        DockPanel.SetDock(release, Dock.Top);
        root.Children.Add(release);
        message = new TextBlock { Text = "Drop a running application here", TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(125, 147, 174)), FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(7) };
        Surface.Visibility = Visibility.Hidden;
        var viewport = new Grid();
        viewport.Children.Add(Surface);
        viewport.Children.Add(message);
        root.Children.Add(new Border
        {
            Child = viewport,
            BorderBrush = new SolidColorBrush(Color.FromRgb(66, 84, 109)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(3, 0, 3, 3)
        });
        Content = root;
        release.Click += (_, _) => Release();
        root.DragOver += (_, e) =>
        {
            e.Effects = Window == null && e.Data.GetDataPresent(typeof(WindowInfo)) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        root.Drop += (_, e) =>
        {
            // Keep the outer tile from replacing the entire Roost dashboard.
            e.Handled = true;
            if (Window == null && e.Data.GetData(typeof(WindowInfo)) is WindowInfo window)
                AttachRequested?.Invoke(window);
        };
    }

    internal void Attach(WindowInfo window)
    {
        if (disposed) throw new ObjectDisposedException(nameof(RoostTerminalView));
        Surface.Visibility = Visibility.Visible;
        Surface.UpdateLayout();
        try { Surface.Attach(window); }
        catch
        {
            Surface.Visibility = Visibility.Hidden;
            throw;
        }
        // Show after reparenting in case the shell's saved styles were hidden.
        Native.ShowWindow(window.Handle, 8);
        message.Text = "";
        message.Visibility = Visibility.Collapsed;
        release.Visibility = Visibility.Visible;
        Changed?.Invoke();
    }

    internal void Release()
    {
        Surface.Release();
        Surface.Visibility = Visibility.Hidden;
        message.Text = "Drop a running application here";
        message.Visibility = Visibility.Visible;
        release.Visibility = Visibility.Collapsed;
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
        if (Window == null && (message.Text != "Drop a running application here" ||
            message.Visibility != Visibility.Visible || release.Visibility != Visibility.Collapsed || Surface.IsVisible))
            throw new Exception("Empty Terminal must show only the application drop target.");
        if (Surface.ActualHeight < 70 || Surface.ActualWidth < 120 ||
            (Window != null && release.TranslatePoint(new Point(release.ActualWidth, 0), this).X > ActualWidth + 1))
            throw new Exception("Terminal viewport or controls do not fit the Roost panel.");
    }
}
