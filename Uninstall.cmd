@echo off
if exist "%~dp0Campus.Settings.exe" (
    start "" "%~dp0Campus.Settings.exe" --uninstall
    exit /b
)
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File "%~dp0Setup.ps1" -Uninstall
