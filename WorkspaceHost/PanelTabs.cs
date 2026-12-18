using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace WorkspaceHost;

public partial class MainWindow
{
    void SetPaneTabMode(PanelProfile panel, int paneIndex, bool enabled)
    {
        panel.EnsurePanes();
        panel.Panes[paneIndex].EnableTabs = enabled;
        panel.SyncTabSummary();
    }

    StackPanel PaneTabStrip(PanelProfile panel, int paneIndex) =>
        (StackPanel)panelLayouts[panel].Grid.Children.OfType<ScrollViewer>()
            .Single(scroll => ReferenceEquals(scroll.Tag, panel.Panes[paneIndex])).Content;

    void ConfigurePanelTabs(PanelProfile panel)
    {
        panel.EnsurePanes();
        var grid = panelLayouts[panel].Grid;
        foreach (var oldStrip in grid.Children.OfType<ScrollViewer>().Where(s => s.Tag is PaneProfile).ToList())
            grid.Children.Remove(oldStrip);
        foreach (var cell in cells.Where(c => c.Panel == panel))
        {
            UIElement tile = expandedCells.TryGetValue(cell, out var expanded) ? expanded.Placeholder : cell.Tile;
            int paneIndex = panel.PaneIndex(cell.Index);
            tile.Visibility = paneIndex >= 0 && panel.IsSelectedSlot(cell.Index) ? Visibility.Visible : Visibility.Hidden;
            if (paneIndex < 0) continue;
            Grid.SetRow(tile, paneIndex / panel.Columns);
            Grid.SetColumn(tile, paneIndex % panel.Columns);
            Grid.SetRowSpan(tile, 1); Grid.SetColumnSpan(tile, 1);
            var margin = new Thickness(1, panel.Panes[paneIndex].EnableTabs ? 32 : 1,
                panel.EnableResizeDividers && paneIndex % panel.Columns < panel.Columns - 1 ? 7 : 1,
                panel.EnableResizeDividers && paneIndex / panel.Columns < panel.Rows - 1 ? 7 : 1);
            cell.Tile.Margin = expanded == null ? margin : new Thickness(1);
            if (expanded != null) expanded.Placeholder.Margin = margin;
        }
        for (int paneIndex = 0; paneIndex < panel.Panes.Count; paneIndex++)
        {
            var pane = panel.Panes[paneIndex];
            if (!pane.EnableTabs) continue;
            var strip = new StackPanel { Orientation = Orientation.Horizontal };
            var scroll = new ScrollViewer
            {
                Content = strip, Tag = pane, Height = 30, VerticalAlignment = VerticalAlignment.Top,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(1, 0, panel.EnableResizeDividers && paneIndex % panel.Columns < panel.Columns - 1 ? 7 : 1, 0)
            };
            Grid.SetRow(scroll, paneIndex / panel.Columns); Grid.SetColumn(scroll, paneIndex % panel.Columns);
            Panel.SetZIndex(scroll, 2); grid.Children.Add(scroll);
            foreach (int slot in pane.TabOrder)
            {
                var cell = cells.Single(c => c.Panel == panel && c.Index == slot);
                var header = new StackPanel { Orientation = Orientation.Horizontal };
                var label = new TextBlock { MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis };
                label.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = cell.Label });
                var select = new Button { Content = label, ToolTip = "Select tab", FontWeight = slot == pane.SelectedTab ? FontWeights.Bold : FontWeights.Normal };
                select.Click += (_, _) =>
                {
                    pane.SelectedTab = slot; panel.SyncTabSummary();
                    ConfigurePanelTabs(panel); UpdateLayout(); ResizeDockedWindows();
                };
                header.Children.Add(select);
                var menu = new ContextMenu();
                var close = new MenuItem { Header = "Close tab", ToolTip = "Close tab and release its contents", IsEnabled = pane.TabOrder.Count > 1 };
                close.Click += (_, _) => Guard(() =>
                {
                    Release(cell, true); pane.TabOrder.Remove(slot);
                    if (pane.SelectedTab == slot) pane.SelectedTab = pane.TabOrder[0];
                    panel.SyncTabSummary(); ConfigurePanelTabs(panel); UpdateLayout(); ResizeDockedWindows();
                });
                menu.Items.Add(close); select.ContextMenu = menu; strip.Children.Add(header);
            }
            if (pane.TabOrder.Count >= 5) continue;
            var add = new Button { Content = "+", ToolTip = "Add tab to this pane", Padding = new Thickness(8, 0, 8, 0) };
            add.Click += (_, _) =>
            {
                int slot = panel.NextSlot();
                pane.TabOrder.Add(slot); pane.SelectedTab = slot; panel.SyncTabSummary();
                for (int index = 0; index < panel.Capacity; index++)
                    if (!cells.Any(c => c.Panel == panel && c.Index == index)) CreateCell(panel, index, grid);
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
        var lease = native.Surface.Lease; var anchor = native.Surface.Handle;
        if (panel.EnableTabs) throw new Exception("Tabs must default to off.");
        SetPaneTabMode(panel, 0, true); ConfigureDividers(panel);
        for (int count = 1; count < 5; count++)
        {
            PaneTabStrip(panel, 0).Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            cells.Single(c => c.Panel == panel && c.Index == panel.Panes[0].SelectedTab).Header.ContextMenu!.IsOpen = false;
        }
        UpdateLayout();
        var pane = panel.Panes[0];
        if (pane.TabOrder.Count != 5 || PaneTabStrip(panel, 0).Children.OfType<Button>().Any() || native.Tile.IsVisible ||
            native.Surface.Lease != lease || native.Surface.Handle != anchor)
            throw new Exception("Per-pane tab limit or native retention failed.");
        var first = (StackPanel)PaneTabStrip(panel, 0).Children[0];
        ((Button)first.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); UpdateLayout();
        if (!native.Tile.IsVisible || native.Surface.Lease != lease)
            throw new Exception("Switching tabs did not restore the native tile.");
        TogglePlayer(native); ReturnPlayer(native);
        if (native.Surface.Lease != lease || Grid.GetColumnSpan(native.Tile) != 1)
            throw new Exception("Tabbed Expand/Return lost the native tile.");
        var lastTab = (Button)((StackPanel)PaneTabStrip(panel, 0).Children[4]).Children[0];
        ((MenuItem)lastTab.ContextMenu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (pane.TabOrder.Count != 4 || PaneTabStrip(panel, 0).Children.OfType<Button>().Count() != 1)
            throw new Exception("Closing a tab did not restore the add button.");
        var saved = System.Text.Json.JsonSerializer.Deserialize<Profile>(System.Text.Json.JsonSerializer.Serialize(profile))!;
        saved.Validate(); var copy = saved.Panels.Single().Panes[0];
        if (!copy.EnableTabs || !copy.TabOrder.SequenceEqual(pane.TabOrder) || copy.SelectedTab != pane.SelectedTab)
            throw new Exception("Pane tabs did not round trip.");
        SetPaneTabMode(panel, 0, false); ConfigureDividers(panel); UpdateLayout();
        if (panelLayouts[panel].Grid.Children.OfType<ScrollViewer>().Any() || !native.Tile.IsVisible || native.Surface.Lease != lease)
            throw new Exception("Disabling pane tabs did not retain its selected content.");
        SetPaneTabMode(panel, 0, true); ConfigureDividers(panel);
        if (panel.Panes[0].TabOrder.Count != 4) throw new Exception("Re-enabling tabs lost retained contents.");
        RowsChoice.SelectedItem = 2; ApplyGrid(this, new RoutedEventArgs());
        panel.EnableResizeDividers = true; ConfigureDividers(panel); UpdateLayout();
        var plain = cells.Single(c => c.Panel == panel && c.Index == panel.Panes[1].SelectedTab);
        AddCalculator(plain); var plainView = plain.CalculatorView;
        var grid = panelLayouts[panel].Grid;
        if (grid.Children.OfType<System.Windows.Controls.Primitives.Thumb>().Count() != 1 ||
            !native.Tile.IsVisible || !plain.Tile.IsVisible || Grid.GetRow(native.Tile) != 0 || Grid.GetRow(plain.Tile) != 1)
            throw new Exception("Native tabbed/plain split did not preserve its two panes and divider.");
        ResizeDivider(panel, false, 0, 30);
        TogglePlayer(native); ResizeDivider(panel, false, 0, -20); ReturnPlayer(native); UpdateLayout();
        if (native.Surface.Lease != lease || native.Surface.Handle != anchor || plain.CalculatorView != plainView ||
            !native.Tile.IsVisible || !plain.Tile.IsVisible)
            throw new Exception("Mixed split divider or Expand/Return replaced a native app or adjacent view.");
    }
}
