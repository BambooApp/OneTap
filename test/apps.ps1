$ErrorActionPreference = 'Continue'
$out = "$PWD\out"; New-Item -ItemType Directory -Force $out | Out-Null
Start-Transcript "$out\log.txt" | Out-Null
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
New-Item -ItemType Directory -Force test\site | Out-Null; Copy-Item test\bamboo.html test\site\index.html; Copy-Item test\song.html test\site\song.html; Copy-Item icon.png test\site\
$n=48000*40; $ms=New-Object IO.MemoryStream; $bw=New-Object IO.BinaryWriter $ms; $e=[Text.Encoding]::ASCII; $bw.Write($e.GetBytes('RIFF')); $bw.Write([int](36+$n)); $bw.Write($e.GetBytes('WAVEfmt ')); $bw.Write(16); $bw.Write([int16]1); $bw.Write([int16]1); $bw.Write(24000); $bw.Write(48000); $bw.Write([int16]2); $bw.Write([int16]16); $bw.Write($e.GetBytes('data')); $bw.Write([int]$n); $one=New-Object byte[] 4800; for($i=0;$i -lt 2400;$i++){ $v=[int16](6000*[math]::Sin(2*[math]::PI*440*$i/24000)); [BitConverter]::GetBytes($v).CopyTo($one,$i*2) }; for($i=0;$i -lt $n/4800;$i++){ $bw.Write($one) }; [IO.File]::WriteAllBytes("$PWD\test\site\song.wav",$ms.ToArray())
$srv = Start-Process python -PassThru -WindowStyle Hidden -RedirectStandardError "$out\server.log" -ArgumentList '-m','http.server','8123','--bind','127.0.0.1','--directory','test\site'
Start-Process $chrome '--no-first-run --no-default-browser-check --disable-search-engine-choice-screen --autoplay-policy=no-user-gesture-required --window-position=200,20 --window-size=800,600 --new-window http://127.0.0.1:8123/song.html'; Start-Sleep 12; Set-Content $dir\settings.txt 'tray=1'; 1..1 | % { Get-Process OneTap -ErrorAction SilentlyContinue | Stop-Process; Start-Sleep 1; Start-Process $exe '--tray'; Start-Sleep 7; "start ${_}: running $((Get-Process OneTap -ErrorAction SilentlyContinue).Count), problem $(Test-Path $dir\last-problem.txt)" }; Shot 'M1'

Get-Process OneTap | Stop-Process; $ProgressPreference='SilentlyContinue'

try { Invoke-WebRequest 'https://claude.ai/api/desktop/win32/x64/msix/latest/redirect' -OutFile claude.msix -UseBasicParsing; "msix $((Get-Item claude.msix).Length)"; Add-AppxPackage claude.msix; "claude package $((Get-AppxPackage *Claude*).PackageFullName)" } catch { "claude: $_" }
Start-Sleep 5; Get-Process claude -ErrorAction SilentlyContinue | Stop-Process -Force; "claude exe $(Test-Path $env:LOCALAPPDATA\AnthropicClaude\claude.exe)"; Get-StartApps | Where-Object { $_.Name -match 'Claude|Spotify|Chrome|Notepad' } | % { "$($_.Name) = $($_.AppID)" }

$set = @('tray=1','reuse=1','music=0','at=0','setup=Work','count=3','split=0.5|0.5|0.5',"slot0=claudeapp`t0`t","slot1=notepad`t0`t","slot2=web`t0`thttps://github.com/")
$set | Set-Content $dir\settings.txt; Start-Process $exe; Start-Sleep 9; Shot 'S1'
function C { Get-Content $dir\settings.txt | Select-String '^(app|slot[012])=' | % { "  $_" } }; 'start'; C
function Mid($n) { $q = Box 'Sunday' $n; if ($q) { ,@(($q.X+$q.Width/2),($q.Y+$q.Height/2)) } }
$c = Mid 'Chrome. Drag onto your screen'; $n = Mid 'Notepad. Change'
Mouse $c[0] $c[1]; Down; 1..10 | % { Mouse ($c[0]+($n[0]-$c[0])*$_/10) ($c[1]+($n[1]-$c[1])*$_/10) }; Start-Sleep 1; Shot 'S2'; Up; Start-Sleep 1; 'chrome dropped top right'; C; Shot 'S3'
$p = Mid 'Notepad. Drag onto your screen'; $q = Mid 'Claude app. Drag onto your screen'; Mouse $p[0] $p[1]; Down; 1..10 | % { Mouse ($p[0]+($q[0]-15-$p[0])*$_/10) ($p[1]) }; Start-Sleep 1; Shot 'S4'; Up; Start-Sleep 1; 'notepad dragged to the front'; C
Tap 'Sunday' 'Notepad. Drag onto your screen'; Tap 'Sunday' 'Claude app. Change'; Start-Sleep 1; 'notepad clicked, then the left spot'; C
Tap 'Sunday' 'Add an app'; Start-Sleep 14; Shot 'S5'; [Windows.Forms.SendKeys]::SendWait('paint'); Start-Sleep 1; Shot 'S6'; Tap 'Sunday' 'Paint'; Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('^ayoutube.com'); Start-Sleep 1; Shot 'S11'; Tap 'Sunday' 'Add youtube.com'; Start-Sleep 5; Key 0x1B; Start-Sleep 1; Shot 'S7'; 'paint and youtube added'; C
$c = Mid 'Paint. Drag onto your screen'; $n = Mid 'Chrome. Change'; if ($c -and $n) { Mouse $c[0] $c[1]; Down; 1..10 | % { Mouse ($c[0]+($n[0]-$c[0])*$_/10) ($c[1]+($n[1]-$c[1])*$_/10) }; Up; Start-Sleep 1 }
$c = Mid 'Spotify. Drag onto your screen'; Mouse $c[0] $c[1]; Start-Sleep 1; Shot 'S8'; Mouse ($c[0]+15) ($c[1]-15); Down; Up; Start-Sleep 1; 'paint top right, spotify removed'; C
Tap 'Sunday' 'Paint. Change'; Start-Sleep 1; Shot 'S9'; Key 0x1B; Start-Sleep 1; Tap 'Sunday' 'Close'; (Get-Content $dir\settings.txt) -replace '^music=0','music=1' | Set-Content $dir\settings.txt; Get-Process OneTap | Stop-Process -Force; Start-Process $exe '--tray'; Start-Sleep 8
function Bar { $q = $A::RootElement.FindFirst($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,'Music'))); "$($q.Current.BoundingRectangle)" }
"bar $(Bar)"; Shot 'Z1'; $r = Box 'Music' 'Pause'; Drag ($r.X-2) ($r.Y-10) ($r.X+198) ($r.Y-210); Start-Sleep 1; "by the background $(Bar)"
$r = Box 'Music' 'Pause'; Drag ($r.X+20) ($r.Y+20) ($r.X+120) ($r.Y-80); Start-Sleep 1; "by the pause button $(Bar), still playing $([bool](Box 'Music' 'Pause'))"
$r = Box 'Music' 'Pause'; Drag ($r.X-150) ($r.Y+15) ($r.X-250) ($r.Y+115); Start-Sleep 1; "by the title $(Bar)"; Tap 'Music' 'Pause'; Start-Sleep 2; "a plain press pauses: $([bool](Box 'Music' 'Play'))"; Shot 'Z2' 
if (Test-Path $dir\last-problem.txt) { '--- problem'; Get-Content $dir\last-problem.txt }; "running $((Get-Process OneTap).Count)"; Stop-Process $srv.Id
Stop-Transcript | Out-Null
