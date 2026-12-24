# Real pictures of GlassDock on a Windows desktop: starts bin\GlassDock.exe over a photo, opens a few windows, and saves the
# screen. For a computer nobody is using (GitHub's test computers): it moves the pointer, changes the wallpaper and writes
# GlassDock's settings.
#   powershell -File tests\pictures\pictures.ps1 <folder with bin\GlassDock.exe> <folder for the pictures> <photo> <dark|light> <main|buttons|panels|corners> <icon style> <smooth corners>
param([string]$App, [string]$Out, [string]$Photo, [string]$Theme = "dark", [string]$Scene = "main", [int]$Icons = 0, [string]$Smooth = "False")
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
  [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
  public static void Right() { mouse_event(8, 0, 0, 0, IntPtr.Zero); Thread.Sleep(60); mouse_event(16, 0, 0, 0, IntPtr.Zero); }
  public static void Click() { Down(); Thread.Sleep(90); Up(); }
  [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h, IntPtr r);
  [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int a, int b, int c, int d);
  [DllImport("gdi32.dll")] static extern int GetRgnBox(IntPtr r, out R b);
  [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr r, int x, int y);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out R v, int n);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
  // the shape a window has been given, and whether its corners are cut in it
  public static string Shape(IntPtr h) { var g = CreateRectRgn(0, 0, 0, 0); int k = GetWindowRgn(h, g); R b, f, w; GetRgnBox(g, out b); DwmGetWindowAttribute(h, 9, out f, 16); GetWindowRect(h, out w); int nc = -1; DwmGetWindowAttribute(h, 1, out nc, 4);
    return "kind " + k + " (0 none, 3 shaped), box " + b.L + "," + b.T + "-" + b.Rt + "," + b.B + ", top left cut " + !PtInRegion(g, b.L + 1, b.T + 1) + ", top right cut " + !PtInRegion(g, b.Rt - 2, b.T + 1) + ", bottom left cut " + !PtInRegion(g, b.L + 1, b.B - 2) + ", window " + w.L + "," + w.T + "-" + w.Rt + "," + w.B + ", frame " + f.L + "," + f.T + "-" + f.Rt + "," + f.B + ", drawn by the window manager " + nc + ", style " + GetWindowLong(h, -16).ToString("X") + ", ex " + GetWindowLong(h, -20).ToString("X"); }
  delegate bool EP(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EP p, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  [StructLayout(LayoutKind.Sequential)] struct R { public int L, T, Rt, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
  // the middle of a window button: 0 red, 1 yellow, 2 green. The row lies on the right in the order yellow, green, red, or on the
  // left as on a Mac, where GlassDock's window is as wide as the title bar
  public static void Light(int which) { R r; GetWindowRect(Find("", "GlassDock Traffic Lights"), out r); bool left = r.Rt - r.L > 300;
    Go(left ? r.L + 19 + 23 * which : r.Rt - (which == 0 ? 23 : which == 1 ? 79 : 51), (r.T + r.B) / 2); }
  public static void Tile(IntPtr panel) { R r; GetWindowRect(panel, out r); Go(r.L + 60, r.T + 80); }   // "left half" in Move & Resize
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
@("Appearance=$appearance", "SetupOffered=True", "SetupDone=True", "FirstRun=False", "UpdateBanner=False", "IncludePreviewUpdates=False", "CornerTopLeft=5", "Magnify=False", "IconStyle=$Icons", "SmoothCorners=$Smooth",
  "pin=Finder|finder", "pin=Launchpad|launchpad", "pin=Notepad|$env:WINDIR\notepad.exe", "pin=Paint|$env:WINDIR\System32\mspaint.exe", "pin=Calculator|$env:WINDIR\System32\calc.exe", "pin=Terminal|$env:WINDIR\System32\cmd.exe", "pin=Settings|settings") | Set-Content "$data\settings.txt"
$p = Start-Process "$App\bin\GlassDock.exe" -PassThru
Start-Sleep 8
function Shoot($name) { [T]::Lift(); [T]::Shot("$Out\$name.png"); [T]::List() | Set-Content "$Out\$name.txt" }
function Wait-Glass { Start-Sleep 10 }   # the glass stands still for 8 s after a picture
function Notes {
  "One line of text.`r`nAnother line." | Set-Content "$env:TEMP\Notes.txt"
  Start-Process notepad.exe "$env:TEMP\Notes.txt"; Start-Sleep 3
  $script:n = [T]::Find("Notepad", "")
  [T]::MoveWindow($n, 200, 260, 760, 520, $true) | Out-Null; [T]::SetForegroundWindow($n) | Out-Null; Start-Sleep 3
}
if ($Scene -eq "main") {
  [T]::Go(960, 500); Start-Sleep 1
  Shoot "1-desktop-and-dock"; Wait-Glass
  Start-Process explorer.exe "$env:WINDIR"; Start-Sleep 3
  $e = [T]::Find("CabinetWClass", ""); if ($e -ne 0) { [T]::MoveWindow($e, 860, 180, 900, 560, $true) | Out-Null }
  Notes
  Shoot "2-windows-with-lights"; Wait-Glass
  # Control Center, from the hot corner
  [T]::Go(300, 300); Start-Sleep 1; [T]::Go(0, 0); Start-Sleep 2; [T]::Go(700, 600); Start-Sleep 1
  Shoot "4-control-center"
}
if ($Scene -eq "buttons") {
  Notes
  [T]::Go(600, 500); Start-Sleep 1; [T]::Light(2); Start-Sleep -Milliseconds 300; [T]::Down(); Start-Sleep -Milliseconds 900
  $c = [T]::Find("", "Move & Resize"); "hold green: Move & Resize open = $($c -ne 0)"
  [T]::Up(); Start-Sleep 1
  "after letting go: still open = $([T]::Find('', 'Move & Resize') -ne 0), maximized = $([T]::IsZoomed($n))"
  Shoot "5-hold-green"; Wait-Glass
  [T]::Go(300, 900); [T]::Click(); Start-Sleep 1; [T]::SetForegroundWindow($n) | Out-Null; Start-Sleep 1
  "clicked away: open = $([T]::Find('', 'Move & Resize') -ne 0)"
  [T]::Light(2); Start-Sleep -Milliseconds 200; [T]::Click(); Start-Sleep 2
  "click green: maximized = $([T]::IsZoomed($n))"
  [T]::Go(1000, 500); Start-Sleep 1; [T]::Light(2); Start-Sleep -Milliseconds 150; [T]::Click(); Start-Sleep 2; "click green again: maximized = $([T]::IsZoomed($n))"
  [T]::Go(1000, 500); [T]::ShowWindow($n, 3) | Out-Null; Start-Sleep 2
  [T]::Go(1000, 500); Start-Sleep 1; [T]::Light(2); Start-Sleep -Milliseconds 1500
  "resting on green, maximized: Move & Resize open = $([T]::Find('', 'Move & Resize') -ne 0)"
  Shoot "6-maximized"
  $c = [T]::Find("", "Move & Resize"); [T]::Go(1000, 500); Start-Sleep -Milliseconds 400; [T]::Light(2); Start-Sleep -Milliseconds 720
  "back on green while it is open: the same panel = $($c -ne 0 -and [T]::Find('', 'Move & Resize') -eq $c)"
  [T]::Click(); Start-Sleep 2; "click green with the panel open: maximized = $([T]::IsZoomed($n)), panel open = $([T]::Find('', 'Move & Resize') -ne 0)"
  [T]::Go(300, 900); [T]::Click(); Start-Sleep 1; [T]::ShowWindow($n, 9) | Out-Null; [T]::SetForegroundWindow($n) | Out-Null; Start-Sleep 3
  # hold, then pick the left half
  [T]::Light(2); Start-Sleep -Milliseconds 100; [T]::Down(); Start-Sleep -Milliseconds 800; [T]::Up(); Start-Sleep 1
  $c = [T]::Find('', 'Move & Resize'); [T]::Tile($c); Start-Sleep -Milliseconds 300; [T]::Click(); Start-Sleep 2; "hold green, left half: $([T]::Shape($n))"
  [T]::MoveWindow($n, 200, 260, 760, 520, $true) | Out-Null; [T]::SetForegroundWindow($n) | Out-Null; Start-Sleep 3
  # pressed on red, let go elsewhere: nothing may happen
  [T]::Light(0); Start-Sleep -Milliseconds 200; [T]::Down(); Start-Sleep -Milliseconds 200; [T]::Go(930, 400); Start-Sleep -Milliseconds 200; [T]::Up(); Start-Sleep 1
  "red, let go elsewhere: window still there = $([T]::IsWindow($n))"
  # pressed elsewhere, let go on red: nothing may happen
  [T]::Go(600, 500); Start-Sleep -Milliseconds 300; [T]::Down(); Start-Sleep -Milliseconds 200; [T]::Light(0); Start-Sleep -Milliseconds 200; [T]::Up(); Start-Sleep 1
  "pressed elsewhere, let go on red: window still there = $([T]::IsWindow($n))"
  [T]::Light(1); Start-Sleep -Milliseconds 200; [T]::Click(); Start-Sleep 2; "click yellow: minimized = $([T]::IsIconic($n))"
  [T]::ShowWindow($n, 9) | Out-Null; [T]::SetForegroundWindow($n) | Out-Null; Start-Sleep 3
  [T]::Light(0); Start-Sleep -Milliseconds 200; [T]::Click(); Start-Sleep 2; "click red: closed = $(-not [T]::IsWindow($n))"
}
if ($Scene -eq "panels") {
  [T]::Go(590, 1045); Start-Sleep 1; [T]::Click(); Start-Sleep 5; [T]::Go(960, 700); Start-Sleep 2
  Shoot "7-finder"; Wait-Glass
  [T]::Go(800, 1064); Start-Sleep 1; [T]::Right(); Start-Sleep 2
  Shoot "8-menu"; Wait-Glass
  [T]::Key(0x1B, $false); [T]::Key(0x1B, $true); Start-Sleep 1
  [T]::Key(0x12, $false); [T]::Key(0x20, $false); [T]::Key(0x20, $true); [T]::Key(0x12, $true); Start-Sleep 2
  [T]::Key(0x4E, $false); [T]::Key(0x4E, $true); [T]::Key(0x4F, $false); [T]::Key(0x4F, $true); Start-Sleep 2
  Shoot "9-spotlight"
}
if ($Scene -eq "corners") {
  Notes
  Start-Process explorer.exe "$env:WINDIR"; Start-Sleep 3
  $e = [T]::Find("CabinetWClass", ""); if ($e -ne 0) { [T]::MoveWindow($e, 1000, 260, 760, 520, $true) | Out-Null }
  Start-Sleep 3
  "Notepad: $([T]::Shape($n))"; "Explorer: $([T]::Shape($e))"
  Shoot "A-corners"
}
if ($p.HasExited) { "GLASSDOCK EXITED: $($p.ExitCode)" }
"memory $([int]($p.WorkingSet64/1MB)) MB, processor $($p.TotalProcessorTime.TotalSeconds) s"
Copy-Item "$data\error.log" "$Out\error.log" -ErrorAction SilentlyContinue
if (Test-Path "$data\error.log") { Get-Content "$data\error.log" | Select-Object -First 60 }
Start-Process "$App\bin\GlassDock.exe" "--quit" -Wait; Start-Sleep 3
if (-not $p.HasExited) { "did not quit in 3 s"; Stop-Process -Id $p.Id -Force }
Get-Process notepad -ErrorAction SilentlyContinue | Stop-Process -Force
# the pictures in the log as well, for reading them back without the download
foreach ($f in Get-ChildItem $Out -Include *.jpg, *.txt, *.log -Recurse) {
  "@@begin $($f.Name)"
  $b = [Convert]::ToBase64String([IO.File]::ReadAllBytes($f.FullName))
  for ($i = 0; $i -lt $b.Length; $i += 8000) { "@@" + $b.Substring($i, [Math]::Min(8000, $b.Length - $i)) }
  "@@end"
}
exit 0
