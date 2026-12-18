# Roost

Roost combines process and network diagnostics, a terminal, and Authenticator. The native Windows C backend is version 0.1.0.

The authenticator generator and encrypted vault are in `Authenticator/`, with isolated tests in `Authenticator.Tests/`. Perch hosts the four-tab Roost dashboard. Existing vault paths and encrypted backup formats remain compatible.

Roost observes and coordinates emulator processes through Windows APIs. BlueStacks is the first target (`HD-Player.exe` by default). It does not implement Android virtualization, replace BlueStacks, or alter its internal allocator.

## What is implemented

- A Windows x64 C11 DLL with a versioned, UTF-16 C ABI.
- Process discovery, creation timestamps, image paths, window titles, and bounded window-responsiveness checks. Processes that deny inspection remain in the snapshot with error/availability flags.
- Full working set, private working set, shared working set, private commit, CPU deltas, and system physical/commit pressure.
- Events for process discovery/start/exit, unavailable/recovered measurements, private-commit thresholds and growth, resident drops with stable commit, pressure entry/recovery, and unresponsive/recovered windows.
- An explicit launch handler with maximum instance count, minimum launch interval, fresh-snapshot requirement, fresh system-pressure check, and reservations for launches not yet observed by polling.
- An explicit graceful-close handler guarded by PID **and process creation time**, plus the configured executable name. It posts WM_CLOSE and never force-kills an instance.
- A read-only console monitor with UTF-8 CSV export and a C# SafeHandle adapter with a runnable JSON probe.

No operation automatically restarts instances, trims working sets, terminates processes, changes guest RAM settings, or changes game state. Polling never calls the control APIs. Window responsiveness means the Windows UI responds, not that Android or a game is ready.

## Build

Prerequisites: Windows x64, Visual Studio 2022 Build Tools with **Desktop development with C++**, a Windows SDK, and **C++ CMake tools for Windows**. These are installed on the development machine. No third-party C libraries or NuGet packages are required. Distributing the MSVC-built binaries to another computer also requires the matching Microsoft Visual C++ runtime. The managed probe requires a .NET 8 Windows-compatible runtime; building it requires a .NET 8 or newer SDK.

From the Perch project folder:

```powershell
.\Roost\build.cmd
```

This discovers the native toolchain with vswhere, configures CMake, compiles the DLL/monitor/tests, and runs CTest. Native library and test compilation use MSVC `/W4 /WX`.

Outputs:

- `Roost/build/roost.dll` — backend.
- `Roost/build/roost.lib` — C import library.
- `Roost/build/roost-monitor.exe` — read-only console monitor.
- `Roost/build/roost-tests.exe` — isolated native regression tests.

## Monitor existing instances

```powershell
# One snapshot; does not launch or stop anything.
.\Roost\build\roost-monitor.exe

# Continuous observation; Ctrl+C stops the monitor, not the emulators.
.\Roost\build\roost-monitor.exe --watch --interval-ms 1000

# Record two minutes for a manually controlled launch-order experiment.
.\Roost\build\roost-monitor.exe --samples 120 --interval-ms 1000 --csv --output memory.csv
```

CSV stdout contains samples; stderr contains events. `--output` writes UTF-8 directly to a file (replacing it if it exists), avoiding older PowerShell's redirection encoding conversion. Missing measurements are blank, not zero. Timestamps use UTC Windows FILETIME units (100 ns since 1601). Console RAM values use MiB; CSV/API values use bytes. CPU is per logical core: 100% means one fully occupied core and values may exceed 100%. The first sample has no CPU baseline.

`--image another-engine.exe` selects a different executable basename. Executable-name matching discovers processes; it does not authenticate a vendor binary. Configure a trusted absolute executable path for explicit launches. Image paths/titles may be unavailable, or a path too long for the ABI buffer may be omitted; flags indicate availability. BlueStacks instance IDs are not inferred from a display title. Use the PID, creation time, and title to correlate a player; supply its actual instance ID when launching.

CSV repeats system measurements on process rows. If there are no matching processes, the CSV has no process rows; the console view still reports system measurements. Poll intervals are delays between completed polls, not fixed-rate scheduling deadlines.

## Interpreting memory

| Field | Meaning |
|---|---|
| Working set | All currently resident pages mapped into this process |
| Private working set | Resident pages private to this process |
| Shared working set | Full working set minus private working set |
| Private commit | Private committed memory, including memory that is not currently resident |
| Physical available | RAM the OS can make available without first writing its contents to disk |
| System commit total/limit | Current committed memory and its system limit |

Private working set uses [PROCESS_MEMORY_COUNTERS_EX2](https://learn.microsoft.com/en-us/windows/win32/api/psapi/ns-psapi-process_memory_counters_ex2), available on supported updated Windows 10/11 versions. Older systems fall back to EX and mark private/shared working set unavailable (`UINT64_MAX` plus a cleared validity flag). The managed adapter exposes unavailable values as null. System pressure comes from [GlobalMemoryStatusEx and GetPerformanceInfo](https://learn.microsoft.com/en-us/windows/win32/memory/memory-performance-information).

Shared-working-set values are **not unique physical savings**: the same physical pages can be counted in several processes. Do not sum them to estimate total RAM saved. A resident drop with stable commit is consistent with a residency change; it does not establish trimming, paging, sharing, or a leak as the cause. A private-commit-growth event describes a sampled delta, not a diagnosis of leakage.

On the development machine, read-only native and managed probes both detected the six running players. Their private working sets and private commit were substantially different. The BlueStacks guest RAM setting is therefore not used as a host private-commit warning threshold. This backend is intended to measure the launch-order question before a frontend chooses a corrective policy.

## Defaults and handlers

Defaults are created by `roost_default_config`, then may be changed before `roost_create`:

| Setting | Default |
|---|---|
| Process image | HD-Player.exe |
| Maximum instances for new launches | 6 |
| Minimum interval between successful launches | 3 seconds |
| Maximum snapshot age for launch | 5 seconds |
| Physical-pressure entry / recovery | 85% / 75% |
| Commit-pressure entry / recovery | 90% / 80% |
| Window response timeout | 100 ms per matching player window |
| Private commit warning | Disabled until explicitly configured |
| Private commit growth event | At least 64 MiB between samples |
| Private resident drop event | At least 64 MiB, with commit changing by no more than 8 MiB |

Pressure remains high until **both** physical and commit use have recovered. Growth/drop thresholds are per sample and depend on the caller's sampling interval. Existing instances are never stopped when counts or thresholds are exceeded. Reservations and pacing apply to launches through this context, not to other programs concurrently launching emulators. OS inspection and process creation are not an atomic system-wide admission lock.

`roost_launch_instance` requires a fresh successful poll. It validates the executable basename against the context, requires an absolute executable path, and accepts an instance identifier containing ASCII letters, numbers, underscores, hyphens, and periods (maximum 128 characters). It calls CreateProcess with an explicit executable and quoted `--instance` argument; no shell or arbitrary command line is accepted. The returned identity refers to the process actually created; BlueStacks may redirect to an existing instance, spawn other processes, or exit. That result is not an Android-readiness guarantee.

`roost_request_close` checks the process creation timestamp and executable name before posting WM_CLOSE to its primary visible windows. Windows with a foreign owner, such as a player docked by the workspace, are supported. Success means a close message was posted, not that the application has exited. It can prompt, ignore the request, or deny cross-integrity access. No privilege escalation is attempted.

## C integration

```c
roost_config config;
roost_context *backend = NULL;
roost_default_config(&config, sizeof(config));
if (roost_create(&config, &backend) == ROOST_OK) {
    if (roost_poll(backend) == ROOST_OK) {
        uint32_t count = 0;
        roost_copy_processes(backend, NULL, 0, &count);
        /* Allocate count entries, then copy the stable snapshot. */
    }
    roost_destroy(backend);
}
```

The public contract is [include/roost.h](include/roost.h). Structs use pack 8, fixed-width integers, UTF-16 arrays, and size/version checks. Check `roost_get_abi` before using a different-language adapter. Context memory remains owned by the DLL. Callers own output buffers. A successful poll publishes a complete new snapshot; failed polls retain the previous one. Count/copy operations are stable until the next successful poll. Buffer-too-small calls report the required count without partial writes.

Serialize calls on a context, including polling, launch/close, copying, and destruction. There are no internal worker threads or callbacks. Different contexts are independent. Polling can wait for each selected window's response timeout; keep it off a UI thread.

## C# integration

```powershell
dotnet build .\Roost\managed\Roost.Probe.csproj --configuration Release
dotnet run --project .\Roost\managed\Roost.Probe.csproj --configuration Release
dotnet run --project .\Roost\managed\Roost.Probe.csproj --configuration Release -- --self-test
```

The project copies the already-built DLL next to the managed executable. [managed/RoostBackend.cs](managed/RoostBackend.cs) supplies validated ABI marshalling, nullable unavailable metrics, serialized access, SafeHandle ownership, launch planning, and explicit launch/close methods. The JSON probe is read-only except its own managed self-test, which also performs no instance control operations.

```csharp
using var backend = new Roost.Interop.RoostBackend();
var snapshot = await Task.Run(() => backend.Poll());
// Dispatch snapshot.Processes / snapshot.Events to WPF controls on the UI thread.
```

WorkspaceHost links the adapter into its read-only instance-health window. Select **Diagnostics → Instance health → View**, then all instances or one specific player. From 0.10, Roost is the optional default in Tools 02, with Git Bash in Tools 03. The host runs the actual native watch executable with redirected UTF-8 stdout/stderr and presents bounded output in a dockable WPF view. **Start/Stop Roost watch** controls that same process. It creates a private named event and passes `--stop-event <name>` so the CLI can exit gracefully; this internal option only stops the observer. Expand/Return preserves its PID. Existing independently started monitors are not adopted or terminated. The existing window/focus code has not been migrated to this DLL.

The desktop launcher uses `build.cmd --build-only` for incremental native builds without running fixtures during normal startup; `build.cmd` without that argument still builds and runs CTest.

## Validation

Native tests use synthetic snapshots, their own process, and an isolated fixture process that exits on WM_CLOSE or its timeout. They cover threshold events, PID reuse, unavailable metrics, pressure hysteresis, ABI sizes, no-partial-write buffers, an actual committed/touched allocation, launch reservations/pacing, stale snapshots, argument validation, start/exit events, hung/recovered windows, and graceful close. They do not restart or stop the user's BlueStacks players. The managed self-test checks ABI/struct/string marshalling, self-process metrics, CPU deltas, launch counts, and disposed-handle behavior.

Live verification additionally compared the native CSV and managed JSON for the same six player PIDs and checked that private plus shared working set equals full working set wherever private WS is available. Guest-level memory allocation, GPU memory, actual shared-page deduplication, leak diagnosis, and Android/game readiness remain outside these measurements.


### All-process dashboard (Workspace Host 0.12)

`roost_poll_all(context)` collects all processes for a read-only Task Manager style view, regardless of `image_name`. Use a dedicated context for this scope. Existing `roost_poll` remains image-scoped, and launch/close executable validation is unchanged. No ABI structs changed. When full image paths are unavailable, samples retain the executable name from process enumeration; `ROOST_IMAGE_PATH_VALID` remains unset. The dashboard supports assigned-application, selected-process, and text filters. Metrics describe each process, without aggregating browser/emulator child processes.

### Network / ad diagnostics

The Roost dashboard now includes a **Network / ad diagnostics** tab. Select a player in **Processes**, or use the network tab's process selector (the current process filter applies). While Roost is running, the view samples Windows IPv4/IPv6 owner-PID TCP tables once per refresh, alongside the existing health poll. It displays local/remote IP addresses, ports, and TCP states for that process. Baseline connections, newly observed connections/states, and connections/states no longer observed are timestamped. Pausing Roost pauses network sampling too.

Click **Mark ad click** for each manual ad-button attempt, then **Ad started** or **Ad failed** after observing its outcome. These controls record observations; they do not click the game or infer ad success. **Export network CSV** saves the last 5,000 session events across selected processes, including offset timestamps, PID, process creation time, application, attempt number, and endpoints. The on-screen history shows the latest 100 events. History is in memory until exported and closes with the dashboard.

This is connection-level observation, not packet capture or a bandwidth meter. Polling can miss short-lived connections. UDP/QUIC, DNS names, HTTP status codes, encrypted request contents, and byte counts are not captured. Existing persistent connections can carry ad traffic without a connection change; a missing event does not prove no traffic occurred. BlueStacks may route traffic through another host process, and host connections cannot identify individual guest apps or prove why an ad failed. Process exit is reported; PID reuse does not silently select a replacement. No proxy, certificate, guest setting, or network configuration changes are made.

Validation: build WorkspaceHost, then run `WorkspaceHost.exe --network-self-test` for real IPv4/IPv6 loopback endpoint, port, state, and PID checks plus UI timeline/retry-marker checks. The test writes a rendered preview to the temporary directory as `roost-network-preview.png`.

### Compact dashboard layout

Processes and Network / ads share a dark dashboard theme, including selectors, data tables, tabs, buttons, and scrollbars. Process filters and memory details live inside Processes so they do not consume network space. Network / ads has separate Connections and History tabs using the full remaining height, replacing the fixed history strip. Status text is one line; hover for the full status and collection details. Endpoint columns fit the current width; hovering a trimmed value reveals its full text, and history rows expose the complete event. CSV retains full values and the latest 5,000 events.

`WorkspaceHost.exe --dashboard-layout-test` verifies compact 520 x 260 and expanded 1380 x 840 layouts for all three data views, including minimum table height and column fit. Rendered previews are saved in the temporary directory as `roost-connections-520.png`, `roost-history-520.png`, and corresponding process/expanded files.
