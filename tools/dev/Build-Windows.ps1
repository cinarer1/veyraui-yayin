param([ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.2.1')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
Set-Location $root
$url = (Get-Content -Raw 'src/VeyraUI.Core/Packs/update.url').Trim()
if ($url -notmatch '^https://github\.com/[A-Za-z0-9-]+/[A-Za-z0-9_.-]+$') { throw 'GitHub depo adresini update.url içinde kontrol edin.' }
$out = Join-Path $root 'releases/Windows/output'
if (Test-Path -LiteralPath $out) { throw 'Önce releases/Windows/output dizinini taşıyın.' }
$tools = Join-Path $root 'artifacts/vpk'
$vpk = Join-Path $tools 'vpk.exe'
if (!(Test-Path -LiteralPath $vpk)) {
    dotnet tool install vpk --version 1.2.161 --tool-path $tools
    if ($LASTEXITCODE) { throw 'Velopack kurulamadı.' }
}
$work = Join-Path $root ('artifacts/windows-' + [Guid]::NewGuid().ToString('N'))
$publish = Join-Path $work 'publish'
$packages = Join-Path $work 'packages'
[IO.Directory]::CreateDirectory($work) | Out-Null
dotnet publish src/VeyraUI.App -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false "-p:Version=$Version" -o $publish
if ($LASTEXITCODE) { throw 'Windows derlemesi başarısız.' }
& $vpk pack --packId VeyraUIApp --packTitle VeyraUI --packVersion $Version --packDir $publish --icon src/VeyraUI.App/veyraui.ico --mainExe VeyraUI.exe --runtime win-x64 --shortcuts Desktop,StartMenuRoot --outputDir $packages
if ($LASTEXITCODE) { throw 'Velopack paketlemesi başarısız.' }
[IO.Directory]::CreateDirectory($out) | Out-Null
foreach ($pattern in @('releases.win.json', "VeyraUIApp-$Version-full.nupkg", 'VeyraUIApp-win-Setup.exe')) {
    Copy-Item -LiteralPath (Join-Path $packages $pattern) -Destination $out
}
Write-Output "Windows yayın dosyaları: $out"
