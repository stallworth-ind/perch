@echo off
setlocal
set "ROOST_VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%ROOST_VSWHERE%" (
    echo Install Visual Studio Build Tools with Desktop development with C++.
    exit /b 1
)
for /f "usebackq tokens=*" %%I in (`"%ROOST_VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "ROOST_VSROOT=%%I"
if not defined ROOST_VSROOT exit /b 1
call "%ROOST_VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
set "ROOST_CMAKE=%ROOST_VSROOT%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
set "ROOST_CTEST=%ROOST_VSROOT%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\ctest.exe"
if not exist "%ROOST_CMAKE%" (
    echo Install the C++ CMake tools component in Visual Studio Build Tools.
    exit /b 1
)
"%ROOST_CMAKE%" -S "%~dp0." -B "%~dp0build" -G "NMake Makefiles" -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=ON
if errorlevel 1 exit /b 1
"%ROOST_CMAKE%" --build "%~dp0build"
if errorlevel 1 exit /b 1
if /I "%~1"=="--build-only" exit /b 0
"%ROOST_CTEST%" --test-dir "%~dp0build" --output-on-failure
exit /b %errorlevel%
