<#
.SYNOPSIS
    Generates custom DomaiNation application icons (appicon.png and multi-size icon.ico)
    in Zed.dev / GitHub Dark visual style without external image assets.
#>
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot '..\src\DomaiNation.App\Assets')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]($Radius * 2.0)
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc([float]($X + $Width - $d), $Y, $d, $d, 270, 90)
    $path.AddArc([float]($X + $Width - $d), [float]($Y + $Height - $d), $d, $d, 0, 90)
    $path.AddArc($X, [float]($Y + $Height - $d), $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-DomaiNationBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]$Size
    $pad = [float]([Math]::Max(1.0, $s * 0.045))
    $rectSize = [float]($s - ($pad * 2.0))
    $radius = [float]($s * 0.22)

    $pt1 = New-Object System.Drawing.PointF($pad, $pad)
    $pt2 = New-Object System.Drawing.PointF([float]($pad + $rectSize), [float]($pad + $rectSize))
    $cTop = [System.Drawing.Color]::FromArgb(255, 24, 28, 36)
    $cBot = [System.Drawing.Color]::FromArgb(255, 14, 16, 21)

    $bgPath = New-RoundedRectPath -X $pad -Y $pad -Width $rectSize -Height $rectSize -Radius $radius
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($pt1, $pt2, $cTop, $cBot)
    $g.FillPath($bgBrush, $bgPath)

    # Subtle ambient radial glow top-left (Zed Blue)
    $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glowPath.AddEllipse($pad, $pad, [float]($rectSize * 0.85), [float]($rectSize * 0.85))
    $glowBrush = New-Object System.Drawing.Drawing2D.PathGradientBrush($glowPath)
    $glowBrush.CenterColor = [System.Drawing.Color]::FromArgb(56, 76, 139, 245)
    $glowBrush.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 76, 139, 245))
    $g.SetClip($bgPath)
    $g.FillPath($glowBrush, $glowPath)
    $g.ResetClip()

    # Outer border (#343d4b)
    $borderWidth = [float]([Math]::Max(1.0, $s * 0.032))
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 52, 61, 75), $borderWidth)
    $g.DrawPath($borderPen, $bgPath)

    # Tabler-inspired Globe + Network Shield mark
    $cx = [float]($s * 0.50)
    $cy = [float]($s * 0.50)
    $r = [float]($s * 0.285)
    $stroke = [float]([Math]::Max(1.3, $s * 0.062))

    $bluePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 76, 139, 245), $stroke)
    $bluePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $bluePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $bluePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $orangePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 243, 128, 32), $stroke)
    $orangePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $orangePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    # Main globe outer circle
    $g.DrawEllipse($bluePen, [float]($cx - $r), [float]($cy - $r), [float]($r * 2.0), [float]($r * 2.0))

    # Meridian ellipse
    $merW = [float]($r * 0.92)
    $g.DrawEllipse($bluePen, [float]($cx - ($merW / 2.0)), [float]($cy - $r), $merW, [float]($r * 2.0))

    # Equator line
    $g.DrawLine($bluePen, [float]($cx - $r), $cy, [float]($cx + $r), $cy)

    # Upper & lower latitude chords
    if ($Size -ge 24) {
        $latStroke = [float]([Math]::Max(1.0, $stroke * 0.72))
        $latPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(195, 92, 124, 250), $latStroke)
        $g.DrawLine($latPen, [float]($cx - ($r * 0.84)), [float]($cy - ($r * 0.48)), [float]($cx + ($r * 0.84)), [float]($cy - ($r * 0.48)))
        $g.DrawLine($latPen, [float]($cx - ($r * 0.84)), [float]($cy + ($r * 0.48)), [float]($cx + ($r * 0.84)), [float]($cy + ($r * 0.48)))
        $latPen.Dispose()
    }

    # Cloudflare-orange orbital shield arc on bottom-right
    $arcRectX = [float]($cx - ($r * 1.18))
    $arcRectY = [float]($cy - ($r * 1.18))
    $arcRectW = [float]($r * 2.36)
    $g.DrawArc($orangePen, $arcRectX, $arcRectY, $arcRectW, $arcRectW, -32, 95)

    # Brand-red accent node badge at bottom-right
    $dotR = [float]([Math]::Max(1.6, $s * 0.088))
    $dotCx = [float]($cx + ($r * 0.86))
    $dotCy = [float]($cy + ($r * 0.78))
    $dotBgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 14, 16, 21))
    $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 239, 68, 68))
    $g.FillEllipse($dotBgBrush, [float]($dotCx - ($dotR * 1.38)), [float]($dotCy - ($dotR * 1.38)), [float]($dotR * 2.76), [float]($dotR * 2.76))
    $g.FillEllipse($dotBrush, [float]($dotCx - $dotR), [float]($dotCy - $dotR), [float]($dotR * 2.0), [float]($dotR * 2.0))

    $dotBrush.Dispose()
    $dotBgBrush.Dispose()
    $orangePen.Dispose()
    $bluePen.Dispose()
    $borderPen.Dispose()
    $glowBrush.Dispose()
    $glowPath.Dispose()
    $bgBrush.Dispose()
    $bgPath.Dispose()
    $g.Dispose()

    return $bmp
}

function Write-MultiSizeIco {
    param(
        [string]$IcoPath,
        [int[]]$Sizes
    )

    $pngBuffers = New-Object System.Collections.ArrayList
    foreach ($sz in $Sizes) {
        $bmp = New-DomaiNationBitmap -Size $sz
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        [void]$pngBuffers.Add(@($sz, $ms.ToArray()))
        $ms.Dispose()
        $bmp.Dispose()
    }

    $fs = [System.IO.File]::Open($IcoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    $bw = New-Object System.IO.BinaryWriter($fs)

    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$pngBuffers.Count)

    $offset = 6 + (16 * $pngBuffers.Count)
    foreach ($entry in $pngBuffers) {
        $sz = [int]$entry[0]
        $bytes = [byte[]]$entry[1]
        $dim = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
        $bw.Write($dim)
        $bw.Write($dim)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $bytes.Length
    }

    foreach ($entry in $pngBuffers) {
        $bytes = [byte[]]$entry[1]
        $bw.Write($bytes)
    }

    $bw.Flush()
    $bw.Dispose()
    $fs.Dispose()
}

if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
}

$resolvedOut = (Resolve-Path $OutputDir).Path
$pngPath = Join-Path $resolvedOut 'appicon.png'
$icoPath = Join-Path $resolvedOut 'icon.ico'

$mainBmp = New-DomaiNationBitmap -Size 256
$mainBmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$mainBmp.Dispose()

Write-MultiSizeIco -IcoPath $icoPath -Sizes @(16, 24, 32, 48, 64, 128, 256)

Write-Host "Generated PNG: $pngPath"
Write-Host "Generated ICO: $icoPath"
