# Redraws GHLarp's GH3 HUD pieces in a Guitar Hero Live-like style for the "GHL Style" theme:
# flat see-through shapes, thin white edges, blue-white Hero Power, clean white multiplier digits.
# GHLarp places these pieces in GH3's layout, so each new piece keeps the outline (alpha mask) of the
# original it replaces; only the look changes. Output: <theme>\hud\gh3\*.png (pieces left out fall back to GH3).
# Run with Windows PowerShell 5.1 after make-themes.ps1.
param([string]$Themes = "$env:USERPROFILE\Documents\Clone Hero 6161\ghlarp\themes", [string]$Name = "GHL Style")
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class HudPix {
  static byte[] Read(Bitmap b, out BitmapData d) { d = b.LockBits(new Rectangle(0,0,b.Width,b.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb); var a = new byte[d.Stride*b.Height]; Marshal.Copy(d.Scan0, a, 0, a.Length); return a; }
  static void Write(Bitmap b, BitmapData d, byte[] a) { Marshal.Copy(a, 0, d.Scan0, a.Length); b.UnlockBits(d); }
  static Bitmap Load(string p) { using (var i = Image.FromFile(p)) { var b = new Bitmap(i.Width, i.Height, PixelFormat.Format32bppArgb); using (var g = Graphics.FromImage(b)) g.DrawImage(i, 0, 0, i.Width, i.Height); return b; } }
  // mode 0: flat colour; 1: keep each pixel's hue but flatten to bright, even colour; 2: outline (white edge, dark see-through inside)
  public static Bitmap Recolor(string src, int mode, int r, int g, int b, double alphaScale, double inner) {
    var bmp = Load(src); BitmapData d; var a = Read(bmp, out d); int w = bmp.Width, h = bmp.Height, s = d.Stride; var orig = (byte[])a.Clone();
    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
      int i = y*s + x*4; int A = orig[i+3]; if (A == 0) continue;
      int R = orig[i+2], G = orig[i+1], B = orig[i]; int nr = r, ng = g, nb = b; double na = A * alphaScale;
      if (mode == 1) { int mx = Math.Max(R, Math.Max(G, B)), mn = Math.Min(R, Math.Min(G, B));
        if (mx - mn < 25) { nr = ng = nb = 245; } else { double k = 255.0 / Math.Max(1, mx); nr = (int)Math.Min(255, (R - mn*0.6) * k); ng = (int)Math.Min(255, (G - mn*0.6) * k); nb = (int)Math.Min(255, (B - mn*0.6) * k); } }
      if (mode == 2) { bool edge = false;
        for (int dy = -2; dy <= 2 && !edge; dy++) for (int dx = -2; dx <= 2; dx++) { int xx = x+dx, yy = y+dy;
          if (xx < 0 || yy < 0 || xx >= w || yy >= h || orig[yy*s + xx*4 + 3] < 110) { edge = true; break; } }
        if (A < 110) edge = false;
        if (edge) { nr = ng = nb = 235; na = 200 * alphaScale; } else { nr = r; ng = g; nb = b; na = A * inner; } }
      a[i+2] = (byte)nr; a[i+1] = (byte)ng; a[i] = (byte)nb; a[i+3] = (byte)Math.Max(0, Math.Min(255, na)); }
    Write(bmp, d, a); return bmp; }
  // bounding box of gold-ish pixels (the multiplier ring on GH3's score box)
  public static Rectangle GoldBox(string src) {
    var bmp = Load(src); BitmapData d; var a = Read(bmp, out d); int w = bmp.Width, h = bmp.Height, s = d.Stride; int x0 = w, y0 = h, x1 = -1, y1 = -1;
    // inside the box's gold trim: the ring is the only bright gold there (measured 72,96-188,211 on GH3's 256x256)
    for (int y = h*80/256; y < h*235/256; y++) for (int x = w*55/256; x < w*220/256; x++) { int i = y*s + x*4; int R = a[i+2], G = a[i+1], B = a[i], A = a[i+3];
      if (A > 200 && R > 170 && G > 140 && B < 140 && R - B > 60) { if (x < x0) x0 = x; if (y < y0) y0 = y; if (x > x1) x1 = x; if (y > y1) y1 = y; } }
    bmp.UnlockBits(d); bmp.Dispose(); return x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1); }
}
"@

$src = Join-Path $Themes "fallback\hud\gh3"
$dst = Join-Path $Themes "$Name\hud\gh3"
if (-not (Test-Path $src)) { throw "GHLarp's GH3 HUD not found at $src" }
New-Item -ItemType Directory -Force $dst | Out-Null
function Hex($h) { [Drawing.ColorTranslator]::FromHtml($h) }
function Put($name, $mode, $hex, $alpha, $inner = 0.35) { $c = Hex $hex
  $b = [HudPix]::Recolor((Join-Path $src "$name.png"), $mode, $c.R, $c.G, $c.B, $alpha, $inner); $b.Save((Join-Path $dst "$name.png"), [Drawing.Imaging.ImageFormat]::Png); $b.Dispose() }
function Size($name) { $i = [Drawing.Image]::FromFile((Join-Path $src "$name.png")); $s = @($i.Width, $i.Height); $i.Dispose(); return $s }
function Blank($name) { $s = Size $name; $b = New-Object Drawing.Bitmap $s[0], $s[1]; $b.Save((Join-Path $dst "$name.png"), [Drawing.Imaging.ImageFormat]::Png); $b.Dispose() }
function Pick([double]$cx, [double]$y, [double]$W, [double]$H) { # guitar pick, point down
  $p = New-Object Drawing.Drawing2D.GraphicsPath; $l = $cx - $W / 2; $r = $cx + $W / 2
  $p.AddBezier($l, ($y + $H * 0.32), $l, ($y - 2), $r, ($y - 2), $r, ($y + $H * 0.32))
  $p.AddBezier($r, ($y + $H * 0.32), $r, ($y + $H * 0.66), ($cx + $W * 0.13), ($y + $H), $cx, ($y + $H))
  $p.AddBezier($cx, ($y + $H), ($cx - $W * 0.13), ($y + $H), $l, ($y + $H * 0.66), $l, ($y + $H * 0.32)); $p.CloseFigure(); return $p }
function Draw($name, [scriptblock]$paint) { $s = Size $name; $b = New-Object Drawing.Bitmap $s[0], $s[1]; $g = [Drawing.Graphics]::FromImage($b)
  $g.SmoothingMode = "AntiAlias"; $g.TextRenderingHint = "AntiAliasGridFit"; & $paint $g $s[0] $s[1]; $g.Dispose(); $b.Save((Join-Path $dst "$name.png"), [Drawing.Imaging.ImageFormat]::Png); $b.Dispose() }
$white = [Drawing.Color]::White; $cyan = Hex "#2CD5F2"

# rock meter: frame becomes a thin white outline (clear inside), the dome a soft flat colour (no lettering), lamps flat dots
Put "HUD_rock_body" 2 "#0A0F18" 1.0 0
Put "HUD_rock_BG_green" 0 "#3BD46E" 0.5; Put "HUD_rock_BG_yellow" 0 "#F2C230" 0.5; Put "HUD_rock_BG_red" 0 "#F0453A" 0.55; Put "HUD_rock_BG_nofail" 0 "#8C98AA" 0.4
Put "HUD_rock_lights_green" 0 "#5BFF8E" 1.0; Put "HUD_rock_lights_yellow" 0 "#FFE066" 1.0; Put "HUD_rock_lights_red" 0 "#FF5A4E" 1.0; Put "HUD_rock_lights_all" 1 "#FFFFFF" 0.9
Put "HUD_rock_needle" 0 "#FFFFFF" 1.0
# Hero Power: GH Live shows it as a cyan pick. Each tube slot becomes a pick: empty = dark outline, full = glowing cyan
Draw "HUD_rock_tube" { param($g, $w, $h) $p = Pick ($w / 2) ($h * 0.22) ($w * 0.82) ($h * 0.6)
  $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(150, 6, 10, 16))), $p); $g.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(200, 230, 240, 250)), 2.5), $p) }
foreach ($v in @(@("HUD_rock_tube_glow_full", "#2CD5F2"), @("HUD_rock_tube_glow_full_b", "#BFF6FF"))) { $c = Hex $v[1]
  Draw $v[0] { param($g, $w, $h) $p = Pick ($w / 2) ($h * 0.22) ($w * 0.82) ($h * 0.6)
    foreach ($k in 4, 3, 2, 1) { $g.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(50, $c.R, $c.G, $c.B), ($k * 5))), $p) }
    $g.FillPath((New-Object Drawing.SolidBrush $c), $p); $g.DrawPath((New-Object Drawing.Pen $white, 2.5), $p)
    $g.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(230, 255, 255, 255)), 2), (Pick ($w / 2) ($h * 0.22 + $h * 0.12) ($w * 0.32) ($h * 0.26))) } }
Put "HUD_rock_tube_glow_fill" 0 "#2CD5F2" 1.0; Put "HUD_rock_tube_glow_fill_b" 0 "#BFF6FF" 1.0
# multiplier streak lights: white (coloured ones keep their hue); flash cyan-white
Get-ChildItem $src -Filter "HUD_score_light_*.png" | % { if ($_.BaseName -match "_\d$") { Put $_.BaseName 0 "#F4F8FF" 1.0 } else { Put $_.BaseName 1 "#FFFFFF" 1.0 } }
Put "HUD_score_flash" 0 "#CFF6FF" 0.9
# note streak: GH Live shows just "44 NOTE STREAK" text, so the counter box, drum and icon go
Blank "HUD_counter_body"; Blank "HUD_counter_drum"; Blank "HUD_counter_drum_icon"

# score box -> GH Live's multiplier: a bold white ring on the ring's spot, faint dark inside
$ring = [HudPix]::GoldBox((Join-Path $src "HUD_score_body.png"))
$s = Size "HUD_score_body"; $W = $s[0]; $H = $s[1]
if ($ring.IsEmpty) { $ring = New-Object Drawing.Rectangle ([int]($W * 0.28)), ([int]($H * 0.37)), ([int]($W * 0.45)), ([int]($W * 0.45)) }
$cx = $ring.X + $ring.Width / 2; $cy = $ring.Y + $ring.Height / 2; $rad = [Math]::Max($ring.Width, $ring.Height) / 2
Draw "HUD_score_body" { param($g, $w, $h)
  $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(110, 0, 0, 0))), [single]($cx - $rad), [single]($cy - $rad), [single](2 * $rad), [single](2 * $rad))
  $g.DrawEllipse((New-Object Drawing.Pen ([Drawing.Color]::FromArgb(90, 0, 0, 0)), 11), [single]($cx - $rad), [single]($cy - $rad), [single](2 * $rad), [single](2 * $rad))
  $g.DrawEllipse((New-Object Drawing.Pen $white, 6), [single]($cx - $rad), [single]($cy - $rad), [single](2 * $rad), [single](2 * $rad)) }

# multiplier digits: small "x" and a big number in white on a clear background ("b" = Hero Power doubled: cyan glow)
Get-ChildItem $src -Filter "HUD_score_nixie_*.png" | % {
  $m = [regex]::Match($_.BaseName, 'nixie_(\d)([ab])'); $num = $m.Groups[1].Value; $hp = $m.Groups[2].Value -eq 'b'
  Draw $_.BaseName { param($g, $w, $h)
    $fam = New-Object Drawing.FontFamily "Segoe UI"; $fmt = New-Object Drawing.StringFormat; $fmt.LineAlignment = "Center"
    $big = $h * 0.62; $small = $h * 0.3
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddString("x", $fam, 1, [single]$small, (New-Object Drawing.RectangleF ([single]($w * 0.14)), ([single]($h * 0.08)), $w, $h), $fmt)
    $p.AddString($num, $fam, 1, [single]$big, (New-Object Drawing.RectangleF ([single]($w * 0.32)), 0, $w, $h), $fmt)
    $glow = if ($hp) { $cyan } else { [Drawing.Color]::Black }
    foreach ($k in 4, 3, 2) { $g.DrawPath((New-Object Drawing.Pen ([Drawing.Color]::FromArgb($(if ($hp) { 70 } else { 45 }), $glow.R, $glow.G, $glow.B), ($k * 3))), $p) }
    $g.FillPath((New-Object Drawing.SolidBrush $(if ($hp) { Hex "#E6FCFF" } else { $white })), $p) } }

"GHL HUD ($Name): $((Get-ChildItem $dst -File).Count) pieces (ring at $ring)"
