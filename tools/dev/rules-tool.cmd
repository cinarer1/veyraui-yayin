@echo off
rem Developer tool for the signed rule pack. Run without arguments to see the commands.
cd /d "%~dp0..\.."
dotnet run --project tools\RulePackTool -c Release -- %*
