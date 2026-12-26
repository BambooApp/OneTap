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

$ok=[char]0x2705; $bad=[char]0x274C; function L { Get-Content $dir\my-list.txt -Encoding UTF8 }
Combo 0x4E; Start-Sleep 2; Shot 'T1'; [Windows.Forms.SendKeys]::SendWait('Make the chat text bigger{ENTER}'); [Windows.Forms.SendKeys]::SendWait('Add a dark icon{ENTER}'); Start-Sleep 1
Set-Clipboard "Things to do`r`n- New voice bug on iPhone`r`n- Pinning messages`r`n- Scroll bar in the message box"; Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('^v'); Start-Sleep 1; Shot 'T2'; '-- after typing and pasting'; L
Tap 'My list' 'Send 5 to Bamboo'; Start-Sleep 14; Shot 'T3'; '-- after sending'; L; Get-Content $out\server.log | Select-String 'sent' | % { [uri]::UnescapeDataString("$_") }
Set-Clipboard "Here is how it went.`r`n`r`n- $ok Make the chat text bigger`r`n- $ok Added the dark icon`r`n- $bad New voice bug on iPhone - blocked until Jan 1`r`n- $ok **Pinning messages**: done`r`n- $bad Message box still shows its scrollbar"; Start-Sleep 2; Shot 'T4'; Tap 'Sunday says' 'Update my list'; Start-Sleep 2; Shot 'T5'; '-- after the answer'; L
Tap 'My list' 'Yes, same'; Start-Sleep 1; Mouse 900 20; Start-Sleep 1; Shot 'T6'; '-- after yes, same'; L
Tap 'My list' 'Clear done'; Start-Sleep 1; '-- after clear done'; L; Combo 0x4E; Start-Sleep 1; Remove-Item $dir\my-list.txt; Get-Process OneTap | Stop-Process; Start-Sleep 1; Start-Process $exe '--tray'; Start-Sleep 6
Set-Clipboard "- $ok Cloud browser opens instantly`r`n- $ok My slow fixes: one last timing check left`r`n- $ok Pinning messages: done`r`n`r`nStill open`r`n- $bad New voice bug: nothing new, iPhone tests are blocked until the GitHub budget resets, which should be Fri Jan 1"; Start-Sleep 2; Shot 'T7'; Tap 'Sunday says' 'Add to my list'; Start-Sleep 2; Mouse 900 20; Start-Sleep 1; Shot 'T8'; '-- his own checklist'; L
Set-Clipboard "$ok Order confirmed"; Start-Sleep 2; Shot 'T9'
function There { [bool]$A::RootElement.FindFirst($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,'My list'))) }
function Out { Mouse 900 500; Down; Up; Start-Sleep 1 }
"open $(There)"; Out; "after a click outside $(There)"
Combo 0x4E; Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('half a thought'); Start-Sleep 1; Out; "closed $(-not (There))"; Combo 0x4E; Start-Sleep 1; Shot 'U1'
$w=$A::RootElement.FindFirst($T::Children, (New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,'My list'))); $r=$w.FindFirst($T::Descendants,(New-Object System.Windows.Automation.PropertyCondition($A::NameProperty,'Cloud browser opens instantly'))).Current.BoundingRectangle; Mouse ($r.X+20) ($r.Y+8); Down; Up; Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait(' now'); Start-Sleep 1; Out; "closed $(-not (There))"; '-- changed, then clicked outside'; L
Combo 0x4E; Start-Sleep 1; "open $(There)"; Combo 0x4E; Start-Sleep 1; "key closes it $(-not (There))"
$was = (L) -join '|'; Get-Process OneTap | Stop-Process -Force; Start-Sleep 2; Start-Process $exe '--tray'; Start-Sleep 7; Combo 0x4E; Start-Sleep 2; Shot 'R1'; [Windows.Forms.SendKeys]::SendWait('added after restart{ENTER}'); Start-Sleep 1; $now = (L) -join '|'; "kept all $($now.StartsWith($was))"; '-- after restart'; L; Combo 0x4E; Start-Sleep 1
Start-Process $exe; Start-Sleep 3; Shot 'D1'
if (Test-Path $dir\last-problem.txt) { '--- problem'; Get-Content $dir\last-problem.txt }; "running $((Get-Process OneTap).Count)"; Stop-Process $srv.Id
Stop-Transcript | Out-Null
