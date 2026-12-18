# Regenerates src/AzSwitch/Assets/AzSwitch.ico: a cloud with switch arrows, in the style of EdgeLink and Houston.
Add-Type -AssemblyName System.Drawing

function New-IconPng([int] $size) {
    $bitmap = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 32.0

    $fill = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 34, 52, 74))
    $border = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 96, 205, 255)), ([Math]::Max(2.0, 4 * $s))
    $arrow = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 140, 66)), ([Math]::Max(1.3, 2.4 * $s))
    $arrow.StartCap = 'Round'
    $arrow.EndCap = 'Round'
    $arrow.LineJoin = 'Round'

    # the cloud: three puffs over a rounded base. Every part is stroked first and filled after, so
    # that only the outer half of the strokes remains, as one outline around the whole cloud
    $base = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = 5.5 * $s
    $base.AddArc(3 * $s, 16 * $s, 2 * $r, 2 * $r, 90, 180)
    $base.AddArc((29 * $s) - 2 * $r, 16 * $s, 2 * $r, 2 * $r, 270, 180)
    $base.CloseFigure()
    $puffs = @(
        @(10.5, 17.5, 6.5),
        @(18, 13.5, 8.5),
        @(24, 18.5, 5.5)
    )
    $parts = @($base)
    foreach ($p in $puffs) {
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddEllipse(($p[0] - $p[2]) * $s, ($p[1] - $p[2]) * $s, 2 * $p[2] * $s, 2 * $p[2] * $s)
        $parts += $path
    }
    foreach ($part in $parts) { $g.DrawPath($border, $part) }
    foreach ($part in $parts) { $g.FillPath($fill, $part) }

    # the switch: one arrow to the right above one to the left
    $head = 2.6 * $s
    $y1 = 17 * $s; $y2 = 22.5 * $s; $x1 = 10 * $s; $x2 = 22 * $s
    $g.DrawLine($arrow, $x1, $y1, $x2, $y1)
    $g.DrawLines($arrow, [System.Drawing.PointF[]] @((New-Object System.Drawing.PointF ($x2 - $head), ($y1 - $head)), (New-Object System.Drawing.PointF $x2, $y1), (New-Object System.Drawing.PointF ($x2 - $head), ($y1 + $head))))
    $g.DrawLine($arrow, $x2, $y2, $x1, $y2)
    $g.DrawLines($arrow, [System.Drawing.PointF[]] @((New-Object System.Drawing.PointF ($x1 + $head), ($y2 - $head)), (New-Object System.Drawing.PointF $x1, $y2), (New-Object System.Drawing.PointF ($x1 + $head), ($y2 + $head))))

    $g.Dispose()
    $stream = New-Object System.IO.MemoryStream
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    return , $stream.ToArray()
}

$sizes = 16, 20, 24, 32, 48, 64, 256
$images = $sizes | ForEach-Object { , (New-IconPng $_) }

$target = Join-Path $PSScriptRoot '..\src\AzSwitch\Assets\AzSwitch.ico'
New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null

$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter $out
$writer.Write([uint16] 0); $writer.Write([uint16] 1); $writer.Write([uint16] $sizes.Count)

$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dimension = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte] $dimension); $writer.Write([byte] $dimension)
    $writer.Write([byte] 0); $writer.Write([byte] 0)
    $writer.Write([uint16] 1); $writer.Write([uint16] 32)
    $writer.Write([uint32] $images[$i].Length); $writer.Write([uint32] $offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write([byte[]] $image) }

[System.IO.File]::WriteAllBytes($target, $out.ToArray())
Write-Host "Wrote $target ($($out.Length) bytes)"

# a preview of the sizes side by side, for a look without building
$preview = New-Object System.Drawing.Bitmap 520, 270
$pg = [System.Drawing.Graphics]::FromImage($preview)
$pg.Clear([System.Drawing.Color]::FromArgb(255, 32, 32, 32))
$x = 4
foreach ($image in $images) {
    $img = [System.Drawing.Image]::FromStream((New-Object System.IO.MemoryStream (, $image)))
    $pg.DrawImage($img, $x, 4, $img.Width, $img.Height)
    $x += $img.Width + 6
}
$preview.Save((Join-Path ([System.IO.Path]::GetTempPath()) 'AzSwitch-icon-preview.png'))
