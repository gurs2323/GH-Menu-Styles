# Draws original look-alike GHLarp themes for games GHLarp has no theme for:
#   "RB4 Style" (Rock Band 4) and "GHL Style" (Guitar Hero Live).
# Every note, fret and sustain image is drawn here with GDI+; nothing is taken from the games.
# Hit effects come from GHLarp's own GH3 theme (each theme falls back to it; GH Live's flares are a blue recolour made
# on this PC), so GHLarp must be installed. Nothing from another theme is copied.
# Run with Windows PowerShell 5.1:  powershell -File make-themes.ps1 [-Themes "C:\...\ghlarp\themes"]
param([string]$Themes = "$env:USERPROFILE\Documents\Clone Hero 6161\ghlarp\themes",
  [string]$Highways = (Join-Path ([Environment]::GetFolderPath("MyDocuments")) "Clone Hero\Custom\Highways"))
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = "Stop"
$gh3 = Join-Path $Themes "GH3"
if (-not (Test-Path "$gh3\FX\note_hit.png")) { throw "GHLarp's GH3 theme not found in $Themes" }
$settings = @"
[theme]
fallback=GH3

[presentation]
highway_layout=gh3
hud_style=gh3
flame_style=gh3
sustain_mapping=tail
beat_line_pivot=0.421875

[notes]
scale=1.25
star_scale=1
pivot=0.25
star_pivot=0.25
open_pivot=0.5
normal_fps=1
hopo_fps=1

[fret]
scale=1.5
show_lift=false
lift_limit=9
"@

# ---------- helpers ----------
function C([string]$hex, [int]$a = 255) { $c = [Drawing.ColorTranslator]::FromHtml($hex); [Drawing.Color]::FromArgb($a, $c.R, $c.G, $c.B) }
function Mix($c, [double]$f, $to) { # move colour c toward colour 'to' by f (0..1)
  [Drawing.Color]::FromArgb($c.A, [int]($c.R + ($to.R - $c.R) * $f), [int]($c.G + ($to.G - $c.G) * $f), [int]($c.B + ($to.B - $c.B) * $f)) }
function Light($c, $f) { Mix $c $f ([Drawing.Color]::White) }
function Dark($c, $f) { Mix $c $f ([Drawing.Color]::Black) }
function Alpha($c, [int]$a) { [Drawing.Color]::FromArgb($a, $c.R, $c.G, $c.B) }
function Canvas([int]$w, [int]$h) {
  $b = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = "AntiAlias"; $g.PixelOffsetMode = "HighQuality"; $g.Clear([Drawing.Color]::Transparent)
  return @{ B = $b; G = $g } }
function Save($cv, [string]$path) {
  New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
  $cv.G.Dispose(); $cv.B.Save($path, [Drawing.Imaging.ImageFormat]::Png); $cv.B.Dispose() }
function RRect([double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
  $p = New-Object Drawing.Drawing2D.GraphicsPath; $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
  $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90); $p.CloseFigure(); return $p }
function VGrad([double]$y, [double]$h, $cols) { # vertical gradient through evenly spaced colours
  $br = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.PointF 0, ($y - 1)), (New-Object Drawing.PointF 0, ($y + $h + 1)), $cols[0], $cols[-1])
  $cb = New-Object Drawing.Drawing2D.ColorBlend $cols.Count; $cb.Colors = $cols
  $cb.Positions = [single[]](0..($cols.Count - 1) | % { $_ / ($cols.Count - 1) }); $br.InterpolationColors = $cb; return $br }
function Glow($g, $path, $col, [int]$width, [int]$steps = 4) { # soft outer glow: wide faint strokes under the shape
  for ($i = $steps; $i -ge 1; $i--) { $pen = New-Object Drawing.Pen ((Alpha $col ([int]($col.A / ($i + 1)))), ($width * $i / $steps)); $pen.LineJoin = "Round"; $g.DrawPath($pen, $path); $pen.Dispose() } }
function Pen($col, [double]$w) { $p = New-Object Drawing.Pen $col, $w; $p.LineJoin = "Round"; return $p }

$lanes = [ordered]@{ green = "#2FCB3A"; red = "#E52B2B"; yellow = "#F3CF1A"; blue = "#2A7EF0"; orange = "#F2861A" }
$white = [Drawing.Color]::White

function Sustain([string]$path, $col, [int]$w, [int]$h, [double]$core, [double]$body, [int]$bodyA, [int]$coreA) {
  # tail-mapped: bright at the bottom (the note end), easing off toward the far end
  $cv = Canvas $w $h; $g = $cv.G; $cx = $w / 2
  for ($s = 5; $s -ge 1; $s--) {
    $ww = $body * (1 + ($s - 1) * 0.45); $a = [int]($bodyA / ($s * 1.6))
    $g.FillRectangle((VGrad 0 $h @((Alpha $col ([int]($a * 0.35))), (Alpha $col $a))), [single]($cx - $ww / 2), 0, [single]$ww, $h) }
  $g.FillRectangle((VGrad 0 $h @((Alpha $col ([int]($bodyA * 0.45))), (Alpha $col $bodyA))), [single]($cx - $body / 2), 0, [single]$body, $h)
  $g.FillRectangle((VGrad 0 $h @((Alpha (Light $col 0.7) ([int]($coreA * 0.4))), (Alpha (Light $col 0.85) $coreA))), [single]($cx - $core / 2), 0, [single]$core, $h)
  Save $cv $path }

# ---------- Rock Band 4 style ----------
function RBGem($g, $col, [string]$kind) {
  # kind: normal | hopo | tap | star | sp (overdrive active) ; star/sp tint the face silver/white
  $hopo = $kind -match 'hopo|tap'; $W = if ($hopo) { 80 } else { 98 }; $x = 64 - $W / 2; $y = 22; $H = 24; $D = 8
  $face = switch -regex ($kind) { 'star' { C "#E9EEF3" } 'sp' { C "#C9F3FF" } default { $col } }
  $edge = if ($kind -match 'star|sp') { $col } else { Dark $col 0.35 }
  $sideP = RRect $x ($y + $D) $W $H 9; $g.FillPath((New-Object Drawing.SolidBrush (Dark $face 0.62)), $sideP)
  $g.FillPath((New-Object Drawing.SolidBrush (C "#000000" 70)), (RRect ($x + 2) ($y + $D + 4) ($W - 4) $H 9))
  $faceP = RRect $x $y $W $H 9
  $fa = if ($kind -match 'tap') { 120 } else { 255 }
  $g.FillPath((VGrad $y $H @((Alpha (Light $face 0.55) $fa), (Alpha $face $fa), (Alpha (Dark $face 0.28) $fa))), $faceP)
  $g.SetClip($faceP)
  $capB = New-Object Drawing.SolidBrush (Dark $edge 0.15)
  $g.FillRectangle($capB, [single]$x, [single]$y, 9, $H); $g.FillRectangle($capB, [single]($x + $W - 9), [single]$y, 9, $H)
  if ($hopo) { $g.FillRectangle((VGrad $y 11 @((C "#FFFFFF" 250), (C "#F2F2F2" 230))), [single]($x + 9), [single]$y, [single]($W - 18), 11) } # HOPOs: white top
  $g.FillPath((New-Object Drawing.SolidBrush (C "#FFFFFF" 120)), (RRect ($x + 12) ($y + 3) ($W - 24) 4 2))
  $g.ResetClip()
  $g.DrawPath((Pen (Alpha (Dark $face 0.55) 220) 1.6), $faceP)
  if ($kind -match 'tap') { $g.DrawPath((Pen (Light $col 0.4) 3), $faceP) }
  if ($kind -eq 'sp') { Glow $g $faceP (C "#8FE6FF" 200) 12 }
}
function RBFret($g, $col, [string]$state) {
  $x = 18; $y = 24; $W = 92; $H = 26
  $p = RRect $x ($y + 6) $W $H 7; $g.FillPath((New-Object Drawing.SolidBrush (C "#0B0D10" 230)), $p)
  $top = RRect $x $y $W $H 7
  switch ($state) {
    'head' { $g.FillPath((VGrad $y $H @((C "#3A3F46"), (C "#1B1E23"))), $top); $g.DrawPath((Pen $col 4), (RRect ($x + 5) ($y + 4) ($W - 10) ($H - 8) 5)) }
    'lit'  { Glow $g $top (Alpha (Light $col 0.3) 220) 16; $g.FillPath((VGrad $y $H @((Light $col 0.65), (Light $col 0.15))), $top); $g.DrawPath((Pen (C "#FFFFFF" 230) 2.5), (RRect ($x + 5) ($y + 4) ($W - 10) ($H - 8) 5)) }
    'down' { $g.FillPath((VGrad $y $H @($col, (Dark $col 0.35))), $top); $g.DrawPath((Pen (Light $col 0.45) 3), (RRect ($x + 5) ($y + 4) ($W - 10) ($H - 8) 5)) }
  }
  $g.DrawPath((Pen (C "#C9CED6" 200) 1.5), $top)
}

# ---------- Guitar Hero Live style ----------
function PickPath([double]$cx, [double]$y, [double]$W, [double]$H) { # rounded guitar-pick outline, point toward the player
  $p = New-Object Drawing.Drawing2D.GraphicsPath; $l = $cx - $W / 2; $r = $cx + $W / 2
  $p.AddBezier($l, ($y + $H * 0.32), $l, ($y - 2), $r, ($y - 2), $r, ($y + $H * 0.32))
  $p.AddBezier($r, ($y + $H * 0.32), $r, ($y + $H * 0.66), ($cx + $W * 0.13), ($y + $H), $cx, ($y + $H))
  $p.AddBezier($cx, ($y + $H), ($cx - $W * 0.13), ($y + $H), $l, ($y + $H * 0.66), $l, ($y + $H * 0.32))
  $p.CloseFigure(); return $p }
function GHLGem($g, $col, [string]$kind) {
  $W = if ($kind -match 'hopo|tap') { 74 } else { 84 }; $y = 14; $H = 42
  $p = PickPath 64 $y $W $H; $side = PickPath 64 ($y + 5) $W $H
  switch -regex ($kind) {
    '^(normal|hopo)$' {
      $g.FillPath((New-Object Drawing.SolidBrush (C "#050607" 230)), $side)
      Glow $g $p (Alpha $col 150) 14
      if ($kind -eq 'hopo') { $g.FillPath((New-Object Drawing.SolidBrush (Alpha (Dark $col 0.55) 200)), $p); $g.DrawPath((Pen (C "#FFFFFF" 245) 4), $p) }
      else { $g.FillPath((VGrad $y $H @((C "#454B54"), (C "#1C1F24"), (C "#0B0C0F"))), $p); $g.DrawPath((Pen $col 5), $p) }
      $g.FillPath((New-Object Drawing.SolidBrush (C "#FFFFFF" 225)), (RRect 52 ($y + 12) 24 6 3)) }
    'tap' {
      Glow $g $p (Alpha $col 170) 16; $g.FillPath((New-Object Drawing.SolidBrush (Alpha $col 55)), $p)
      $g.DrawPath((Pen (Light $col 0.55) 4), $p); $g.DrawPath((Pen (C "#FFFFFF" 200) 1.5), (PickPath 64 ($y + 6) ($W - 16) ($H - 13))) }
    'star' { # notes in a Hero Power phrase: white body, lane-coloured edge
      $g.FillPath((New-Object Drawing.SolidBrush (C "#6E8CA8" 230)), $side); Glow $g $p (C "#9AD8FF" 190) 18
      $g.FillPath((VGrad $y $H @((C "#FFFFFF"), (C "#DDEBFA"), (C "#A9C6E6"))), $p)
      $g.DrawPath((Pen $col 4), $p); $g.FillPath((New-Object Drawing.SolidBrush (Alpha (Dark $col 0.2) 230)), (RRect 52 ($y + 12) 24 6 3)) }
    'sp' { # Hero Power active
      $g.FillPath((New-Object Drawing.SolidBrush (C "#3C7FB8" 220)), $side); Glow $g $p (C "#7FD0FF" 230) 22
      $g.FillPath((VGrad $y $H @((C "#FFFFFF"), (C "#C8EEFF"), (C "#7FC8F5"))), $p)
      $g.DrawPath((Pen (C "#FFFFFF") 3), $p) }
  }
}
function GHLFret($g, $col, [string]$state) {
  $p = PickPath 64 16 80 40
  switch ($state) {
    'head' { $g.FillPath((New-Object Drawing.SolidBrush (C "#000000" 110)), $p); $g.DrawPath((Pen (Alpha $col 230) 3.5), $p); $g.DrawPath((Pen (C "#FFFFFF" 110) 1.2), (PickPath 64 22 66 30)) }
    'lit'  { Glow $g $p (Alpha (Light $col 0.3) 230) 22; $g.FillPath((VGrad 16 40 @((Light $col 0.75), (Light $col 0.2))), $p); $g.DrawPath((Pen (C "#FFFFFF") 3), $p) }
    'down' { $g.FillPath((New-Object Drawing.SolidBrush (Alpha (Dark $col 0.2) 200)), $p); $g.DrawPath((Pen (Light $col 0.5) 3), $p) }
  }
}

# ---------- GHTV look (GH Live as in its TV mode): black picks with a white rim and pick icon, cyan Hero Power ----------
$cyan = C "#2CD5F2"
function GHTVGem($g, $col, [string]$kind) { # lane colour is ignored on purpose: GH Live's notes are not colour-coded
  # GH Live's picks are nearly as tall as they are wide; the canvas is 128x64, so use its full height
  $W = 68; $y = 3; $H = 55; $p = PickPath 64 $y $W $H; $side = PickPath 64 ($y + 4) $W $H; $inner = PickPath 64 ($y + 6) ($W - 16) ($H - 15)
  $icon = PickPath 64 ($y + 16) 26 21
  switch -regex ($kind) {
    '^(normal|hopo|tap)$' {
      $g.FillPath((New-Object Drawing.SolidBrush (C "#000000" 190)), $side)
      if ($kind -ne 'normal') { Glow $g $p (C "#FFFFFF" 200) 16 }                 # hammer-ons/taps: white halo
      $fill = if ($kind -eq 'tap') { VGrad $y $H @((C "#1E2126" 120), (C "#050607" 120)) } else { VGrad $y $H @((C "#3A3E45"), (C "#15171B"), (C "#050607")) }
      $g.FillPath($fill, $p); $g.DrawPath((Pen (C "#F4F6F8") 4), $p)
      $g.DrawPath((Pen (C "#FFFFFF" 235) 2.4), $icon) }
    '^(star|sp)$' { # Hero Power notes: thick silver-white rim, dark slate face, round cyan badge with a white bolt
      $hot = $kind -eq 'sp'
      $g.FillPath((New-Object Drawing.SolidBrush (C "#000000" 180)), $side)
      Glow $g $p $(if ($hot) { Alpha $cyan 240 } else { C "#FFFFFF" 150 }) $(if ($hot) { 24 } else { 12 })
      $g.FillPath((VGrad $y $H @((C "#FFFFFF"), (C "#D9E1E7"), (C "#9FAAB4"))), $p)            # rim
      # the whole face is cyan (brighter while Hero Power is on), with a big white bolt
      $g.FillPath((VGrad ($y + 6) ($H - 15) $(if ($hot) { @((C "#D6FBFF"), (C "#5FE3F7"), (C "#1AA9CF")) } else { @((C "#9DEFFC"), $cyan, (C "#0E7FA3")) })), $inner)
      $g.DrawPath((Pen (C "#FFFFFF" 170) 1.5), $inner)
      $bt = Bolt 64 ($y + 11) 16 28; Glow $g $bt (C "#FFFFFF" 160) 6
      $g.FillPath((New-Object Drawing.SolidBrush (C "#FFFFFF")), $bt); $g.DrawPath((Pen (C "#0B6F8C" 220) 1.2), $bt) }
  }
}function Bolt([double]$cx, [double]$y, [double]$w, [double]$h) { # lightning bolt, w wide and h tall, top centre at (cx, y)
  $pts = @(@(0.15, 0), @(0.75, 0), @(0.42, 0.42), @(0.9, 0.42), @(-0.05, 1), @(0.25, 0.55), @(-0.2, 0.55)) |
    % { New-Object Drawing.PointF ([single]($cx + ($_[0] - 0.35) * $w * 1.4)), ([single]($y + $_[1] * $h)) }
  $p = New-Object Drawing.Drawing2D.GraphicsPath; $p.AddPolygon([Drawing.PointF[]]$pts); return $p
}
# Star power hit burst (GHLarp's FX\note_hit_blue.png): a 4x4 sheet of 128x256 frames drawn additively on black, the
# strike line at y 213 in each frame. GH Live's Hero Power hit is a ball of blue-white fire rising off the bar.
function HeroHit([string]$path) {
  $cv = Canvas 512 1024; $g = $cv.G; $g.Clear([Drawing.Color]::Black); $frames = 7
  $rnd = New-Object Random 5
  for ($i = 0; $i -lt $frames; $i++) {
    $ox = ($i % 4) * 128; $oy = [Math]::Floor($i / 4) * 256; $t = $i / ($frames - 1); $fade = 1 - $t * 0.85
    $g.SetClip((New-Object Drawing.Rectangle $ox, $oy, 128, 256))
    $cy = $oy + 213; $cx = $ox + 64
    # tall flame column, growing then thinning
    $hgt = 70 + 80 * [Math]::Sin([Math]::Min(1, $t * 1.6) * [Math]::PI / 2); $wid = 74 - 26 * $t
    for ($k = 0; $k -lt 5; $k++) { # a few overlapping tongues
      $dx = ($rnd.NextDouble() - 0.5) * 22; $hh = $hgt * (0.65 + 0.35 * $rnd.NextDouble()); $ww = $wid * (0.45 + 0.25 * $rnd.NextDouble())
      $e = New-Object Drawing.Drawing2D.GraphicsPath; $e.AddEllipse([single]($cx + $dx - $ww / 2), [single]($cy - $hh), [single]$ww, [single]($hh * 1.25))
      $pg = New-Object Drawing.Drawing2D.PathGradientBrush($e); $pg.CenterPoint = New-Object Drawing.PointF ([single]($cx + $dx)), ([single]($cy - 4))
      $bl = New-Object Drawing.Drawing2D.ColorBlend 4
      $bl.Colors = [Drawing.Color[]]@((C "#0A3CFF" 0), (C "#1E6BFF" ([int](150 * $fade))), (C "#57C8FF" ([int](210 * $fade))), (C "#E8FBFF" ([int](235 * $fade))))
      $bl.Positions = [single[]]@(0, 0.4, 0.75, 1); $pg.InterpolationColors = $bl; $g.FillPath($pg, $e) }
    # bright orb on the bar
    $r = 34 - 14 * $t; $o = New-Object Drawing.Drawing2D.GraphicsPath; $o.AddEllipse([single]($cx - $r * 1.3), [single]($cy - $r * 0.8), [single]($r * 2.6), [single]($r * 1.6))
    $po = New-Object Drawing.Drawing2D.PathGradientBrush($o); $po.CenterColor = C "#FFFFFF" ([int](255 * $fade)); $po.SurroundColors = [Drawing.Color[]]@((C "#2C8CFF" 0)); $g.FillPath($po, $o)
    # sparks
    for ($k = 0; $k -lt 6; $k++) { $sx = $cx + ($rnd.NextDouble() - 0.5) * 80; $sy = $cy - 20 - $rnd.NextDouble() * $hgt; $sr = 1.5 + $rnd.NextDouble() * 2
      $g.FillEllipse((New-Object Drawing.SolidBrush (C "#CFF6FF" ([int](220 * $fade)))), [single]($sx - $sr), [single]($sy - $sr), [single]($sr * 2), [single]($sr * 2)) }
    $g.ResetClip() }
  Save $cv $path }
function GHTVFret($g, $col, [string]$state) { # one lane's piece of the silver strike bar; side by side they make one bar
  $y = 31; $h = 12
  if ($state -eq 'lit') { # hit: a soft cyan flare rising from the bar (no hard edges)
    $g.SetClip((New-Object Drawing.Rectangle 0, 0, 128, ($y + 3)))
    $e = New-Object Drawing.Drawing2D.GraphicsPath; $e.AddEllipse(8, -6, 112, (2 * ($y + 3) + 12) - 0)
    $pg = New-Object Drawing.Drawing2D.PathGradientBrush($e)
    $pg.CenterPoint = New-Object Drawing.PointF 64, ($y + 3)
    $blend = New-Object Drawing.Drawing2D.ColorBlend 4   # edge -> centre: clear, cyan, light cyan, near white
    $blend.Colors = [Drawing.Color[]]@((Alpha $cyan 0), (Alpha $cyan 150), (C "#8FEFFF" 215), (C "#E6FCFF" 240))
    $blend.Positions = [single[]]@(0, 0.45, 0.8, 1)
    $pg.InterpolationColors = $blend
    $g.FillPath($pg, $e)
    $core = New-Object Drawing.Drawing2D.GraphicsPath; $core.AddEllipse(30, ($y - 10), 68, 26)   # brighter core right on the bar
    $pc = New-Object Drawing.Drawing2D.PathGradientBrush($core); $pc.CenterColor = C "#FFFFFF" 220; $pc.SurroundColors = [Drawing.Color[]]@((Alpha $cyan 0))
    $g.FillPath($pc, $core)
    $g.ResetClip() }
  $g.FillRectangle((VGrad $y $h @((C "#F2F4F6"), (C "#9AA2AC"), (C "#5E6670"), (C "#C9CED4"))), 2, $y, 124, $h)
  $slot = switch ($state) { 'lit' { VGrad ($y + 3) 6 @((C "#FFFFFF"), $cyan) } 'down' { VGrad ($y + 3) 6 @((C "#DDE3E8"), (C "#9AA6B0")) } default { VGrad ($y + 3) 6 @((C "#0E1013"), (C "#2A2E34")) } }
  $g.FillRectangle($slot, 16, ($y + 3), 96, 6)
  $g.FillRectangle((New-Object Drawing.SolidBrush (C "#000000" 120)), 2, ($y + $h), 124, 3)
}

function OpenBar([string]$path, $col, [string]$style, [string]$kind) {
  $cv = Canvas 512 64; $g = $cv.G
  $face = switch ($kind) { 'star' { C "#EEF3F8" } 'sp' { C "#C9F3FF" } default { $col } }
  if ($style -like 'ghl*') { $p = RRect 24 30 464 12 6; Glow $g $p (Alpha $(if ($kind -eq 'normal') { $col } else { C "#8FD8FF" }) 200) 18; $g.FillPath((VGrad 30 12 @((Light $face 0.6), $face)), $p); $g.DrawPath((Pen (C "#FFFFFF" 230) 2), $p) }
  else { $g.FillPath((New-Object Drawing.SolidBrush (Dark $face 0.6)), (RRect 20 34 472 16 7)); $p = RRect 20 28 472 16 7; $g.FillPath((VGrad 28 16 @((Light $face 0.5), $face, (Dark $face 0.25))), $p); $g.DrawPath((Pen (C "#FFFFFF" 150) 1.5), $p) }
  if ($kind -match 'hopo') { $g.FillRectangle((New-Object Drawing.SolidBrush (C "#FFFFFF" 210)), 40, 29, 432, 5) }
  Save $cv $path }

function Build([string]$name, [string]$style, [string]$about, [hashtable]$noteSettings) {
  $dst = Join-Path $Themes $name
  if (Test-Path $dst) { Remove-Item $dst -Recurse -Force }
  New-Item -ItemType Directory -Force "$dst\FX" | Out-Null          # everything not drawn here falls back to GHLarp's GH3 theme
  if ($style -like 'ghl*') { # GH Live's hit flares are blue, not orange: swap red and blue in GH3's flame sheets
    $cm = New-Object Drawing.Imaging.ColorMatrix(,[single[][]]@(@(0,0,1,0,0), @(0,1,0,0,0), @(1,0,0,0,0), @(0,0,0,1,0), @(0,0,0,0,1)))
    $ia = New-Object Drawing.Imaging.ImageAttributes; $ia.SetColorMatrix($cm)
    foreach ($fx in 'note_hit.png', 'note_hit_blue.png') {
      $sp0 = "$gh3\FX\$fx"; $fp = "$dst\FX\$fx"; if (-not (Test-Path $sp0)) { continue }
      $src = [Drawing.Image]::FromFile($sp0); $bmp = New-Object Drawing.Bitmap $src.Width, $src.Height
      $gg = [Drawing.Graphics]::FromImage($bmp)
      $gg.DrawImage($src, (New-Object Drawing.Rectangle 0, 0, $src.Width, $src.Height), 0, 0, $src.Width, $src.Height, [Drawing.GraphicsUnit]::Pixel, $ia)
      $gg.Dispose(); $src.Dispose(); $bmp.Save($fp, [Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose() }
    if ($style -eq 'ghl') { HeroHit "$dst\FX\note_hit_blue.png" } }
  # style: rb = Rock Band 4, ghl = GH Live as in GHTV (black/white picks), ghlc = GH Live picks in lane colours
  $gem = switch ($style) { 'ghl' { ${function:GHTVGem} } 'ghlc' { ${function:GHLGem} } default { ${function:RBGem} } }
  $fret = switch ($style) { 'ghl' { ${function:GHTVFret} } 'ghlc' { ${function:GHLFret} } default { ${function:RBFret} } }
  foreach ($lane in $lanes.Keys) {
    $col = C $lanes[$lane]; $n = "$dst\Notes\$lane"; $f = "$dst\Frets\$lane"
    $susCol = if ($style -eq 'ghl') { C "#F4F8FF" } else { $col }
    foreach ($pair in @(@('normal','normal'), @('hopo','hopo'), @('tap','tap'), @('star_normal','star'), @('star_hopo','star'), @('tap_starpower','star'))) {
      $cv = Canvas 128 64; & $gem $cv.G $col $pair[1]; Save $cv "$n\$($pair[0]).png" }
    foreach ($pair in @(@('head','head'), @('head_lit','lit'), @('head_lit_open','lit'), @('down','down'))) {
      $cv = Canvas 128 64; & $fret $cv.G $col $pair[1]; Save $cv "$f\$($pair[0]).png" }
    foreach ($blank in 'mid', 'lip') { Save (Canvas 128 64) "$f\$blank.png" }
    if ($style -like 'ghl*') { Sustain "$n\sustain.png" $susCol 128 256 5 14 150 230; Sustain "$n\sustain_active.png" $susCol 128 256 7 20 220 255 }
    else { Sustain "$n\sustain.png" $col 128 256 6 24 190 150; Sustain "$n\sustain_active.png" $col 128 256 8 30 240 220 }
    Copy-Item "$n\sustain.png" "$n\sustain_tap.png"; Copy-Item "$n\sustain_active.png" "$n\sustain_tap_active.png"
  }
  $gn = "$dst\Notes\generic"; $sp = if ($style -eq 'ghl') { $cyan } else { C "#9FE4FF" }; $dead = C "#7A7F87"
  foreach ($pair in @(@('star_power','sp'), @('star_power_hopo','sp'), @('star_power_tap','sp'), @('phrase_strum','star'), @('phrase_hopo','star'), @('phrase_tap','star'))) {
    $cv = Canvas 128 64; & $gem $cv.G (C "#7FC8F5") $pair[1]; Save $cv "$gn\$($pair[0]).png" }
  Sustain "$gn\sustain_star_power.png" $sp 128 256 6 22 200 230; Sustain "$gn\sustain_star_power_active.png" $sp 128 256 8 28 240 255
  Copy-Item "$gn\sustain_star_power.png" "$gn\sustain_tap_star_power.png"; Copy-Item "$gn\sustain_star_power_active.png" "$gn\sustain_tap_star_power_active.png"
  Sustain "$gn\sustain_dead.png" $dead 128 256 4 18 110 120
  $purple = if ($style -eq 'ghl') { C "#E8EEF4" } else { C "#A63CF0" }; $o = "$dst\Notes\open"   # GH Live's open notes are white bars
  OpenBar "$o\normal.png" $purple $style 'normal'; OpenBar "$o\hopo.png" $purple $style 'hopo'
  OpenBar "$o\star_normal.png" $purple $style 'star'; OpenBar "$o\star_hopo.png" $purple $style 'star hopo'
  OpenBar "$gn\star_power_open.png" $purple $style 'sp'; OpenBar "$gn\star_power_open_hopo.png" $purple $style 'sp hopo'
  OpenBar "$gn\phrase_open.png" $purple $style 'star'; OpenBar "$gn\phrase_open_hopo.png" $purple $style 'star hopo'
  Sustain "$o\sustain.png" $purple 256 256 10 150 150 150; Sustain "$o\sustain_active.png" $purple 256 256 14 170 210 210
  Sustain "$o\sustain_dead.png" $dead 256 256 8 140 90 90
  Sustain "$gn\sustain_open_star_power.png" $sp 256 256 10 150 160 170; Sustain "$gn\sustain_open_star_power_active.png" $sp 256 256 14 170 220 230
  if ($style -eq 'ghl') { # GHTV fretboard: silver strings, dark metal edges, beat lines drawn as fret wires
    $h = "$dst\Highway"
    $cv = Canvas 32 512; $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#000000" 90)), 13, 0, 7, 512)
    $cv.G.FillRectangle((New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.PointF 14, 0), (New-Object Drawing.PointF 19, 0), (C "#F2F4F6"), (C "#7C848E"))), 14, 0, 4, 512); Save $cv "$h\string.png"
    $cv = Canvas 32 512; $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#121418" 235)), 6, 0, 20, 512); $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#C9CED4" 230)), 22, 0, 3, 512); $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#5A616B" 230)), 7, 0, 2, 512); Save $cv "$h\sidebar2d.png"
    foreach ($fb in @(@('large', 7), @('medium', 5), @('small', 4))) {
      $cv = Canvas 1024 64; $t = [single](37 - $fb[1] / 2)
      $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#000000" 110)), 0, ($t + 2), 1024, $fb[1])
      $cv.G.FillRectangle((VGrad $t $fb[1] @((C "#FFFFFF" 240), (C "#B6BDC5" 235), (C "#6D747D" 230))), 0, $t, 1024, $fb[1]); Save $cv "$h\fretbar_$($fb[0]).png" }
  }
  if ($style -eq 'rb') { # Rock Band 4 board lines: thin pale strings, bright rails, soft beat lines
    $h = "$dst\Highway"
    $cv = Canvas 32 512; $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#DDE6F2" 80)), 15, 0, 2, 512); Save $cv "$h\string.png"
    $cv = Canvas 32 512; $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#20242C" 235)), 6, 0, 20, 512); $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#F2F6FF" 235)), 13, 0, 6, 512); Save $cv "$h\sidebar2d.png"
    foreach ($fb in @(@('large', 4, 190), @('medium', 2, 120), @('small', 1, 70))) {
      $cv = Canvas 1024 64; $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#FFFFFF" $fb[2])), 0, [single](37 - $fb[1] / 2), 1024, $fb[1]); Save $cv "$h\fretbar_$($fb[0]).png" }
  }
  if ($style -eq 'ghlc') { # minimal see-through highway: thin white lane lines, blue-white rails, faint beat lines
    $h = "$dst\Highway"
    $cv = Canvas 32 512; $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#FFFFFF" 95)), 15, 0, 2, 512); Save $cv "$h\string.png"
    $cv = Canvas 32 512; $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#7FCBFF" 70)), 10, 0, 12, 512); $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#E6F6FF" 235)), 14, 0, 4, 512); Save $cv "$h\sidebar2d.png"
    foreach ($fb in @(@('large', 4, 200), @('medium', 2, 120), @('small', 1, 70))) {
      $cv = Canvas 1024 64; $cv.G.FillRectangle((New-Object Drawing.SolidBrush (C "#FFFFFF" $fb[2])), 0, [single](37 - $fb[1] / 2), 1024, $fb[1]); Save $cv "$h\fretbar_$($fb[0]).png" }
  }
  $ini = $settings
  foreach ($k in $noteSettings.Keys) { $ini = $ini -replace "(?m)^$k=.*$", "$k=$($noteSettings[$k])" }
  if ($style -like 'ghl*') { # GH3's board port draws an opaque board and hides Clone Hero's; turn it off so the
    # player's own highway image (GH Live Fretboard or GH Live See-Through) shows instead.
    $ini += "`r`n[gh3]`r`n; off: use Clone Hero's highway image (pick GH Live Fretboard or GH Live See-Through) instead of GHLarp's GH3 board.`r`nenabled=false`r`nhide_vanilla_board=false`r`nhide_vanilla_beats=false`r`n" }
  Set-Content "$dst\settings.ini" ("; $about`r`n; Drawn by GHMenuStyles\themes\make-themes.ps1 (original look-alike art). Anything not here comes from GHLarp's GH3 theme.`r`n" + $ini) -Encoding ascii
  "built $name ($((Get-ChildItem $dst -Recurse -File).Count) files)"
}

# Clone Hero's own highway board sits under GHLarp's lines and notes. GH Live's board is see-through over the
# crowd video, so write a mostly clear highway image to Clone Hero's Custom\Highways (pick it per player in game).
function SeeThroughHighway([string]$path) {
  $cv = Canvas 1024 1024; $g = $cv.G
  $edge = C "#03060C" 170; $mid = C "#0A1424" 72
  $br = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.PointF 0, 0), (New-Object Drawing.PointF 1024, 0), $edge, $edge)
  $cb = New-Object Drawing.Drawing2D.ColorBlend 5; $cb.Colors = @($edge, $mid, (C "#0C1828" 60), $mid, $edge); $cb.Positions = [single[]](0, 0.18, 0.5, 0.82, 1); $br.InterpolationColors = $cb
  $g.FillRectangle($br, 0, 0, 1024, 1024)
  foreach ($x in 0, 1012) { $g.FillRectangle((New-Object Drawing.SolidBrush (C "#9FD8FF" 60)), $x, 0, 12, 1024) }  # faint cool rim under GHLarp's rails
  Save $cv $path; "wrote $path" }
SeeThroughHighway (Join-Path $Highways "GH Live See-Through.png")

# GHTV's dark rosewood fretboard. Clone Hero scrolls this image, so the grain runs along the highway and it
# has no top-to-bottom fade (Clone Hero fades the far end itself); fret wires come from the theme's beat lines.
function FretboardHighway([string]$path) {
  $cv = Canvas 1024 1024; $g = $cv.G; $rnd = New-Object Random 7
  $g.FillRectangle((New-Object Drawing.SolidBrush (C "#2A1A12" 228)), 0, 0, 1024, 1024)
  for ($i = 0; $i -lt 900; $i++) { # grain: long thin streaks, darker and lighter than the base
    $x = $rnd.Next(0, 1024); $w = 1 + $rnd.Next(0, 4); $a = 18 + $rnd.Next(0, 40)
    $c = if ($rnd.Next(0, 3) -eq 0) { C "#5A3A26" $a } else { C "#120A06" $a }
    $g.FillRectangle((New-Object Drawing.SolidBrush $c), $x, 0, $w, 1024) }
  for ($i = 0; $i -lt 60; $i++) { # a few soft knots/variations that still tile top to bottom
    $x = $rnd.Next(0, 1024); $y = $rnd.Next(0, 1024); $ww = 6 + $rnd.Next(0, 18); $hh = 120 + $rnd.Next(0, 300)
    foreach ($dy in -1024, 0, 1024) { $g.FillEllipse((New-Object Drawing.SolidBrush (C "#0E0805" 22)), $x, ($y + $dy), $ww, $hh) } }
  $br = New-Object Drawing.Drawing2D.LinearGradientBrush ((New-Object Drawing.PointF 0, 0), (New-Object Drawing.PointF 1024, 0), (C "#000000" 150), (C "#000000" 150))
  $cb = New-Object Drawing.Drawing2D.ColorBlend 4; $cb.Colors = @((C "#000000" 150), (C "#000000" 0), (C "#000000" 0), (C "#000000" 150)); $cb.Positions = [single[]](0, 0.12, 0.88, 1); $br.InterpolationColors = $cb
  $g.FillRectangle($br, 0, 0, 1024, 1024)                      # darker toward the edges, like the lit centre of GHTV's board
  Save $cv $path; "wrote $path" }
FretboardHighway (Join-Path $Highways "GH Live Fretboard.png")

Build "RB4 Style" 'rb' "Rock Band 4 look-alike: glossy bar gems, white-topped HOPOs, silver overdrive phrases." @{ scale = '1.25' }
Build "GHL Style" 'ghl' "Guitar Hero Live look-alike (GHTV): black picks with white rims, cyan Hero Power, silver strike bar, metal strings and fret wires." @{ scale = '1.2' }
Build "GHL Style Color" 'ghlc' "Guitar Hero Live look-alike with lane colours: dark pick gems ringed in lane colour, glowing HOPOs, thin highway." @{ scale = '1.2' }
foreach ($t in "GHL Style", "GHL Style Color") {
  & (Join-Path $PSScriptRoot "make-ghl-hud.ps1") -Themes $Themes -Name $t   # GH Live side gauges (Build wiped the folders)
  # GH Live's clean white type for "NOTE STREAK" and the score digits, instead of GH3's fonts
  $fb = Join-Path $Themes "fallback\hud\gh3"; $hud = Join-Path $Themes "$t\hud\gh3"
  & (Join-Path $PSScriptRoot "make-hud-font.ps1") -Ref "$fb\text_a6.font.txt" -Out $hud -Font "Bahnschrift" -Bold -Caps
  foreach ($n in 'num_a9', 'num_a7') { & (Join-Path $PSScriptRoot "make-hud-font.ps1") -Ref "$fb\$n.font.txt" -Out $hud -Font "Bahnschrift" -Bold }
}
