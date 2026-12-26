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

# An older Sunday with its desktop icon, then the new one takes over
Copy-Item versions\OneTap-1.5.0.exe $dir\OneTap.exe
$sh = New-Object -ComObject WScript.Shell; $l = $sh.CreateShortcut("$HOME\Desktop\Set up my screen.lnk"); $l.TargetPath = "$dir\OneTap.exe"; $l.Arguments = '--go'; $l.IconLocation = "$dir\OneTap.exe,0"; $l.Save()
(New-Object -ComObject Shell.Application).MinimizeAll(); Start-Sleep 5; Shot 'I1'
Start-Process $exe; Start-Sleep 9; $n = $sh.CreateShortcut("$HOME\Desktop\Set up my screen.lnk"); "icon: $($n.IconLocation) args: $($n.Arguments)"
Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\*.lnk" | % Name; if (Test-Path $dir\last-problem.txt) { Get-Content $dir\last-problem.txt }
Get-Process OneTap | Stop-Process; Start-Sleep 3; Shot 'I2'
Stop-Transcript | Out-Null
