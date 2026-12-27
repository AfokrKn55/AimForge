@echo off
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Could not find the C# compiler. .NET Framework 4 is required.
    pause
    exit /b 1
)
"%CSC%" /nologo /target:winexe /optimize /out:AimForge.exe /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /resource:ui.html,ui.html /resource:bg-classic.png,bg-classic.png /resource:bg-hard.png,bg-hard.png /resource:bg-chill.png,bg-chill.png /resource:bg-perf.png,bg-perf.png AimForge.cs
if errorlevel 1 (
    echo.
    echo Build failed. Copy the messages above and send them to me.
    pause
    exit /b 1
)
echo Done! Starting AimForge...
start "" AimForge.exe
