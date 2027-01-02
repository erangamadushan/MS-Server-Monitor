@echo off
setlocal
set "ROOT=%~dp0"
set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if not exist "%CSC%" (
    echo [ERROR] .NET Framework 4.x csc.exe not found at %CSC%
    exit /b 1
)

if not exist "%ROOT%build" mkdir "%ROOT%build"
if not exist "%ROOT%dist" mkdir "%ROOT%dist"
if not exist "%ROOT%assets" mkdir "%ROOT%assets"

echo [1/4] Building icon generator...
"%CSC%" /nologo /optimize+ /out:"%ROOT%build\MakeIcon.exe" ^
    /r:System.Drawing.dll ^
    "%ROOT%src\Models.cs" "%ROOT%src\IconHelper.cs" "%ROOT%tools\MakeIcon.cs"
if errorlevel 1 exit /b 1

"%ROOT%build\MakeIcon.exe" "%ROOT%assets\MSServerMonitor.ico" "%ROOT%assets\ms-logo.png"
if errorlevel 1 exit /b 1

echo [2/4] Compiling MSServerMonitor.exe...
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:"%ROOT%assets\MSServerMonitor.ico" /win32manifest:"%ROOT%assets\app.manifest" ^
    /out:"%ROOT%dist\MSServerMonitor.exe" ^
    /resource:"%ROOT%assets\ms-logo.png",ms-logo.png ^
    /r:System.dll ^
    /r:System.Core.dll ^
    /r:System.Drawing.dll ^
    /r:System.Windows.Forms.dll ^
    /r:System.ServiceProcess.dll ^
    /r:System.Management.dll ^
    /r:System.Security.dll ^
    /r:System.Web.Extensions.dll ^
    "%ROOT%src\MonitorSupport.cs" ^
    "%ROOT%src\Models.cs" ^
    "%ROOT%src\IconHelper.cs" ^
    "%ROOT%src\ConfigManager.cs" ^
    "%ROOT%src\Probes.cs" ^
    "%ROOT%src\AutoDiscovery.cs" ^
    "%ROOT%src\DataUsageTracker.cs" ^
    "%ROOT%src\RouterManager.cs" ^
    "%ROOT%src\ModernControls.cs" ^
    "%ROOT%src\Updater.cs" ^
    "%ROOT%src\Dialogs.cs" ^
    "%ROOT%src\DashboardForm.cs" ^
    "%ROOT%src\Program.cs"
if errorlevel 1 exit /b 1

echo [3/4] Compiling MSServerMonitor-Setup.exe (embedded installer)...
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:"%ROOT%assets\MSServerMonitor.ico" /win32manifest:"%ROOT%assets\setup.manifest" ^
    /out:"%ROOT%dist\MSServerMonitor-Setup.exe" ^
    /r:System.dll ^
    /r:System.Drawing.dll ^
    /r:System.Windows.Forms.dll ^
    /resource:"%ROOT%dist\MSServerMonitor.exe",MSServerMonitor.exe ^
    /resource:"%ROOT%assets\MSServerMonitor.ico",MSServerMonitor.ico ^
    /resource:"%ROOT%assets\ms-logo.png",ms-logo.png ^
    "%ROOT%installer\SetupForm.cs"
if errorlevel 1 exit /b 1

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%tools\Write-Checksums.ps1" -Directory "%ROOT%dist"
if errorlevel 1 exit /b 1

echo [4/4] Done! Output in %ROOT%dist\:
dir /b "%ROOT%dist\"
endlocal
