param([string]$Out, [int]$Size = 1024, [switch]$Opaque)
# ChocoboPilot logo: the Pilot family frame (gold crescents + four-point guiding star) around a
# stylised chocobo head in profile: S-curved neck (FatePilot's swirl), swept-back crest feathers,
# cream beak and eye, and cream speed sweeps at the base.
Add-Type -AssemblyName System.Drawing
$s = $Size / 1024.0
$bmp = New-Object System.Drawing.Bitmap $Size, $Size
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
if ($Opaque) { $g.Clear([System.Drawing.Color]::White) } else { $g.Clear([System.Drawing.Color]::Transparent) }
$gold  = [System.Drawing.Color]::FromArgb(255, 211, 170, 106)
$cream = [System.Drawing.Color]::FromArgb(255, 236, 222, 196)
$goldB = New-Object System.Drawing.SolidBrush $gold
$creamB = New-Object System.Drawing.SolidBrush $cream
function P([double]$x, [double]$y) { New-Object System.Drawing.PointF ([float]($x * $s)), ([float]($y * $s)) }
function Fill-Path($brush, [scriptblock]$build) { $p = New-Object System.Drawing.Drawing2D.GraphicsPath; & $build $p; $p.CloseFigure(); $g.FillPath($brush, $p); $p.Dispose() }
function Fill-Poly($brush, $pts) { $g.FillPolygon($brush, [System.Drawing.PointF[]]$pts) }
function Bez($p0, $p1, $p2, $p3, [double]$t) { $u = 1 - $t; @(($u*$u*$u*$p0[0] + 3*$u*$u*$t*$p1[0] + 3*$u*$t*$t*$p2[0] + $t*$t*$t*$p3[0]), ($u*$u*$u*$p0[1] + 3*$u*$u*$t*$p1[1] + 3*$u*$t*$t*$p2[1] + $t*$t*$t*$p3[1])) }

# Tapered crescent: arc of a circle whose thickness grows from 0 at both tips to $max in the middle.
function Crescent([double]$cx, [double]$cy, [double]$r, [double]$a0, [double]$a1, [double]$max) {
  $outer = @(); $inner = @(); $n = 90
  for ($i = 0; $i -le $n; $i++) {
    $f = $i / $n; $a = ($a0 + ($a1 - $a0) * $f) * [Math]::PI / 180
    $t = $max * [Math]::Pow([Math]::Sin([Math]::PI * $f), 1.3)
    $outer += P ($cx + $r * [Math]::Cos($a)) ($cy + $r * [Math]::Sin($a))
    $inner += P ($cx + ($r - $t) * [Math]::Cos($a)) ($cy + ($r - $t) * [Math]::Sin($a))
  }
  [array]::Reverse($inner); Fill-Poly $goldB ($outer + $inner)
}

# A stroke along chained Bezier segments whose width goes from $w0 at the start to $w1 at the end.
function Taper($brush, $segs, [double]$w0, [double]$w1, [double]$power = 1.0) {
  $center = @()
  foreach ($sg in $segs) { for ($i = 0; $i -lt 40; $i++) { $center += ,(Bez $sg[0] $sg[1] $sg[2] $sg[3] ($i / 40)) } }
  $center += ,$segs[-1][3]
  $left = @(); $right = @(); $n = $center.Count
  for ($i = 0; $i -lt $n; $i++) {
    $a = $center[[Math]::Max(0, $i - 1)]; $b = $center[[Math]::Min($n - 1, $i + 1)]
    $dx = $b[0] - $a[0]; $dy = $b[1] - $a[1]; $len = [Math]::Sqrt($dx*$dx + $dy*$dy); if ($len -eq 0) { $len = 1 }
    $nx = -$dy / $len; $ny = $dx / $len
    $f = $i / ($n - 1); $w = $w1 + ($w0 - $w1) * [Math]::Pow(1 - $f, $power)
    $left += P ($center[$i][0] + $nx * $w / 2) ($center[$i][1] + $ny * $w / 2)
    $right += P ($center[$i][0] - $nx * $w / 2) ($center[$i][1] - $ny * $w / 2)
  }
  [array]::Reverse($right); Fill-Poly $brush ($left + $right)
}

Crescent 512 610 400 128 238 58
Crescent 512 610 400 -58 52 58

# Four-point guiding star, gold rim with cream heart.
function Star($brush, [double]$c, [double]$cy, [double]$r, [double]$w, [double]$k) {
  Fill-Path $brush { param($p)
    $p.AddBezier((P $c ($cy - $r)), (P ($c + $k) ($cy - $w)), (P ($c + $w) ($cy - $k)), (P ($c + $r * .95) $cy))
    $p.AddBezier((P ($c + $r * .95) $cy), (P ($c + $w) ($cy + $k)), (P ($c + $k) ($cy + $w)), (P $c ($cy + $r)))
    $p.AddBezier((P $c ($cy + $r)), (P ($c - $k) ($cy + $w)), (P ($c - $w) ($cy + $k)), (P ($c - $r * .95) $cy))
    $p.AddBezier((P ($c - $r * .95) $cy), (P ($c - $w) ($cy - $k)), (P ($c - $k) ($cy - $w)), (P $c ($cy - $r))) }
}
Star $goldB 512 150 118 30 8
Star $creamB 512 150 88 20 5

# Speed sweeps at the base: cream, both trailing to the left (the bird runs right).
Fill-Path $creamB { param($p)
  $p.AddBezier((P 190 760), (P 320 735), (P 430 760), (P 500 830))
  $p.AddBezier((P 500 830), (P 410 795), (P 300 778), (P 190 760)) }
Fill-Path $creamB { param($p)
  $p.AddBezier((P 230 840), (P 340 820), (P 440 845), (P 505 905))
  $p.AddBezier((P 505 905), (P 420 875), (P 330 860), (P 230 840)) }

# Crest first, so the head covers the feather roots: three flame-like feathers swept back from
# behind the crown, tips curling upward; the lowest one cream.
Taper $goldB @(,@(@(590, 405), @(480, 330), @(390, 330), @(335, 252))) 80 0 0.75
Taper $goldB @(,@(@(585, 420), @(460, 380), @(365, 395), @(298, 330))) 72 0 0.75
Taper $creamB @(,@(@(580, 440), @(460, 440), @(385, 470), @(318, 436))) 54 0 0.75

# Neck: bows back, then reaches forward into the head; thick at the base.
Taper $goldB @(,@(@(510, 985), @(400, 840), @(420, 630), @(550, 440))) 96 76 1.0

# Head: big and round, the way chocobos are drawn.
$g.FillEllipse($goldB, [float](462 * $s), [float](330 * $s), [float](196 * $s), [float](180 * $s))

# Beak: cream, short and stout, pointing right and a little down.
Fill-Path $creamB { param($p)
  $p.AddBezier((P 625 382), (P 690 385), (P 745 405), (P 790 440))
  $p.AddBezier((P 790 440), (P 740 462), (P 685 474), (P 630 470))
  $p.AddBezier((P 630 470), (P 650 445), (P 650 405), (P 625 382)) }
# Gold line where the beak closes.
$pen = New-Object System.Drawing.Pen $gold, ([float](8 * $s)); $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
$g.DrawBezier($pen, (P 650 432), (P 690 434), (P 730 437), (P 768 444))
$pen.Dispose()

# Eye: cream with a gold pupil looking ahead.
$g.FillEllipse($creamB, [float](563 * $s), [float](372 * $s), [float](40 * $s), [float](40 * $s))
$g.FillEllipse($goldB, [float](580 * $s), [float](383 * $s), [float](17 * $s), [float](17 * $s))

$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
"saved $Out"
