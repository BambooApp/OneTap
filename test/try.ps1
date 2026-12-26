param($mode)
$ErrorActionPreference = 'Continue'
$out = "$PWD\out"; New-Item -ItemType Directory -Force $out | Out-Null
Start-Transcript "$out\log-$mode.txt" | Out-Null
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public class U {
  [DllImport("user32")] public static extern void keybd_event(byte k, byte s, uint f, UIntPtr e);
  [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr h, int id, uint m, uint vk);
  [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  delegate bool E(IntPtr h, IntPtr p);
  [DllImport("user32")] static extern bool EnumWindows(E f, IntPtr p);
  [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  struct R { public int l,t,r,b; }
  public static string List() { var o = new StringBuilder(); EnumWindows((h,p) => { if (IsWindowVisible(h)) { var s = new StringBuilder(300); GetWindowTextW(h,s,300); R r; GetWindowRect(h,out r); uint id; GetWindowThreadProcessId(h,out id); if (s.Length>0 && r.r-r.l>100) o.AppendLine("  "+h+" "+System.Diagnostics.Process.GetProcessById((int)id).ProcessName+" ["+r.l+","+r.t+" "+(r.r-r.l)+"x"+(r.b-r.t)+"] "+s); } return true; }, IntPtr.Zero); return o.ToString(); }
}
'@
function Key($k) { [U]::keybd_event($k,0,1,[UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [U]::keybd_event($k,0,3,[UIntPtr]::Zero) }
function Shot($n) { $b=[System.Windows.Forms.SystemInformation]::VirtualScreen; $i=New-Object Drawing.Bitmap $b.Width,$b.Height; $g=[Drawing.Graphics]::FromImage($i); $g.CopyFromScreen($b.Location,[Drawing.Point]::Empty,$b.Size); $i.Save("$out\$n.png"); $g.Dispose() }
function State($t) { "=== $t"; [U]::List(); if (Test-Path $log) { Get-Content $log } }
$dir = "$env:LOCALAPPDATA\OneTap"; $log = "$dir\last-run.txt"; New-Item -ItemType Directory -Force $dir | Out-Null
$exe = "$PWD\bin\Release\net48\OneTap.exe"; $chrome = "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"
$A = [System.Windows.Automation.AutomationElement]; $T = [System.Windows.Automation.TreeScope]
function Mouse($x,$y) { [U]::SetCursorPos([int]$x,[int]$y) | Out-Null; Start-Sleep -Milliseconds 60 }
function Down { [U]::mouse_event(2,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }
function Up { [U]::mouse_event(4,0,0,0,[UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }
function Drag($x1,$y1,$x2,$y2) { Mouse $x1 $y1; Down; 1..12 | % { Mouse ($x1+($x2-$x1)*$_/12) ($y1+($y2-$y1)*$_/12) }; Up }
function Box($win,$name) { $w = $A::RootElement.FindFirst($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,$win))); if (!$w) { "no window $win" | Out-Host; return $null }
  $e = $w.FindFirst($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,$name))); if (!$e) { "no '$name' in $win" | Out-Host; return $null }; $e.Current.BoundingRectangle }
function Tap($win,$name) { $r = Box $win $name; if ($r) { Mouse ($r.X+$r.Width/2) ($r.Y+$r.Height/2); Down; Up; Start-Sleep -Milliseconds 700 } }
function Combo($k) { [U]::keybd_event(0x11,0,0,[UIntPtr]::Zero); [U]::keybd_event(0x12,0,0,[UIntPtr]::Zero); Key $k; [U]::keybd_event(0x12,0,2,[UIntPtr]::Zero); [U]::keybd_event(0x11,0,2,[UIntPtr]::Zero) }
New-Item -Force 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' | Out-Null; Set-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' HideFirstRunExperience 1 -Type DWord
(New-Object -ComObject Shell.Application).MinimizeAll(); Start-Sleep 2


"=== 0"
Invoke-WebRequest 'https://download.scdn.co/SpotifyFullSetupX64.exe' -OutFile sp.exe -UseBasicParsing; "installer $((Get-Item sp.exe).Length)"
Start-Process .\sp.exe -ArgumentList '/extract',"$env:APPDATA\Spotify" -Wait; "spotify there: $(Test-Path $env:APPDATA\Spotify\Spotify.exe)"
Start-Process $chrome '--no-first-run --no-default-browser-check --disable-search-engine-choice-screen --new-window https://appbamboo.co'; Start-Sleep 6

New-Item -ItemType Directory -Force "$out\sp" | Out-Null
foreach ($n in 'xpui','login') { Copy-Item "$env:APPDATA\Spotify\Apps\$n.spa" "$env:TEMP\$n.zip"; Expand-Archive "$env:TEMP\$n.zip" "$env:TEMP\x-$n" -Force
  Get-ChildItem "$env:TEMP\x-$n" -Recurse -Include *.js | % { $t=[IO.File]::ReadAllText($_.FullName); foreach ($m in [regex]::Matches($t,'(?i).{0,160}zoom[-_ ]?(level|factor|in|out|percent).{0,200}')) { "$n/$($_.Name): $($m.Value)" } } | Out-File "$out\sp\zoom-$n.txt" -Encoding utf8 }
$b=[IO.File]::ReadAllBytes("$env:APPDATA\Spotify\Spotify.dll"); $t=[Text.Encoding]::ASCII.GetString($b); [regex]::Matches($t,'[ -~]{0,80}(?i:zoom)[ -~]{0,80}') | % Value | Sort-Object -Unique | Out-File "$out\sp\dll-zoom.txt" -Encoding utf8
$sp="$env:APPDATA\Spotify\Spotify.exe"
Start-Process $sp; Start-Sleep 14; function Ctrl($k) { [U]::keybd_event(0x11,0,0,[UIntPtr]::Zero); Key $k; [U]::keybd_event(0x11,0,2,[UIntPtr]::Zero); Start-Sleep -Milliseconds 300 }
Mouse 700 40; Down; Up; 1..3 | % { Ctrl 0xBD }; Start-Sleep 2; Get-Process Spotify | % { $_.CloseMainWindow() } | Out-Null; Start-Sleep 5; Get-Process Spotify -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
'prefs:'; Get-ChildItem "$env:APPDATA\Spotify" -Recurse -Filter prefs | % { $_.FullName; Get-Content $_.FullName }
Start-Process $sp -ArgumentList '--force-device-scale-factor=0.5'; Start-Sleep 14; Shot 'F1'; [U]::List(); Get-Process Spotify -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
$pf="$env:APPDATA\Spotify\prefs"; (Get-Content $pf | Where-Object { $_ -notmatch 'zoom' }) + 'app.browser.zoom-level=-40' | Set-Content $pf -Encoding ascii; Start-Process $sp; Start-Sleep 14; Shot 'F2'; [U]::List()
Stop-Transcript | Out-Null
