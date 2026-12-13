using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace WorkspaceHost;

public sealed class CalculatorTile
{
    public string Expression { get; set; } = "";
    public void Validate()
    {
        if (Expression == null || Expression.Length > 256) throw new InvalidDataException("Invalid calculator expression.");
    }
}

internal sealed class CalculatorTileView : UserControl
{
    readonly TextBox input = new() { FontSize = 22, MaxLength = 256, TextAlignment = TextAlignment.Right, Margin = new Thickness(4), ToolTip = "Enter an expression; Enter calculates, Escape clears. Use a dot for decimals." };
    readonly TextBlock result = new() { Text = "Ready", TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4), Foreground = Brushes.LightSteelBlue };
    internal CalculatorTileView(CalculatorTile settings)
    {
        settings.Validate();
        var root = new DockPanel { Margin = new Thickness(6), Background = new SolidColorBrush(Color.FromRgb(20, 30, 44)) };
        input.Text = settings.Expression;
        input.TextChanged += (_, _) => { settings.Expression = input.Text; result.Text = ""; };
        System.Windows.Automation.AutomationProperties.SetName(input, "Calculator expression");
        DockPanel.SetDock(input, Dock.Top); root.Children.Add(input);
        DockPanel.SetDock(result, Dock.Top); root.Children.Add(result);
        var keys = new UniformGrid { Columns = 4, Rows = 5 };
        foreach (string key in new[] { "C", "⌫", "(", ")", "7", "8", "9", "/", "4", "5", "6", "*", "1", "2", "3", "-", "0", ".", "=", "+" })
        {
            var button = new Button { Content = key, FontSize = 18, Margin = new Thickness(2), MinHeight = 30, Focusable = false };
            button.Click += (_, _) => Press(key);
            System.Windows.Automation.AutomationProperties.SetName(button, key == "⌫" ? "Backspace" : key == "C" ? "Clear" : key);
            keys.Children.Add(button);
        }
        root.Children.Add(new ScrollViewer { Content = keys, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Press("="); e.Handled = true; }
            else if (e.Key == Key.Escape) { Press("C"); e.Handled = true; }
        };
    }
    internal void Press(string key)
    {
        if (key == "C") { input.Clear(); result.Text = "Ready"; }
        else if (key == "=")
        {
            try { result.Text = "= " + Evaluate(input.Text).ToString(CultureInfo.InvariantCulture); }
            catch (Exception error) when (error is FormatException or DivideByZeroException or OverflowException) { result.Text = error is DivideByZeroException ? "Cannot divide by zero" : error is OverflowException ? "Number is too large" : "Check the expression"; }
        }
        else if (key == "⌫")
        {
            if (input.SelectionLength > 0) input.SelectedText = "";
            else if (input.CaretIndex > 0) { int position = input.CaretIndex; input.Text = input.Text.Remove(position - 1, 1); input.CaretIndex = position - 1; }
        }
        else if (input.Text.Length - input.SelectionLength + key.Length <= input.MaxLength)
        {
            int position = input.SelectionStart; input.SelectedText = key; input.CaretIndex = position + key.Length;
        }
        input.Focus();
    }
    internal string Result => result.Text;
    internal static decimal Evaluate(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > 256) throw new FormatException();
        int index = 0;
        void Space() { while (index < expression.Length && char.IsWhiteSpace(expression[index])) index++; }
        bool Take(char token) { Space(); if (index >= expression.Length || expression[index] != token) return false; index++; return true; }
        decimal Value()
        {
            if (Take('+')) return Value();
            if (Take('-')) return -Value();
            if (Take('(')) { decimal nested = Sum(); if (!Take(')')) throw new FormatException(); return nested; }
            Space(); int start = index;
            while (index < expression.Length && (char.IsAsciiDigit(expression[index]) || expression[index] == '.')) index++;
            if (start == index || !decimal.TryParse(expression[start..index], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)) throw new FormatException();
            return value;
        }
        decimal Product() { decimal value = Value(); while (true) { if (Take('*')) value *= Value(); else if (Take('/')) value /= Value(); else return value; } }
        decimal Sum() { decimal value = Product(); while (true) { if (Take('+')) value += Product(); else if (Take('-')) value -= Product(); else return value; } }
        decimal answer = Sum(); Space(); if (index != expression.Length) throw new FormatException(); return answer;
    }
}
