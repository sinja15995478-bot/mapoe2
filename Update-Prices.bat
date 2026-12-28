@echo off
setlocal
cd /d "%~dp0"
set "RUNTIME=%USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe"
if exist "%RUNTIME%" (
  "%RUNTIME%" -B scripts\update_prices.py
) else (
  where py >nul 2>nul
  if errorlevel 1 (python -B scripts\update_prices.py) else (py -3 -B scripts\update_prices.py)
)
if errorlevel 1 (
  echo Update failed. Check the message above.
) else (
  echo Restart ExilePulse to reload the market data.
)
pause
