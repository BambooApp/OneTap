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
Set-Content $dir\settings.txt 'tray=1'; Start-Process $exe '--tray'; Start-Sleep 6; Start-Process $exe; Start-Sleep 3; Shot 'A0'; Combo 0x31; Start-Sleep 1
Start-Process $chrome '--no-first-run --no-default-browser-check --disable-search-engine-choice-screen --autoplay-policy=no-user-gesture-required --window-position=200,20 --window-size=800,600 --new-window http://127.0.0.1:8123/song.html'; Start-Sleep 12; Shot 'M1'
'music buttons:'; Tap 'Music' 'Next'; Tap 'Music' 'Pause'; Start-Sleep 2; Shot 'M2'; Tap 'Music' 'Back'; Tap 'Music' 'Play'; Start-Sleep 1
$r = Box 'Music' 'Next'; if ($r) { Drag ($r.X-150) ($r.Y+15) 400 60; Start-Sleep 1; Shot 'M3' }
# copied things
Set-Content "$HOME\Desktop\My notes.txt" ''; Start-Process notepad "`"$HOME\Desktop\My notes.txt`""; Start-Sleep 3
Set-Clipboard 'first words I copied'; Start-Sleep 1; Set-Clipboard 'https://appbamboo.co'; Start-Sleep 1; [Windows.Forms.Clipboard]::SetImage([Drawing.Image]::FromFile("$PWD\icon.png")); Start-Sleep 1
$do = New-Object Windows.Forms.DataObject; $do.SetText('SECRET password'); $do.SetData('ExcludeClipboardContentFromMonitorProcessing', $true); [Windows.Forms.Clipboard]::SetDataObject($do,$true); Start-Sleep 1
Set-Clipboard 'the last thing'; Start-Sleep 1
(New-Object -ComObject WScript.Shell).AppActivate('My notes') | Out-Null; Start-Sleep 1; Combo 0x56; Start-Sleep 2; Shot 'C1'
[Windows.Forms.SendKeys]::SendWait('first'); Start-Sleep 1; Shot 'C2'; Key 0x0D; Start-Sleep 2; Shot 'C3'; "clipboard now: $(Get-Clipboard)"; "saved files: $((Get-ChildItem $dir\copied).Count), readable: $((Get-ChildItem $dir\copied | Select-String 'first words').Count)"
# ask Bamboo, plain then with a picture
Combo 0x42; Start-Sleep 2; [Windows.Forms.SendKeys]::SendWait('What is a good pasta for tonight?'); Start-Sleep 1; Shot 'B1'; Key 0x0D; Start-Sleep 12; Shot 'B2'; "clipboard after: $(Get-Clipboard)"
[Windows.Forms.Clipboard]::SetImage([Drawing.Image]::FromFile("$PWD\icon.png")); Start-Sleep 1; Combo 0x42; Start-Sleep 2; Tap 'Ask Bamboo' 'Add the picture you copied'; [Windows.Forms.SendKeys]::SendWait('what is this'); Start-Sleep 1; Shot 'B3'; Key 0x0D; Start-Sleep 9; Shot 'B4'
'server heard:'; Get-Content "$out\server.log" | Select-String 'got|sent|did' | % { ($_ -split 'GET ')[1] }
if (Test-Path $dir\last-problem.txt) { '--- problem'; Get-Content $dir\last-problem.txt }; "running: $((Get-Process OneTap).Count)"; Stop-Process $srv.Id
Stop-Transcript | Out-Null
