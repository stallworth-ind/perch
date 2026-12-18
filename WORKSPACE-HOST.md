# Perch desktop workspace

**Current version: Demo 0.14.0. This is not a beta release.**

Perch is a C# / WPF desktop host for arranging running Windows applications in saved panel grids. Roost provides process and network diagnostics, a terminal, and Authenticator within the workspace.

## Native tools and panel improvements (Prototype 0.13.0)

- Native **Roost Authenticator**: compact account codes, countdowns, Copy, setup-key/account-URI and QR-image import, passphrase and Windows-protected vault, encrypted backup/restore, and automatic locking. Its generator and vault are in the independent `Roost/Authenticator/` library for later standalone hosting. Profiles retain only the tile marker. This remains an unaudited prototype; retain a working authenticator and recovery methods while evaluating it.
- **Chat**: OpenAI, Claude, and custom compatible providers, multiple conversations with drafts, streaming replies and cancellation, and API keys stored in Windows Credential Manager.
- **MyTunes**: local folder scanning, track selection, playback, seeking, volume, and saved folder settings.
- **MyMovies**: native video playback with aspect-preserving black letterboxing, file selection, pause/stop, seeking, volume/mute, and saved position. Expand/Return retains playback; profile restore loads the file paused. Actual format support depends on Windows codecs. Use `--movie-self-test` to check generated local AVI playback and lifecycle behavior.
- **Panels**: foreground panel clipping for overlapping native applications, selection to bring panels forward, and manual screen refresh.

See [README](README.md) for current setup, limitations, and test commands. Screenshots are labeled with their prototype versions; the historical feature sections below retain their original version numbers.


## Layout panels

Perch starts with an empty workspace. Click **Add layout panel**, or use **Layout > Panels > Add panel**. Drag a panel's title to position it anywhere in the workspace; drag its lower-right grip to resize. Panels can overlap; dragging a title brings that panel to the front.

Use **Configure** on a panel to edit its name, columns, and rows. Use **X** to close that panel and release its apps to the desktop. Other panels keep their apps, timers, and popouts. You can close the last panel. **Layout > New / close layout** releases all hosted apps and starts a fresh empty layout; save the current profile first if you want to keep it.

Save a profile to retain panel positions and sizes. Open it through **File > Profiles > Open**, then **Restore assignments** to reattach running apps. Older profiles open in their original weighted column arrangement and can then be moved freely. The Players/Tools layouts remain available under **Layout > Presets**. Optional automatic tools still use the named Tools panel.

Use **Ctrl+S** to save and **Ctrl+O** to open a profile, including from expanded panels. Saving requires **Save / Cancel** confirmation before writing the file. Launch applications normally, then assign their windows from **Available Applications**.

## Resize panels without releasing applications (Prototype 0.12.6)

**Configure panels > Apply grid** updates only the selected panel in place. Increasing Tools from three to four rows keeps existing native assignments, anchors, popouts, and Roost's dashboard and paused state. Changing columns rearranges surviving slots by their existing slot numbers. Shrinking releases only applications whose slots no longer exist; applications in surviving slots and other panels remain attached. No-op grid changes leave the workspace alone. Tests cover growth, column changes, paused Roost, an independent popout, and releasing only a removed fourth slot. Preset/profile replacement and removing entire panels retain their existing rebuild behavior.

## Passive native PiP (Prototype 0.12.5)

Browser Picture-in-Picture retains its original top-level native hierarchy and styles while assigned, instead of being reparented into a foreign child application. This addresses a suspected cause of sticky playback controls/focus state. The host owns, positions, and clips it to its tile with no title-bar crop. PiP remains non-topmost and nonactivating, including on Expand, and release restores its previous owner, clipping, position, and extended styles. Idle placement suppression remains active. Fixture checks cover top-level identity, passive activation, styles, input, idle placement, Expand/Return, and restoration. Browser control auto-hide still requires a live playback check; the host does not synthesize focus or mouse-leave events.

## Collapsible application list (Prototype 0.12.4)

Click **×** beside **Available Applications** to close the sidebar and reclaim its full width, with no collapsed rail. Press **Ctrl+Shift+A** in Perch to toggle it open or closed, or toggle **View > Available Applications**. Ctrl+A retains its normal select-all behavior in text fields. The filter and selected application are retained. Assigned applications stay attached and resize with the workspace. Visibility is temporary for the current host session.

## Clean popouts (Prototype 0.12.3)

Move or resize an expanded app using the Perch wrapper's title bar and borders. Perch cancels independent native app move/resize loops while the app is hosted. If an app temporarily rejects docking coordinates, its visible area is clipped to the wrapper and placement is retried; the layout callback does not terminate Perch. Releasing the app removes the movement guard and restores its normal desktop behavior.

Expanded applications hide the workspace tile's title/menu strip. A **Return to grid** button remains above the content, alongside the regular popout title bar and the application's own controls. Use that button or the popout's regular **X** to return the same application to its grid tile; the slim title/menu strip reappears automatically. This applies to BlueStacks, PiP, tools, browsers, and Roost. The grid placeholder and Layout menu can also return applications. Browser regression checks cover caption close, maximized close, and the Return button while retaining the same page session.

VS Code and VS Code Insiders use top-level native docking rather than foreign child parenting. Perch clips the editor to the tile or popout content bounds so it cannot cover the host controls, and Release restores its original desktop window state. Fixture tests cover assignment, placement correction, resize, Expand/Return, popout close, and release; a live editor check is still required.

## BlueStacks controls in popouts (Prototype 0.12.2)

BlueStacks stays slim in the workspace grid. **Expand** automatically reveals its normal native top bar, including Home, Back, and Recent Apps. Returning to the grid automatically crops the toolbar again. There is no separate toolbar toggle.

To restart FHC while keeping the instance running, expand its tile, open **Recent Apps**, close FHC using the X on its Android app card, then reopen it from **Home**. The emulator's own Close button still closes the instance. This workflow requires no ADB configuration. The same native player and assignment survive Expand/Return. Isolated tests check both toolbar states, panel movement/resizing, and restoration; the actual FHC restart is left to the user.

## Process monitoring (Prototype 0.12)

Roost?s dashboard defaults to **All processes**, including background processes, without a BlueStacks image filter. Rows show PID, application/process name, private resident RAM, commit, CPU, and main-window responsiveness. Memory is per process, not the total of a browser or application's child processes. Unavailable counters use a dash; processes with no main window are labeled accordingly. The summary explicitly reports system-wide RAM.

Use the scope selector for **Assigned applications** (all currently assigned native applications, including popouts) or **Selected processes**. Check **Watch** in All processes to build the selected list. The text field searches application titles, executable names, and PIDs. Multiple assigned applications sharing one process are combined into one process row. Assigning/releasing applications updates the assigned filter on the next sample. Process choices last for the lifetime of that dashboard and use PID plus creation time. Pause retains samples, selections, and filters; filtering also works while paused.

The native DLL adds `roost_poll_all` as an additive API; existing image-scoped monitoring, the standalone CLI, and control-policy validation remain unchanged. Samples are gathered off the UI thread. Native and WPF checks verify all-process discovery with an unrelated image configuration, application filtering, release filtering, explicit process selection, and text filtering.

## Expanded PiP stability (Prototype 0.11.1)

Expanded Picture-in-Picture now skips unchanged native placement requests, just as grid playback does. Frame changes are sent on the transition to the popout, rather than every 100 ms reconciliation tick. Actual panel moves and resizes still update the application. The cache resets on Expand/Return. An isolated regression reproduces the previous repeated messages and verifies idle stability before and after a popout move/resize, passive input, and release restoration. Live browser playback remains a manual check.

## Compact menus (Prototype 0.11)

The top toolbar is replaced by File, Layout, and View menus. The active profile name stays visible beside the menu.

- **File > Profiles**: Open, Save, Save as, Rename, Restore assignments. Save updates the current file; Save as chooses another file.
- **Layout > Panels**: Configure the selected panel?s columns/rows, add a panel, or remove the selected panel. Right-click a panel heading to configure or remove that panel.
- **Layout > Presets**: Screenshot layout or 2?6 + 1?4. Return all to grid and Release all are also under Layout.
- **View > Diagnostics**: Instance health and Window / focus reports.
- **View > Tools**: Toggle the Roost and Git Bash defaults, load optional tools, and start/pause Roost watch.

Tools 02 now displays a native-backed Roost dashboard with instance name, private resident RAM, commit, CPU, and responsiveness. Select an instance for details. Samples update each second without a command window. Pause retains the last sample; resume keeps the same dashboard. Expand/Return preserves it, and opting out disposes its native monitor. Missing counters display a dash. The standalone CLI remains available separately.

Earlier prototype notes below describe historical toolbar and terminal behavior superseded by these menus and dashboard.

## Roost native backend

[Roost — Organized Machine Negotiated Instance](Roost/README.md) is the native C backend for process discovery, memory telemetry, lifecycle events, pressure-aware launch admission, and identity-checked graceful close. WorkspaceHost uses its C# SafeHandle adapter for the read-only health view and, from 0.10, automatically docks the native watch monitor in Tools 02. Window/focus management remains in the existing host code. See the Roost README for API contracts and counter interpretation.

## Selected diagnostics and health (Prototype 0.9)

Prototype 0.9.1 fixes the tile-options popup: an explicit dark template removes the system icon gutter, keeps labels within the popup, and gives disabled actions readable muted text. Hover a disabled action for the reason. Expand/Release need an assigned or remembered app as appropriate; Assign needs a selected sidebar window. The collapsed tile headers and thin borders are unchanged.

Choose a report in the main toolbar's **Diagnostics** selector, then click **View**:

- **Instance health** opens a live, read-only health window. It refreshes approximately every second on a background worker, showing each player's private RAM, full/shared working set, private commit, CPU, and Windows UI responsiveness. System memory/commit and launch-admission status appear above/below the table. No launch or close APIs are called by this view.
- **Window / focus** opens the detailed placement/focus report with **Refresh** and **Copy report**. Reports are generated on selection and are only copied when requested.

In the health window, choose **All instances** or one instance in **Diagnostics for**. Selecting a table row shows its detailed identity, counters, availability flags, image path, and errors. **Copy health report** copies the current scope and matching recent events. Selection is preserved across updates by PID plus creation time, so a reused PID is treated as a new process. Missing counters display a dash; they are not treated as zero. Event history is limited to the most recent 200 observations. The health view stops its polling and releases its native context when closed.

**Start Roost watch** starts or resumes `roost-monitor.exe --watch` in Tools 02. Output from the real native process is captured into a docked, scrollable view; no terminal window needs to be dragged into place. The same button changes to **Stop Roost watch** and sends that monitor a named stop event. Stopping retains the last output for inspection. Expanding/returning the tile preserves the running process. Closing the host stops its own monitor. If the monitor cannot stop within the shutdown timeout, only that exact launched process is terminated; emulator processes and separately started monitors are never targeted. The health view and watch monitor are independent: stopping the watch does not close an open health view.

The output view retains at most 500 lines, batches UI updates, and follows the tail only when already scrolled to the bottom. **⋯ → Release** on this built-in tile stops the owned monitor and clears the tile. It does not stop a monitor you started separately in Git Bash. The monitor does not run shell commands or control BlueStacks instances.

`launch-workspace.cmd` now performs an incremental native build with `Roost\build.cmd --build-only`, then builds the desktop app and copies `roost.dll` and `roost-monitor.exe` beside it. Normal launches do not run the native regression fixtures. Close older host/monitor processes before rebuilding changed native binaries. A direct desktop-app build can still run without the native files, but the selected health view reports that Roost is unavailable until the native backend is built.

## Run

Double-click `launch-workspace.cmd` in this folder. It builds and opens the app. Requires Windows x64, a .NET 8 or newer SDK, and the .NET 8 Windows Desktop runtime. This machine has the required SDK and runtime.

From PowerShell:

```powershell
cd D:\development\projects\stallworth-tooling\perch
dotnet run --project .\WorkspaceHost\WorkspaceHost.csproj --configuration Release
```

After building, the executable is `WorkspaceHost\bin\Release\net8.0-windows\WorkspaceHost.exe`.

## First use

1. Start BlueStacks and any other tools you want to arrange.
2. Open the host and click **Refresh windows**. Filter by title or process. BlueStacks players appear first.
3. Choose **Screenshot layout** (2 columns × 3 rows plus 1 column × 3 rows), or **2×6 + 1×4**. Dimensions always mean columns × rows.
4. Drag a window from the list into an empty cell. Alternatively, select a window and open the tile's **⋯** menu, then choose **Assign selected window**. For an occupied cell, drop onto its header or use that menu. Its previous window returns to the desktop.
5. Use the panel selector, Columns, Rows, and **Apply grid** to customize. Add up to six panels. In **Configure**, choose **Pane (row, column)** and **Enable tabs in selected pane** independently for each pane. A tabbed pane can sit beside a plain pane; **Enable resize dividers** keeps draggable row and column boundaries in either layout. Each pane supports five tabs. Disabling tabs retains its selection and hidden tabs; re-enabling restores its tab strip. Profiles retain these per-pane settings and divider proportions. `--split-pane-self-test` covers the Configure/Apply flow, mixed layouts, divider drags, profile restore, legacy import, and removal of neighboring panes.
6. Name the profile and **Save profile**. JSON includes grids, panel width proportions, and assignments by process name and exact window title. Default folder: `%LOCALAPPDATA%\Stallworth\WorkspaceHost\Profiles`.
7. Later, **Open profile**, then **Restore assignments**. Only unique matches among running, unassigned app windows attach. Missing or ambiguous matches stay empty for manual assignment. Enabled optional tools may be started by the host; ordinary saved app assignments do not launch their apps.

**⋯ → Release** returns one window to the desktop and clears its assignment. **Release all** returns every window while retaining assignments for reconnection. Normal close restores original parents, styles, placement, and visibility without closing the applications.

Expanded apps are released directly to their saved desktop state during shutdown; they do not need to accept another grid resize first. Restoration includes native frame and extended styles, title-bar clipping, original window regions, size, position, ownership, topmost state, and visibility. Every app is attempted even if another fails. If restoration fails, normal close is cancelled so it can be retried. An unhandled UI exception also triggers a best-effort restore before termination; forced process termination still has no separate recovery process.

## Timers

Timers are built-in tile content and can be added as needed in any panel, including an otherwise unused third panel. Choose **⋯ → Add timer...** on an empty tile, enter any timer name, and set hours:minutes:seconds. Timers are independent of hosted apps and are suitable for any task. Presets provide 5, 15, 30, and 60 minutes. Each tile has its own countdown ring, Start/Pause, Reset, and Edit controls. Completion remains amber with **Time's up** until restarted or reset. Timers do not flash or play an alarm.

Saving a profile records timer settings and its current running deadline or paused remaining time. Reopening a saved running timer includes elapsed time while Perch was closed. Expand/Return, panel resizing, and layout rebuilding retain the same deadline. **⋯ → Release** removes a timer and its saved tile entry; **Release all** retains entries for **Restore assignments**. Changing a running timer's duration resets it; changing only its name preserves its countdown.

## Optional Tools defaults (Prototype 0.10)

- **02 · Roost** automatically runs and docks the native Roost watch monitor in Tools tile 02.
- **Git Bash** fills Tools tile 03 when Roost is absent. When Roost is present, automatic Git Bash loading is skipped; Terminal stays empty until an application is dropped into it.

Both options are enabled by default, including when loading an older profile that has no optional-tool settings. Uncheck either option to disable it. Save the profile to retain those choices. Tools tile 01 remains available for any app, such as Picture-in-Picture. Optional defaults require a panel named Tools with the relevant tile; they do not add rows or change your layout.

Roost's tabs are Processes, Network / ads, Authenticator, and Terminal. Authenticator is accessed within Roost rather than through a separate menu entry. Terminal starts empty with **Drop a running application here**. Drag an application from Available Applications into it; no shell is launched automatically. Switching tabs and Expand/Return preserve the running application. **Release** returns it to the desktop and restores the empty drop target. Releasing Roost, releasing all apps, or closing Perch also returns the application without terminating it. Pausing process sampling and changing Git Bash defaults leave a manually dropped application in place.

Roost owns one dedicated watch process and a WPF output view. It does not adopt or terminate monitors already running in another terminal. Git Bash continues to reuse a unique matching running window, or opens Git Bash and waits up to ten seconds for its window. It is identified by its Git-installed mintty executable or an explicit Git Bash terminal title, so unrelated terminals are not automatically selected. If multiple matching windows exist, assign one manually. Git Bash launch searches standard Git installations and Git directories on PATH; for other installations, open it manually and assign its window.

Older automatic Task Manager assignments are removed when a profile is read, allowing Roost to take the default slot. Task Manager remains available for manual assignment. Explicit manual assignments, including saved ones, take priority. If Tools 02 has a saved manual app (including an old Git Bash monitor), Release it and click **Load optional tools** to dock Roost. Unchecking Roost removes its view and stops only its owned monitor; unchecking Git Bash returns its automatically assigned window to the desktop without closing the shell. Neither checkbox removes unrelated manual assignments. **Release all** pauses loading so tools remain released. **Load optional tools**, **Restore assignments**, checkbox changes, or a layout change can resume loading. **Stop Roost watch** retains output and pauses automatic restarting until an explicit resume or layout change.

Optional-tool tests verify slot mappings, saved switches/tags, legacy migration, manual-assignment preservation, release behavior, native output capture, monitor PID preservation across Expand/Return, stop/restart without duplicates, and graceful monitor exit. Their monitor uses an empty process filter; they do not launch real Task Manager or Git Bash.

## Player input and expanded view

### Picture-in-Picture focus (Prototype 0.8)

Browser windows titled Picture-in-Picture or Picture in Picture are treated as passive playback windows. While hosted, their topmost state is removed and WS_EX_NOACTIVATE is applied. Their native surface returns MA_NOACTIVATE without discarding the mouse click, and the host does not issue PiP focus requests or tab into the video. This is intended to leave keyboard input with the selected game, terminal, or host control while retaining mouse access to playback controls. The passive window-style policy is maintained while hosted, including in a separate expanded panel. Release restores the PiP window's original extended styles and topmost state.

Prototype 0.10 also suppresses redundant child-window resize/frame-change messages when a tile's requested size has not changed. The previous periodic passive-PiP check could repeatedly issue FRAMECHANGED and reflow the video. Actual layout-size changes still resize it; returning from a separate panel explicitly invalidates the cache. An isolated message-count regression verifies that twenty idle update ticks issue no repeated player placement/frame messages. Actual browser playback still needs a live smoothness check.

For other app tiles, delayed click-to-focus requests now check that the same window is still assigned and the pointer is still over that app. A stale queued request cannot focus a replacement app or pull focus back after the pointer has moved elsewhere. Keyboard-driven focus for ordinary apps remains available.

The integration fixture verifies passive activation, no deferred PiP focus change, no tab capture, mouse-message delivery, style-policy reapplication, expansion/Return, and restoration. Actual browser playback/input behavior still needs live validation. Window/focus diagnostics includes passive-PiP classification, extended window styles, the foreground HWND, and the host input-queue focus HWND for troubleshooting.

Prototype 0.7 collapses each tile's actions into a compact **⋯** menu. Right-clicking the tile title opens the same menu. The title strip is 20 pixels high in WPF layout units and the existing half-unit borders are retained. Assign is enabled when a sidebar window is selected; Expand is enabled for occupied tiles; Release is available for occupied tiles and remembered assignments.

Choose **⋯ → Expand** on a populated tile, or double-click its title. The selected app opens in its own resizable player-panel window while the rest of the grid and the Tools panel remain visible. Multiple players can have separate panels open at once. Its original tile shows a placeholder; double-click that placeholder to return the player. You can also close the player-panel window, choose **⋯ → Return to grid** in its tile menu, or use the main toolbar's **Return to grid** to return all players. Closing a player-panel window returns its app to the original tile; it does not close the app. Escape also returns expanded players when keyboard focus is in a host window; use the menu or close the panel when the game has keyboard focus. Grid positions, panel sizes, and profile assignments are preserved. Expanded panel positions are temporary and are not saved into the profile.

The existing WPF/native anchor moves with the tile between the main grid and the separate panel. The original native lease is retained, so normal release and host close still restore the app's pre-host state. BlueStacks keeps its native top-level window throughout; its owner follows the current player-panel window and returns to the main host on Return.

BlueStacks players (`HD-Player`) use native docking in both the grid and expanded view. Their original native hierarchy and window styles are preserved: the host never calls SetParent on these players. The current host window becomes their owner, positions them over their tiles, and clips overflow to the tile boundary. This avoids the cross-process reparenting operation implicated by the reported white-screen and input failures. These are real interactive windows, not screenshots. They follow their current host's moves and resizes, and keep using the same native window on Expand and Return. Expanding one player does not hide the other tiles.

Docking positions come from the WPF visual's physical screen bounds rather than the native anchor's potentially stale rectangle. HwndHost positions its anchor asynchronously, so reading that anchor immediately after a layout change can misalign the player. Native players are initially raised above their owner without activating them. A 100 ms reconciliation pass corrects independent movement while avoiding redundant positioning and clipping when nothing has changed. BlueStacks' draggable title strip (32 DIPs at the host monitor's scale) is cropped out, leaving the host's tile header in control. Exposed native placeholder areas use the system window-frame color instead of system white. Original clipping regions are restored on release.

Prototype 0.5 applies the clipping region before the final move: clipping can itself generate window-placement notifications. The final native move uses [SWP_NOSENDCHANGING](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos) to suppress the pre-move notification that allows a foreign app to rewrite the requested rectangle. The resulting position is read back and checked against the target; a rejected position is reported instead of cached as successful. A regression fixture deliberately rewrites placement notifications and reproduces the 0.4 failure; the same check passes with the updated ordering and flags. This reproduces a relevant failure mechanism, but does not establish that it is the only cause of the live BlueStacks offset.

**Diagnostics → Window / focus → View** displays the host bounds, status, WPF tile bounds, native layout-anchor bounds, player/descendant window bounds, styles, DPI values, and last requested/applied placement. Use **Copy report** to copy the report. If a live player is still misaligned, paste that text into the conversation so its measured geometry can be inspected. Reports are not uploaded or written to a log automatically.

Other applications continue to use child-window hosting in small tiles, with explicit hit testing and focus handling. Their expanded view uses a native top-level window.

If using the earlier build, save the profile, use **Release all**, close the host normally, and run `launch-workspace.cmd` again to rebuild. Confirm the released players render normally before restoring assignments in the updated host. If a player remains white after release, restart that affected instance once before reassigning it; the previous reparenting may have left its graphics state disrupted. The host does not restart instances itself.

Changing grids, panels, presets, or profiles releases hosted windows first. Grid changes retain in-range assignments; use Restore assignments to reconnect them. Presets replace the unsaved layout. Save before switching to retain it.

## Compatibility and scope

The app uses WPF HwndHost as the layout anchor, native top-level docking for BlueStacks, and Win32 child-window hosting for other apps. These are actual application windows, not video streams. BlueStacks configuration and graphics-engine settings are not modified.

- Automated native and WPF integration checks pass with a separate fixture process. The available-windows list detects the six running BlueStacks player windows. Those windows were left untouched; their rendering, mouse input, keyboard focus, popups, minimum sizes, and mixed-DPI behavior still need live validation.
- Some applications resist parenting or resizing. Different display-scaling modes can affect the hosted process. See [Microsoft's SetParent remarks](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setparent).
- Elevated apps may require the host to run at the same privilege level. Rejected attachment reports the Windows error in the status line.
- Dense grids resize real windows; they do not guarantee readable or proportionally scaled game content. App minimum sizes still apply.
- Native BlueStacks tiles are clipped when the player's minimum size is larger than its cell. Expand the tile for a larger interaction area. Window styles are preserved, with the draggable title strip cropped out; the game is not raster-scaled to fit the cell. The 32-DIP title-strip crop assumes the current BlueStacks desktop layout and may need adjustment for different versions.
- Changing window titles require manual reassignment. Matching is exact; no fuzzy matching, app launching, or automatic reconnect is implemented.
- Cells share equal space within each panel. Individual row resizing, cell-to-cell dragging, and native chrome options are future work.
- Release and normal close restore windows. Forced termination or a host crash has no separate recovery process. Use Release all before force-stopping the prototype.

## Source

- `WorkspaceHost/MainWindow.xaml`: interface and styling.
- `WorkspaceHost/MainWindow.xaml.cs`: panels, drag and drop, assignment, profiles.
- `WorkspaceHost/Profiles.cs`: validated JSON and atomic file replacement.
- `WorkspaceHost/Native.cs`: Win32 calls and reversible attachment.
- `WorkspaceHost/WindowSurface.cs`: WPF/native hosting boundary.
- `WorkspaceHost/SelfTest.cs`: native, cross-process, profile, and WPF checks.

The built-in browser uses the Microsoft.Web.WebView2 NuGet package. The composition control targets the Windows 10 SDK projection; the existing launcher output path is preserved. Other monitoring components retain their existing native/managed build.

## Verify

```powershell
dotnet build .\WorkspaceHost\WorkspaceHost.csproj --configuration Release
$test = Start-Process .\WorkspaceHost\bin\Release\net8.0-windows\WorkspaceHost.exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
$test.ExitCode
Get-Content "$env:TEMP\stallworth-workspace-self-test.txt"
```

Exit 0 indicates success. Tests create a fixture process and never attach user applications. Coverage includes profile round trips, invalid dimensions, native attach/resize, restored parent/styles/bounds, repeated release, closed windows, cross-process hosting, WPF assignment/release, native hit testing and first-click activation, native button mouse input, expansion and Return, native expanded ownership, tools remaining visible, retained grid positions/assignments, expanded release, large preset, panel add/remove, grid edits, and host-close restoration from expanded view. Native docking tests compare the player's actual clipped visible rectangle against the WPF visual's screen coordinates on initial assignment, move, resize, Expand and Return. They also simulate independent player movement and assert that reconciliation restores its tile position, verify that the draggable title strip is excluded, preserve original top-level hierarchy/styles, check tile visibility, and restore ownership/bounds/window regions. Both absent and custom original clipping regions are covered. These tests do not verify BlueStacks GPU rendering or game input end to end; a live player check is still required.

### Release restores native player headers

Native release now removes the tile clipping region before restoring desktop placement, so custom title bars are recalculated without the dock crop. A release-in-progress guard prevents reentrant layout callbacks from clipping/moving the player during restoration. Resize, Expand, Return, and dock-visibility callbacks ignore released leases. Regression checks exercise delayed callbacks after release with both absent and custom original regions, preserving original ownership, styles, and bounds. This change uses fixture verification; live BlueStacks rendering must still be checked after relaunching the updated host.

## Borderlands 2 windowed hosting

Borderlands 2 uses native top-level hosting and keeps its original window owner. Its input queue stays independent of Perch; assignment, keyboard entry, and expansion activate the game through Windows foreground activation. Clicking the game uses its normal native activation. Idle positioning does not reclaim keyboard focus. Perch positions and clips its window in screen coordinates, reconciles independent moves, and restores its original owner, styles, bounds, and clipping when released. When Perch is foreground, the game stays above its panel without taking activation. Perch explicitly hides and restores independent games when their wrapper minimizes and restores. Its native window frame remains visible; the BlueStacks-specific title-bar crop does not apply. Expand/return uses the same game window. Recognition uses the `Borderlands2` process name, independent of the window title.

Application / focus diagnostics includes the hosted thread's active, focus, and capture HWNDs, alongside foreground activation and independent-game classification. Fixture checks cover native activation and ownership; actual Borderlands WASD input requires a live check after restarting Perch.

## Built-in browser tiles

**View > Tools > Web browser** chooses an empty tile in the selected panel, then another panel, and creates a panel if none has space. It preserves occupied and saved tiles. **Tile menu > Add web browser** adds one at a specific empty location. Browsers are explicit additions, never startup defaults.

Each browser uses WebView2CompositionControl so browser content participates in WPF panel overlap and clipping. A compact address/search bar, back/forward, reload, and 25-300% zoom accompany the page's own scrolling. Expand/Return moves the existing control without navigating again. New-window links navigate within the same tile. HTTP, HTTPS, and the blank start page are supported. The local browser data folder is `%LOCALAPPDATA%\Stallworth\WorkspaceHost\BrowserData`; it does not share Firefox cookies or extensions.

Profiles save each browser's current URL and zoom. Browser tiles cannot overlap app assignments or timers. Resizing a grid preserves surviving browser controls; removing a browser tile, closing its panel, Release all, or closing Perch disposes the view. Release all retains saved settings for Restore assignments. Replacing it with a native app clears its browser setting. A missing WebView2 Runtime shows a retryable message. See README for runtime and browser test instructions.

## Explicit Roost and Git Bash launch actions

**View > Tools > Roost dashboard / Git Bash** uses the same empty-tile selection as the browser: selected panel first, other panels next, then a new panel. Empty tile menus can launch either tool at a particular location. Occupied tiles and saved content are preserved by menu-level placement. Existing browser and timer tiles remain available as before.

Explicit tool assignments save an `ExplicitTool` flag alongside their tool identity and slot. They are independent of legacy optional-tool enable flags and remain in their own tiles unless moved manually. Older profiles omit the flag and retain their existing behavior. **Tools panel defaults** contains the older automatic Tools 02/03 options. Start Roost watch resumes existing dashboards or creates a dashboard in an available tile, with no named-panel requirement.

Explicit Git Bash launches are serialized, reserve their target tile, and select only new Git Bash windows observed after launching. Existing shells are left alone. Cancellation, layout replacement, and replacement assignments invalidate a pending request. Failed or timed-out requests free the tile; any shell that did start remains on the desktop. Release returns an attached shell without terminating it. Saved explicit Roost can restart with legacy defaults off; saved explicit Git Bash can restore a matching unhosted shell or launch a new one if none matches.

The fixture suite covers arbitrary-panel launch placement, explicit-tool profile round trips, independence from default checkboxes, expand/release preservation, Roost restore, and pending-launch cancellation, replacement, failure and timeout. The launch fixture injects window discovery and startup, so it does not launch or adopt live user shells.

## PiP aspect fitting and resize settling

PiP has a separate placement path from games and emulators. It starts with the native PiP window's aspect ratio and fits that shape inside the tile or expanded panel, centered with unused space as needed. WindowSurface coalesces continuous size changes with a 150 ms settling timer; moves and clipping can update during the drag, while native video dimensions wait for the pause. Release stops the timer.

An unchanged viewport never resubmits a size solely because the browser settled to different dimensions. Position correction uses NOSIZE, and clipping regions are updated only when their visible intersection changes. PiP placement allows the browser's WINDOWPOSCHANGING size negotiation and sends no FRAMECHANGED flags. Browser minimum sizes can overflow tiny viewports; their visible region stays clipped to the panel. The last observed browser-driven aspect can guide the next panel resize without forcing repeated idle negotiations.

Fixture coverage includes landscape, portrait, ultrawide and tiny aspect fits, a continuous resize burst, final settled placement, asynchronous browser size changes, minimum-size clipping, preservation of the video aspect when growing after minimum-size negotiation, and idle message stability. Native input/activation and restoration checks remain in the main suite. Live Firefox/video smoothness requires a playback check after restarting Perch.
