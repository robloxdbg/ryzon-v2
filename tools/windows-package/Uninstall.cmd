@echo off
if not exist "%LOCALAPPDATA%\Ryzon\Player\uninstall.ps1" (echo Ryzon Player is not installed.& pause& exit /b 0)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%LOCALAPPDATA%\Ryzon\Player\uninstall.ps1"
