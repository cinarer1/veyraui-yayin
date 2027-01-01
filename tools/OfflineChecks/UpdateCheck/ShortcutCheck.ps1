param([Parameter(Mandatory)][ValidateSet('Preflight','Installed','RemoveDesktop','Updated','Uninstalled')][string]$Step)
$ErrorActionPreference = 'Stop'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'VeyraUIUpdateTest.lnk'
$menu = Join-Path ([Environment]::GetFolderPath('StartMenu')) 'Programs/VeyraUIUpdateTest.lnk'
$install = Join-Path $env:LOCALAPPDATA 'VeyraUIUpdateTest'
try {
    switch ($Step) {
        'Preflight' {
            foreach ($path in @($desktop, $menu, $install)) {
                if (Test-Path -LiteralPath $path) { throw 'Existing test installation or shortcut. Test stopped.' }
            }
        }
        'Installed' {
            if (!(Test-Path -LiteralPath $desktop) -or !(Test-Path -LiteralPath $menu)) { throw 'Installation shortcuts missing.' }
        }
        'RemoveDesktop' { Remove-Item -LiteralPath $desktop }
        'Updated' {
            if (Test-Path -LiteralPath $desktop) { throw 'Desktop shortcut recreated on update.' }
            if (!(Test-Path -LiteralPath $menu)) { throw 'Start menu shortcut missing after update.' }
        }
        'Uninstalled' {
            if ((Test-Path -LiteralPath $desktop) -or (Test-Path -LiteralPath $menu)) { throw 'Test shortcuts remain after uninstall.' }
        }
    }
    Write-Output "PASS $Step"
    exit 0
} catch {
    Write-Output "FAIL $Step : $_"
    exit 1
}
