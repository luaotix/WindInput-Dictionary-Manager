# 绘制 WDM 的双色书页和书签图标。
#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw '图标生成需要 Windows 和 System.Drawing。' }
Add-Type -AssemblyName System.Drawing

function Write-WdmArtwork {
    param([string]$Path, [byte[]]$Content)
    $temporary = "$Path.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        [IO.File]::WriteAllBytes($temporary, $Content)
        if (Test-Path -LiteralPath $Path -PathType Leaf) {
            [IO.File]::Move($temporary, $Path, $true)
        } else {
            [IO.File]::Move($temporary, $Path)
        }
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
    }
}

function Get-WdmPoints {
    param([int[]]$Coordinates)
    for ($index = 0; $index -lt $Coordinates.Length; $index += 2) {
        [Drawing.Point]::new($Coordinates[$index], $Coordinates[$index + 1])
    }
}

$desktop = Join-Path (Split-Path -Parent $PSScriptRoot) 'desktop'
$stream = [IO.MemoryStream]::new()
$brand = $null
$writer = [IO.BinaryWriter]::new($stream)
try {
    $sizes = 16,24,32,48,64,128,256
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    foreach ($size in $sizes) {
        $bmp = $g = $path = $fill = $pen = $mem = $null
        try {
            $bmp=[Drawing.Bitmap]::new($size,$size)
            $g=[Drawing.Graphics]::FromImage($bmp)
            $g.SmoothingMode='AntiAlias'
            $g.ScaleTransform($size/64,$size/64)
            $path=[Drawing.Drawing2D.GraphicsPath]::new()
            $path.AddArc(6,3,18,18,180,90)
            $path.AddArc(40,3,18,18,270,90)
            $path.AddArc(40,43,18,18,0,90)
            $path.AddArc(6,43,18,18,90,90)
            $path.CloseFigure()
            $fill=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,64,64),[Drawing.Color]::FromArgb(47,180,157),[Drawing.Color]::FromArgb(16,63,90),55)
            $g.FillPath($fill,$path)
            $g.FillRectangle([Drawing.Brushes]::Ivory,14,50,44,5)
            $g.FillPolygon([Drawing.Brushes]::Gold,[Drawing.Point[]](Get-WdmPoints (41,3,50,3,50,18,45,14,41,18)))
            $pen=[Drawing.Pen]::new([Drawing.Color]::White,3.2)
            $pen.StartCap='Round'
            $pen.EndCap='Round'
            $g.DrawLine($pen,30,12,30,15)
            $g.DrawLines($pen,[Drawing.Point[]](Get-WdmPoints (17,23,17,18,43,18,43,23)))
            $g.DrawLines($pen,[Drawing.Point[]](Get-WdmPoints (23,25,37,25,31,31,31,42,26,42)))
            $g.DrawLine($pen,17,33,44,33)
            $mem=[IO.MemoryStream]::new()
            $bmp.Save($mem,[Drawing.Imaging.ImageFormat]::Png)
            $bytes=$mem.ToArray()
            $writer.Write([byte]($size%256))
            $writer.Write([byte]($size%256))
            $writer.Write([uint16]0)
            $writer.Write([uint16]1)
            $writer.Write([uint16]32)
            $writer.Write([int]$bytes.Length)
            $writer.Write([int]$offset)
            $pos=$stream.Position
            $stream.Position=$offset
            $writer.Write($bytes)
            $offset+=$bytes.Length
            $stream.Position=$pos
            if ($size -eq 128) { $brand = $bytes }
        } finally {
            foreach ($resource in @($mem, $pen, $fill, $path, $g, $bmp)) {
                if ($null -ne $resource) { $resource.Dispose() }
            }
        }
    }
    $writer.Flush()
    $icon = $stream.ToArray()
} finally { $writer.Dispose() }

Write-WdmArtwork -Path (Join-Path $desktop 'app.ico') -Content $icon
Write-WdmArtwork -Path (Join-Path $desktop 'brand.png') -Content $brand
