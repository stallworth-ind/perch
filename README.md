# Perch

Perch is a Windows desktop workspace that organizes running apps into a customizable grid, with expandable panels, saved layouts, and built-in process and network diagnostics.

**Status: Demo 0.14.0. Perch is not a beta release.** Layout behavior, native app hosting, setup, and built-in tools are still being developed and tested. The screenshots below include earlier prototype versions, identified by their captions. The demo remains a work in progress.

## Demo scope and project direction

The demo showcases Perch with Roost embedded in the workspace. Roost brings together process and network diagnostics, a terminal, and Authenticator account codes with an encrypted vault. Roost is intended to become a separate project; it is currently hosted by Perch for the demo.

Features are frozen for the demo. Try the application with your own running windows and saved layouts; menus, tooltips, and layout details will continue to be refined.

## Demo 0.14.0

- Updated the application title, demo label, and version metadata to Demo 0.14.0.
- Restored the tile options ellipsis so the menu button displays correctly.
- Renamed Omni to **Roost** and brought Authenticator into its dashboard, preserving existing profile identifiers and encrypted vault compatibility.
- Made **Terminal** the last Roost tab, with an empty application drop target and no automatic Git Bash launch or docking. Users can attach their preferred running terminal.
- Added independent tabbed and plain panes within the same split panel, preserving divider proportions, hosted applications, and saved pane selections.
- Added profile Open/Save shortcuts in the main window and expanded panels, improved VS Code hosting, and kept PiP hidden when switching to music or movies during Expand/Return.
- Established a Windows Jenkins build with native tests, desktop compilation, Authenticator library tests, and archived outputs. Desktop UI verification remains a separate interactive check.

## Prototype 0.13.1 verified fixes

- **MyTunes track selection:** replaced the expanding track list with a single-song dropdown in the song-title area, keeping the dial and playback controls visible. Verified in use after restarting Perch, including arrow-key track selection.
- **Panels over Omni:** the nested Git Bash terminal now clips beneath foreground panels using its own viewport bounds. The automated panel overlap test covers the terminal window and its native anchor, bringing panels forward, moving and closing covering panels, and restoring the released window.
- **Validation:** Release build passed with no warnings or errors; the updated selector was verified in use by the user.

Prototype 0.13.0 adds the native Perch Authenticator with a separate encrypted vault and backups, configurable chat providers and conversations, MyTunes, the local music player, and panel-overlap and native-window fitting improvements.

## Prototype 0.13.0 showcase

![Perch Prototype 0.13.0 with six Football Head Coach games in a three-column, two-row Players panel, MyTunes playing in Entertainment, and Git Bash in Omni's Terminal tab](docs/images/perch-prototype-0.13.0-football.png)

Six Football Head Coach games running in BlueStacks across the Players panel, with MyTunes playing in the Entertainment panel and Git Bash open in Omni's Terminal tab below. The Available Applications sidebar is collapsed to give the workspace more room.

![Perch Prototype 0.13.0 with six BlueStacks instances showing Football Head Coach training and an in-game ad, Picture-in-Picture video in Entertainment, Omni's Git Bash terminal, and the Available Applications sidebar](docs/images/perch-prototype-0.13.0-training-pip.png)

A training-session layout with six BlueStacks instances, including an in-game ad in one tile, plus Picture-in-Picture video in Entertainment and Git Bash in Omni. The Available Applications sidebar is open for assigning more windows. This screenshot was captured with Prototype 0.13.0.

![Perch with the Entertainment panel's MyMovies tab showing a paused local video and playback controls, alongside six BlueStacks instances and Omni's terminal](docs/images/perch-prototype-0.13.0-mymovies-tab.png)

The same workspace with **MyMovies** selected in Entertainment, showing a local video paused with its seek, volume, and playback controls visible.

![Perch with the Entertainment panel's MyTunes tab showing the single-song dropdown above the fully visible music dial, seek bar, and volume controls](docs/images/perch-prototype-0.13.0-mytunes-tab.png)

The **MyTunes** tab with the updated single-song selector in the title area, leaving the dial, seek bar, and volume controls fully visible. Together with the PIP screenshot above, these show all three Entertainment tabs. Both tab screenshots display the Prototype 0.13.0 title; the selector fix is recorded in the 0.13.1 notes.

![Perch Prototype 0.13.0 with six BlueStacks instances, Picture-in-Picture video, Omni's assigned-process diagnostics, and the Perch Authenticator vault setup panel](docs/images/perch-prototype-0.13.0-omni-authenticator.png)

Omni's **Processes** tab filtered to assigned applications, showing RAM, commit, CPU, and health alongside the games and Picture-in-Picture video. A separate panel shows Perch Authenticator's initial vault setup with empty passphrase fields. Captured with Prototype 0.13.0.

## Earlier prototype examples

The in-app examples below were captured with Prototype 0.12.6; a desktop example also shows the apps after exiting Perch.

![Perch prototype with six BlueStacks instances in the Players panel, plus video Picture-in-Picture, Omni's Git Bash terminal, and MyTunes, the local music player](docs/images/perch-prototype-workspace.png)

Six BlueStacks home screens above separate Video, Tools, and MyTunes panels, with Picture-in-Picture video, Omni's Git Bash terminal, and a loaded music folder.

![Perch prototype with Football Head Coach loading in six BlueStacks instances alongside video, terminal, and music panels](docs/images/perch-prototype-football.png)

The same workspace with Football Head Coach loading across all six instances.

![Perch prototype with Borderlands 2 as the main game panel, alongside video, Omni process diagnostics, music, a countdown timer, and a browser tile](docs/images/perch-prototype-borderlands.png)

A game-focused layout with Borderlands 2, Picture-in-Picture video, Omni process diagnostics, music, a countdown timer, and a browser tile. The Available Applications sidebar is collapsed to leave more room for the workspace.

![Perch prototype with the built-in browser expanded into its own resizable panel over the game workspace](docs/images/perch-prototype-browser-expanded.png)

The built-in browser expanded for more reading space. Close the expanded panel to return the browser to its tile with its page and session preserved.

![Perch prototype with Omni process diagnostics expanded into its own panel, showing RAM, commit, CPU, and health columns](docs/images/perch-prototype-omni-expanded.png)

Omni expanded to inspect the process list and resource usage. Close the expanded panel to return the dashboard to its tile.

![Desktop after exiting Perch, with six BlueStacks windows showing their normal title bars and controls, plus a separate Picture-in-Picture video window](docs/images/perch-after-exit.png)

After exiting Perch: the six BlueStacks instances and Picture-in-Picture video remain open as desktop windows. The BlueStacks title bars and controls are visible again. Perch releases hosted external applications when it closes; they can continue to be used independently.

Panels can be moved, resized, expanded, and saved as a profile. The Available Applications sidebar supplies running windows to assign to tiles.

Current tools include a WebView2 browser, MyMovies for video, MyTunes for music, countdown timers, a native authenticator, and a text chat tile with OpenAI, Claude, and custom compatible API connections.

## What to expect on first launch

Use **Ctrl+F**, **Ctrl+L**, and **Ctrl+V** to open the **File**, **Layout**, and **View** menus. Their initial letters are underlined. Focused editors and embedded tools retain shortcuts they handle, such as paste or the browser's address-bar shortcut.

Use **Ctrl+S** to save the current profile and **Ctrl+O** to open a profile. These also work in expanded panels. Saving asks you to confirm with **Save** or **Cancel** before writing the file; a new profile first prompts for a filename. The menu's **Save** and **Save as** actions use the same confirmation.

Perch opens with an **empty workspace** and an **Available Applications** sidebar listing running windows. The profile is shown as **Untitled workspace** until you save one.

1. Click **Add layout panel** in the center of the workspace.
2. Drag the panel's title to position it; drag its lower-right corner to resize it.
3. Drag an application from the sidebar onto an empty cell, or select it and use the tile's **⋯ > Assign** action. Use **Refresh applications** to update the list of running windows.
4. Save your layout as a profile through **File > Profiles**.

Right-click a tile's title for more options. Closing Perch releases its hosted external applications so they can continue running on the desktop.

## Layout panels

New panels default to **1 column × 1 row**. In **Configure**, **Enable resize dividers** starts unchecked. Enable it and apply to drag the boundaries between columns or rows, giving tools different amounts of space inside the same panel. Column dividers affect every row; row dividers affect every column. Dividers preserve hosted apps and Expand/Return state, and profile saves retain the option and proportions. Turning the option off gives equal cells; changing the number of rows or columns resets their proportions. A 1×1 panel has no internal divider.

Perch starts with an empty workspace. Click **Add layout panel**, or use **Layout > Panels > Add panel**. Drag a panel's title to position it anywhere in the workspace; drag its lower-right grip to resize. Panels can overlap; dragging a title brings that panel to the front.

Use **Configure** on a panel to edit its name, columns, and rows. Use **X** to close that panel and release its apps to the desktop. Other panels keep their apps, timers, and popouts. You can close the last panel. **Layout > New / close layout** releases all hosted apps and starts a fresh empty layout; save the current profile first if you want to keep it.

Save a profile to retain panel positions and sizes. Open it through **File > Profiles > Open**, then **Restore assignments** to reattach running apps. Older profiles open in their original weighted column arrangement and can then be moved freely. The Players/Tools layouts remain available under **Layout > Presets**. Optional automatic tools still use the named Tools panel.

New panels open in front of existing panels, including docked native games and browser PiP. Overlapping native content is clipped so the foreground panel's title, controls, and tiles stay accessible. Select a panel from the panel selector to bring it forward without moving other panels. Moving or closing the foreground panel reveals the content underneath. `WorkspaceHost.exe --panel-self-test` checks this with isolated native fixtures and writes results to `%TEMP%\perch-panel-self-test.txt`.

In **Configure**, set the panel's **Columns** and **Rows**, then choose a **Pane (row, column)** and set **Enable tabs in selected pane**. Apply the grid, then select another pane to configure its tabs independently. Tabs are off by default: one pane can have tabs while its neighbor remains plain. **Enable resize dividers** works with either arrangement; enabling tabs preserves the split layout and its divider proportions.

**+** adds a tab to its pane and opens its tile options. Each pane allows up to five tabs; **+** hides at five. Right-click a tab and choose **Close tab** to release its contents (one always remains). Switching tabs affects only that pane and retains hosted apps and tool state. Turning tabs off leaves the selected content visible and retains the other tabs for re-enabling. Profiles save each pane's tab option, order, selection, and the panel's divider proportions. Older profiles with panel-wide tabs import those tabs into the first pane; the other grid panes start plain. Reducing the grid releases contents only from removed panes, preserving all tabs in surviving panes.

Run `WorkspaceHost.exe --split-pane-self-test` to check the actual Configure/Apply flow, mixed tabbed/plain panes, row and column divider drags, tab independence, profile restore, legacy import, and grid growth/shrink with isolated local fixtures. Results and a preview image go under `%TEMP%`.


## Run

### Run a demo build

Extract the complete Windows build output and run `WorkspaceHost.exe` from its extracted folder. Keep the executable, DLLs, configuration files, and supporting folders together; copying only the EXE is not sufficient. The source launchers below rebuild the application and are not needed to run a prebuilt demo.

The current build requires Windows 10 version 1809 or newer on x64, the .NET 8 Desktop Runtime, and the matching Microsoft Visual C++ runtime. The built-in browser also needs the Edge WebView2 Runtime. Source build tools are not required to run the prebuilt output.

### Build and run from source

On Windows x64, install Visual Studio 2022 Build Tools with **Desktop development with C++**, a Windows SDK, and **C++ CMake tools for Windows**, plus the .NET 8 or newer SDK.

**Perch must be run as administrator.** Open PowerShell or Windows Terminal using **Run as administrator**, navigate to this directory, then run:

```powershell
.\launch-perch.cmd
```

The launcher builds Roost and the WPF app before opening Perch. Release docked apps and close any running Perch/WorkspaceHost before rebuilding its executable. `launch-workspace.cmd` remains available as a compatibility launcher.

Closing Perch through the window's **X**, **Alt+F4**, or **File > Eject** asks for confirmation. **No** is the default and keeps the workspace running. **Yes** releases hosted apps and stops built-in playback. Save your profile before exiting to retain your latest layout and tool settings.

Roost's **Terminal** tab starts empty with **Drop a running application here**. Drag a running application from Available Applications into the pane. Switching tabs preserves the session. **Release** returns the application to the desktop without closing it and restores the empty pane. Terminal does not launch or automatically dock Git Bash.

## Picture-in-Picture resizing

If a hosted app looks out of sync after switching between a video and ads, click **↻** in the top bar, or **Layout > Refresh panel screens**. This reapplies window fitting and clipping to visible hosted apps, including expanded panels, without restarting playback or changing assignments.

PiP windows fit inside their panels using the browser window's aspect ratio, with unused space around the video where needed. During a continuous panel resize, Perch moves and clips the existing video window without repeatedly changing its video size. It applies the fitted size after a 150 ms pause in resizing. The same behavior applies in expanded panels.

Perch accepts a browser's own minimum-size or asynchronous size adjustment instead of repeatedly forcing the panel's exact rectangle. Very small panels may still clip a browser window that cannot shrink further. Release returns the PiP window to its original desktop geometry and window settings. Live playback smoothness still depends on the browser and video source.

## Launch and dock tools

Choose **View > Tools > Roost dashboard**, **Git Bash**, **Web browser**, **Calculator**, or **Chat** to launch a tool into an empty tile in the selected panel. **View > Tools > Entertainment** contains **PIP**, **MyTunes**, and **MyMovies**; these open the shared Entertainment tile at the selected tab. Perch uses another empty tile or creates a panel when needed. For a specific location, open an empty tile's menu and choose its launch/add action. No panel name or slot number is required.

Roost and Git Bash support the same **Expand/Return** flow as other tiles. Git Bash opens a new shell for an explicit launch; it does not take over an existing shell. **Release** returns that shell to the desktop without closing it. You can also drag a running Git Bash window from Available Applications into a tile. Releasing Roost closes its dashboard and stops its observer, leaving monitored applications alone.

Save the profile to retain tool placements. After opening it, use **File > Profiles > Restore assignments**. Explicit Roost/Git Bash placements restore independently of the old Tools-panel default checkboxes. A missing saved shell can be launched again; an unambiguous matching running shell can be reattached. **View > Tools > Tools panel defaults** retains the older automatic Tools 02/03 behavior; automatic Git Bash loading is skipped while Roost is present, and explicit Git Bash tiles remain in place.

## Roost Authenticator

Omni is now Roost. Its four tabs are **Processes**, **Network / ads**, **Authenticator**, and **Terminal**. Existing profiles retain the `UseOmni` JSON key and tool ID 2 for compatibility. Vaults stay at `%LOCALAPPDATA%\Stallworth\Authenticator\vault.dat`; the encrypted vault and `.perchotp` backup formats are unchanged.

The external Open Authenticator integration has been removed. Older external-tool assignments load as ordinary window assignments; Perch no longer launches that app or applies app-specific cropping.

Choose **View > Tools > Roost dashboard**, then select the **Authenticator** tab. Authenticator is part of Roost and has no separate menu entry. Account rows resize and scroll within the dashboard, and **Expand/Return** preserves the same view. The generator and vault live in `Roost/Authenticator/Roost.Authenticator.csproj`. Existing standalone authenticator tiles still restore from saved profiles.

1. Create a vault with a passphrase of at least 12 characters. Subsequent sessions require that passphrase to unlock it. Perch cannot recover a forgotten vault passphrase.
2. Open the tile's **⋯** menu and choose **Add setup key or account URI…**. For manual setup, enter the service, account name, and Base32 setup key. Typical TOTP settings are SHA1, 6 digits, and 30 seconds; use the service's actual settings. Alternatively, paste a single `otpauth://totp` URI. **Import QR image…** reads an account QR code from a PNG/JPEG/BMP image. Camera scanning, HOTP, and Google/provider migration QR formats are not supported.
3. Compare the code with your current authenticator, finish verification on the service, and test signing in before relying on Perch. Existing account secrets are not automatically imported from other authenticators.
4. Use **Export encrypted backup…** and keep the backup and vault passphrase somewhere recoverable. **Import encrypted backup…** merges accounts into an unlocked local vault, using the source backup's passphrase. On another PC, create a local vault first, then import. Duplicate accounts are skipped; existing accounts remain.

The compact tile shows the account, code, countdown, and **Copy**. Copied codes are cleared from the current clipboard after 15 seconds if unchanged; this does not erase clipboard history or copies held by other applications. Right-click an account to delete it from the vault. This does not disable 2FA at its service.

The vault locks after five minutes without interaction, on Windows session lock/logoff/disconnect, and when its last tile closes. Secrets are cleared from the vault's managed account buffers when it locks. Layout profiles store only a tile marker, never accounts or secrets. Removing a tile retains the encrypted vault at `%LOCALAPPDATA%\Stallworth\Authenticator\vault.dat`. All native authenticator tiles in the same Perch process share this vault and lock state. Conflicting edits from another process are rejected; lock and unlock to reload before editing.

Local vault files use AES-256-GCM with a PBKDF2-SHA256 passphrase key (600,000 iterations), then Windows DPAPI protection for the current user. Portable `.perchotp` backups use the passphrase encryption without the Windows-specific wrapper. Code generation follows [RFC 6238](https://www.rfc-editor.org/rfc/rfc6238.txt); encryption uses the .NET cryptography APIs. This remains a prototype, not an independently audited authenticator. Keep a working alternative and service recovery codes while evaluating it.

Run `dotnet run --project .\Roost\Authenticator.Tests\Roost.Authenticator.Tests.csproj --configuration Release` for published TOTP examples, input validation, vault/backup encryption, tamper rejection, deletion, and conflicting-write checks. Run `WorkspaceHost.exe --native-auth-self-test` for compact rendering, QR decoding, profile isolation, locking, and Expand/Return. The UI test writes `%TEMP%\perch-native-auth-self-test.txt` and synthetic preview images; both suites use temporary test vaults and do not read your real accounts.


## Chat tile

Choose **View > Tools > Chat**, or **tile menu > Add chat** on an empty tile. The tile contains a conversation selector, provider selector, and text field. Enter sends; Shift+Enter adds a line. Replies stream into selectable, copyable text; **Stop** cancels the reply. Expand/Return preserves the view.

Open **⋯ > Chat settings** to enter a model ID and API key for the OpenAI or Claude preset. **Add provider** creates another named connection with a full endpoint URL and either the OpenAI Chat Completions or Claude Messages protocol. OpenAI-compatible services can use their own model IDs and endpoints, including HTTP localhost servers that need no key. Services with other protocols require an adapter; this is not a general plugin loader. The formats follow the [OpenAI Chat Completions reference](https://developers.openai.com/api/reference/typescript/resources/chat/subresources/completions/methods/create) and [Claude Messages reference](https://platform.claude.com/docs/en/api/messages/create).

Use **⋯ > New chat** for another conversation, **Copy conversation** to transfer text, and **Delete conversation** to remove one. Each conversation remembers its provider and draft. Changing providers sends the completed conversation history to the selected service on the next message. Interrupted turns remain visible but are excluded from later requests; the prompt returns to the text field for retry.

Save your Perch profile to retain connections, conversations, and drafts. These are ordinary local profile JSON files containing chat text. API keys are stored separately in Windows Credential Manager and are tied to the connection, endpoint, and protocol. Leave the key field blank to keep the saved key, or select **Remove saved key**. Changing endpoints requires saving a key for that endpoint. API calls use the provider account's billing and access; browser and Codex chat histories are separate and are not imported. This tile sends text conversations only; it does not run project tools or read your workspace.

Run `WorkspaceHost.exe --chat-self-test` to check provider requests and streaming with local HTTP fixtures, cancellation, failures, Windows credential isolation, profile compatibility, compact rendering, and tile lifecycle. Results are written to `%TEMP%\perch-chat-self-test.txt`. The test makes no external API requests.

### Connect OpenAI

1. Open [OpenAI API keys](https://platform.openai.com/api-keys), create a secret key named `perch`, and copy the full secret when it is displayed. An active key's masked value and Tracking ID cannot be used as the secret; if you did not save the secret, create another key. Paste it directly into Perch's API key field.
2. In the chat tile, select **OpenAI**, then open **⋯ > Chat settings**. Enter:

   | Field | Value |
   | --- | --- |
   | Provider name | `OpenAI` |
   | API protocol | `OpenAI` |
   | Full API endpoint URL | `https://api.openai.com/v1/chat/completions` |
   | Model ID | `gpt-6.1-terra`, or another model your API account can access that supports streaming Chat Completions |
   | API key | Your full secret key |

3. Click **Save**, send a short message such as `Hello`, and save your Perch profile to retain the connection and conversation. The example model's supported endpoints are listed in its [model reference](https://developers.openai.com/api/docs/models/gpt-6.1-terra).

API access and billing are managed separately from a ChatGPT subscription. Eligible subscriptions may provide API credits after activation and linking; check your account before purchasing credits. See [API billing](https://help.openai.com/en/articles/9039756-managing-billing-for-chatgpt-and-the-api-platform) and [subscription API credit eligibility](https://help.openai.com/en/articles/20001626-api-credits-benefit-for-eligible-chatgpt-subscriptions).

### Chat connection troubleshooting

If the tile reports **No connection could be made because the target machine actively refused it (localhost:11434)**, it is trying to reach a local model server, not OpenAI. The custom connection starts with a localhost endpoint; it only works when a compatible local server is running there.

To use OpenAI, select the intended provider and open **⋯ > Chat settings**. Change the endpoint to `https://api.openai.com/v1/chat/completions`, use the **OpenAI** protocol, enter your model ID, and paste the API key again. Keys are tied to the endpoint, so changing the URL does not carry the old endpoint's key across. Click **Save**, resend the message, and save your profile.

An **unfinished** label means the request did not complete. The draft is restored for retry, and the unfinished turn is excluded from later requests. HTTP errors can indicate a key, model-access, quota, or billing problem; check the selected provider's settings and account.

## Built-in web browser

Choose **View > Tools > Web browser** to add a browser to an empty tile (or create a panel when needed). You can also use **tile menu > Add web browser** on any empty tile. Enter an address or search and press Enter. Back, Forward, Reload, and zoom controls stay above the page. The page scrolls inside the tile; zoom out to fit more content without wrapping a full browser window inside Perch.

Use **Expand** from the tile menu, or double-click its title, for a larger browser. Use **Return to grid** or the expanded window's **X** to return it. The native browser host and viewport follow the current window from the first expansion, including after address-bar navigation and resizing. Returning keeps the same page, history, and session. Save the profile to retain the current URL and zoom. Browser cookies and site data use Perch's own local browser folder, separate from Firefox. Links that request a new window open in the same tile.

The browser uses Microsoft WebView2 and requires Windows 10 version 1809 or newer and the Edge WebView2 Runtime. A missing-runtime message appears in the tile; install the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) and retry Reload. Hosted Firefox still supports Expand as before.

## MyMovies

Choose **View > Tools > Entertainment > PIP** for one tile with **PIP**, **MyTunes**, and **MyMovies** tabs, in that order. Each tab retains its view while you switch. Open browser Picture-in-Picture first, then drag that window into the Entertainment tile or use its Assign action. Release returns PIP to the desktop and stops built-in media. Profiles save the selected tab and music/movie settings; Restore assignments can reconnect an available saved PIP window. Existing standalone media tiles remain supported. Use **tile menu > Add Entertainment** to place another shared tile.

Run `WorkspaceHost.exe --entertainment-self-test` to check tab retention, native PIP visibility, Expand/Return, profile settings, restore, and release with an isolated fixture.

Choose **View > Tools > Entertainment > MyMovies**, or use **tile menu > Add Entertainment** on an empty tile and select **MyMovies**. Click **Open…** to choose a local video; an explicitly opened file starts playing. Video stays inside the tile on a black background, with its aspect ratio preserved. There is no external player window to dock.

Use **Play/Pause**, **Stop** (rewind), the seek bar, volume, and **Mute**. Clicking the video also toggles playback. **Expand/Return** keeps the same player and position without restarting playback. **Release** stops playback and removes the tile.

Save your profile to retain the local file path, current position, volume, and mute setting. Opening/restoring the profile loads the movie paused at the saved position; it does not start playback automatically. Moving the file requires selecting it again through **Open…**.

The chooser lists MP4, M4V, MOV, WMV, AVI, MKV, WebM, MPG, and MPEG files. Playback depends on the actual video/audio encoding and codecs available to Windows; a listed extension does not guarantee support. Missing, damaged, audio-only, and unsupported files show an error in the tile. The player uses WPF's [MediaPlayer and VideoDrawing](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/graphics-multimedia/how-to-play-media-using-a-videodrawing). It does not bundle VLC or add subtitle/audio-track selection, disc playback, or streaming-service support. Browser PiP remains a separate option for online video.

Run `WorkspaceHost.exe --movie-self-test` to check actual playback of a generated silent AVI, pause, seek, stop, saved-position restoration, Expand/Return, compact rendering, invalid-file handling, and disposal. Results go to `%TEMP%\perch-movie-self-test.txt`; preview images use synthetic media. The test does not access your movies or live player windows.

## MyTunes

The directory field sits on the left, with the song search field labeled **Seek** alongside it. This field filters song names in the loaded folder and its subfolders, ignoring case. It updates the single-song dropdown without interrupting the current track; clear the field to restore the full list. Press **Enter** in the directory field to load a new folder.

Choose **View > Tools > Entertainment > MyTunes**, or use **tile menu > Add Entertainment** and select **MyTunes**. Paste a local folder path and press **Enter** to scan it and its subfolders. Click the music-note button to open a track dropdown and select a song, or press Play to start the first track. The selector shows one song in the title area, keeping the dial and playback controls visible. The circular controller provides Play/Pause, Previous, Next, and Stop. Use the timeline to seek and the volume slider to adjust volume; the mouse wheel over the controller also changes volume.

The player uses the timer's dark background and cyan ring. The selected song's local album artwork appears as an 18%-opacity watermark below the folder controls, behind the song selector, dial, and playback controls. It fills and crops to the playback area as the panel resizes, without changing control sizes. Artwork comes from Windows' music thumbnail, with `cover.jpg`, `folder.jpg`, `front.jpg`, `cover.png`, and `folder.png` beside the song as fallbacks. No online artwork lookup is performed; missing artwork leaves the dark background. Run `WorkspaceHost.exe --music-layout-test` for compact, wide, and expanded artwork-boundary checks and synthetic previews.

Expand/Return keeps playback in the same tile. Save the profile to retain the folder and volume; reopening scans the folder without starting playback. Release stops playback and removes the player. MP3, WAV, WMA, M4A, AAC, and FLAC files are listed; playback support depends on installed Windows codecs. Files are ordered by path, and playback stops after the last track.

## Calculator

Choose **View > Tools > Calculator**, or **tile menu > Add calculator** on an empty tile. Type an expression or use the keypad, then press **Enter** or **=** to calculate. Supports `+`, `-`, `*`, `/`, parentheses, negative numbers, and decimal numbers using a dot. Normal arithmetic precedence applies: `2+3*4` gives `14`; `(2+3)*4` gives `20`. **C** or **Escape** clears the input; Backspace edits it. Invalid expressions, division by zero, and numbers outside decimal range show an error without closing the tool.

**Expand/Return** retains the calculator and its expression. Save a profile to retain the expression; **Release** removes the calculator from the tile. The host's `--self-test` checks arithmetic, errors, keypad entry, Expand/Return, profile restoration, overlap validation, and release using isolated fixtures.

## Timers

Use **⋯ → Add timer...** on an empty tile in any panel to create a visual countdown. Give it any name and duration, then use **Start/Pause**, **Reset**, or **Edit** directly in the tile. Add timers as needed; they are independent of hosted apps and can be used for any task. The ring turns amber and displays **Time's up** when finished. **Layout → Panels → Configure panels...** controls how many timer tiles fit in your panel.

Save the profile to retain timer names, durations, and countdown state. Saved running timers use an absolute deadline, so elapsed time is included when the profile is reopened. Alerts are visual while Perch is open. **⋯ → Release** removes a timer from its tile.

## Gaming layouts and launch screenshots

**Your game. Your tools. Your layout.**

Use a game as the main panel, with supporting tools arranged around it. These are layout ideas to assemble, rather than built-in presets:

| Setup | What to show alongside the game |
| --- | --- |
| Raid night | Voice chat, a strategy guide in the browser, and a countdown timer |
| Achievement hunt | A walkthrough and an achievement checklist |
| Chill session | The local music player and a video in Picture-in-Picture |
| Build lab | A browser-based build calculator, map, or crafting reference |
| Performance tuning | Roost process and network diagnostics |

The application itself is the demo: arrange your own running apps, try the built-in tools, and save a layout. Screenshots illustrate possible workspaces; a recorded walkthrough is not required. Older screenshots above retain their original version labels.

## Near-term development

- **Desktop test support job:** add a downstream job after successful `perch-pipeline` builds. It should consume artifacts from the exact upstream build, run UI checks in a signed-in Windows desktop session, archive their logs, and report skipped checks. This job is planned; desktop UI checks are currently run manually. Chat tests should continue to use local fixtures without provider keys or paid API calls.
- Refine compact tab menus, hover tooltips, panel labels, and layout details based on demo feedback.
- Continue testing panel overlap, native hosting, resize/Expand/Return, and profile restoration before considering beta status.

### Future panel ideas

These ideas are planned concepts, not available features:

- **Game panel:** optional FPS, frame-time, and other diagnostics. Actual game FPS needs a frame-monitoring source; the panel's refresh rate is not a game FPS measurement.
- **Session panel:** play time, a current objective, and an optional break timer.

## Project layout

- `WorkspaceHost/`: Perch's C# / WPF desktop app. The existing project, executable, and namespace names are retained for compatibility.
- `Roost/`: native Windows monitoring backend, CLI, managed adapter, Authenticator, assets, and tests.
- `Roost/Authenticator/`: managed TOTP generator and encrypted vault owned by Roost.
- `Roost/Authenticator.Tests/`: isolated Windows tests using published RFC test secrets and temporary vaults.
- `WORKSPACE-HOST.md`: detailed desktop app usage and implementation notes.

Perch organizes running Windows applications. Launch an application normally, assign its window from **Available Applications**, and save the workspace as a JSON profile. Profiles are stored by default in `%LOCALAPPDATA%\Stallworth\WorkspaceHost\Profiles`.

## Build and validate

### Jenkins

The `perch-pipeline` Windows job defaults to `main`; the updated job template also accepts `PROJECT_TAG` and `PROJECT_REVISION` to build a tag and verify its exact commit. It records the selected revision in the build description, builds and tests the native Roost backend, compiles WorkspaceHost in Release configuration, and runs the Authenticator library tests. It archives the desktop build output and native test logs. The job uses an inline Pipeline script maintained in the separate Pipelines repository; it does not use that repository's shared Python project workflow.

Desktop UI fixtures are explicitly skipped by the project job because they require an interactive Windows session. Local builds and downloaded Jenkins artifacts have been manually verified with the main UI self-test and Authenticator UI checks. The updated template can build the demo website with `BUILD_SITE` and publish it to `gh-pages` with `PUBLISH_SITE`; the live Jenkins job and GitHub Pages source must first be configured. See [site publication](docs/site/README.md). GitHub release uploads and the downstream desktop test job remain separate.

### Local checks

Run from the source directory:

```powershell
.\Roost\build.cmd
dotnet build .\WorkspaceHost\WorkspaceHost.csproj --configuration Release
dotnet run --project .\Roost\Authenticator.Tests\Roost.Authenticator.Tests.csproj --configuration Release
$test = Start-Process .\WorkspaceHost\bin\Release\net8.0-windows\WorkspaceHost.exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
$test.ExitCode
Get-Content "$env:TEMP\stallworth-workspace-self-test.txt"
$authTest = Start-Process .\WorkspaceHost\bin\Release\net8.0-windows\WorkspaceHost.exe -ArgumentList '--native-auth-self-test' -WindowStyle Hidden -Wait -PassThru
$authTest.ExitCode
Get-Content "$env:TEMP\perch-native-auth-self-test.txt"
```

For Jenkins artifacts, run `WorkspaceHost.exe --self-test` and `WorkspaceHost.exe --native-auth-self-test` from the extracted application folder in a signed-in Windows desktop session. Inspect both exit codes and the logs above; foreground-focus assertions may be skipped when Windows denies activation.

The native and desktop fixture tests do not control your live apps or games. Additional read-only checks are available with `--network-self-test`, `--health-self-test`, and `--dashboard-layout-test`; see [Roost documentation](Roost/README.md).

Use `--browser-self-test` for local browser navigation, scrolling, zoom, history, session preservation on Expand/Return, profile persistence, and compact-viewport checks. It writes its result and preview images under `%TEMP%`; it does not use live Firefox windows.
