@echo off
cd /d "%~dp0..\.."
dotnet run --project tests\VeyraUI.Tests -c Release -- %*
