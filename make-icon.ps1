# Draws the radar icon and saves it as a multi-size .ico (PNG frames).
param([string]$OutPath = (Join-Path $PSScriptRoot 'src\DiskRadar.ico'))
Add-Type -AssemblyName System.Drawing

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $pad = [math]::Max(1, $s * 0.04)
    $rect = New-Object System.Drawing.RectangleF $pad, $pad, ($s - 2 * $pad), ($s - 2 * $pad)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 24, 28, 40))), $rect)
    $ring = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 76, 141, 255)), ([math]::Max(1, $s * 0.05))
    $g.DrawEllipse($ring, $rect)
    $thin = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(120, 76, 141, 255)), ([math]::Max(1, $s * 0.025))
    foreach ($k in 0.33, 0.62) {
        $r = ($s - 2 * $pad) * $k / 2; $c = $s / 2
        $g.DrawEllipse($thin, ($c - $r), ($c - $r), (2 * $r), (2 * $r))
    }
    # Sweep wedge
    $sweep = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(150, 61, 214, 140))
    $g.FillPie($sweep, $rect.X, $rect.Y, $rect.Width, $rect.Height, -90, 70)
    $beam = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 61, 214, 140)), ([math]::Max(1, $s * 0.05))
    $c = $s / 2
    $g.DrawLine($beam, $c, $c, $c, $pad)
    # Blip
    $b = [math]::Max(2, $s * 0.12)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 245, 194, 107))), ($s * 0.64), ($s * 0.24), $b, $b)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 256
$frames = @(); foreach ($s in $sizes) { $frames += , (New-Frame $s) }
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $frames[$i].Length
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$len); $w.Write([uint32]$offset); $offset += $len
}
foreach ($f in $frames) { $w.Write($f) }
[System.IO.File]::WriteAllBytes($OutPath, $out.ToArray())
Write-Host "Icon written: $OutPath"
