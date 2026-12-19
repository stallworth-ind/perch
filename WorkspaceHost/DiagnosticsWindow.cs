using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WorkspaceHost;

internal sealed class DiagnosticsWindow : Window
{
    public DiagnosticsWindow(Func<string> sample)
    {
        Title = "Window and focus diagnostics";
        Width = 1000;
        Height = 650;
        Background = new SolidColorBrush(Color.FromRgb(16, 23, 34));
        Foreground = Brushes.WhiteSmoke;
        var root = new DockPanel { Margin = new Thickness(10) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var refresh = new Button { Content = "Refresh" };
        var copy = new Button { Content = "Copy report" };
        actions.Children.Add(refresh);
        actions.Children.Add(copy);
        DockPanel.SetDock(actions, Dock.Top);
        root.Children.Add(actions);
        var text = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            VerticalContentAlignment = VerticalAlignment.Top,
            Background = Background,
            Foreground = Foreground,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        root.Children.Add(text);
        Content = root;
        void Refresh()
        {
            try
            {
                text.Text = sample();
            }
            catch (Exception ex) { text.Text = ex.ToString(); }
        }
        refresh.Click += (_, _) => Refresh();
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(text.Text);
            }
            catch (Exception error) { text.Text = "Could not copy diagnostics: " + error.Message; }
        };
        Loaded += (_, _) => Refresh();
    }
}
