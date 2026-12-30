@echo off
setlocal
cd /d "%~dp0"
if not exist "dist\Scribe\engine\cohere-transcribe-2-nano.int8.onnx" (
    call build_desktop_app.bat
    if errorlevel 1 exit /b 1
)
start "" "%~dp0dist\Scribe\Scribe.exe"
