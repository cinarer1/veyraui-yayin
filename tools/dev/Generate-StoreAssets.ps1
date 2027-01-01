$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$source = Join-Path $root 'src/VeyraUI.App/veyraui-128.png'
$output = Join-Path $root 'releases/MicrosoftStore/packaging/Assets'
[IO.Directory]::CreateDirectory($output) | Out-Null
$image = [Drawing.Image]::FromFile($source)
try {
    foreach ($item in @(@('StoreLogo.png',50), @('Square44.png',44), @('Square150.png',150))) {
        $size = [int]$item[1]
        $bitmap = [Drawing.Bitmap]::new($size, $size)
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.DrawImage($image, 0, 0, $size, $size)
            $bitmap.Save((Join-Path $output $item[0]), [Drawing.Imaging.ImageFormat]::Png)
        } finally { $graphics.Dispose(); $bitmap.Dispose() }
    }
} finally { $image.Dispose() }
