<#
  zAlixoBattery ikonu (src\zalixo.ico) üretir: mor-mavi geçişli yuvarlak kare üzerinde beyaz pil,
  nane yeşili dolgu ve büyük boyutlarda şimşek. 16-256 px arası her boyut ayrı çizilir.
  Kullanım: powershell -ExecutionPolicy Bypass -File ikon-olustur.ps1
#>
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function New-RoundPath([System.Drawing.RectangleF]$r, [float]$rad) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min($rad * 2, [Math]::Min($r.Width, $r.Height))
    $p.AddArc($r.X, $r.Y, $d, $d, 180, 90)
    $p.AddArc($r.Right - $d, $r.Y, $d, $d, 270, 90)
    $p.AddArc($r.Right - $d, $r.Bottom - $d, $d, $d, 0, 90)
    $p.AddArc($r.X, $r.Bottom - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap([int]$n) {
    $bmp = New-Object System.Drawing.Bitmap $n, $n, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([System.Drawing.Color]::Transparent)
    $s = $n / 256.0

    # zemin: yuvarlak kare, uygulamanın vurgu renkleri
    $pad = [Math]::Max(0.5, 8 * $s)
    $tile = New-Object System.Drawing.RectangleF $pad, $pad, ($n - 2 * $pad), ($n - 2 * $pad)
    $tp = New-RoundPath $tile (56 * $s)
    $gb = New-Object System.Drawing.Drawing2D.LinearGradientBrush $tile, ([System.Drawing.Color]::FromArgb(110, 140, 255)), ([System.Drawing.Color]::FromArgb(160, 120, 255)), 45.0
    $g.FillPath($gb, $tp)
    if ($n -ge 32) {   # üstte hafif parlaklık
        $hl = New-Object System.Drawing.RectangleF $tile.X, $tile.Y, $tile.Width, ($tile.Height * 0.5)
        $hb = New-Object System.Drawing.Drawing2D.LinearGradientBrush $hl, ([System.Drawing.Color]::FromArgb(40, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255)), 90.0
        $g.SetClip($tp); $g.FillRectangle($hb, $hl); $g.ResetClip()
    }

    # pil gövdesi (küçük boyutta daha kalın ve iri)
    $small = $n -le 24
    $bw = if ($small) { 196 * $s } else { 168 * $s }
    $bh = if ($small) { 118 * $s } else { 100 * $s }
    $bx = ($n - $bw) / 2 - 8 * $s; $by = ($n - $bh) / 2
    $body = New-Object System.Drawing.RectangleF $bx, $by, $bw, $bh
    $stroke = if ($small) { [Math]::Max(1.4, 22 * $s) } else { 14 * $s }
    $white = [System.Drawing.Color]::White
    $pen = New-Object System.Drawing.Pen $white, $stroke
    $bp = New-RoundPath $body (24 * $s)
    $g.DrawPath($pen, $bp)
    $capW = if ($small) { 22 * $s } else { 16 * $s }
    $cap = New-Object System.Drawing.RectangleF ($body.Right + $stroke / 2 + 2 * $s), ($by + $bh * 0.3), $capW, ($bh * 0.4)
    $g.FillPath((New-Object System.Drawing.SolidBrush $white), (New-RoundPath $cap (6 * $s)))

    # dolgu: %70 nane yeşili
    $in = $stroke / 2 + [Math]::Max(1, 12 * $s)
    if ($small) { $in = $stroke / 2 + [Math]::Max(1, 10 * $s) }
    $inner = New-Object System.Drawing.RectangleF ($bx + $in), ($by + $in), ($bw - 2 * $in), ($bh - 2 * $in)
    $fill = New-Object System.Drawing.RectangleF $inner.X, $inner.Y, ($inner.Width * 0.7), $inner.Height
    $fb = New-Object System.Drawing.Drawing2D.LinearGradientBrush $inner, ([System.Drawing.Color]::FromArgb(110, 240, 190)), ([System.Drawing.Color]::FromArgb(40, 190, 140)), 90.0
    $g.FillPath($fb, (New-RoundPath $fill (12 * $s)))

    # şimşek (48 px ve üstü)
    if ($n -ge 48) {
        $cx = $body.X + $body.Width / 2; $cy = $body.Y + $body.Height / 2
        $pts = [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF ($cx + 6 * $s), ($cy - 38 * $s)),
            (New-Object System.Drawing.PointF ($cx - 18 * $s), ($cy + 6 * $s)),
            (New-Object System.Drawing.PointF ($cx - 2 * $s), ($cy + 6 * $s)),
            (New-Object System.Drawing.PointF ($cx - 6 * $s), ($cy + 38 * $s)),
            (New-Object System.Drawing.PointF ($cx + 18 * $s), ($cy - 6 * $s)),
            (New-Object System.Drawing.PointF ($cx + 2 * $s), ($cy - 6 * $s)))
        $g.FillPolygon((New-Object System.Drawing.SolidBrush $white), $pts)
        $g.DrawPolygon((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(70, 30, 40, 90)), ([Math]::Max(1, 3 * $s))), $pts)
    }
    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @()
foreach ($n in $sizes) {
    $ms = New-Object System.IO.MemoryStream
    (New-IconBitmap $n).Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
}

# ICO dosyası: başlık + dizin + PNG verileri
$out = Join-Path $PSScriptRoot 'src\zalixo.ico'
$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $n = $sizes[$i]; $len = $pngs[$i].Length
    $w.Write([byte]($(if ($n -ge 256) { 0 } else { $n }))); $w.Write([byte]($(if ($n -ge 256) { 0 } else { $n })))
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()

# önizleme
$prev = New-Object System.Drawing.Bitmap 560, 280
$g = [System.Drawing.Graphics]::FromImage($prev); $g.Clear([System.Drawing.Color]::FromArgb(32, 32, 32))
$x = 10
foreach ($n in 16, 24, 32, 48, 64, 128) { $g.DrawImage((New-IconBitmap $n), $x, (140 - $n / 2), $n, $n); $x += $n + 14 }
$g.DrawImage((New-IconBitmap 256), 300, 12, 256, 256)
$g.Dispose()
$prev.Save((Join-Path $PSScriptRoot 'src\ikon-onizleme.png'))
Write-Host "Oluşturuldu: $out"
