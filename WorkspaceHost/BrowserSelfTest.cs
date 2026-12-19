using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WorkspaceHost;

internal static class BrowserSelfTest
{
    internal static void VerifyModel()
    {
        if (BrowserTile.AddressOrSearch("example.com") != "https://example.com" ||
            !BrowserTile.AddressOrSearch("a small browser").Contains("a%20small%20browser") ||
            BrowserTile.IsWebAddress("javascript:alert(1)") || BrowserTile.IsWebAddress("file:///C:/test.html"))
            throw new Exception("Browser address normalization failed.");
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var profile = new Profile { Panels = new() { new PanelProfile { Columns = 1, Rows = 1 } } };
            var panel = profile.Panels[0];
            panel.Browsers[0] = new BrowserTile { Url = "https://example.com/guide", Zoom = 0.75 };
            Profiles.Save(path, profile);
            var restored = Profiles.Load(path).Panels[0].Browsers[0];
            if (restored.Url != panel.Browsers[0].Url || restored.Zoom != 0.75) throw new Exception("Browser profile round trip failed.");
            panel.Timers[0] = new TeamTimer();
            ExpectInvalid(profile);
            panel.Timers.Clear();
            panel.Browsers[0].Zoom = double.NaN;
            ExpectInvalid(profile);
            panel.Browsers[0].Zoom = 1;
            panel.Browsers[0].Url = "javascript:alert(1)";
            ExpectInvalid(profile);
            File.WriteAllText(path, "{\"Name\":\"Older profile\",\"Panels\":[{\"Name\":\"Tools\"}]}");
            if (Profiles.Load(path).Panels[0].Browsers.Count != 0) throw new Exception("Legacy profile acquired an unsolicited browser.");
        }
        finally { File.Delete(path); }
    }

    static void ExpectInvalid(Profile profile)
    {
        try { profile.Validate(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Invalid browser tile was accepted.");
    }

    internal static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        for (int attempt = 0; attempt < 60; attempt++)
        {
            if (await condition()) return;
            await Task.Delay(50);
        }
        throw new Exception("Browser did not settle to the expected state.");
    }

    internal static async Task NavigateAsync(CoreWebView2 core, string url, Action navigate)
    {
        var complete = new TaskCompletionSource<bool>();
        ulong? id = null;
        void Starting(object? sender, CoreWebView2NavigationStartingEventArgs e) { if (e.Uri == url) id = e.NavigationId; }
        void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.NavigationId != id) return;
            if (e.IsSuccess) complete.TrySetResult(true);
            else complete.TrySetException(new Exception("Browser fixture navigation failed: " + e.WebErrorStatus));
        }
        core.NavigationStarting += Starting;
        core.NavigationCompleted += Completed;
        try
        {
            navigate();
            await complete.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally { core.NavigationStarting -= Starting; core.NavigationCompleted -= Completed; }
    }
}

public partial class MainWindow
{
    static T FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            try { return FindVisual<T>(VisualTreeHelper.GetChild(root, i)); }
            catch (InvalidOperationException) { }
        }
        throw new InvalidOperationException($"No {typeof(T).Name} in the visual tree.");
    }

    static void AssertBrowserHost(BrowserTileView view, Window expectedWindow)
    {
        // Inspect the native controller as well as WPF's visual parent. A live
        // page can render while still routing focus/popups to the old HWND.
        var web = FindVisual<Microsoft.Web.WebView2.Wpf.WebView2CompositionControl>(view);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var webBase = web.GetType().GetField("m_webview2Base", flags)!.GetValue(web)!;
        var controller = (CoreWebView2Controller)webBase.GetType().GetProperty("CoreWebView2Controller", flags)!.GetValue(webBase)!;
        var expected = new System.Windows.Interop.WindowInteropHelper(expectedWindow).Handle;
        if (controller.ParentWindow != expected)
            throw new Exception($"Browser native host was not updated on its first transition: expected={expected:X}, actual={controller.ParentWindow:X}");
        var root = (UIElement)PresentationSource.FromVisual(web).RootVisual;
        var origin = web.TranslatePoint(new Point(), root);
        var dpi = VisualTreeHelper.GetDpi(web);
        var bounds = controller.Bounds;
        if (Math.Abs(bounds.X - origin.X * dpi.DpiScaleX) > 1 || Math.Abs(bounds.Y - origin.Y * dpi.DpiScaleY) > 1 ||
            Math.Abs(bounds.Width - web.ActualWidth * dpi.DpiScaleX) > 1 || Math.Abs(bounds.Height - web.ActualHeight * dpi.DpiScaleY) > 1)
            throw new Exception("Browser native bounds did not follow its current host window and size.");
    }

    static Task NavigateBrowserAddressAsync(BrowserTileView view, CoreWebView2 core, string url)
    {
        var address = FindVisual<TextBox>(view);
        return BrowserSelfTest.NavigateAsync(core, url, () =>
        {
            address.Text = url;
            address.Focus();
            var enter = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(address), Environment.TickCount, System.Windows.Input.Key.Enter)
                { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent };
            address.RaiseEvent(enter);
            if (!enter.Handled) throw new Exception("Browser address field did not handle Enter.");
        });
    }

    internal async Task RunBrowserSmokeTestAsync()
    {
        BrowserSelfTest.VerifyModel();
        string folder = Path.Combine(Path.GetTempPath(), "perch-browser-test-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "index.html"), """
            <!doctype html><html><head><title>Perch browser fixture</title><meta name="viewport" content="width=device-width,initial-scale=1">
            <style>body{margin:20px;background:#14202c;color:#e8eef7;font:18px system-ui}a{color:#8acbff}section{height:1400px;background:linear-gradient(#233b50,#14202c);padding:20px}</style></head>
            <body><h1>A browser that fits</h1><p>This local page checks responsive layout, scrolling, zoom and expansion.</p>
            <a id="pop" href="/next.html" target="_blank">Open a link in this browser</a><section>Scroll down to see the end.</section><p id="end">End of page</p></body></html>
            """);
        File.WriteAllText(Path.Combine(folder, "next.html"), "<!doctype html><title>Second page</title><body>Local history fixture</body>");
        profile = new Profile { Panels = new() { new PanelProfile { Name = "Browser", Columns = 1, Rows = 1, X = 0, Y = 0, Width = 0.5, Height = 0.65 } } };
        Build(); UpdateLayout();
        var cell = cells[0];
        cell.Panel.Browsers[0] = new BrowserTile();
        AttachBrowser(cell, Path.Combine(folder, "runtime"));
        var view = cell.BrowserView!;
        try
        {
            await view.InitializeAsync();
            var core = view.Core;
            core.SetVirtualHostNameToFolderMapping("browser.perch.test", folder, CoreWebView2HostResourceAccessKind.DenyCors);
            const string first = "https://browser.perch.test/index.html", second = "https://browser.perch.test/next.html";
            await BrowserSelfTest.NavigateAsync(core, first, () => core.Navigate(first));
            if (cell.Label.Text.Contains("Empty")) throw new Exception("Browser page title did not reach the tile.");
            await core.ExecuteScriptAsync("window.sessionMarker=42;window.scrollTo(0,500)");
            await BrowserSelfTest.WaitUntilAsync(async () => await core.ExecuteScriptAsync("window.scrollY > 0") == "true");
            double viewport = double.Parse(await core.ExecuteScriptAsync("window.innerWidth"), System.Globalization.CultureInfo.InvariantCulture);
            view.SetZoom(0.5);
            await BrowserSelfTest.WaitUntilAsync(async () => double.Parse(await core.ExecuteScriptAsync("window.innerWidth"), System.Globalization.CultureInfo.InvariantCulture) > viewport * 1.5);
            TogglePlayer(cell); UpdateLayout();
            await Task.Delay(100);
            if (cell.BrowserView != view || await core.ExecuteScriptAsync("window.sessionMarker") != "42")
                throw new Exception("Expanding recreated the browser session.");
            var popout = expandedCells[cell].Window;
            AssertBrowserHost(view, popout);
            await NavigateBrowserAddressAsync(view, core, first);
            await core.ExecuteScriptAsync("window.sessionMarker=42");
            popout.Left += 40; popout.Top += 25;
            popout.Width -= 120; popout.Height -= 60;
            popout.UpdateLayout();
            await Task.Delay(100);
            AssertBrowserHost(view, popout);
            popout.Close();
            await BrowserSelfTest.WaitUntilAsync(() => Task.FromResult(!expandedCells.ContainsKey(cell)));
            UpdateLayout();
            if (popout.IsVisible || Window.GetWindow(cell.Tile) != this)
                throw new Exception("Closing the browser panel did not return it to the grid.");
            AssertBrowserHost(view, this);
            if (cell.BrowserView != view || await core.ExecuteScriptAsync("window.sessionMarker") != "42")
                throw new Exception("Returning recreated the browser session.");
            foreach (bool useButton in new[] { false, true })
            {
                TogglePlayer(cell); UpdateLayout();
                popout = expandedCells[cell].Window;
                popout.WindowState = WindowState.Maximized;
                popout.UpdateLayout();
                if (useButton)
                {
                    var toolbar = (DockPanel)popout.Content;
                    var returnButton = toolbar.Children.OfType<Button>().Single();
                    returnButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else
                {
                    // Exercise the native caption X / Alt+F4 path, not just Close().
                    var handle = new System.Windows.Interop.WindowInteropHelper(popout).Handle;
                    if (Native.SendMessageTimeout(handle, 0x0112, 0xF060, 0, 2, 1000, out _) == 0)
                        throw new Exception("Browser caption close timed out.");
                }
                await BrowserSelfTest.WaitUntilAsync(() => Task.FromResult(!expandedCells.ContainsKey(cell)));
                UpdateLayout();
                if (popout.IsVisible || Window.GetWindow(cell.Tile) != this || view.IsDisposed ||
                    cell.BrowserView != view || await core.ExecuteScriptAsync("window.sessionMarker") != "42")
                    throw new Exception("Maximized browser close/Return button lost the live session.");
            }
            // Reproduce the demo workspace: a non-maximized browser expanded
            // from a 3x2 grid, with focus and a text selection inside the page.
            PanelChoice.SelectedIndex = 0;
            ColumnsChoice.SelectedItem = 3; RowsChoice.SelectedItem = 2;
            ApplyGrid(this, new RoutedEventArgs()); UpdateLayout();
            foreach (bool useButton in new[] { true, false })
            {
                TogglePlayer(cell); UpdateLayout();
                popout = expandedCells[cell].Window;
                await NavigateBrowserAddressAsync(view, core, first);
                await core.ExecuteScriptAsync("window.sessionMarker=42;var r=document.createRange();r.selectNodeContents(document.querySelector('h1'));var s=window.getSelection();s.removeAllRanges();s.addRange(r)");
                await Task.Delay(100);
                AssertBrowserHost(view, popout);
                if (useButton)
                {
                    var toolbar = (DockPanel)popout.Content;
                    toolbar.Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                else
                {
                    var handle = new System.Windows.Interop.WindowInteropHelper(popout).Handle;
                    Native.SendMessageTimeout(handle, 0x0112, 0xF060, 0, 2, 1000, out _);
                }
                try { await BrowserSelfTest.WaitUntilAsync(() => Task.FromResult(!expandedCells.ContainsKey(cell))); }
                catch (Exception error) { throw new Exception($"3x2 browser return failed (button={useButton}); status: {Status.Text}", error); }
                if (popout.IsVisible || Window.GetWindow(cell.Tile) != this || view.IsDisposed ||
                    cell.BrowserView != view || await core.ExecuteScriptAsync("window.sessionMarker") != "42")
                    throw new Exception("Focused browser return from a 3x2 grid lost its session.");
                AssertBrowserHost(view, this);
            }
            ColumnsChoice.SelectedItem = 1; RowsChoice.SelectedItem = 1;
            ApplyGrid(this, new RoutedEventArgs()); UpdateLayout();
            PanelChoice.SelectedIndex = 0;
            ColumnsChoice.SelectedItem = 1; RowsChoice.SelectedItem = 2;
            ApplyGrid(this, new RoutedEventArgs()); UpdateLayout();
            if (cell.BrowserView != view || await core.ExecuteScriptAsync("window.sessionMarker") != "42")
                throw new Exception("Growing a grid recreated its surviving browser.");
            var removed = cells.Single(c => c.Index == 1);
            removed.Panel.Browsers[1] = new BrowserTile();
            AttachBrowser(removed, Path.Combine(folder, "runtime"));
            var removedView = removed.BrowserView!;
            await removedView.InitializeAsync();
            RowsChoice.SelectedItem = 1;
            ApplyGrid(this, new RoutedEventArgs()); UpdateLayout();
            if (!removedView.IsDisposed || cell.Panel.Browsers.ContainsKey(1) || cell.BrowserView != view)
                throw new Exception("Shrinking a grid did not dispose only the removed browser.");
            await BrowserSelfTest.NavigateAsync(core, second, () => core.Navigate(second));
            if (!core.CanGoBack) throw new Exception("Browser did not retain history.");
            await BrowserSelfTest.NavigateAsync(core, first, core.GoBack);
            if (!core.CanGoForward) throw new Exception("Browser forward history missing.");
            await BrowserSelfTest.NavigateAsync(core, second, core.GoForward);
            await BrowserSelfTest.NavigateAsync(core, first, core.GoBack);
            await BrowserSelfTest.NavigateAsync(core, second, () => _ = core.ExecuteScriptAsync("document.getElementById('pop').click()"));
            await BrowserSelfTest.NavigateAsync(core, first, () => core.Navigate(first));
            view.SetZoom(0.75);
            string saved = Path.Combine(folder, "profile.json");
            Profiles.Save(saved, profile);
            var settings = Profiles.Load(saved).Panels[0].Browsers[0];
            if (settings.Url != first || settings.Zoom != 0.75) throw new Exception("Browser did not save the current URL and zoom.");
            // Capture both a compact viewport and the complete toolbar/window.
            foreach (var size in new[] { (320, 220), (640, 400) })
            {
                cell.Panel.Width = size.Item1 / Workspace.ActualWidth;
                cell.Panel.Height = size.Item2 / Workspace.ActualHeight;
                ArrangePanels(); UpdateLayout();
                await Task.Delay(100);
                using var stream = File.Create(Path.Combine(Path.GetTempPath(), $"perch-browser-page-{size.Item1}.png"));
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            }
            var bitmap = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(this);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(Path.GetTempPath(), "perch-browser-layout.png"))) png.Save(stream);
            // A browser in one tabbed pane must survive switching tabs while
            // a neighboring plain pane stays visible and the divider moves.
            await core.ExecuteScriptAsync("window.sessionMarker=42");
            RowsChoice.SelectedItem = 2; ApplyGrid(this, new RoutedEventArgs());
            var neighbor = cells.Single(c => c.Index == cell.Panel.Panes[1].SelectedTab);
            AddCalculator(neighbor); var neighborView = neighbor.CalculatorView;
            cell.Panel.EnableResizeDividers = true;
            SetPaneTabMode(cell.Panel, 0, true); ConfigureDividers(cell.Panel); UpdateLayout();
            PaneTabStrip(cell.Panel, 0).Children.OfType<System.Windows.Controls.Button>().Single()
                .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            cells.Single(c => c.Index == cell.Panel.Panes[0].SelectedTab).Header.ContextMenu!.IsOpen = false;
            UpdateLayout();
            if (cell.Tile.IsVisible || !neighbor.Tile.IsVisible || cell.BrowserView != view ||
                await core.ExecuteScriptAsync("window.sessionMarker") != "42")
                throw new Exception("Switching browser tabs changed its session or the plain neighbor.");
            var browserTab = (System.Windows.Controls.Button)((System.Windows.Controls.StackPanel)PaneTabStrip(cell.Panel, 0).Children[0]).Children[0];
            browserTab.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            ResizeDivider(cell.Panel, false, 0, 20); UpdateLayout();
            if (!cell.Tile.IsVisible || neighbor.CalculatorView != neighborView ||
                await core.ExecuteScriptAsync("window.sessionMarker") != "42")
                throw new Exception("Returning to the browser tab or moving the mixed divider lost state.");
            RowsChoice.SelectedItem = 1; ApplyGrid(this, new RoutedEventArgs()); UpdateLayout();
            if (cell.BrowserView != view || await core.ExecuteScriptAsync("window.sessionMarker") != "42")
                throw new Exception("Removing the adjacent pane recreated the browser.");
            Release(cell, false);
            if (!view.IsDisposed || !cell.Panel.Browsers.ContainsKey(0)) throw new Exception("Release did not dispose the browser while retaining saved settings.");
            cell.Panel.Browsers[0].Url = "about:blank";
            AttachBrowser(cell, Path.Combine(folder, "runtime"));
            var restored = cell.BrowserView!;
            await restored.InitializeAsync();
            Release(cell, true);
            if (!restored.IsDisposed || cell.Panel.Browsers.Count != 0) throw new Exception("Browser removal did not clear its tile.");
        }
        finally
        {
            Release(cell, true);
            // Runtime processes may still be flushing this isolated test folder.
            // It is intentionally left under TEMP rather than deleting live files.
        }
    }
}
