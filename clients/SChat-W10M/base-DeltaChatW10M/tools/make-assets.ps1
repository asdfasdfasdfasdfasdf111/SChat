# Builds the PNG assets the appx manifest needs from the app icon (tools\app-icon.png):
# the Start tiles, the app-list icon, the store/installer logo and the splash screen are
# all resized from that one picture, so the app shows the same icon everywhere. The lock-
# screen badge is the exception: it must be a white-on-transparent glyph, so it is drawn.
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot '..\src\DeltaChat.W10M\Assets'
$null = New-Item -ItemType Directory -Force -Path $out
$iconPath = Join-Path $PSScriptRoot 'app-icon.png'

$splashBg = [System.Drawing.Color]::FromArgb(0xFF, 0x21, 0x8F, 0x8F)   # #218F8F, as in the manifest

# Draws the icon, scaled to fit, centred on a canvas of the given size and background
# (Transparent for tiles; the teal for the splash). Square targets fill completely.
function FromIcon([int]$w, [int]$h, [string]$path, $bg) {
    $src = [System.Drawing.Image]::FromFile($iconPath)
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear($bg)
    # Fit the (square) icon inside the canvas, keeping its aspect ratio.
    $scale = [Math]::Min($w / $src.Width, $h / $src.Height)
    $dw = [int]($src.Width * $scale); $dh = [int]($src.Height * $scale)
    $dx = [int](($w - $dw) / 2); $dy = [int](($h - $dh) / 2)
    $g.DrawImage($src, $dx, $dy, $dw, $dh)
    $g.Dispose()
    $bmp.Save((Join-Path $out $path), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose(); $src.Dispose()
    Write-Host "  $path  ${w}x${h}"
}

# The lock-screen badge: a white delta-in-a-bubble on transparent, per the badge rules.
function RenderBadge([int]$w, [int]$h, [string]$path) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = [Math]::Min($w, $h) / 32.0 * 0.74
    $g.TranslateTransform(($w - 32 * $s) / 2, ($h - 32 * $s) / 2)
    $g.ScaleTransform($s, $s)
    $body = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $gp = New-Object System.Drawing.Drawing2D.GraphicsPath
    $gp.AddArc(2, 3, 8, 8, 180, 90)
    $gp.AddArc(22, 3, 8, 8, 270, 90)
    $gp.AddArc(22, 17, 8, 8, 0, 90)
    $gp.AddLine(12, 25, 6, 30)
    $gp.AddLine(6, 30, 7, 25)
    $gp.AddArc(2, 17, 8, 8, 90, 90)
    $gp.CloseFigure()
    $g.FillPath($body, $gp)
    $cut = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::Transparent)
    $g.CompositingMode = 'SourceCopy'
    $tri = @(
        (New-Object System.Drawing.PointF 16, 7.5),
        (New-Object System.Drawing.PointF 23.5, 20.5),
        (New-Object System.Drawing.PointF 8.5, 20.5))
    $g.FillPolygon($cut, $tri)
    $body.Dispose(); $cut.Dispose(); $gp.Dispose(); $g.Dispose()
    $bmp.Save((Join-Path $out $path), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "  $path  ${w}x${h}"
}

$transparent = [System.Drawing.Color]::Transparent

Write-Host 'DeltaChat assets from app-icon.png:'
FromIcon 150 150 'Square150x150Logo.png' $transparent
FromIcon 71  71  'Square71x71Logo.png'   $transparent
FromIcon 44  44  'Square44x44Logo.png'   $transparent
FromIcon 24  24  'Square44x44Logo.targetsize-24_altform-unplated.png' $transparent
FromIcon 310 150 'Wide310x150Logo.png'   $transparent
FromIcon 50  50  'StoreLogo.png'         $transparent
FromIcon 620 300 'SplashScreen.png'      $splashBg
RenderBadge 24 24 'BadgeLogo.png'
Write-Host 'Done.'
