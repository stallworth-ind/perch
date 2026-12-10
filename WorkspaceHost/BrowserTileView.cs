using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WorkspaceHost;

internal sealed class BrowserTileView : UserControl, IDisposable
{
    readonly BrowserTile settings;
    readonly WebView2CompositionControl web = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(20, 30, 44) };
    readonly TextBox address;
    readonly TextBlock message;
    readonly Button back, forward, zoom;
    Task? initialization;
    bool disposed;
    public event Action? TitleChanged;
    public string PageTitle => web.CoreWebView2?.DocumentTitle is { Length: > 0 } title ? title : "Web browser";
    internal CoreWebView2 Core => web.CoreWebView2;
    internal bool IsDisposed => disposed;

    public BrowserTileView(BrowserTile settings, string? userDataFolder = null)
    {
        this.settings = settings;
        settings.Validate();
        web.CreationProperties = new CoreWebView2CreationProperties
        {
            UserDataFolder = userDataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Stallworth", "WorkspaceHost", "BrowserData")
        };
        var root = new DockPanel { LastChildFill = true };
        var controls = new StackPanel();
        var navigation = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        back = ActionButton("<", "Back", () => { if (web.CanGoBack) web.GoBack(); });
        forward = ActionButton(">", "Forward", () => { if (web.CanGoForward) web.GoForward(); });
        buttons.Children.Add(back); buttons.Children.Add(forward);
        buttons.Children.Add(ActionButton("Reload", "Reload page / retry browser", async () =>
        {
            try { await InitializeAsync(); if (!disposed) web.Reload(); }
            catch (Exception error) { ShowError(error); }
        }));
        DockPanel.SetDock(buttons, Dock.Left); navigation.Children.Add(buttons);
        address = new TextBox { Text = settings.Url == "about:blank" ? "" : settings.Url, MinWidth = 30,
            ToolTip = "Address or search. Press Enter to go.", VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(address, "Browser address or search");
        address.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await NavigateAsync(address.Text);
        };
        navigation.Children.Add(address); controls.Children.Add(navigation);
        var sizing = new StackPanel { Orientation = Orientation.Horizontal };
        sizing.Children.Add(ActionButton("-", "Zoom out", () => SetZoom(settings.Zoom - 0.1)));
        zoom = ActionButton("100%", "Reset zoom", () => SetZoom(1));
        sizing.Children.Add(zoom);
        sizing.Children.Add(ActionButton("+", "Zoom in", () => SetZoom(settings.Zoom + 0.1)));
        message = new TextBlock { Foreground = Brushes.LightSteelBlue, Margin = new Thickness(6, 4, 3, 3),
            TextTrimming = TextTrimming.CharacterEllipsis, Text = "Enter a web address or search above." };
        var status = new DockPanel(); DockPanel.SetDock(sizing, Dock.Right); status.Children.Add(sizing); status.Children.Add(message);
        controls.Children.Add(status);
        DockPanel.SetDock(controls, Dock.Top); root.Children.Add(controls);
        root.Children.Add(web); Content = root;
        web.ZoomFactorChanged += (_, _) =>
        {
            if (disposed) return;
            settings.Zoom = Math.Clamp(web.ZoomFactor, 0.25, 3);
            zoom.Content = $"{settings.Zoom:P0}";
        };
        Loaded += async (_, _) =>
        {
            try { await InitializeAsync(); }
            catch (Exception error) { ShowError(error); }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.L)
            { address.Focus(); address.SelectAll(); e.Handled = true; }
        };
        UpdateNavigation();
        SetZoom(settings.Zoom);
    }

    static Button ActionButton(string text, string tip, Action action)
    {
        var button = new Button { Content = text, ToolTip = tip, Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(2), MinHeight = 23, FontSize = 11 };
        System.Windows.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    internal Task InitializeAsync()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (initialization?.IsFaulted == true) initialization = null;
        return initialization ??= InitializeCoreAsync();
    }

    async Task InitializeCoreAsync()
    {
        await web.EnsureCoreWebView2Async();
        if (disposed) return;
        var core = web.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = true;
        core.NavigationStarting += (_, e) =>
        {
            if (!BrowserTile.IsWebAddress(e.Uri))
            { e.Cancel = true; message.Text = "This browser opens http and https pages."; return; }
            message.Text = "Loading...";
        };
        core.SourceChanged += (_, _) =>
        {
            if (!BrowserTile.IsWebAddress(core.Source)) return;
            settings.Url = core.Source;
            if (!address.IsKeyboardFocusWithin) address.Text = settings.Url == "about:blank" ? "" : settings.Url;
        };
        core.DocumentTitleChanged += (_, _) => TitleChanged?.Invoke();
        core.HistoryChanged += (_, _) => UpdateNavigation();
        core.NavigationCompleted += (_, e) =>
        {
            message.Text = e.IsSuccess ? (core.Source == "about:blank" ? "Enter a web address or search above." : "Ready") : $"Could not load page: {e.WebErrorStatus}. Try Reload.";
            message.ToolTip = message.Text;
            UpdateNavigation();
        };
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (BrowserTile.IsWebAddress(e.Uri)) core.Navigate(e.Uri);
            else message.Text = "This link requires another application.";
        };
        core.ProcessFailed += (_, _) => message.Text = "Browser process stopped. Try Reload or remove and re-add this browser.";
        SetZoom(settings.Zoom);
        core.Navigate(settings.Url);
    }

    public async Task NavigateAsync(string text)
    {
        try
        {
            string url = string.IsNullOrWhiteSpace(text) ? "about:blank" : BrowserTile.AddressOrSearch(text);
            await InitializeAsync();
            if (disposed) return;
            address.Text = url == "about:blank" ? "" : url;
            web.CoreWebView2.Navigate(url);
            web.Focus();
        }
        catch (Exception error) { ShowError(error); }
    }

    public void SetZoom(double factor)
    {
        if (disposed) return;
        settings.Zoom = Math.Clamp(Math.Round(factor, 2), 0.25, 3);
        web.ZoomFactor = settings.Zoom;
        zoom.Content = $"{settings.Zoom:P0}";
    }

    void UpdateNavigation()
    {
        back.IsEnabled = web.CanGoBack; forward.IsEnabled = web.CanGoForward;
    }

    void ShowError(Exception error)
    {
        if (disposed) return;
        message.Text = error is WebView2RuntimeNotFoundException ?
            "Install Microsoft Edge WebView2 Runtime, then click Reload." : error.Message;
        message.ToolTip = message.Text;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        web.Dispose();
    }
}
