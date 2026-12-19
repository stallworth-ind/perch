using System.Windows;
using System.Windows.Controls;

namespace WorkspaceHost;

public partial class MainWindow
{
    void AddEntertainmentTool(object sender, RoutedEventArgs e) => Guard(() => OpenEntertainment(0));

    void OpenEntertainment(int tab)
    {
        var cell = cells.FirstOrDefault(c => c.EntertainmentView != null);
        if (cell == null) { cell = EmptyToolCell(); AddEntertainment(cell); }
        cell.EntertainmentView!.Select(tab);
    }

    void AddEntertainment(Cell cell)
    {
        if (IsOccupied(cell)) throw new InvalidOperationException("Choose an empty tile for Entertainment.");
        cell.Panel.Entertainment[cell.Index] = new EntertainmentTile();
        AttachEntertainment(cell);
    }

    void AttachEntertainment(Cell cell)
    {
        var settings = cell.Panel.Entertainment[cell.Index];
        Release(cell, true);
        cell.Panel.Entertainment[cell.Index] = settings;
        var parent = (Grid)cell.Surface.Parent;
        parent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        parent.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(cell.Surface, 1);
        var view = new EntertainmentView(settings, cell.Surface);
        Grid.SetRowSpan(view, 2);
        parent.Children.Insert(0, view);
        cell.EntertainmentView = view;
        cell.Surface.PanelOcclusions = () => PanelOcclusions(cell);
        cell.Hint.Visibility = Visibility.Collapsed;
        cell.ExpandAction.IsEnabled = true;
        UpdateLabel(cell);
    }

    internal void RunEntertainmentSmokeTest()
    {
        profile = Profile.Classic(); Build();
        var cell = cells.First();
        AddEntertainment(cell); UpdateLayout();
        var view = cell.EntertainmentView!;
        var settings = cell.Panel.Entertainment[cell.Index];
        if (!BuildWindowDiagnostics().Contains("built-in Entertainment"))
            throw new Exception("Diagnostics did not describe Entertainment without an attached PiP window.");
        var pending = cells.First(c => c != cell);
        pending.ToolLaunch = new object();
        try
        {
            if (!BuildWindowDiagnostics().Contains("starting Git Bash"))
                throw new Exception("Diagnostics did not describe a pending tool launch.");
        }
        finally { pending.ToolLaunch = null; }
        settings.Music.Folder = @"C:\EntertainmentFixture";
        string handlePath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".handle");
        using (var fixture = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
        { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--fixture", handlePath } })!)
        {
            try
            {
                if (!SpinWait.SpinUntil(() => System.IO.File.Exists(handlePath) && new System.IO.FileInfo(handlePath).Length > 0, 10000))
                    throw new Exception("Entertainment PiP fixture did not start.");
                nint handle = (nint)long.Parse(System.IO.File.ReadAllText(handlePath));
                Native.ShowWindow(handle, 8);
                Attach(cell, new WindowInfo(handle, "Picture-in-Picture", "firefox"));
                var lease = cell.Surface.Lease;
                string diagnostics = BuildWindowDiagnostics();
                if (!diagnostics.Contains("built-in Entertainment") || !diagnostics.Contains("Assigned window"))
                    throw new Exception("Entertainment diagnostics lost its attached PiP window details.");
                foreach (int tab in new[] { 1, 2, 0 })
                {
                    view.Select(tab); UpdateLayout(); ResizeDockedWindows();
                    if (Native.IsWindowVisible(handle) != (tab == 0) || cell.Surface.Lease != lease)
                        throw new Exception("Entertainment PiP visibility or lease changed incorrectly.");
                }
                TogglePlayer(cell); ReturnPlayer(cell);
                if (cell.Surface.Lease != lease) throw new Exception("Entertainment expansion replaced the PiP lease.");
                foreach (int tab in new[] { 2, 1 })
                {
                    view.Select(0); UpdateLayout();
                    TogglePlayer(cell);
                    view.Select(tab); UpdateLayout(); ResizeDockedWindows();
                    if (Native.IsWindowVisible(handle)) throw new Exception("PiP remained visible after selecting a media tab while expanded.");
                    ReturnPlayer(cell); UpdateLayout(); ResizeDockedWindows();
                    if (Native.IsWindowVisible(handle) || settings.SelectedTab != tab || cell.Surface.Lease != lease)
                        throw new Exception("Returning Entertainment showed PiP over the selected media tab.");
                    TogglePlayer(cell); UpdateLayout(); ResizeDockedWindows();
                    if (Native.IsWindowVisible(handle) || settings.SelectedTab != tab)
                        throw new Exception("Expanding Entertainment showed PiP over the selected media tab.");
                    ReturnPlayer(cell); UpdateLayout();
                    view.Select(0); UpdateLayout(); ResizeDockedWindows();
                    if (!Native.IsWindowVisible(handle) || cell.Surface.Lease != lease)
                        throw new Exception("Returning to the PiP tab lost its window or lease.");
                }
                cell.Surface.Release(); view.RefreshPane();
                if (!Native.IsWindowVisible(handle)) throw new Exception("Entertainment did not restore released PiP visibility.");
            }
            finally
            {
                cell.Surface.Release();
                if (!fixture.HasExited) { fixture.Kill(); fixture.WaitForExit(); }
                if (System.IO.File.Exists(handlePath)) System.IO.File.Delete(handlePath);
            }
        }
        foreach (int tab in new[] { 0, 1, 2, 0, 2 })
        {
            view.Select(tab); UpdateLayout();
            if (settings.SelectedTab != tab || cell.EntertainmentView != view)
                throw new Exception("Entertainment tab switch lost its view or selection.");
        }
        TogglePlayer(cell); ReturnPlayer(cell);
        if (cell.EntertainmentView != view) throw new Exception("Expand/Return replaced Entertainment.");
        var restored = System.Text.Json.JsonSerializer.Deserialize<Profile>(System.Text.Json.JsonSerializer.Serialize(profile))!;
        restored.Validate();
        if (restored.Panels[0].Entertainment[0].SelectedTab != 2 || restored.Panels[0].Entertainment[0].Music.Folder != settings.Music.Folder)
            throw new Exception("Entertainment settings failed to round trip.");
        Release(cell, false); AttachEntertainment(cell);
        if (cell.Panel.Entertainment[cell.Index] != settings) throw new Exception("Release/Restore lost settings.");
        Release(cell, true);
        if (IsOccupied(cell) || cell.Panel.Entertainment.Count != 0 || ((Grid)cell.Surface.Parent).RowDefinitions.Count != 0)
            throw new Exception("Release failed to clear Entertainment.");
    }
}
