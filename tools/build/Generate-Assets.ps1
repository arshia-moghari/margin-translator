$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$path = Join-Path $PSScriptRoot '../../packaging/Assets'
$null = New-Item -Force -ItemType Directory -Path $path
foreach ($asset in @{Icon=44;Tile=150;StoreLogo=50;App=256}.GetEnumerator()) {
    $size = [int]$asset.Value
    $bitmap = [Drawing.Bitmap]::new($size,$size)
    $image = [Drawing.Graphics]::FromImage($bitmap)
    $image.SmoothingMode = 'AntiAlias'
    $image.ScaleTransform($size / 64.0,$size / 64.0)
    $dark = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#163D3C'))
    $mint = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#BFF1D5'))
    $ink = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#FFFFFF'))
    $image.FillRectangle($dark,2,2,60,60)
    $pen = [Drawing.Pen]::new($mint,3)
    $image.DrawLines($pen,[Drawing.Point[]]@([Drawing.Point]::new(15,43),[Drawing.Point]::new(15,15),[Drawing.Point]::new(38,15)))
    $image.DrawLines($pen,[Drawing.Point[]]@([Drawing.Point]::new(24,49),[Drawing.Point]::new(48,49),[Drawing.Point]::new(48,21)))
    $image.FillRectangle($ink,22,24,17,2)
    $image.FillRectangle($ink,22,31,14,2)
    $image.FillRectangle($ink,22,38,10,2)
    $pen.Dispose()
    $file=Join-Path $path ($asset.Key+'.png')
    $bitmap.Save($file,[Drawing.Imaging.ImageFormat]::Png)
    $image.Dispose(); $bitmap.Dispose(); $dark.Dispose(); $mint.Dispose(); $ink.Dispose()
}
$bytes = [IO.File]::ReadAllBytes((Resolve-Path "$path/App.png"))
$ico = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $path 'Margin.ico')))
try {
  $ico.Write([uint16]0); $ico.Write([uint16]1); $ico.Write([uint16]1)
  $ico.Write([uint32]0); $ico.Write([uint16]1); $ico.Write([uint16]32)
  $ico.Write([uint32]$bytes.Length); $ico.Write([uint32]22); $ico.Write($bytes)
} finally { $ico.Dispose() }
