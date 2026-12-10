# Perch

Perch is a Windows desktop workspace that organizes running apps into a customizable grid, with expandable panels, saved layouts, and built-in process and network diagnostics.

## Layout panels

Perch starts with an empty workspace. Click **Add layout panel**, or use **Layout > Panels > Add panel**. Drag a panel's title to position it anywhere in the workspace; drag its lower-right grip to resize. Panels can overlap; dragging a title brings that panel to the front.

Use **Configure** on a panel to edit its name, columns, and rows. Use **X** to close that panel and release its apps to the desktop. Other panels keep their apps, timers, and popouts. You can close the last panel. **Layout > New / close layout** releases all hosted apps and starts a fresh empty layout; save the current profile first if you want to keep it.

Save a profile to retain panel positions and sizes. Open it through **File > Profiles > Open**, then **Restore assignments** to reattach running apps. Older profiles open in their original weighted column arrangement and can then be moved freely. The Players/Tools layouts remain available under **Layout > Presets**. Optional automatic tools still use the named Tools panel.


## Run

On Windows x64, install Visual Studio 2022 Build Tools with **Desktop development with C++**, a Windows SDK, and **C++ CMake tools for Windows**, plus the .NET 8 or newer SDK.

**Perch must be run as administrator.** Open PowerShell or Windows Terminal using **Run as administrator**, navigate to this directory, then run:

```powershell
.\launch-perch.cmd
```

The launcher builds Omni and the WPF app before opening Perch. Release docked apps and close any running Perch/WorkspaceHost before rebuilding its executable. `launch-workspace.cmd` remains available as a compatibility launcher.

Omni's **Terminal** tab hosts Git Bash alongside **Processes** and **Network / ads**. With both optional tools enabled, Git Bash docks inside Omni instead of using its own Tools tile. Switching tabs preserves the shell session. **Release** returns the shell to the desktop without closing it; **Open Git Bash** docks it again. Manual tile assignments are preserved.

## Picture-in-Picture resizing

PiP windows fit inside their panels using the browser window's aspect ratio, with unused space around the video where needed. During a continuous panel resize, Perch moves and clips the existing video window without repeatedly changing its video size. It applies the fitted size after a 150 ms pause in resizing. The same behavior applies in expanded panels.

Perch accepts a browser's own minimum-size or asynchronous size adjustment instead of repeatedly forcing the panel's exact rectangle. Very small panels may still clip a browser window that cannot shrink further. Release returns the PiP window to its original desktop geometry and window settings. Live playback smoothness still depends on the browser and video source.

## Launch and dock tools

Choose **View > Tools > Omni dashboard**, **Git Bash**, or **Web browser** to launch a tool into an empty tile in the selected panel. Perch uses another empty tile or creates a panel when needed. For a specific location, open an empty tile's menu and choose **Launch Omni dashboard**, **Launch Git Bash**, or **Add web browser**. No panel name or slot number is required.

Omni and Git Bash support the same **Expand/Return** flow as other tiles. Git Bash opens a new shell for an explicit launch; it does not take over an existing shell. **Release** returns that shell to the desktop without closing it. You can also drag a running Git Bash window from Available Applications into a tile. Releasing Omni closes its dashboard and stops its observer, leaving monitored applications alone.

Save the profile to retain tool placements. After opening it, use **File > Profiles > Restore assignments**. Explicit Omni/Git Bash placements restore independently of the old Tools-panel default checkboxes. A missing saved shell can be launched again; an unambiguous matching running shell can be reattached. **View > Tools > Tools panel defaults** retains the older automatic Tools 02/03 behavior; it does not relocate explicitly launched Git Bash into Omni's Terminal tab.

## Built-in web browser

Choose **View > Tools > Web browser** to add a browser to an empty tile (or create a panel when needed). You can also use **tile menu > Add web browser** on any empty tile. Enter an address or search and press Enter. Back, Forward, Reload, and zoom controls stay above the page. The page scrolls inside the tile; zoom out to fit more content without wrapping a full browser window inside Perch.

Use **Expand** from the tile menu, or double-click its title, for a larger browser. Returning keeps the same page, history, and session. Save the profile to retain the current URL and zoom. Browser cookies and site data use Perch's own local browser folder, separate from Firefox. Links that request a new window open in the same tile.

The browser uses Microsoft WebView2 and requires Windows 10 version 1809 or newer and the Edge WebView2 Runtime. A missing-runtime message appears in the tile; install the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) and retry Reload. Hosted Firefox still supports Expand as before.

## Timers

Use **⋯ → Add timer...** on an empty tile in any panel to create a visual countdown. Give it any name and duration, then use **Start/Pause**, **Reset**, or **Edit** directly in the tile. Add timers as needed; they are independent of hosted apps and can be used for any task. The ring turns amber and displays **Time's up** when finished. **Layout → Panels → Configure panels...** controls how many timer tiles fit in your panel.

Save the profile to retain timer names, durations, and countdown state. Saved running timers use an absolute deadline, so elapsed time is included when the profile is reopened. Alerts are visual while Perch is open. **⋯ → Release** removes a timer from its tile.

## Project layout

- `WorkspaceHost/`: Perch's C# / WPF desktop app. The existing project, executable, and namespace names are retained for compatibility.
- `Omni/`: native Windows monitoring backend, CLI, managed adapter, and tests.
- `WORKSPACE-HOST.md`: detailed desktop app usage and implementation notes.
- `start_bluestacks.py`, `shutdown_bluestacks.py`, `snapshot_bluestacks.py`, `bluestacks_health.py`: optional, independent BlueStacks utilities.
- `HEALTH.md`: BlueStacks health utility documentation.

The desktop app can organize other Windows apps; the Python utilities are specific to BlueStacks. Existing saved profiles continue to use `%LOCALAPPDATA%\Stallworth\WorkspaceHost\Profiles`.

## BlueStacks utility configuration

Copy `config.example.ini` to `config.ini` and edit it for your installed player, instance IDs, and Android package. `config.ini` is machine-specific and ignored by Git. Existing local configuration is preserved during migration.

## Build and validate

```powershell
.\Omni\build.cmd
dotnet build .\WorkspaceHost\WorkspaceHost.csproj --configuration Release
$test = Start-Process .\WorkspaceHost\bin\Release\net8.0-windows\WorkspaceHost.exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
$test.ExitCode
```

The native and desktop fixture tests do not control your live apps or games. Additional read-only checks are available with `--network-self-test`, `--health-self-test`, and `--dashboard-layout-test`; see [Omni documentation](Omni/README.md).

Use `--browser-self-test` for local browser navigation, scrolling, zoom, history, session preservation on Expand/Return, profile persistence, and compact-viewport checks. It writes its result and preview images under `%TEMP%`; it does not use live Firefox windows.
