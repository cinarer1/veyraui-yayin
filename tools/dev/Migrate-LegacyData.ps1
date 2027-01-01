param([string]$LocalAppDataRoot = [Environment]::GetFolderPath('LocalApplicationData'))
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$compat = Get-Content -Raw (Join-Path $root 'src/VeyraUI.Core/LegacyCompatibility.cs')
function Get-LegacyValue([string]$name) {
    $match = [regex]::Match($compat, 'const string ' + $name + ' = "([^"]+)";')
    if (!$match.Success) { throw "Uyumluluk değeri bulunamadı: $name" }
    $match.Groups[1].Value
}
$local = $LocalAppDataRoot
$source = Join-Path $local ((Get-LegacyValue 'DataFolder') + '/Data')
$target = Join-Path $local 'VeyraUI/Data'
$dbName = Get-LegacyValue 'DatabaseFile'
if (!(Test-Path -LiteralPath $source -PathType Container)) { throw 'Eski veri dizini bulunamadı.' }
if (Test-Path -LiteralPath $target) { throw 'Hedef mevcut. Üzerine yazılmayacak.' }
if (Get-Process -Name VeyraUI -ErrorAction SilentlyContinue) { throw 'Önce VeyraUI uygulamalarını kapatın.' }
$db = Join-Path $source $dbName
if (!(Test-Path -LiteralPath $db -PathType Leaf)) { throw 'Eski veritabanı bulunamadı.' }
foreach ($suffix in @('-wal', '-journal')) {
    $sidecar = $db + $suffix
    if ((Test-Path -LiteralPath $sidecar) -and (Get-Item -LiteralPath $sidecar).Length -gt 0) {
        throw 'Veritabanı günlüğü mevcut. Eski uygulamayı normal biçimde kapatıp tekrar deneyin.'
    }
}
$locked = [IO.File]::Open($db, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
$temp = Join-Path (Split-Path $target -Parent) ('Data-migration-' + [Guid]::NewGuid().ToString('N'))
try {
    [IO.Directory]::CreateDirectory($temp) | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $source -Recurse -Force) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Bağlantı noktaları taşınmaz.' }
        $relative = $item.FullName.Substring($source.Length + 1)
        if ($relative -eq $dbName -or $relative -in @($dbName + '-wal', $dbName + '-shm', $dbName + '-journal')) { continue }
        $oldPrefix = (Get-LegacyValue 'DataFolder').ToLowerInvariant() + '-'
        if ($relative.StartsWith('Backups\Database\', [StringComparison]::OrdinalIgnoreCase)) {
            $relative = $relative.Replace('\' + $oldPrefix, '\veyraui-')
        }
        $destination = Join-Path $temp $relative
        if ($item.PSIsContainer) { [IO.Directory]::CreateDirectory($destination) | Out-Null }
        else {
            [IO.Directory]::CreateDirectory((Split-Path $destination -Parent)) | Out-Null
            Copy-Item -LiteralPath $item.FullName -Destination $destination
        }
    }
    $output = [IO.File]::Create((Join-Path $temp 'veyraui.db'))
    try { $locked.CopyTo($output) } finally { $output.Dispose() }
    Move-Item -LiteralPath $temp -Destination $target
    Write-Output 'Veriler kopyalandı. Kaynak dizin korundu.'
} finally { $locked.Dispose() }
