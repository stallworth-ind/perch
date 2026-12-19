using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WorkspaceHost;

public partial class MainWindow
{
    static readonly RoutedCommand RestoreAssignmentsCommand = new();
    Window? shortcutHelpWindow;

    void OpenShortcutHelp(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (shortcutHelpWindow != null)
        {
            shortcutHelpWindow.WindowState = WindowState.Normal;
            shortcutHelpWindow.Activate();
            return;
        }

        var body = new StackPanel { Margin = new Thickness(18) };
        body.Children.Add(new TextBlock
        {
            Text = "Keyboard shortcuts", FontSize = 18,
            Margin = new Thickness(0, 0, 0, 14)
        });
        foreach (var (keys, action) in new[]
        {
            ("Ctrl+O", "Open a profile"),
            ("Ctrl+S", "Save the profile"),
            ("Ctrl+Shift+R", "Restore saved assignments"),
            ("Ctrl+Shift+A", "Show or hide Available Applications"),
            ("Ctrl+F", "Open the File menu"),
            ("Ctrl+L", "Open the Layout menu"),
            ("Ctrl+V", "Open the View menu"),
            ("Ctrl+H", "Open the Help menu"),
            ("Esc", "Return expanded tiles to the grid"),
            ("F1", "Show keyboard shortcuts")
        })
        {
            var row = new Grid { Margin = new Thickness(0, 5, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(new TextBlock { Text = keys, FontWeight = FontWeights.SemiBold });
            var description = new TextBlock { Text = action, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(description, 1);
            row.Children.Add(description);
            body.Children.Add(row);
        }
        body.Children.Add(new TextBlock
        {
            Text = "Shortcuts apply while Perch has keyboard focus. Focused editors may handle their own shortcuts.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0)
        });
        var help = OptionsDialog("Keyboard shortcuts", body);
        help.Width = 540;
        help.Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        help.MaxHeight = SystemParameters.WorkArea.Height;
        DarkTitleBar.Attach(help);
        shortcutHelpWindow = help;
        help.Closed += (_, _) => shortcutHelpWindow = null;
        help.Show();
    });
}
