using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WorkspaceHost;

public partial class MainWindow
{
    void ConfigureDividers(PanelProfile panel)
    {
        var grid = panelLayouts[panel].Grid;
        foreach (var divider in grid.Children.OfType<Thumb>().ToList()) grid.Children.Remove(divider);
        for (int i = 0; i < panel.Columns; i++)
            grid.ColumnDefinitions[i].Width = new GridLength(panel.EnableResizeDividers && panel.ColumnProportions.Count == panel.Columns ? panel.ColumnProportions[i] : 1, GridUnitType.Star);
        for (int i = 0; i < panel.Rows; i++)
            grid.RowDefinitions[i].Height = new GridLength(panel.EnableResizeDividers && panel.RowProportions.Count == panel.Rows ? panel.RowProportions[i] : 1, GridUnitType.Star);
        foreach (var cell in cells.Where(c => c.Panel == panel))
        {
            var margin = new Thickness(1, 1, panel.EnableResizeDividers && cell.Index % panel.Columns < panel.Columns - 1 ? 7 : 1,
                panel.EnableResizeDividers && cell.Index / panel.Columns < panel.Rows - 1 ? 7 : 1);
            cell.Tile.Margin = margin;
            if (expandedCells.TryGetValue(cell, out var expanded)) expanded.Placeholder.Margin = margin;
        }
        ConfigurePanelTabs(panel);
        if (!panel.EnableResizeDividers || panel.EnableTabs) return;
        void Add(bool column, int index)
        {
            var divider = new Thumb
            {
                Cursor = column ? Cursors.SizeWE : Cursors.SizeNS,
                ToolTip = column ? "Drag to resize columns" : "Drag to resize rows",
                HorizontalAlignment = column ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
                VerticalAlignment = column ? VerticalAlignment.Stretch : VerticalAlignment.Bottom
            };
            if (column) divider.Width = 6; else divider.Height = 6;
            var visual = new FrameworkElementFactory(typeof(Border));
            visual.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(66, 84, 109)));
            divider.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = visual };
            if (column) { Grid.SetColumn(divider, index); Grid.SetRowSpan(divider, panel.Rows); }
            else { Grid.SetRow(divider, index); Grid.SetColumnSpan(divider, panel.Columns); }
            Panel.SetZIndex(divider, 10);
            divider.DragStarted += (_, _) => SelectPanel(panel);
            divider.DragDelta += (_, e) => ResizeDivider(panel, column, index, column ? e.HorizontalChange : e.VerticalChange);
            grid.Children.Add(divider);
        }
        for (int i = 0; i < panel.Columns - 1; i++) Add(true, i);
        for (int i = 0; i < panel.Rows - 1; i++) Add(false, i);
    }
    void ResizeDivider(PanelProfile panel, bool column, int index, double delta)
    {
        var grid = panelLayouts[panel].Grid;
        double[] pixels = column ? grid.ColumnDefinitions.Select(d => d.ActualWidth).ToArray() : grid.RowDefinitions.Select(d => d.ActualHeight).ToArray();
        double pair = pixels[index] + pixels[index + 1];
        if (pair <= 0) return;
        // Tiny outer panels remain resizable; clamp to half the pair when necessary.
        double minimum = Math.Min(column ? 120 : 90, pair / 2);
        pixels[index] = Math.Clamp(pixels[index] + delta, minimum, pair - minimum);
        pixels[index + 1] = pair - pixels[index];
        double total = pixels.Sum();
        var proportions = pixels.Select(v => Math.Max(0.001, v / total)).ToList();
        if (column) panel.ColumnProportions = proportions; else panel.RowProportions = proportions;
        for (int i = 0; i < proportions.Count; i++)
        {
            var length = new GridLength(proportions[i], GridUnitType.Star);
            if (column) grid.ColumnDefinitions[i].Width = length; else grid.RowDefinitions[i].Height = length;
        }
        grid.UpdateLayout(); ResizeDockedWindows();
    }
    internal void RunDividerSmokeTest(WindowInfo fixture)
    {
        var host = new MainWindow(false) { ShowInTaskbar = false };
        try
        {
            host.Show(); host.AddPanel(host, new RoutedEventArgs());
            var panel = host.profile.Panels.Single();
            if (panel.EnableResizeDividers || panel.Columns != 1 || panel.Rows != 1) throw new Exception("New panel defaults changed.");
            host.ColumnsChoice.SelectedItem = 2; host.RowsChoice.SelectedItem = 2;
            host.ApplyGrid(host, new RoutedEventArgs());
            panel.EnableResizeDividers = true; host.ConfigureDividers(panel); host.UpdateLayout();
            var grid = host.panelLayouts[panel].Grid;
            if (grid.Children.OfType<Thumb>().Count() != 2) throw new Exception("Panel dividers were not created.");
            var cell = host.cells.First(); host.Attach(cell, fixture);
            var lease = cell.Surface.Lease; var anchor = cell.Surface.Handle;
            var calculator = host.cells[1]; host.AddCalculator(calculator); var calculatorView = calculator.CalculatorView;
            double before = grid.ColumnDefinitions[0].ActualWidth;
            host.ResizeDivider(panel, true, 0, -60); host.ResizeDivider(panel, false, 0, 40);
            if (grid.ColumnDefinitions[0].ActualWidth >= before - 10 || cell.Surface.Lease != lease || cell.Surface.Handle != anchor || calculator.CalculatorView != calculatorView)
                throw new Exception("Divider resize lost state or did not resize columns.");
            var saved = System.Text.Json.JsonSerializer.Deserialize<Profile>(System.Text.Json.JsonSerializer.Serialize(host.profile))!;
            saved.Validate();
            if (!saved.Panels[0].EnableResizeDividers || !saved.Panels[0].ColumnProportions.SequenceEqual(panel.ColumnProportions) || !saved.Panels[0].RowProportions.SequenceEqual(panel.RowProportions))
                throw new Exception("Divider settings did not round trip.");
            host.TogglePlayer(cell); host.ResizeDivider(panel, true, 0, 20); host.ReturnPlayer(cell);
            if (cell.Surface.Lease != lease) throw new Exception("Divider resize lost an expanded native lease.");
            panel.EnableResizeDividers = false; host.ConfigureDividers(panel); host.UpdateLayout();
            if (grid.Children.OfType<Thumb>().Any() || Math.Abs(grid.ColumnDefinitions[0].ActualWidth - grid.ColumnDefinitions[1].ActualWidth) > 1)
                throw new Exception("Disabling dividers did not restore equal cells.");
            host.ColumnsChoice.SelectedItem = 1; host.RowsChoice.SelectedItem = 1;
            host.ApplyGrid(host, new RoutedEventArgs());
            if (panel.ColumnProportions.Count != 0 || panel.RowProportions.Count != 0 || cell.Surface.Lease != lease)
                throw new Exception("Grid change did not reset proportions while retaining the surviving window.");
            saved.Panels[0].ColumnProportions[0] = double.NaN;
            bool rejected = false;
            try { saved.Validate(); } catch (System.IO.InvalidDataException) { rejected = true; }
            if (!rejected) throw new Exception("Profile accepted invalid divider proportions.");
            host.RunPanelTabsSmokeTest(panel, cell);
        }
        finally { host.RestoreAppsBeforeExit(); host.Close(); }
    }
}
