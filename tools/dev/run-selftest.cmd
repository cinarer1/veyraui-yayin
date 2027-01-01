@echo off
cd /d "%~dp0..\.."
dotnet run --project src\VeyraUI.Cli -c Release -- selftest %*
