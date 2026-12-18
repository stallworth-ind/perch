@echo off
setlocal
cd /d "%~dp0"
call Roost\build.cmd --build-only
if errorlevel 1 (
  echo Roost build failed. See the errors above.
  pause
  exit /b 1
)
dotnet build WorkspaceHost\WorkspaceHost.csproj --configuration Release --nologo
if errorlevel 1 (
  echo Build failed. See the errors above.
  pause
  exit /b 1
)
start "" "%~dp0WorkspaceHost\bin\Release\net8.0-windows\WorkspaceHost.exe"
