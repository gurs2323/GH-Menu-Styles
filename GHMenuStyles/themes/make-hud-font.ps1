# Redraws one of GHLarp's HUD bitmap fonts (text_a6 = "Note Streak!" text, num_a7 / num_a9 = score digits) in a
# Windows font, keeping the original's page size, line metrics and character list so GHLarp lays it out the same.
#   -Ref   the original <name>.font.txt (its .png sits next to it)
#   -Out   folder to write <name>.font.txt and <name>.png into (a theme's hud\gh3)
#   -Font  Windows font family; -Bold; -Caps draws lower-case letters as capitals ("Note Streak" -> "NOTE STREAK")
#   -Color glyph colour (#RRGGBB); -Glow optional glow colour drawn behind each glyph
param([Parameter(Mandatory)][string]$Ref, [Parameter(Mandatory)][string]$Out, [string]$Font = "Bahnschrift",
      [switch]$Bold, [switch]$Caps, [string]$Color = "#FFFFFF", [string]$Glow = "")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class InkBox {
  // Bounding box of pixels with alpha > 8; Rectangle.Empty when blank.
  public static Rectangle Find(Bitmap b) {
    var d = b.LockBits(new Rectangle(0,0,b.Width,b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
    var px = new byte[d.Stride*b.Height]; Marshal.Copy(d.Scan0, px, 0, px.Length); b.UnlockBits(d);
    int x0=int.MaxValue,y0=int.MaxValue,x1=-1,y1=-1;
    for (int y=0;y<b.Height;y++) for (int x=0;x<b.Width;x++) if (px[y*d.Stride+x*4+3]>8) { if(x<x0)x0=x; if(y<y0)y0=y; if(x>x1)x1=x; if(y>y1)y1=y; }
    return x1<0 ? Rectangle.Empty : Rectangle.FromLTRB(x0,y0,x1+1,y1+1);
  }
}
"@

$name = [IO.Path]::GetFileName($Ref) -replace '\.font\.txt$', ''
$lines = Get-Content $Ref
$hdr = @{}; $glyphs = @()
foreach ($l in $lines) {
  if ($l -match '^(page|lineheight|spacewidth|yorigin|pre|post)\s+(.+)$') { $hdr[$matches[1]] = $matches[2] }
  elseif ($l -match '^glyph\s+(\S+)\s+(-?\d+)\s+(-?\d+)\s+(-?\d+)\s+(-?\d+)\s+(-?\d+)') {
    $c = $matches[1]; $ch = if ($c -match '^U\+([0-9A-Fa-f]{4,6})$') { [char]::ConvertFromUtf32([Convert]::ToInt32($matches[1], 16)) } else { $c }
    $glyphs += [pscustomobject]@{ Key = $c; Ch = $ch; H = [int]$matches[5]; Yoff = [int]$matches[6] } }
}
$pw, $ph = ($hdr.page -split '\s+') | % { [int]$_ }
$lineH = [int]$hdr.lineheight; $yorigin = [int]$hdr.yorigin
# Size: make our capital/digit height match the original's (ascent above the baseline = height - yoff).
$refAsc = ($glyphs | ? { $_.Ch -match '^[0-9A-Z]$' } | % { $_.H - $_.Yoff } | Sort-Object)
$targetAsc = if ($refAsc) { $refAsc[[int]($refAsc.Count / 2)] } else { [int]($lineH * 0.6) }

$style = if ($Bold) { [Drawing.FontStyle]::Bold } else { [Drawing.FontStyle]::Regular }
function Draw([string]$s, [float]$size) {
  $f = New-Object Drawing.Font($Font, $size, $style, [Drawing.GraphicsUnit]::Pixel)
  $b = New-Object Drawing.Bitmap ([int]($size * 3)), ([int]($size * 2.2)); $g = [Drawing.Graphics]::FromImage($b)
  $g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit; $g.Clear([Drawing.Color]::Transparent)
  $base = [int]($size * 1.4)   # baseline row
  $asc = $f.FontFamily.GetCellAscent($style) * $size / $f.FontFamily.GetEmHeight($style)
  $sf = [Drawing.StringFormat]::GenericTypographic
  if ($Glow) {
    $gc = [Drawing.ColorTranslator]::FromHtml($Glow)
    foreach ($o in @(@(-2,0),@(2,0),@(0,-2),@(0,2),@(-1,-1),@(1,1),@(-1,1),@(1,-1))) {
      $g.DrawString($s, $f, (New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(70, $gc))), [float]($size * 0.5 + $o[0]), [float]($base - $asc + $o[1]), $sf) } }
  $g.DrawString($s, $f, (New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($Color))), [float]($size * 0.5), [float]($base - $asc), $sf)
  $g.Dispose(); $f.Dispose()
  return @{ Bmp = $b; Base = $base }
}
# Find the pixel size that gives the target capital height.
$size = [float]$targetAsc
foreach ($i in 1..4) { $r = Draw "H" $size; $box = [InkBox]::Find($r.Bmp); $r.Bmp.Dispose(); if ($box.Height -gt 0) { $size = $size * $targetAsc / ($r.Base - $box.Top) } }

$page = New-Object Drawing.Bitmap $pw, $ph; $pg = [Drawing.Graphics]::FromImage($page); $pg.Clear([Drawing.Color]::Transparent)
$pad = if ($ph -lt 64) { 0 } else { 1 }   # tiny pages (num_a7 is 32px tall) have no room for padding
$x = $pad; $y = $pad; $rowH = 0; $txt = New-Object Collections.Generic.List[string]
$txt.Add("# HUD font ""$name"" redrawn in $Font by GHMenuStyles\themes\make-hud-font.ps1 (same layout as GHLarp's original).")
$txt.Add("# glyph <char|U+XXXX> <x> <y> <width> <height> <yoff> [xoff] [extra]")
foreach ($k in 'page', 'lineheight', 'spacewidth', 'yorigin', 'pre', 'post') { if ($hdr[$k]) { $txt.Add("$k $($hdr[$k])") } }
foreach ($gl in $glyphs) {
  $s = if ($Caps -and $gl.Ch -cmatch '^[a-z]$') { $gl.Ch.ToUpperInvariant() } else { $gl.Ch }
  $r = Draw $s $size; $box = [InkBox]::Find($r.Bmp)
  if ($box.Width -eq 0) { $r.Bmp.Dispose(); continue }
  $w = $box.Width + 2 * $pad; $h = [Math]::Min($box.Height + 2 * $pad, $ph)
  if ($x + $w + $pad -gt $pw) { $x = $pad; $y += $rowH + 1; $rowH = 0 }
  if ($y + $h + $pad -gt $ph) { Write-Warning "$name page full at '$($gl.Key)'"; $r.Bmp.Dispose(); break }
  $src = New-Object Drawing.Rectangle ($box.X - $pad), ($box.Y - $pad), $w, $h
  $pg.DrawImage($r.Bmp, (New-Object Drawing.Rectangle $x, $y, $w, $h), $src, [Drawing.GraphicsUnit]::Pixel)
  $ascent = $r.Base - ($box.Y - $pad)            # pixels above the baseline
  $txt.Add(("glyph {0} {1} {2} {3} {4} {5} 0 0" -f $gl.Key, $x, $y, $w, $h, ($h - $ascent)))
  $x += $w + 1 - (1 - $pad); if ($h -gt $rowH) { $rowH = $h }
  $r.Bmp.Dispose()
}
$pg.Dispose()
New-Item -ItemType Directory -Force $Out | Out-Null
$page.Save((Join-Path $Out "$name.png"), [Drawing.Imaging.ImageFormat]::Png); $page.Dispose()
Set-Content (Join-Path $Out "$name.font.txt") $txt -Encoding ascii
"$name -> $Font $([int]$size)px, $($txt.Count - 8) glyphs"
