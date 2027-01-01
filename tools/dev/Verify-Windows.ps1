param([switch]$IncludeUpdateTest, [switch]$Interactive)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
Set-Location $root
function Invoke-Check([string]$exe, [string[]]$arguments) {
    & $exe @arguments
    if ($LASTEXITCODE) { throw "Denetim başarısız: $exe" }
}
Invoke-Check 'dotnet' @('build','VeyraUI.slnx','-c','Release')
Invoke-Check 'cmd' @('/c','tools\dev\run-tests.cmd')
Invoke-Check 'cmd' @('/c','tools\dev\run-selftest.cmd')
Invoke-Check 'node' @('tools/report-backend/test.js')
Invoke-Check 'dotnet' @('build','tools/OfflineChecks/UpdateCheck','-c','Release')
Invoke-Check 'dotnet' @('build','tools/OfflineChecks/CliCheck','-c','Release')
Invoke-Check 'dotnet' @('build','tools/OfflineChecks/WinCheck','-c','Release')
Invoke-Check 'dotnet' @('run','--project','tools/OfflineChecks/SelfSim/Sim.csproj','-c','Release')
if ($IncludeUpdateTest) { Invoke-Check 'cmd' @('/c','tools\dev\update-test.cmd') }
if ($Interactive) {
    Invoke-Check 'dotnet' @('run','--project','src/VeyraUI.App','-c','Release','--no-build','--','--ui-diag')
    Invoke-Check 'dotnet' @('run','--project','src/VeyraUI.App','-c','Release','--no-build','--','--tray-selftest')
}
