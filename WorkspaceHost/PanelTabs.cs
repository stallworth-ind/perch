using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WorkspaceHost;

public partial class MainWindow
{
    bool SetPanelTabMode(PanelProfile panel, bool enabled)
    {
        if (panel.EnableTabs == enabled) return true;
        if (enabled)
        {
            var existing = cells.Where(c => c.Panel == panel && IsOccupied(c)).Select(c => c.Index).ToList();
            var savedSlots = panel.Assignments.Keys.Concat(panel.Timers.Keys).Concat(panel.Browsers.Keys)
                .Concat(panel.Calculators.Keys).Concat(panel.Authenticators.Keys).Concat(panel.Chats.Keys)
                .Concat(panel.Music.Keys).Concat(panel.Movies.Keys).Concat(panel.Entertainment.Keys);
            if (existing.Concat(savedSlots).Any(i => i >= 5))
            {
                Status.Text = "Move contents from slots 6 and above before enabling tabs (maximum five).";
                return false;
            }
            panel.TabOrder = Enumerable.Range(0, Math.Min(5, panel.Capacity)).ToList();
            panel.SelectedTab = panel.TabOrder[0];
        }
        panel.EnableTabs = enabled;
        return true;
    }

    void ConfigurePanelTabs(PanelProfile panel)
    {
        var grid = panelLayouts[panel].Grid;
        var strip = (StackPanel)grid.Tag;
        strip.Children.Clear();
        strip.Visibility = panel.EnableTabs ? Visibility.Visible : Visibility.Collapsed;
        foreach (var cell in cells.Where(c => c.Panel == panel))
        {
            UIElement tile = expandedCells.TryGetValue(cell, out var expanded) ? expanded.Placeholder : cell.Tile;
            Grid.SetRow(tile, panel.EnableTabs ? 0 : cell.Index / panel.Columns);
            Grid.SetColumn(tile, panel.EnableTabs ? 0 : cell.Index % panel.Columns);
            Grid.SetRowSpan(tile, panel.EnableTabs ? panel.Rows : 1);
            Grid.SetColumnSpan(tile, panel.EnableTabs ? panel.Columns : 1);
            tile.Visibility = !panel.EnableTabs || cell.Index == panel.SelectedTab ? Visibility.Visible : Visibility.Hidden;
        }
        if (!panel.EnableTabs) return;
        foreach (int slot in panel.TabOrder)
        {
            var cell = cells.Single(c => c.Panel == panel && c.Index == slot);
            var header = new StackPanel { Orientation = Orientation.Horizontal };
            var label = new TextBlock { MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis };
            label.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = cell.Label });
            var select = new Button { Content = label, ToolTip = "Select tab", FontWeight = slot == panel.SelectedTab ? FontWeights.Bold : FontWeights.Normal };
            select.Click += (_, _) => { panel.SelectedTab = slot; ConfigurePanelTabs(panel); UpdateLayout(); ResizeDockedWindows(); };
            header.Children.Add(select);
            var menu = new ContextMenu();
            var close = new MenuItem { Header = "Close tab", ToolTip = "Close tab and release its contents", IsEnabled = panel.TabOrder.Count > 1 };
            close.Click += (_, _) => Guard(() =>
            {
                Release(cell, true);
                panel.TabOrder.Remove(slot);
                if (panel.SelectedTab == slot) panel.SelectedTab = panel.TabOrder[0];
                ConfigurePanelTabs(panel); UpdateLayout(); ResizeDockedWindows();
            });
            menu.Items.Add(close);
            select.ContextMenu = menu;
            strip.Children.Add(header);
        }
        if (panel.TabOrder.Count < 5)
        {
            var add = new Button { Content = "+", ToolTip = "Add tab", Padding = new Thickness(8, 0, 8, 0) };
            add.Click += (_, _) =>
            {
                int slot = Enumerable.Range(0, 5).First(i => !panel.TabOrder.Contains(i));
                panel.TabOrder.Add(slot); panel.SelectedTab = slot;
                ConfigurePanelTabs(panel); UpdateLayout(); ResizeDockedWindows();
                var cell = cells.Single(c => c.Panel == panel && c.Index == slot);
                cell.Header.ContextMenu!.PlacementTarget = cell.Header;
                cell.Header.ContextMenu.IsOpen = true;
            };
            strip.Children.Add(add);
        }
    }

    void RunPanelTabsSmokeTest(PanelProfile panel, Cell native)
    {
        var lease = native.Surface.Lease;
        var anchor = native.Surface.Handle;
        if (panel.EnableTabs) throw new Exception("Tabs must default to off.");
        SetPanelTabMode(panel, true);
        ApplyGrid(this, new RoutedEventArgs());
        var grid = panelLayouts[panel].Grid;
        var strip = (StackPanel)grid.Tag;
        for (int count = 1; count < 5; count++)
        {
            var add = strip.Children.OfType<Button>().Single();
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            cells.Single(c => c.Panel == panel && c.Index == panel.SelectedTab).Header.ContextMenu!.IsOpen = false;
        }
        UpdateLayout();
        if (panel.TabOrder.Count != 5 || strip.Children.OfType<Button>().Any() || native.Tile.IsVisible ||
            native.Surface.Lease != lease || native.Surface.Handle != anchor)
            throw new Exception("Tab limit or native retention failed.");
        var first = (StackPanel)strip.Children[0];
        ((Button)first.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        if (!native.Tile.IsVisible || native.Surface.Lease != lease)
            throw new Exception("Switching tabs did not restore the native tile.");
        TogglePlayer(native); ReturnPlayer(native);
        if (native.Surface.Lease != lease || Grid.GetColumnSpan(native.Tile) != panel.Columns)
            throw new Exception("Tabbed Expand/Return lost the native tile.");
        var last = (StackPanel)strip.Children[4];
        var lastTab = (Button)last.Children[0];
        ((MenuItem)lastTab.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (panel.TabOrder.Count != 4 || strip.Children.OfType<Button>().Count() != 1)
            throw new Exception("Closing a tab did not restore the add button.");
        var saved = System.Text.Json.JsonSerializer.Deserialize<Profile>(System.Text.Json.JsonSerializer.Serialize(profile))!;
        saved.Validate();
        var copy = saved.Panels.Single();
        if (!copy.EnableTabs || !copy.TabOrder.SequenceEqual(panel.TabOrder) || copy.SelectedTab != panel.SelectedTab)
            throw new Exception("Panel tabs did not round trip.");
        SetPanelTabMode(panel, false);
        ColumnsChoice.SelectedItem = 4; RowsChoice.SelectedItem = 1;
        ApplyGrid(this, new RoutedEventArgs()); UpdateLayout();
        if (strip.Visibility != Visibility.Collapsed || cells.Any(c => c.Panel == panel && !c.Tile.IsVisible) || native.Surface.Lease != lease)
            throw new Exception("Disabling tabs did not restore the grid.");
    }
}
