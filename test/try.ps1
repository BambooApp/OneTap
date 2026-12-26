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
Set-Content "$HOME\Desktop\My notes.txt" 'hello'; Start-Process notepad "`"$HOME\Desktop\My notes.txt`""; Start-Sleep 2
@('tray=1','reuse=1','at=0','setup=Work','count=1',"slot0=notepad`t0`t",'setup=Study','count=2',"slot0=app`t0`t$env:WINDIR\System32\charmap.exe","slot1=notepad`t0`t") | Set-Content $dir\settings.txt
Start-Process $exe '--tray'; Start-Sleep 6
$f = New-Object Windows.Forms.Form; $f.Text='Always on top'; $f.StartPosition='Manual'; $f.Bounds='0,0,1024,720'; $f.BackColor='Maroon'; $f.TopMost=$true; $f.Show(); $f.Activate(); [Windows.Forms.Application]::DoEvents(); Start-Sleep 1
function Wait($ms) { $e=(Get-Date).AddMilliseconds($ms); while ((Get-Date) -lt $e) { [Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 15 } }
function Top { ([U]::List() -split "`n")[0] }
"start: $(Top)"; Combo 0x31; Wait 2000; "after key: $(Top)"; Shot 'T1'
Combo 0x31; Wait 1000; "again: $(Top)"; Combo 0x31; Wait 1500; "third: $(Top)"; Combo 0x31; Wait 500; $f.Close(); [Windows.Forms.Application]::DoEvents()
Combo 0x31; Start-Sleep 1; "open: $(Top)"; Key 0x0D; Start-Sleep 4; 'Enter:'; [U]::List(); Shot 'T2'
Combo 0x31; Start-Sleep 1; if ((Top) -notmatch 'Sunday') { Combo 0x31; Start-Sleep 1 }; Key 0x32; Start-Sleep 5; 'Key 2:'; [U]::List()
if (Test-Path $dir\last-problem.txt) { '--- problem'; Get-Content $dir\last-problem.txt }
Stop-Transcript | Out-Null
