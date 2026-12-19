using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WorkspaceHost;

public partial class MainWindow
{
    internal void RunSplitPaneSmokeTest()
    {
        var legacy = JsonSerializer.Deserialize<Profile>("""
            {"Panels":[{"Columns":1,"Rows":2,"EnableTabs":true,"TabOrder":[0,1],"SelectedTab":1}]}
            """)!;
        legacy.Validate();
        if (legacy.Panels[0].Panes.Count != 2 || !legacy.Panels[0].Panes[0].TabOrder.SequenceEqual(new[] { 0, 1 }) ||
            legacy.Panels[0].Panes[0].SelectedTab != 1 || legacy.Panels[0].Panes[1].EnableTabs)
            throw new Exception("Legacy panel tabs did not migrate into the first split pane.");

        AddPanel(this, new RoutedEventArgs()); UpdateLayout();
        var panel = profile.Panels.Single();
        var original = cells.Single();
        SetPaneTabMode(panel, 0, true); ConfigureDividers(panel); UpdateLayout();
        var initialTab = (Button)((StackPanel)PaneTabStrip(panel, 0).Children[0]).Children[0];
        var initialMenu = initialTab.ContextMenu;
        initialMenu.PlacementTarget = initialTab;
        initialMenu.IsOpen = true;
        try
        {
            if (!ReferenceEquals(initialMenu, original.Header.ContextMenu) ||
                initialMenu.Items.OfType<MenuItem>().Single(item => (string)item.Header == "Close tab").IsEnabled)
                throw new Exception("Initial tab did not expose tile actions or allowed closing the only tab.");
            var calculatorAction = initialMenu.Items.OfType<MenuItem>().Single(item => (string)item.Header == "Add _calculator");
            if (!calculatorAction.IsEnabled) throw new Exception("Initial empty tab cannot add content.");
            calculatorAction.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        finally { initialMenu.IsOpen = false; }
        if (original.CalculatorView == null || panel.Panes[0].TabOrder.Count != 1)
            throw new Exception("Initial tab required a replacement tab to add content.");
        SetPaneTabMode(panel, 0, false); ConfigureDividers(panel);
        var originalView = original.CalculatorView;
        Exception? dialogFailure = null;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var dialog = OwnedWindows.Cast<Window>().Single(w => w.Title == "Configure panels");
            try
            {
                var content = (StackPanel)dialog.Content;
                var choices = content.Children.OfType<ComboBox>().ToArray();
                var options = content.Children.OfType<CheckBox>().ToArray();
                choices[1].SelectedItem = 1; choices[2].SelectedItem = 2;
                choices[3].SelectedIndex = 0;
                options[0].IsChecked = true; options[1].IsChecked = true;
                var apply = content.Children.OfType<Button>().Single(b => (string)b.Content == "Apply grid");
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                choices[3].SelectedIndex = 1;
                if (options[1].IsChecked == true) throw new Exception("Plain pane inherited the other pane's tabs option.");
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catch (Exception error) { dialogFailure = error; }
            finally { dialog.Close(); }
        }));
        ConfigurePanels(this, new RoutedEventArgs());
        if (dialogFailure != null) throw new Exception("Configure dialog failed.", dialogFailure);
        UpdateLayout();
        var grid = panelLayouts[panel].Grid;
        var lower = cells.Single(c => c.Index == panel.Panes[1].SelectedTab);
        AddCalculator(lower); var lowerView = lower.CalculatorView;
        if (panel.Rows != 2 || panel.Columns != 1 || !panel.Panes[0].EnableTabs || panel.Panes[1].EnableTabs ||
            !original.Tile.IsVisible || !lower.Tile.IsVisible || original.CalculatorView != originalView ||
            Grid.GetRow(original.Tile) != 0 || Grid.GetRow(lower.Tile) != 1 || Grid.GetRowSpan(original.Tile) != 1)
            throw new Exception("Mixed tabs/plain Apply replaced the split layout or its surviving view.");
        double before = grid.RowDefinitions[0].ActualHeight;
        var divider = grid.Children.OfType<Thumb>().Single();
        divider.RaiseEvent(new DragDeltaEventArgs(0, 35) { RoutedEvent = Thumb.DragDeltaEvent });
        if (grid.RowDefinitions[0].ActualHeight <= before + 10 || original.CalculatorView != originalView || lower.CalculatorView != lowerView)
            throw new Exception("Mixed split divider did not resize or lost contents.");

        void AddTab(int paneIndex)
        {
            PaneTabStrip(panel, paneIndex).Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            cells.Single(c => c.Panel == panel && c.Index == panel.Panes[paneIndex].SelectedTab).Header.ContextMenu!.IsOpen = false;
        }
        AddTab(0); UpdateLayout();
        var extra = cells.Single(c => c.Index == panel.Panes[0].SelectedTab);
        AddCalculator(extra); var extraView = extra.CalculatorView;
        if (original.Tile.IsVisible || !extra.Tile.IsVisible || !lower.Tile.IsVisible || lower.CalculatorView != lowerView)
            throw new Exception("Top tab selection changed the plain lower pane.");
        TogglePlayer(extra); ReturnPlayer(extra); UpdateLayout();
        if (extra.CalculatorView != extraView || Grid.GetRow(extra.Tile) != 0 || Grid.GetRowSpan(extra.Tile) != 1)
            throw new Exception("Expanded extra tab returned to the wrong pane.");
        SetPaneTabMode(panel, 0, false); ConfigureDividers(panel); UpdateLayout();
        if (!extra.Tile.IsVisible || !lower.Tile.IsVisible || grid.Children.OfType<ScrollViewer>().Any())
            throw new Exception("Disabling tabs did not keep the selected view in its pane.");
        SetPaneTabMode(panel, 0, true); SetPaneTabMode(panel, 1, true); ConfigureDividers(panel);
        int topSelected = panel.Panes[0].SelectedTab;
        for (int count = 1; count < 5; count++) AddTab(1);
        if (panel.Panes[1].TabOrder.Count != 5 || PaneTabStrip(panel, 1).Children.OfType<Button>().Any() ||
            panel.Panes[0].SelectedTab != topSelected || extra.CalculatorView != extraView)
            throw new Exception("Lower tabs changed the other pane or exceeded the five-tab limit.");
        var closingTab = (Button)((StackPanel)PaneTabStrip(panel, 1).Children[4]).Children[0];
        closingTab.ContextMenu.Items.OfType<MenuItem>().Single(item => (string)item.Header == "Close tab").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var proportionsBeforeApply = panel.RowProportions.ToArray();
        ApplyGrid(this, new RoutedEventArgs());
        if (!panel.RowProportions.SequenceEqual(proportionsBeforeApply))
            throw new Exception("Reapplying an unchanged grid after closing a tab reset its divider proportions.");
        SetPaneTabMode(panel, 1, false); ConfigureDividers(panel); UpdateLayout();
        string path = Path.Combine(Path.GetTempPath(), "perch-split-profile-" + Guid.NewGuid() + ".json");
        try
        {
            Profiles.Save(path, profile); var restored = Profiles.Load(path);
            var savedPanel = restored.Panels.Single();
            if (!savedPanel.Panes[0].EnableTabs || savedPanel.Panes[1].EnableTabs ||
                !savedPanel.RowProportions.SequenceEqual(panel.RowProportions) ||
                !savedPanel.Panes[1].TabOrder.SequenceEqual(panel.Panes[1].TabOrder))
                throw new Exception("Mixed panes and divider proportions did not round trip.");
            var invalid = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(restored))!;
            invalid.Panels[0].Panes[1].TabOrder.Add(invalid.Panels[0].Panes[0].SelectedTab);
            try { invalid.Validate(); throw new Exception("Duplicate slot across panes accepted."); }
            catch (InvalidDataException) { }
            invalid = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(restored))!;
            invalid.Panels[0].Panes[0].SelectedTab = 179;
            try { invalid.Validate(); throw new Exception("Missing selected pane tab accepted."); }
            catch (InvalidDataException) { }

            // Removing the lower pane must retain the upper pane's extra slot,
            // even though its slot ID is greater than the new grid capacity.
            ColumnsChoice.SelectedItem = 1; RowsChoice.SelectedItem = 1;
            ApplyGrid(this, new RoutedEventArgs()); UpdateLayout();
            if (panel.Panes.Count != 1 || extra.CalculatorView != extraView || !extra.Tile.IsVisible ||
                panel.Calculators.ContainsKey(lower.Index) || !panel.Calculators.ContainsKey(extra.Index))
                throw new Exception("Shrinking the grid discarded a surviving pane's extra tab.");
            ColumnsChoice.SelectedItem = 2; ApplyGrid(this, new RoutedEventArgs()); UpdateLayout();
            if (extra.CalculatorView != extraView || Grid.GetColumn(extra.Tile) != 0 || grid.Children.OfType<Thumb>().Count() != 1)
                throw new Exception("Growing a mixed grid lost its tab or column divider.");
            double columnBefore = grid.ColumnDefinitions[0].ActualWidth;
            grid.Children.OfType<Thumb>().Single().RaiseEvent(new DragDeltaEventArgs(30, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            if (grid.ColumnDefinitions[0].ActualWidth <= columnBefore + 10)
                throw new Exception("Column divider did not resize a tabbed/plain split.");
            profile = restored; Build(); UpdateLayout();
            panel = profile.Panels.Single(); grid = panelLayouts[panel].Grid;
            if (panel.Rows != 2 || grid.Children.OfType<Thumb>().Count() != 1 ||
                cells.Count(c => c.Tile.IsVisible) != 2 || cells.Single(c => c.Index == panel.Panes[0].SelectedTab).CalculatorView == null)
                throw new Exception("Restoring the mixed split did not restore visible pane contents.");
            var preview = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
            preview.Render(this); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(preview));
            using var stream = File.Create(Path.Combine(Path.GetTempPath(), "perch-split-pane-preview.png")); png.Save(stream);
        }
        finally { File.Delete(path); }
    }
}
