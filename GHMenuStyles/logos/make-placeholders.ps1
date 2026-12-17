# Draws the placeholder logos (placeholders.html) into transparent PNGs, one per built-in style.
param([string]$Out = $PSScriptRoot, [string]$Chrome = "$env:ProgramFiles\Google\Chrome\Application\chrome.exe")
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class Trim { public static Rectangle Box(Bitmap b) {
  var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb); var p = new byte[d.Stride * b.Height]; Marshal.Copy(d.Scan0, p, 0, p.Length); b.UnlockBits(d);
  int x0 = b.Width, y0 = b.Height, x1 = 0, y1 = 0; for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (p[y * d.Stride + x * 4 + 3] > 6) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
  return Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1); } }
'@
$page = 'file:///' + ((Join-Path $PSScriptRoot 'placeholders.html') -replace '\\', '/')
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('logos-' + [guid]::NewGuid().ToString('N')); New-Item -ItemType Directory $tmp | Out-Null
foreach ($id in 'gh1', 'gh2', 'gh3', 'ghwt', 'gh5', 'ghwor', 'ghlive', 'rb1', 'rb2', 'rb3', 'rb4') {
  $raw = Join-Path $tmp "$id.png"
  Start-Process $Chrome -Wait -ArgumentList '--headless=new', "`"--user-data-dir=$tmp\profile`"", '--no-first-run', '--hide-scrollbars', '--force-device-scale-factor=1', '--default-background-color=00000000', '--window-size=960,420', "`"--screenshot=$raw`"", "`"${page}?$id`""
  $b = New-Object Drawing.Bitmap $raw; $r = [Trim]::Box($b); $c = $b.Clone($r, 'Format32bppArgb'); $c.Save((Join-Path $Out "$id.png"), 'Png'); "$id $($c.Width)x$($c.Height)"; $c.Dispose(); $b.Dispose()
}
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
