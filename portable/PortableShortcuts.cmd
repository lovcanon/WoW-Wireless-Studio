@echo off
rem Double-click helper for the portable build. Nothing is copied or installed.
setlocal
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0PortableShortcuts.ps1"
exit /b %errorlevel%
