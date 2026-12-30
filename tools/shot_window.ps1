param([string]$Out = "$PSScriptRoot\..\tmp\window.png")
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class WinShot {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
"@
[void][WinShot]::SetProcessDPIAware()

$proc = Get-Process CamStreamLab -ErrorAction Stop | Where-Object { $_.MainWindowHandle -ne 0 -and $_.MainWindowTitle -like "*CamStreamLab*" } | Select-Object -First 1
if (-not $proc) { throw "找不到 CamStreamLab 主窗口" }
$h = $proc.MainWindowHandle
$ok = [WinShot]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 900
$r = New-Object WinShot+RECT
[void][WinShot]::GetWindowRect($h, [ref]$r)
$w = $r.Right - $r.Left; $hh = $r.Bottom - $r.Top
"h=$h foreground=$ok rect=$($r.Left),$($r.Top),$($w)x$($hh)"

# 1) 屏幕抓取
$bmp = New-Object System.Drawing.Bitmap $w, $hh
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size $w, $hh))
$g.Dispose()
$bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()

# 2) PrintWindow 备用
$out2 = $Out -replace '\.png$', '_pw.png'
$bmp2 = New-Object System.Drawing.Bitmap $w, $hh
$g2 = [System.Drawing.Graphics]::FromImage($bmp2)
$hdc = $g2.GetHdc()
[void][WinShot]::PrintWindow($h, $hdc, 2)
$g2.ReleaseHdc($hdc)
$g2.Dispose()
$bmp2.Save($out2, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp2.Dispose()
"saved: $Out  $out2"
