using System.Windows;
using System.Windows.Threading;

namespace WorkspaceHost;

public partial class MainWindow
{
    internal void RunPictureInPictureResizeSmokeTest(WindowInfo fixture)
    {
        foreach (double aspect in new[] { 16d / 9, 4d / 3, 21d / 9, 9d / 16 })
        foreach (var size in new[] { (300, 220), (800, 150), (150, 800), (1, 1) })
        {
            var viewport = new Native.Rect { Left = -400, Top = 50, Right = -400 + size.Item1, Bottom = 50 + size.Item2 };
            var fit = PictureInPictureLayout.Fit(viewport, aspect);
            if (fit.Left < viewport.Left || fit.Top < viewport.Top || fit.Right > viewport.Right || fit.Bottom > viewport.Bottom ||
                fit.Right <= fit.Left || fit.Bottom <= fit.Top ||
                Math.Abs(fit.Left + fit.Right - viewport.Left - viewport.Right) > 1 ||
                Math.Abs(fit.Top + fit.Bottom - viewport.Top - viewport.Bottom) > 1)
                throw new Exception("PiP aspect fit escaped its viewport or was not centered.");
        }
        var cell = cells.Single(c => c.Panel.Name == "Tools" && c.Index == 0);
        double panelWidth = cell.Panel.Width, panelHeight = cell.Panel.Height;
        void Settle()
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(250);
            while (DateTime.UtcNow < deadline)
            {
                Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
                Thread.Sleep(10);
            }
            ResizeDockedWindows();
        }
        nint Placements()
        {
            Native.SendMessageTimeout(fixture.Handle, 0x8004, 0, 0, 2, 1000, out var count);
            return count;
        }
        try
        {
            Attach(cell, fixture with { ProcessName = "firefox", Title = "Picture-in-Picture" });
            UpdateLayout(); Settle();
            Native.GetWindowRect(fixture.Handle, out var before);
            for (int frame = 0; frame < 25; frame++)
            {
                cell.Panel.Width = panelWidth * (0.85 - frame * 0.005);
                cell.Panel.Height = panelHeight * (0.95 - frame * 0.003);
                ArrangePanels(); UpdateLayout();
                cell.Surface.ResizeAttachedWindow();
                Native.GetWindowRect(fixture.Handle, out var during);
                if (during.Right - during.Left != before.Right - before.Left || during.Bottom - during.Top != before.Bottom - before.Top)
                    throw new Exception("PiP renegotiated its video size during a continuous panel-resize burst.");
            }
            Settle();
            Native.GetWindowRect(fixture.Handle, out var fitted);
            var target = cell.Surface.ScreenBounds();
            if (fitted.Left < target.Left || fitted.Top < target.Top || fitted.Right > target.Right || fitted.Bottom > target.Bottom)
                throw new Exception("PiP did not fit after the resize pause.");
            if (fitted.Right - fitted.Left == before.Right - before.Left && fitted.Bottom - fitted.Top == before.Bottom - before.Top)
                throw new Exception("PiP did not apply the final requested panel size.");

            // Simulate the browser finishing its own minimum/aspect negotiation
            // after Perch's placement call returned. The old path resubmitted the
            // panel's width/height on every timer tick and fought this result.
            Native.Check(Native.SetWindowPos(fixture.Handle, 0, fitted.Left, fitted.Top, 180, 320, 0x0214));
            ResizeDockedWindows();
            var settledCount = Placements();
            for (int tick = 0; tick < 30; tick++) ResizeDockedWindows();
            Native.GetWindowRect(fixture.Handle, out var accepted);
            if (accepted.Right - accepted.Left != 180 || accepted.Bottom - accepted.Top != 320 || Placements() != settledCount)
                throw new Exception("Perch kept fighting the browser's asynchronous PiP size.");
            var lease = cell.Surface.Lease;
            RefreshPanelScreens();
            Native.GetWindowRect(fixture.Handle, out var refreshed);
            if (!ReferenceEquals(lease, cell.Surface.Lease) || expandedCells.ContainsKey(cell) ||
                refreshed.Right - refreshed.Left == 180 && refreshed.Bottom - refreshed.Top == 320)
                throw new Exception("Manual refresh did not refit the PiP while preserving its lease and grid state.");
            Settle();
            settledCount = Placements();
            for (int tick = 0; tick < 30; tick++) ResizeDockedWindows();
            if (Placements() != settledCount)
                throw new Exception("Manual PiP refresh did not return to idle placement.");
            Native.GetWindowRect(fixture.Handle, out accepted);
            var region = Native.CreateRectRgn(0, 0, 0, 0);
            try
            {
                if (Native.GetWindowRgn(fixture.Handle, region) == 0 || Native.GetRgnBox(region, out var crop) == 0 ||
                    accepted.Left + crop.Left < target.Left || accepted.Top + crop.Top < target.Top ||
                    accepted.Left + crop.Right > target.Right || accepted.Top + crop.Bottom > target.Bottom)
                    throw new Exception("A browser minimum size escaped the panel's clipping bounds.");
            }
            finally { Native.DeleteObject(region); }
            cell.Panel.Height *= 0.8;
            ArrangePanels(); UpdateLayout(); Settle();
            // The fixture's caption imposes a native minimum width. Growing
            // again must retain the learned video aspect, not that minimum's
            // accidental width/height ratio.
            TogglePlayer(cell); UpdateLayout(); Settle();
            Native.GetWindowRect(fixture.Handle, out var portrait);
            double ratio = (portrait.Right - portrait.Left) / (double)(portrait.Bottom - portrait.Top);
            if (Math.Abs(ratio - 9d / 16) > 0.02) throw new Exception($"PiP ignored a changed video aspect ratio on the next panel resize: {portrait}; ratio={ratio}; {cell.Surface.Lease!.PlacementDiagnostics}");
            settledCount = Placements();
            for (int tick = 0; tick < 30; tick++) ResizeDockedWindows();
            if (Placements() != settledCount) throw new Exception("PiP did not settle after the final resize.");
        }
        finally
        {
            Release(cell, true);
            cell.Panel.Width = panelWidth; cell.Panel.Height = panelHeight;
            ArrangePanels(); UpdateLayout();
        }
    }
}
