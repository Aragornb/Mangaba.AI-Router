@echo off
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-mangaba-router.ps1"
echo.
pause
