# Draws the Disk Space Radar icon and saves it as a multi-size .ico (PNG frames).
# The design echoes the widget: a ring split in two halves that fill from the top middle downwards
# (right half blue = the Windows drive, left half teal = the other drives), with a radar sweep in the middle.
param(
    [string]$OutPath = (Join-Path $PSScriptRoot 'src\DiskRadar.ico'),
    [string]$PreviewPath = '',
    [string]$LargePath = ''
)
Add-Type -AssemblyName System.Drawing

function C([int]$a, [int]$r, [int]$g, [int]$b) { [System.Drawing.Color]::FromArgb($a, $r, $g, $b) }

function New-RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $small = $s -le 24

    # Tile: rounded square, deep navy to indigo, with a faint top highlight edge.
    $inset = if ($small) { 0 } else { [single]($s * 0.04) }
    $tw = $s - 2 * $inset
    $tile = New-RoundRect $inset $inset $tw $tw ([single]($tw * 0.22))
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, $inset), (New-Object System.Drawing.PointF 0, ($inset + $tw)), (C 255 30 36 58), (C 255 14 16 28)
    $g.FillPath($grad, $tile)
    if (-not $small) {
        $edge = New-Object System.Drawing.Pen (C 60 255 255 255), ([single][math]::Max(1, $s / 128))
        $g.DrawPath($edge, $tile)
    }

    # Ring geometry
    $c = $s / 2.0
    $thick = if ($s -le 16) { 2.2 } elseif ($s -le 24) { 2.8 } else { [single]($s * 0.085) }
    $rad = if ($small) { $c - $thick / 2 - 1.2 } else { [single]($tw * 0.34) }
    $box = New-Object System.Drawing.RectangleF ([single]($c - $rad)), ([single]($c - $rad)), ([single](2 * $rad)), ([single](2 * $rad))

    $track = New-Object System.Drawing.Pen (C 70 255 255 255), $thick
    $g.DrawEllipse($track, $box)

    $cap = if ($small) { [System.Drawing.Drawing2D.LineCap]::Flat } else { [System.Drawing.Drawing2D.LineCap]::Round }
    # Right half: Windows drive, blue, 75% full (clockwise from the top)
    $blue = New-Object System.Drawing.Pen (C 255 76 141 255), $thick
    $blue.StartCap = $cap; $blue.EndCap = $cap
    $g.DrawArc($blue, $box, -90, 135)
    # Left half: other drives, teal, 60% full (anticlockwise from the top)
    $teal = New-Object System.Drawing.Pen (C 255 45 212 191), $thick
    $teal.StartCap = $cap; $teal.EndCap = $cap
    $g.DrawArc($teal, $box, -90, -108)

    # Centre: radar sweep and blip (larger sizes), or a simple dot (tray sizes)
    $inner = $rad - $thick / 2 - [math]::Max(1, $s * 0.06)
    if ($s -ge 32) {
        $ib = New-Object System.Drawing.RectangleF ([single]($c - $inner)), ([single]($c - $inner)), ([single](2 * $inner)), ([single](2 * $inner))
        # Sweep: a fan trailing behind the beam, fading out (several thin slices, brightest at the beam).
        $beamAngle = -40
        for ($k = 0; $k -lt 30; $k++) {
            $a = [int](150 * [math]::Pow(1 - $k / 30.0, 1.6))
            $br = New-Object System.Drawing.SolidBrush (C $a 96 165 250)
            $g.FillPie($br, $ib.X, $ib.Y, $ib.Width, $ib.Height, [single]($beamAngle - 3 * ($k + 1)), [single]3.6)
        }
        $rad2 = [math]::PI * $beamAngle / 180
        $beam = New-Object System.Drawing.Pen (C 255 190 215 255), ([single][math]::Max(1.2, $s * 0.028))
        $beam.EndCap = 'Round'; $beam.StartCap = 'Round'
        $g.DrawLine($beam, [single]$c, [single]$c, [single]($c + $inner * [math]::Cos($rad2)), [single]($c + $inner * [math]::Sin($rad2)))
        # Blip just behind the beam
        $b = [single]($s * 0.07)
        $ba = [math]::PI * ($beamAngle - 22) / 180
        $g.FillEllipse((New-Object System.Drawing.SolidBrush (C 255 250 204 21)), [single]($c + $inner * 0.62 * [math]::Cos($ba) - $b / 2), [single]($c + $inner * 0.62 * [math]::Sin($ba) - $b / 2), $b, $b)
        $h = [single]($s * 0.07)
        $g.FillEllipse((New-Object System.Drawing.SolidBrush (C 255 235 240 255)), [single]($c - $h / 2), [single]($c - $h / 2), $h, $h)
    } else {
        $h = if ($s -le 16) { 3.2 } else { 4.2 }
        $g.FillEllipse((New-Object System.Drawing.SolidBrush (C 255 235 240 255)), [single]($c - $h / 2), [single]($c - $h / 2), [single]$h, [single]$h)
    }

    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256
$frames = @()
$bitmaps = @{}
foreach ($s in $sizes) {
    $bmp = New-Frame $s
    $bitmaps[$s] = $bmp
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $frames += , $ms.ToArray()
}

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
if ($LargePath) { $bitmaps[256].Save($LargePath, [System.Drawing.Imaging.ImageFormat]::Png) }

# Optional preview sheet: every size at 1:1 on dark and light backgrounds, plus 16/24/32 enlarged 4x.
if ($PreviewPath) {
    $sheet = New-Object System.Drawing.Bitmap 760, 420
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush (C 255 32 32 32)), 0, 0, 760, 210)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush (C 255 243 243 243)), 0, 210, 760, 210)
    foreach ($row in 0, 1) {
        $x = 10
        foreach ($s in 16, 20, 24, 32, 48, 64, 96) { $g.DrawImage($bitmaps[$s], $x, 10 + 210 * $row, $s, $s); $x += $s + 14 }
        $g.InterpolationMode = 'NearestNeighbor'
        $x = 470
        foreach ($s in 16, 24, 32) { $g.DrawImage($bitmaps[$s], $x, 70 + 210 * $row, $s * 4, $s * 4); $x += $s * 4 + 10 }
        $g.InterpolationMode = 'HighQualityBicubic'
    }
    $g.Dispose()
    $sheet.Save($PreviewPath, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Host "Preview written: $PreviewPath"
}
