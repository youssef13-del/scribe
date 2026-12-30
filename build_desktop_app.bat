@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0Release.ps1" %*
if errorlevel 1 (
    echo Build failed. Check the message above.
    if not defined CI pause
    exit /b 1
)
exit /b 0
