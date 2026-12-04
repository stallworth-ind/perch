@echo off
setlocal
set "OMNI_VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%OMNI_VSWHERE%" (
    echo Install Visual Studio Build Tools with Desktop development with C++.
    exit /b 1
)
for /f "usebackq tokens=*" %%I in (`"%OMNI_VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "OMNI_VSROOT=%%I"
if not defined OMNI_VSROOT exit /b 1
call "%OMNI_VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
set "OMNI_CMAKE=%OMNI_VSROOT%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
set "OMNI_CTEST=%OMNI_VSROOT%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\ctest.exe"
if not exist "%OMNI_CMAKE%" (
    echo Install the C++ CMake tools component in Visual Studio Build Tools.
    exit /b 1
)
"%OMNI_CMAKE%" -S "%~dp0." -B "%~dp0build" -G "NMake Makefiles" -DCMAKE_BUILD_TYPE=Release -DBUILD_TESTING=ON
if errorlevel 1 exit /b 1
"%OMNI_CMAKE%" --build "%~dp0build"
if errorlevel 1 exit /b 1
if /I "%~1"=="--build-only" exit /b 0
"%OMNI_CTEST%" --test-dir "%~dp0build" --output-on-failure
exit /b %errorlevel%
