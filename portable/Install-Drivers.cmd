@echo off
rem Installs the bundled factory SteelSeries drivers. Requires administrator rights.
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-Drivers.ps1"
exit /b %errorlevel%
