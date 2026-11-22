@echo off
rem EOSAT-1 VR demo PC pre-flight check. Double-click this file in the build folder (next to EOSAT1.exe).
rem No administrator rights needed; nothing is installed or changed.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0check_demo_pc.ps1"
echo.
pause
