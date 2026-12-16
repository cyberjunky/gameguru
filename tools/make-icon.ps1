param([string]$OutDir)
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function C([string]$hex, [int]$a = 255) { $c = [System.Drawing.ColorTranslator]::FromHtml($hex); [System.Drawing.Color]::FromArgb($a, $c) }

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $p
}

function Draw([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0
    $g.ScaleTransform($s, $s)

    # background tile
    $bg = RoundRect 8 8 240 240 56
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0, 8)), ([System.Drawing.PointF]::new(0, 248)), (C '#232A38'), (C '#0E1015')
    $g.FillPath($bgBrush, $bg)

    # halo (the guru part)
    $halo = New-Object System.Drawing.Pen (C '#F5B83D'), 11
    $g.DrawEllipse($halo, 78, 30, 100, 30)

    # gamepad body = bar + two grips
    $padBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0, 80)), ([System.Drawing.PointF]::new(0, 224)), (C '#6CF0B4'), (C '#22B577')
    $g.FillPath($padBrush, (RoundRect 30 82 196 100 50))
    $g.FillEllipse($padBrush, 30, 120, 78, 102)
    $g.FillEllipse($padBrush, 148, 120, 78, 102)

    # googly eyes, cross-eyed
    $white = New-Object System.Drawing.SolidBrush (C '#FFFFFF')
    $ink = New-Object System.Drawing.SolidBrush (C '#0B1A12')
    $g.FillEllipse($white, 64, 98, 56, 56)
    $g.FillEllipse($white, 136, 98, 56, 56)
    $g.FillEllipse($ink, 92, 120, 26, 26)    # left pupil looks right
    $g.FillEllipse($ink, 138, 120, 26, 26)   # right pupil looks left
    $g.FillEllipse($white, 100, 124, 8, 8)   # tiny shines
    $g.FillEllipse($white, 146, 124, 8, 8)

    # cheeky smile + tongue
    $tongue = New-Object System.Drawing.SolidBrush (C '#FF6B8A')
    $g.FillEllipse($tongue, 128, 170, 22, 26)
    $mouth = New-Object System.Drawing.Pen (C '#0B1A12'), 8
    $mouth.StartCap = 'Round'; $mouth.EndCap = 'Round'
    $g.DrawArc($mouth, 104, 146, 48, 32, 20, 140)

    $g.Dispose()
    $bmp
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$sizes = 256, 128, 64, 48, 32, 24, 16
$pngs = foreach ($sz in $sizes) {
    $b = Draw $sz
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($sz -eq 256) { $b.Save((Join-Path $OutDir 'GameGuru.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
    ,$ms.ToArray()
}

# ICO container with PNG entries
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $pngs[$i].Length
    $w.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $w.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $OutDir 'GameGuru.ico'), $out.ToArray())

# preview strip of all sizes on a light and a dark background
$prev = New-Object System.Drawing.Bitmap 760, 300
$pg = [System.Drawing.Graphics]::FromImage($prev)
$pg.Clear((C '#F3F3F3'))
$pg.FillRectangle((New-Object System.Drawing.SolidBrush (C '#202020')), 0, 150, 760, 150)
$x = 10
foreach ($sz in $sizes) {
    $img = Draw $sz
    $pg.DrawImage($img, $x, 10, $sz * 0 + [Math]::Min($sz, 128), [Math]::Min($sz, 128))
    $pg.DrawImage($img, $x, 160, [Math]::Min($sz, 128), [Math]::Min($sz, 128))
    $x += [Math]::Min($sz, 128) + 14
}
$prev.Save((Join-Path $OutDir 'icon-preview.png'), [System.Drawing.Imaging.ImageFormat]::Png)
"ok"
