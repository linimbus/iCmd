$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$outFile = Join-Path $root 'Assets\iCmd.ico'
$outDir = Split-Path -Parent $outFile
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$pngs = New-Object System.Collections.ArrayList

foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [Math]::Max(0.5, $s * 0.06)
    $rect = New-Object System.Drawing.RectangleF($pad, $pad, ($s - 2 * $pad), ($s - 2 * $pad))

    $penWidth = [Math]::Max(1.5, $s * 0.115)
    $outlineWidth = $penWidth + [Math]::Max(1.0, $s * 0.05)
    $outlineColor = [System.Drawing.Color]::FromArgb(170, 82, 88, 98)
    $outlinePen = New-Object System.Drawing.Pen($outlineColor, $outlineWidth)
    $outlinePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $outlinePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $outlinePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $c1 = [System.Drawing.Color]::FromArgb(255, 248, 249, 252)
    $c2 = [System.Drawing.Color]::FromArgb(255, 198, 204, 214)
    $glyphRect = New-Object System.Drawing.RectangleF($pad, $pad, ($s - 2 * $pad), ($s - 2 * $pad))
    $glyphBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($glyphRect, $c2, $c1, 90.0)
    $pen = New-Object System.Drawing.Pen($glyphBrush, $penWidth)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $points = @(
        (New-Object System.Drawing.PointF(($s * 0.215), ($s * 0.275))),
        (New-Object System.Drawing.PointF(($s * 0.455), ($s * 0.500))),
        (New-Object System.Drawing.PointF(($s * 0.215), ($s * 0.725)))
    )
    $underscoreStart = New-Object System.Drawing.PointF(($s * 0.560), ($s * 0.725))
    $underscoreEnd = New-Object System.Drawing.PointF(($s * 0.790), ($s * 0.725))

    $g.DrawLines($outlinePen, $points)
    $g.DrawLine($outlinePen, $underscoreStart, $underscoreEnd)
    $g.DrawLines($pen, $points)
    $g.DrawLine($pen, $underscoreStart, $underscoreEnd)

    $pen.Dispose()
    $glyphBrush.Dispose()
    $outlinePen.Dispose()
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    [void]$pngs.Add($ms.ToArray())
    $ms.Dispose()
    $bmp.Dispose()
}

$stream = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($stream)
$writer.Write([UInt16]0)
$writer.Write([UInt16]1)
$writer.Write([UInt16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $w = if ($s -ge 256) { 0 } else { $s }
    $h = if ($s -ge 256) { 0 } else { $s }
    $writer.Write([byte]$w)
    $writer.Write([byte]$h)
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([UInt16]1)
    $writer.Write([UInt16]32)
    $writer.Write([UInt32]$pngs[$i].Length)
    $writer.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $writer.Write([byte[]]$png) }

$writer.Flush()
[System.IO.File]::WriteAllBytes($outFile, $stream.ToArray())
$writer.Dispose()
$stream.Dispose()

Write-Host "Icon written: $outFile"
