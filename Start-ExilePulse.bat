@echo off
chcp 65001 >nul
cd /d "%~dp0"

if not exist "companion\bin\ExilePulse.exe" (
    echo [ExilePulse] Building lightweight overlay app...
    powershell -ExecutionPolicy Bypass -File "companion\build.ps1"
    if errorlevel 1 (
        echo Build failed!
        pause
        exit /b 1
    )
)

echo [ExilePulse] Starting PoE2 Lightweight Overlay + Local Web Server...
start "" "companion\bin\ExilePulse.exe" --open-web --demo-overlay
