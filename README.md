# Perch

Perch is a Windows desktop workspace that organizes running apps into a customizable grid, with expandable panels, saved layouts, and built-in process and network diagnostics.

## Run

On Windows x64, install Visual Studio 2022 Build Tools with **Desktop development with C++**, a Windows SDK, and **C++ CMake tools for Windows**, plus the .NET 8 or newer SDK.

**Perch must be run as administrator.** Open PowerShell or Windows Terminal using **Run as administrator**, navigate to this directory, then run:

```powershell
.\launch-perch.cmd
```

The launcher builds Omni and the WPF app before opening Perch. Release docked apps and close any running Perch/WorkspaceHost before rebuilding its executable. `launch-workspace.cmd` remains available as a compatibility launcher.

Omni's **Terminal** tab hosts Git Bash alongside **Processes** and **Network / ads**. With both optional tools enabled, Git Bash docks inside Omni instead of using its own Tools tile. Switching tabs preserves the shell session. **Release** returns the shell to the desktop without closing it; **Open Git Bash** docks it again. Manual tile assignments are preserved.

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
