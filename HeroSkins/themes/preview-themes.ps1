# Writes a preview sheet of each theme's notes, frets and sustains over a dark highway-like background.
param([string]$Themes = "$env:USERPROFILE\Documents\Clone Hero 6161\ghlarp\themes", [string[]]$Names = @("RB4 Style", "GHL Style", "RB3 Lite"), [string]$Out)
Add-Type -AssemblyName System.Drawing
$lanes = "green", "red", "yellow", "blue", "orange"
$rows = @("Notes\{0}\normal.png", "Notes\{0}\hopo.png", "Notes\{0}\tap.png", "Notes\{0}\star_normal.png", "Notes\generic\star_power.png", "Frets\{0}\head.png", "Frets\{0}\head_lit.png", "Frets\{0}\down.png")
$cw = 140; $ch = 76; $W = $cw * 5 * $Names.Count + 20 * $Names.Count; $H = $ch * $rows.Count + 300
$b = New-Object Drawing.Bitmap $W, $H; $g = [Drawing.Graphics]::FromImage($b); $g.Clear([Drawing.Color]::FromArgb(22, 24, 30))
$font = New-Object Drawing.Font "Segoe UI", 11, ([Drawing.FontStyle]::Bold)
$x0 = 10
foreach ($n in $Names) {
  $g.DrawString($n, $font, [Drawing.Brushes]::White, $x0, 2)
  for ($r = 0; $r -lt $rows.Count; $r++) { for ($l = 0; $l -lt 5; $l++) {
    $p = Join-Path (Join-Path $Themes $n) ($rows[$r] -f $lanes[$l])
    if (Test-Path $p) { $i = [Drawing.Image]::FromFile($p); $g.DrawImage($i, $x0 + $l * $cw, 26 + $r * $ch, 128, 64); $i.Dispose() } } }
  for ($l = 0; $l -lt 5; $l++) { $p = Join-Path $Themes "$n\Notes\$($lanes[$l])\sustain_active.png"
    if (Test-Path $p) { $i = [Drawing.Image]::FromFile($p); $g.DrawImage($i, $x0 + $l * $cw + 32, 30 + $rows.Count * $ch, 64, 128); $i.Dispose() } }
  $p = Join-Path $Themes "$n\Notes\open\normal.png"; if (Test-Path $p) { $i = [Drawing.Image]::FromFile($p); $g.DrawImage($i, $x0, 170 + $rows.Count * $ch, 512, 64); $i.Dispose() }
  $x0 += $cw * 5 + 20 }
if (-not $Out) { $Out = Join-Path $env:TEMP "ghlarp-theme-preview.png" }
$b.Save($Out); $Out
