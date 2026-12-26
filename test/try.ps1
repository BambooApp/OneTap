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

# windows somewhere on the desktop
Set-Content "$HOME\Desktop\My notes.txt" 'hello'; Start-Process notepad "`"$HOME\Desktop\My notes.txt`""; Start-Process $chrome '--no-first-run --no-default-browser-check --disable-search-engine-choice-screen --window-position=60,40 --window-size=700,500 --new-window https://example.com'
Start-Sleep 9
@('tray=1','reuse=1','at=0','setup=Main','count=2','split=0.7|0.5|0.5',"slot0=web`t0`thttps://example.com/","slot1=notepad`t0`t",'setup=Study','count=2',"slot0=app`t0`t$env:WINDIR\System32\charmap.exe","slot1=notepad`t0`t") | Set-Content $dir\settings.txt
Start-Process $exe '--tray'; Start-Sleep 6
State '0 before'; Combo 0x31; Start-Sleep 5; State '1 Main at 70 percent'; Shot 'S1'
Combo 0x32; Start-Sleep 5; State '2 Study by its own key'; Shot 'S2'
Combo 0x30; Start-Sleep 3; State '3 put back (should match 0, charmap tucked away)'; Shot 'S3'

Start-Process $exe; Start-Sleep 4; Shot 'W1'
$g = Box 'Sunday' 'Left and right size'; "grip $g"; if ($g) { Drag ($g.X+$g.Width/2) ($g.Y+$g.Height/2) ($g.X-60) ($g.Y+$g.Height/2) }; Start-Sleep 1; Shot 'W2'
Tap 'Sunday' 'New setup'; Tap 'Sunday' 'Chill'; Shot 'W3'; Get-Content $dir\settings.txt | Select-String 'setup|split|^at'
Tap 'Sunday' 'Main'; Tap 'Sunday' 'Set up my screen'; Start-Sleep 4; Start-Process $exe; Start-Sleep 2; Shot 'W4'; Tap 'Sunday' 'Put it back'; Start-Sleep 2; State '4 put back by button'; Tap 'Sunday' 'Close'; Start-Sleep 1

# picture, then draw on it
Key 0x21; Start-Sleep 1; Shot 'P1'; Drag 100 100 800 560; Start-Sleep 3; Shot 'P2'
Tap 'Screenshot taken' 'Draw on it'; Start-Sleep 2; Shot 'D1'
Drag 250 420 480 250; Tap 'Draw on your screenshot' 'Circle'; Drag 500 200 700 330; Tap 'Draw on your screenshot' 'Hide'; Drag 260 262 560 312
Tap 'Draw on your screenshot' 'Text'; Mouse 560 420; Down; Up; Start-Sleep 1; [System.Windows.Forms.SendKeys]::SendWait('look here'); Start-Sleep 1; Shot 'D2'
Tap 'Draw on your screenshot' 'Done, copy it'; Start-Sleep 3; Shot 'D3'; Copy-Item ([Environment]::GetFolderPath('MyPictures')+'\Screenshots\*drawn*.png') $out\drawn.png

# send it to a pretend Bamboo
$srv = Start-Process python -PassThru -WindowStyle Hidden -RedirectStandardError "$out\bamboo.log" -ArgumentList '-m','http.server','8123','--bind','127.0.0.1','--directory','test\site'
New-Item -ItemType Directory -Force test\site | Out-Null; Copy-Item test\bamboo.html test\site\index.html; Start-Sleep 2
Tap 'Screenshot taken' 'Send to Bamboo'; Start-Sleep 12; Shot 'B1'

# film part of the screen while something moves
Key 0x21; Start-Sleep 1; Mouse 575 80; Down; Up; Start-Sleep 1; Shot 'V1'; Drag 101 121 760 500; Start-Sleep 1; Shot 'V2'
1..50 | % { Mouse (200+$_*9) (200+80*[math]::Sin($_/4)); Start-Sleep -Milliseconds 20 }
Key 0x21; Start-Sleep 4; Shot 'V3'; Get-ChildItem ([Environment]::GetFolderPath('MyVideos')+'\Screen recordings') | % { "$($_.Name) $($_.Length)" }
Copy-Item ([Environment]::GetFolderPath('MyVideos')+'\Screen recordings\*.mp4') $out\film.mp4
Tap 'Screenshot taken' 'Send to Bamboo'; Start-Sleep 9; Shot 'B2'
Get-Content $log | Select-Object -Last 3; if (Test-Path $dir\last-problem.txt) { '--- problem'; Get-Content $dir\last-problem.txt }
"still running: $((Get-Process OneTap).Count)"; Stop-Process $srv.Id
Stop-Transcript | Out-Null
