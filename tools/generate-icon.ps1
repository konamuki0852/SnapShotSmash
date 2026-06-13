# Generates SmashSnapShot.Wpf\Assets\app.ico
# Motif: film strip sliced by a red slash on a dark rounded square.
Add-Type -AssemblyName System.Drawing

$outDir = Join-Path $PSScriptRoot "..\SmashSnapShot.Wpf\Assets"
New-Item -ItemType Directory -Force $outDir | Out-Null
$icoPath = Join-Path $outDir "app.ico"

function Draw-Icon([System.Drawing.Graphics]$g, [float]$s) {
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform($s, $s)

    # --- rounded square background (design space 256x256) ---
    $x = 10; $y = 10; $w = 236; $h = 236; $r = 58
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, $r, $r, 180, 90)
    $path.AddArc($x + $w - $r, $y, $r, $r, 270, 90)
    $path.AddArc($x + $w - $r, $y + $h - $r, $r, $r, 0, 90)
    $path.AddArc($x, $y + $h - $r, $r, $r, 90, 90)
    $path.CloseFigure()

    # left = red player side, right = blue player side (VS screen colors)
    $redBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point(0, 0)),
        (New-Object System.Drawing.Point(80, 256)),
        [System.Drawing.Color]::FromArgb(255, 214, 64, 70),
        [System.Drawing.Color]::FromArgb(255, 122, 26, 34))
    $g.FillPath($redBrush, $path)

    # clip everything else inside the rounded square
    $g.SetClip($path)

    # blue region: everything to the right of the slash line (187,26)-(69,230)
    $bluePoly = @(
        (New-Object System.Drawing.PointF(187, 26)),
        (New-Object System.Drawing.PointF(69, 230)),
        (New-Object System.Drawing.PointF(40, 300)),
        (New-Object System.Drawing.PointF(300, 300)),
        (New-Object System.Drawing.PointF(300, -40)),
        (New-Object System.Drawing.PointF(210, -40))
    )
    $blueBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.Point(176, 0)),
        (New-Object System.Drawing.Point(256, 256)),
        [System.Drawing.Color]::FromArgb(255, 58, 104, 222),
        [System.Drawing.Color]::FromArgb(255, 26, 46, 122))
    $g.FillPolygon($blueBrush, $bluePoly)
    $blueBrush.Dispose()
    $redBrush.Dispose()

    # --- film strip (rotated -14 deg), split into two offset pieces ---
    $g.TranslateTransform(128, 128)
    $g.RotateTransform(-14)
    $g.TranslateTransform(-128, -128)

    $stripBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 86, 96, 117))
    $holeBrush  = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 14, 16, 20))
    $frameBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 30, 34, 42))

    # left piece (shifted up), right piece (shifted down)
    $pieces = @(
        @{ X0 = -30; X1 = 117; DY = -9 },
        @{ X0 = 139; X1 = 290; DY = 9 }
    )
    foreach ($p in $pieces) {
        $x0 = [float]$p.X0; $x1 = [float]$p.X1; $dy = [float]$p.DY
        $top = 128 - 44 + $dy
        $g.FillRectangle($stripBrush, $x0, $top, $x1 - $x0, 88)
        # sprocket holes (top and bottom rows)
        for ($hx = $x0 + 6; $hx -lt $x1 - 12; $hx += 24) {
            $g.FillRectangle($holeBrush, $hx, $top + 7, 13, 10)
            $g.FillRectangle($holeBrush, $hx, $top + 71, 13, 10)
        }
        # film frames (middle band)
        for ($fx = $x0 + 4; $fx -lt $x1 - 30; $fx += 40) {
            $g.FillRectangle($frameBrush, $fx, $top + 24, 34, 40)
        }
    }

    # --- red slash across (drawn unrotated) ---
    $g.ResetTransform()
    $g.ScaleTransform($s, $s)

    # white flash slash (VS screen divider)
    $slashOuter = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(200, 236, 239, 244), 22)
    $slashOuter.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $slashOuter.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $slashInner = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 255, 255, 255), 10)
    $slashInner.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $slashInner.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    $g.DrawLine($slashOuter, 187, 26, 69, 230)
    $g.DrawLine($slashInner, 187, 26, 69, 230)

    $g.ResetClip()
    $stripBrush.Dispose(); $holeBrush.Dispose()
    $frameBrush.Dispose(); $slashOuter.Dispose(); $slashInner.Dispose(); $path.Dispose()
}

# --- render all sizes as PNG ---
$sizes = @(256, 128, 64, 48, 32, 16)
$pngs = @()
foreach ($size in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    Draw-Icon $g ($size / 256.0)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $pngs += ,$ms.ToArray()
    $ms.Dispose()
}

# --- assemble ICO (PNG-compressed entries) ---
$count = $sizes.Count
$bw = New-Object System.IO.BinaryWriter([System.IO.File]::Create($icoPath))
$bw.Write([uint16]0)      # reserved
$bw.Write([uint16]1)      # type: icon
$bw.Write([uint16]$count)
$offset = 6 + 16 * $count
for ($i = 0; $i -lt $count; $i++) {
    $size = $sizes[$i]
    $bytes = $pngs[$i]
    $dim = if ($size -eq 256) { 0 } else { $size }
    $bw.Write([byte]$dim)               # width
    $bw.Write([byte]$dim)               # height
    $bw.Write([byte]0)                  # palette colors
    $bw.Write([byte]0)                  # reserved
    $bw.Write([uint16]1)                # color planes
    $bw.Write([uint16]32)               # bits per pixel
    $bw.Write([uint32]$bytes.Length)    # data size
    $bw.Write([uint32]$offset)          # data offset
    $offset += $bytes.Length
}
foreach ($b in $pngs) { $bw.Write($b) }
$bw.Close()

Write-Output "ICO written: $icoPath ($((Get-Item $icoPath).Length) bytes)"

# also save a 256px PNG preview
$bmp = New-Object System.Drawing.Bitmap(256, 256)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::Transparent)
Draw-Icon $g 1.0
$g.Dispose()
$previewPath = Join-Path $outDir "app-icon-preview.png"
$bmp.Save($previewPath, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output "Preview written: $previewPath"
