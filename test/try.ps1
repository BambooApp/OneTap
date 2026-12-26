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

Mouse 900 20; Start-Sleep 2; Shot 'N1'; $r = Box 'Music' 'Pause'; Mouse ($r.X+80) ($r.Y+40); Start-Sleep 1; Shot 'N2'
function Bar { $q = $A::RootElement.FindFirst($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,'Music'))); "$($q.Current.BoundingRectangle)" }
"open $(Bar)"; Tap 'Music' 'Hide the music bar'; Start-Sleep 1; Mouse 900 20; Start-Sleep 1; Shot 'N3'; "hidden $(Bar)"; Mouse 44 676; Down; Up; Start-Sleep 1; "clicked $(Bar)"; Shot 'N4'
Combo 0x4D; Start-Sleep 1; "key $(Bar)"; Combo 0x4D; Start-Sleep 1; "key again $(Bar)"
$r = Box 'Music' 'Pause'; Drag ($r.X-120) ($r.Y+20) 1010 120; Start-Sleep 1; "right side $(Bar)"; Combo 0x4D; Start-Sleep 1; "small $(Bar)"; Shot 'N5'
Get-Process OneTap | Stop-Process; Start-Sleep 1; Start-Process $exe '--tray'; Start-Sleep 7; "after restart $(Bar)"; Combo 0x4D; Start-Sleep 1; "open $(Bar)"
[Windows.Forms.Clipboard]::SetImage([Drawing.Image]::FromFile("$PWD\icon.png")); Start-Sleep 1; Combo 0x42; Start-Sleep 2; Shot 'A1'; Tap 'Ask Bamboo' 'Add the picture you copied'; [Windows.Forms.SendKeys]::SendWait('What is a good pasta for tonight, with things I can buy near me and cook in under twenty minutes?'); Start-Sleep 1; Shot 'A2'; Key 0x1B; Start-Sleep 1
Set-Clipboard 'the last thing'; Start-Sleep 1; Combo 0x42; Start-Sleep 2; Shot 'A3'; Key 0x1B; Start-Sleep 1; Combo 0x56; Start-Sleep 2; Shot 'A4'; Key 0x1B; Start-Sleep 1
Key 0x21; Start-Sleep 1; Drag 100 100 600 460; Start-Sleep 3; Shot 'A5'; $w = $A::RootElement.FindAll($T::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,'Draw on it'))); if ($w.Count) { $r=$w[0].Current.BoundingRectangle; Mouse ($r.X+$r.Width/2) ($r.Y+$r.Height/2); Down; Up; Start-Sleep 2; Shot 'A6'; Key 0x1B; Start-Sleep 1 }
Start-Sleep 1; Shot 'A7'; Key 0x21; Start-Sleep 2; Shot 'A8'; Mouse 575 80; Down; Up; Start-Sleep 1; Shot 'A9'; Drag 101 121 560 500; Start-Sleep 3; Shot 'B1'; Key 0x21; Start-Sleep 3; Shot 'B2'; "video $((Get-ChildItem ([Environment]::GetFolderPath('MyVideos')+'\Screen recordings') -ErrorAction SilentlyContinue).Length)"
$ico=[Environment]::GetFolderPath('Desktop')+'\Bamboo Sunday.lnk'; "icon there $(Test-Path $ico)"; Remove-Item $ico; Get-Process OneTap | Stop-Process; Start-Sleep 1; Start-Process $exe; Start-Sleep 7; "icon back $(Test-Path $ico)"; Shot 'D1'
if (Test-Path $dir\last-problem.txt) { '--- problem'; Get-Content $dir\last-problem.txt }; "running $((Get-Process OneTap).Count)"; Stop-Process $srv.Id
Stop-Transcript | Out-Null
