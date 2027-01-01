param(
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')][string]$Version = '0.2.1.0',
    [switch]$LocalTest,
    [string]$CertificateThumbprint
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
Set-Location $root
$config = Get-Content -Raw 'releases/MicrosoftStore/packaging/identity.json' | ConvertFrom-Json
if (!$LocalTest -and !$config.configured) { throw 'Partner Center kimliğini identity.json içine yazın ve configured değerini true yapın.' }
$parts = $Version.Split('.') | ForEach-Object { [int]$_ }
if (($parts | Where-Object { $_ -gt 65535 }).Count -gt 0 -or (!$LocalTest -and $parts[3] -ne 0)) { throw 'Geçersiz Store sürümü. Son bileşen 0 olmalıdır.' }
$work = Join-Path $root ('artifacts/store-' + [Guid]::NewGuid().ToString('N'))
$stage = Join-Path $work 'package'
$cache = Join-Path $root 'artifacts/nuget'
[IO.Directory]::CreateDirectory($stage) | Out-Null
dotnet restore tools/msix-tools/BuildTools.csproj --packages $cache
if ($LASTEXITCODE) { throw 'Windows SDK araçları indirilemedi.' }
$toolRoot = Join-Path $cache 'microsoft.windows.sdk.buildtools/10.0.26100.9169'
$make = Get-ChildItem -LiteralPath $toolRoot -Filter makeappx.exe -Recurse -File |
    Where-Object { $_.FullName -match '[\\/]x64[\\/]' } | Select-Object -First 1
if (!$make) { throw 'SDK paketinde x64 MakeAppx bulunamadı.' }
$appVersion = ($parts[0..2] -join '.')
dotnet publish src/VeyraUI.App -c Release -r win-x64 --self-contained true -p:StoreBuild=true -p:DebugType=None -p:DebugSymbols=false "-p:Version=$appVersion" -o $stage
if ($LASTEXITCODE) { throw 'Store uygulaması derlenemedi.' }
$manifest = [xml](Get-Content -Raw 'releases/MicrosoftStore/packaging/Package.appxmanifest')
$manifest.Package.Identity.Name = [string]$config.name
$manifest.Package.Identity.Publisher = [string]$config.publisher
$manifest.Package.Identity.Version = $Version
$manifest.Package.Properties.PublisherDisplayName = [string]$config.publisherDisplayName
$manifest.Save((Join-Path $stage 'AppxManifest.xml'))
Copy-Item -LiteralPath 'releases/MicrosoftStore/packaging/Assets' -Destination $stage -Recurse
$out = Join-Path $root 'releases/MicrosoftStore/output'
[IO.Directory]::CreateDirectory($out) | Out-Null
$label = if ($LocalTest) { 'VeyraUI-LocalTest' } else { 'VeyraUI' }
$package = Join-Path $out "$label-$Version-x64.msix"
if (Test-Path -LiteralPath $package) { throw 'Paket zaten var. Önce eski çıktıyı taşıyın.' }
& $make.FullName pack /d $stage /p $package /o
if ($LASTEXITCODE) { throw 'MakeAppx başarısız oldu.' }
if ($CertificateThumbprint) {
    $sign = Get-ChildItem -LiteralPath $toolRoot -Filter signtool.exe -Recurse -File |
        Where-Object { $_.FullName -match '[\\/]x64[\\/]' } | Select-Object -First 1
    if (!$sign) { throw 'SignTool bulunamadı.' }
    & $sign.FullName sign /fd SHA256 /sha1 $CertificateThumbprint $package
    if ($LASTEXITCODE) { throw 'İmzalama başarısız oldu.' }
}
Write-Output "MSIX: $package"
