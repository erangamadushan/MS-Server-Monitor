@echo off
setlocal
set "ROOT=%~dp0..\"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%ROOT%build" mkdir "%ROOT%build"
"%CSC%" /nologo /target:exe /main:MonitorTests /out:"%ROOT%build\MonitorTests.exe" ^
 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
 /r:System.ServiceProcess.dll /r:System.Management.dll /r:System.Security.dll /r:System.Web.Extensions.dll ^
 "%ROOT%src\*.cs" "%ROOT%tests\MonitorTests.cs"
if errorlevel 1 exit /b 1
"%ROOT%build\MonitorTests.exe"
exit /b %errorlevel%
