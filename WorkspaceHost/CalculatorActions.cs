using System.Windows;
using System.Windows.Controls;

namespace WorkspaceHost;

public partial class MainWindow
{
    void AddCalculatorTool(object sender, RoutedEventArgs e) => Guard(() => AddCalculator(EmptyToolCell()));
    void AddCalculator(Cell cell)
    {
        if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for Calculator.");
        cell.Panel.Calculators[cell.Index] = new CalculatorTile();
        AttachCalculator(cell);
    }
    void AttachCalculator(Cell cell)
    {
        var settings = cell.Panel.Calculators[cell.Index];
        Release(cell, true); cell.Panel.Calculators[cell.Index] = settings;
        cell.CalculatorView = new CalculatorTileView(settings);
        ((Grid)cell.Surface.Parent).Children.Add(cell.CalculatorView);
        cell.Hint.Visibility = Visibility.Collapsed; cell.ExpandAction.IsEnabled = true; UpdateLabel(cell);
    }
    internal void RunCalculatorSmokeTest()
    {
        foreach (var test in new[] { ("2+3*4", 14m), ("(2+3)*4", 20m), ("-2*-3", 6m), ("0.1+0.2", 0.3m), ("12/4-1", 2m) })
            if (CalculatorTileView.Evaluate(test.Item1) != test.Item2) throw new Exception("Calculator arithmetic failed.");
        foreach (var invalid in new[] { "1/0", "(1+2", "1..2", "2 3", "", "79228162514264337593543950335+1" })
        {
            bool rejected = false;
            try { CalculatorTileView.Evaluate(invalid); }
            catch (Exception e) when (e is FormatException or DivideByZeroException or OverflowException) { rejected = true; }
            if (!rejected) throw new Exception("Calculator accepted an invalid expression.");
        }
        var cell = EmptyToolCell(); AddCalculator(cell); UpdateLayout();
        var view = cell.CalculatorView!;
        foreach (string key in new[] { "2", "+", "3", "=" }) view.Press(key);
        if (view.Result != "= 5") throw new Exception("Calculator buttons failed.");
        TogglePlayer(cell); ReturnPlayer(cell);
        if (cell.CalculatorView != view) throw new Exception("Calculator expansion lost its state.");
        var restored = System.Text.Json.JsonSerializer.Deserialize<Profile>(System.Text.Json.JsonSerializer.Serialize(profile))!;
        restored.Validate();
        if (restored.Panels[profile.Panels.IndexOf(cell.Panel)].Calculators[cell.Index].Expression != "2+3") throw new Exception("Calculator profile did not round trip.");
        Release(cell, false); AttachCalculator(cell);
        if (cell.Panel.Calculators[cell.Index].Expression != "2+3") throw new Exception("Calculator restore lost its expression.");
        Release(cell, true);
        if (IsOccupied(cell) || cell.Panel.Calculators.ContainsKey(cell.Index)) throw new Exception("Calculator release retained its tile.");
        restored.Panels[profile.Panels.IndexOf(cell.Panel)].Timers[cell.Index] = new TeamTimer();
        bool overlapRejected = false;
        try { restored.Validate(); } catch (System.IO.InvalidDataException) { overlapRejected = true; }
        if (!overlapRejected) throw new Exception("Calculator profile allowed overlapping tools.");
    }
}
