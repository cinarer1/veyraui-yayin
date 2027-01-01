@echo off
setlocal
cd /d "%~dp0..\.."
set "WORK=%CD%\update-test"
set "INST=%LocalAppData%\VeyraUIUpdateTest"
set "REPORT=%WORK%\update-report.txt"
set "CHECK=tools\OfflineChecks\UpdateCheck\ShortcutCheck.ps1"
set "RESULT=1"
rem Never uninstall an existing installation or overwrite an earlier test.
if exist "%WORK%" (echo HATA: update-test dizini mevcut. Once sonuclari koruyup dizini tasiyin. & exit /b 1)
call :shortcut Preflight || exit /b 1
if not exist tools\.vpk\vpk.exe dotnet tool install vpk --version 1.2.161 --tool-path tools\.vpk || exit /b 1
mkdir "%WORK%\feed" || exit /b 1
call :pack 0.0.1 || goto fail
start "" /wait "%WORK%\feed\VeyraUIUpdateTest-win-Setup.exe" --silent
if not exist "%INST%\current\VeyraUI.exe" (echo FAIL install >> "%REPORT%" & goto cleanup)
call :shortcut Installed >> "%REPORT%" || goto cleanup
call :shortcut RemoveDesktop >> "%REPORT%" || goto cleanup
call :pack 0.0.2 || goto cleanup
start "" /wait "%INST%\current\VeyraUI.exe" --update-selftest "%WORK%\feed" "%REPORT%"
for /l %%I in (1,1,90) do (
  findstr /c:"UPDATED 0.0.2" "%REPORT%" >nul 2>&1 && goto updated
  ping -n 2 127.0.0.1 >nul
)
echo FAIL update did not finish >> "%REPORT%"
goto cleanup

:updated
call :shortcut Updated >> "%REPORT%" || goto cleanup
pushd "%WORK%"
start "" /wait "%INST%\current\VeyraUI.exe" --tray-selftest
set "TRAY_RESULT=%errorlevel%"
popd
if not "%TRAY_RESULT%"=="0" (echo FAIL tray >> "%REPORT%" & goto cleanup)
if exist "%WORK%\tray-report.txt" type "%WORK%\tray-report.txt" >> "%REPORT%"
set "RESULT=0"

:cleanup
if exist "%INST%\Update.exe" (
  start "" /wait "%INST%\Update.exe" uninstall --silent
  if errorlevel 1 set "RESULT=1"
)
rem Velopack can finish removing files after Update.exe exits.
for /l %%I in (1,1,30) do (
  if not exist "%INST%" goto removed
  ping -n 2 127.0.0.1 >nul
)
:removed
call :shortcut Uninstalled >> "%REPORT%" || set "RESULT=1"
if exist "%INST%" (echo FAIL installation remains >> "%REPORT%" & set "RESULT=1")
if exist "%REPORT%" type "%REPORT%"
exit /b %RESULT%

:fail
echo FAIL build or packaging
exit /b 1

:shortcut
powershell -NoProfile -ExecutionPolicy Bypass -File "%CHECK%" -Step %1
exit /b %errorlevel%

:pack
if exist "%WORK%\publish" rmdir /s /q "%WORK%\publish"
dotnet publish src\VeyraUI.App -c Release -r win-x64 --self-contained -o "%WORK%\publish" -p:Version=%1 || exit /b 1
tools\.vpk\vpk.exe pack --packId VeyraUIUpdateTest --packTitle VeyraUIUpdateTest --packVersion %1 --packDir "%WORK%\publish" --icon src\VeyraUI.App\veyraui.ico --mainExe VeyraUI.exe --runtime win-x64 --shortcuts Desktop,StartMenuRoot --outputDir "%WORK%\feed" || exit /b 1
exit /b 0
