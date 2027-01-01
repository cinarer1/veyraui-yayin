@echo off
setlocal
set "SETUP=%~dp0releases\Windows\output\VeyraUIApp-win-Setup.exe"
if not exist "%SETUP%" (
  echo Kurulum dosyasi bulunamadi.
  echo Kaynak koddan once tools\dev\Build-Windows.ps1 ile Windows paketi olusturun.
  pause
  exit /b 1
)
start "" /wait "%SETUP%"
exit /b %errorlevel%
