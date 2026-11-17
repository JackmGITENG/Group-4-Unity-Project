@echo off
rem Starts the client test server (all three ICD channels: 8100/8101 state, 8102/8103 power, 8104/8105 requests).
rem Leave this window open while Unity plays. Ctrl+C stops it.
cd /d "%~dp0"
where py >nul 2>nul
if %errorlevel%==0 (py -3 vr_stub.py %*) else (python vr_stub.py %*)
pause
