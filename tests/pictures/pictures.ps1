# Real pictures of GlassDock on a Windows desktop: starts bin\GlassDock.exe over a photo, opens a few windows, and saves the
# screen. For a computer nobody is using (GitHub's test computers): it moves the pointer, changes the wallpaper and writes
# GlassDock's settings.
#   powershell -File tests\pictures\pictures.ps1 <folder with bin\GlassDock.exe> <folder for the pictures> <photo> <dark|light>
param([string]$App, [string]$Out, [string]$Photo, [string]$Theme = "dark")
$ErrorActionPreference = "Continue"
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path; $Photo = (Resolve-Path $Photo).Path; $App = (Resolve-Path $App).Path
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { "resolution: $_" }
Start-Sleep 2
Add-Type -ReferencedAssemblies System.Drawing, System.Windows.Forms @"
using System; using System.Drawing; using System.Runtime.InteropServices; using System.Threading;
public static class T {
  [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int SystemParametersInfo(int a, int b, string c, int d);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, IntPtr e);
  [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte sc, uint f, IntPtr e);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int t, bool r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  delegate bool EP(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EP p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  [StructLayout(LayoutKind.Sequential)] struct R { public int L, T, Rt, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
  public static void Aware() { SetProcessDPIAware(); }
  public static void Wall(string p) { SystemParametersInfo(20, 0, p, 3); }
  public static void Key(byte vk, bool up) { keybd_event(vk, 0, up ? 2u : 0u, IntPtr.Zero); }
  public static void Down() { mouse_event(2, 0, 0, 0, IntPtr.Zero); }
  public static void Up() { mouse_event(4, 0, 0, 0, IntPtr.Zero); }
  public static void Go(int x, int y) { SetCursorPos(x, y); mouse_event(1, 1, 0, 0, IntPtr.Zero); mouse_event(1, -1, 0, 0, IntPtr.Zero); }
  // GlassDock keeps its glass out of screen pictures until a screenshot shortcut is pressed (CaptureGuard): Win+Shift and a key that does nothing
  public static void Lift() { Key(0x5B, false); Key(0x10, false); Key(0x87, false); Key(0x87, true); Key(0x10, true); Key(0x5B, true); Thread.Sleep(350); }
  public static void Shot(string file) {
    var b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
    using (var i = new Bitmap(b.Width, b.Height)) using (var g = Graphics.FromImage(i)) { g.CopyFromScreen(b.X, b.Y, 0, 0, b.Size); i.Save(file, System.Drawing.Imaging.ImageFormat.Png); Small(i, file); } }
  static void Small(Bitmap i, string file) { foreach (var c in System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders()) if (c.MimeType == "image/jpeg") { var p = new System.Drawing.Imaging.EncoderParameters(1); p.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 93L); i.Save(file.Replace(".png", ".jpg"), c, p); } }
  public static string List() { var o = new System.Text.StringBuilder(); EnumWindows((h, l) => { if (!IsWindowVisible(h)) return true; var t = new System.Text.StringBuilder(200); GetWindowText(h, t, 200); var c = new System.Text.StringBuilder(200); GetClassName(h, c, 200); R r; GetWindowRect(h, out r); o.AppendLine(h + " [" + c + "] " + t + " " + r.L + "," + r.T + " " + (r.Rt - r.L) + "x" + (r.B - r.T)); return true; }, IntPtr.Zero); return o.ToString(); }
  public static IntPtr Find(string cls, string title) { IntPtr f = IntPtr.Zero; EnumWindows((h, l) => { if (!IsWindowVisible(h)) return true; var t = new System.Text.StringBuilder(200); GetWindowText(h, t, 200); var c = new System.Text.StringBuilder(200); GetClassName(h, c, 200); if ((cls == "" || c.ToString() == cls) && t.ToString().Contains(title)) { f = h; return false; } return true; }, IntPtr.Zero); return f; }
}
"@
[T]::Aware()
$light = if ($Theme -eq "light") { 1 } else { 0 }
$key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"
New-Item -Force $key -ErrorAction SilentlyContinue | Out-Null
Set-ItemProperty $key AppsUseLightTheme $light -Type DWord; Set-ItemProperty $key SystemUsesLightTheme $light -Type DWord
Set-ItemProperty "HKCU:\Control Panel\Desktop" WallpaperStyle 10; Set-ItemProperty "HKCU:\Control Panel\Desktop" TileWallpaper 0
[T]::Wall($Photo)
# the runner's own console windows out of the way
Get-Process | Where-Object { $_.MainWindowHandle -ne 0 } | ForEach-Object { "had a window: $($_.ProcessName) $($_.MainWindowTitle)"; [T]::ShowWindow($_.MainWindowHandle, 6) | Out-Null }
$data = "$env:APPDATA\GlassDock"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
$appearance = if ($Theme -eq "light") { 1 } else { 2 }
@("Appearance=$appearance", "SetupOffered=True", "SetupDone=True", "FirstRun=False", "UpdateBanner=False", "IncludePreviewUpdates=False", "CornerTopLeft=5", "Magnify=False",
  "pin=Finder|finder", "pin=Launchpad|launchpad", "pin=Notepad|$env:WINDIR\notepad.exe", "pin=Paint|$env:WINDIR\System32\mspaint.exe", "pin=Calculator|$env:WINDIR\System32\calc.exe", "pin=Terminal|$env:WINDIR\System32\cmd.exe", "pin=Settings|settings") | Set-Content "$data\settings.txt"
$p = Start-Process "$App\bin\GlassDock.exe" -PassThru
Start-Sleep 9
[T]::Go(960, 500); Start-Sleep 1
[T]::Lift(); [T]::Shot("$Out\1-desktop-and-dock.png"); [T]::List() | Set-Content "$Out\windows.txt"
Start-Sleep 9
"One line of text.`r`nAnother line." | Set-Content "$env:TEMP\Notes.txt"
Start-Process notepad.exe "$env:TEMP\Notes.txt"; Start-Process explorer.exe "$env:WINDIR"
Start-Sleep 5
$n = [T]::Find("Notepad", ""); $e = [T]::Find("CabinetWClass", "")
if ($e -ne 0) { [T]::MoveWindow($e, 860, 180, 900, 560, $true) | Out-Null }
if ($n -ne 0) { [T]::MoveWindow($n, 200, 260, 760, 520, $true) | Out-Null; [T]::SetForegroundWindow($n) | Out-Null }
Start-Sleep 3
[T]::Lift(); [T]::Shot("$Out\2-windows-with-lights.png"); [T]::List() | Set-Content "$Out\windows2.txt"
Start-Sleep 9
[T]::Go(870, 282); Start-Sleep 1; [T]::Go(872, 283); Start-Sleep 1
[T]::Lift(); [T]::Shot("$Out\3-pointer-near-lights.png")
Start-Sleep 9
# Control Center, from the hot corner
[T]::Go(300, 300); Start-Sleep 1; [T]::Go(0, 0); Start-Sleep 2; [T]::Go(700, 600); Start-Sleep 1
[T]::Lift(); [T]::Shot("$Out\4-control-center.png"); [T]::List() | Set-Content "$Out\windows4.txt"
if ($p.HasExited) { "GLASSDOCK EXITED: $($p.ExitCode)" }
"memory $([int]($p.WorkingSet64/1MB)) MB, processor $($p.TotalProcessorTime.TotalSeconds) s"
Copy-Item "$data\error.log" "$Out\error.log" -ErrorAction SilentlyContinue
if (Test-Path "$data\error.log") { Get-Content "$data\error.log" | Select-Object -First 60 }
Start-Process "$App\bin\GlassDock.exe" "--quit" -Wait; Start-Sleep 3
if (-not $p.HasExited) { "did not quit in 3 s"; Stop-Process -Id $p.Id -Force }
Get-Process notepad -ErrorAction SilentlyContinue | Stop-Process -Force
# the pictures in the log as well, for reading them back without the download
foreach ($f in Get-ChildItem $Out -Include *.jpg, *.txt -Recurse) {
  "@@begin $($f.Name)"
  $b = [Convert]::ToBase64String([IO.File]::ReadAllBytes($f.FullName))
  for ($i = 0; $i -lt $b.Length; $i += 8000) { "@@" + $b.Substring($i, [Math]::Min(8000, $b.Length - $i)) }
  "@@end"
}
exit 0
