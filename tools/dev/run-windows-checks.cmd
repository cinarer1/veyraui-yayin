@echo off
cd /d "%~dp0..\.."
powershell -NoProfile -ExecutionPolicy Bypass -File tools\dev\Verify-Windows.ps1 %*
exit /b %errorlevel%
