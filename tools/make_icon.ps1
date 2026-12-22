# SPDX-FileCopyrightText: 2026 PDF Ezermester contributors
# SPDX-License-Identifier: GPL-3.0-or-later
# Renders src/PdfEzermester.App/Assets/IconDrawing.xaml into PdfEzermester.ico (16-256 px, PNG entries) and
# PdfEzermester.png (256 px). Run: powershell -ExecutionPolicy Bypass -File tools\make_icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

$assets = Join-Path $PSScriptRoot '..\src\PdfEzermester.App\Assets'
$xaml = Get-Content -Raw -Encoding UTF8 (Join-Path $assets 'IconDrawing.xaml')
$drawing = [System.Windows.Markup.XamlReader]::Parse($xaml)

function Render([int]$size) {
    $visual = New-Object System.Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform ($size / 72.0), ($size / 72.0)))
    $dc.DrawDrawing($drawing)
    $dc.Pop()
    $dc.Close()
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([System.Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $ms = New-Object System.IO.MemoryStream
    $encoder.Save($ms)
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = @{}
foreach ($s in $sizes) { $images[$s] = Render $s }

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($s in $sizes) {
    $b = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$images[$s].Length); $w.Write([UInt32]$offset)
    $offset += $images[$s].Length
}
foreach ($s in $sizes) { $w.Write($images[$s]) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets 'PdfEzermester.ico'), $out.ToArray())
[System.IO.File]::WriteAllBytes((Join-Path $assets 'PdfEzermester.png'), $images[256])
Write-Output "icon written: $assets"
