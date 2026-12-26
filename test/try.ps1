$ErrorActionPreference = 'Continue'
$out = "$PWD\out"; New-Item -ItemType Directory -Force $out | Out-Null
Start-Transcript "$out\log.txt" | Out-Null
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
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
"screen: $([System.Windows.Forms.Screen]::PrimaryScreen.Bounds) os: $([Environment]::OSVersion.Version)"

# A browser with Bamboo hidden behind other tabs, and a note that is already open
Start-Process $chrome '--no-first-run --no-default-browser-check --disable-search-engine-choice-screen --new-window https://example.com https://en.wikipedia.org/wiki/Bamboo https://appbamboo.co'
Set-Content "$HOME\Desktop\My notes.txt" 'hello'; Start-Process notepad "`"$HOME\Desktop\My notes.txt`""
Start-Sleep 12
@('tray=1','reuse=1',"slot0=web`t0`thttps://appbamboo.co/","slot1=notepad`t0`t","slot2=web`t0`thttps://www.wikipedia.org/") | Set-Content $dir\settings.txt
State 'before'; Shot '1-before'
Start-Process $exe; Start-Sleep 7; Shot '2-app'
[U]::keybd_event(0x11,0,0,[UIntPtr]::Zero); [U]::keybd_event(0x12,0,0,[UIntPtr]::Zero); Key 0x31; [U]::keybd_event(0x12,0,2,[UIntPtr]::Zero); [U]::keybd_event(0x11,0,2,[UIntPtr]::Zero)
Start-Sleep 16; State 'use what is open'; Shot '3-reuse'
foreach ($n in 1,2,4) {
  Get-Process OneTap | Stop-Process; Start-Sleep 1
  @('tray=1','reuse=1',"count=$n","slot0=web`t0`thttps://appbamboo.co/","slot1=notepad`t0`t","slot2=app`t0`t$env:WINDIR\System32\charmap.exe","slot3=file`t0`t$HOME\Desktop\List.txt") | Set-Content $dir\settings.txt
  Set-Content "$HOME\Desktop\List.txt" 'milk'; Start-Process $exe '--go'; Start-Sleep 12; State "$n apps"; Shot "L$n"
}
Start-Process notepad; Start-Sleep 2
Key 0x21; Start-Sleep 2; "screenshot open: $([U]::List() -match 'Screenshot')"; Shot 'E1'
Key 0x1B; Start-Sleep 2; "after Esc, still open: $([U]::List() -match 'Screenshot')"; Shot 'E2'
"files (should be 0): $((Get-ChildItem ([Environment]::GetFolderPath('MyPictures')+'\Screenshots') -ErrorAction SilentlyContinue).Count)"
if (Test-Path $dir\last-problem.txt) { '--- problem'; Get-Content $dir\last-problem.txt }
Get-Process OneTap | Stop-Process; Start-Sleep 1; Get-Process chrome,msedge,notepad,charmap -ErrorAction SilentlyContinue | Stop-Process
Start-Process $exe; Start-Sleep 6; Shot 'A4'
Stop-Transcript | Out-Null
