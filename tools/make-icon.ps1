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

    # Match the reference icon: solid gray-blue (#B9C1CC) and stroke width ~17.2% of canvas.
    # Keep the existing rounded >_ glyph geometry and transparent background.
    $penWidth = [double]$s * 0.172
    if ($penWidth -lt 1.5) { $penWidth = 1.5 }
    $glyphColor = [System.Drawing.Color]::FromArgb(255, 185, 193, 204)
    $pen = New-Object System.Drawing.Pen($glyphColor, [single]$penWidth)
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

    $g.DrawLines($pen, $points)
    $g.DrawLine($pen, $underscoreStart, $underscoreEnd)

    $pen.Dispose()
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
