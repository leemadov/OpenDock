# Real pictures and real clicks: the lights on the left and Windows' title bar under a cover, on other apps' windows.
# For a computer nobody is using (GitHub's test computers), like pictures.ps1, whose helpers it borrows.
#   powershell -File tests\pictures\top.ps1 <folder with bin\GlassDock.exe> <folder for the pictures> <photo> <dark|light> <True|False: Settings.MacTop>
param([string]$App, [string]$Out, [string]$Photo, [string]$Theme = "light", [string]$MacTop = "True")
$ErrorActionPreference = "Continue"
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path; $Photo = (Resolve-Path $Photo).Path; $App = (Resolve-Path $App).Path
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { "resolution: $_" }
$helpers = [regex]::Match((Get-Content -Raw "$PSScriptRoot\pictures.ps1"), '(?s)@"\r?\n(using System;.*?)\r?\n"@').Groups[1].Value
Add-Type -ReferencedAssemblies System.Drawing, System.Windows.Forms ($helpers + @"

public static class U {
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rt, B; }
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out R r, int n);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int r, int n);
  [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
  public static int Set(IntPtr h, int a, int v) { return DwmSetWindowAttribute(h, a, ref v, 4); }
  [DllImport("user32.dll")] static extern bool SystemParametersInfo(int a, int b, IntPtr c, int d);
  public static void FullDrag() { SystemParametersInfo(37, 1, IntPtr.Zero, 2); }
  public static R Frame(IntPtr h) { R r; DwmGetWindowAttribute(h, 9, out r, 16); return r; }
  public static string Say(IntPtr h) { var r = Frame(h); int nc; DwmGetWindowAttribute(h, 1, out nc, 4); return r.L + "," + r.T + " " + (r.Rt - r.L) + "x" + (r.B - r.T) + (IsZoomed(h) ? " maximized" : "") + (IsIconic(h) ? " minimized" : "") + " style " + GetWindowLong(h, -16).ToString("X") + " dwm-frame " + nc; }
  public static void Drag(int x, int y, int dx, int dy) { T.Go(x, y); Thread.Sleep(300); T.Down(); Thread.Sleep(150); for (int i = 1; i <= 20; i++) { T.Go(x + dx * i / 20, y + dy * i / 20); Thread.Sleep(15); } Thread.Sleep(100); T.Up(); Thread.Sleep(900); }
  public static void Click(int x, int y, int n) { T.Go(x, y); Thread.Sleep(400); for (int i = 0; i < n; i++) { T.Down(); Thread.Sleep(30); T.Up(); Thread.Sleep(60); } Thread.Sleep(1300); }
  public static void Dump() { PostMessage((IntPtr)0xFFFF, RegisterWindowMessage("OpenDockLightsDump"), IntPtr.Zero, IntPtr.Zero); Thread.Sleep(600); }
}
"@)
[T]::Aware(); [U]::FullDrag()
$light = if ($Theme -eq "light") { 1 } else { 0 }
$key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"
New-Item -Force $key -ErrorAction SilentlyContinue | Out-Null
Set-ItemProperty $key AppsUseLightTheme $light -Type DWord; Set-ItemProperty $key SystemUsesLightTheme $light -Type DWord
Set-ItemProperty "HKCU:\Control Panel\Desktop" WallpaperStyle 10
[T]::Wall($Photo)
Get-Process | Where-Object { $_.MainWindowHandle -ne 0 } | ForEach-Object { [T]::ShowWindow($_.MainWindowHandle, 6) | Out-Null }
$data = "$env:APPDATA\GlassDock"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
$appearance = if ($Theme -eq "light") { 1 } else { 2 }
@("Appearance=$appearance", "SetupOffered=True", "SetupDone=True", "FirstRun=False", "UpdateBanner=False", "IncludePreviewUpdates=False", "Widgets=False", "MacTop=$MacTop", "pin=Finder|finder", "pin=Settings|settings") | Set-Content "$data\settings.txt"
"Windows $([Environment]::OSVersion.Version)"

# a small app with a sidebar and a page, like Mail
$mail = "$env:TEMP\mail.ps1"
@'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()
$f = New-Object System.Windows.Forms.Form -Property @{ Text = "Mail"; StartPosition = "Manual"; Left = 80; Top = 120; Width = 860; Height = 500; BackColor = "White" }
$s = New-Object System.Windows.Forms.Panel -Property @{ Dock = "Left"; Width = 240; BackColor = [System.Drawing.Color]::FromArgb(232, 232, 236) }
$y = 24; foreach ($t in "Inbox", "Drafts", "Sent", "Archive") { $s.Controls.Add((New-Object System.Windows.Forms.Label -Property @{ Text = $t; Left = 18; Top = $y; AutoSize = $true; Font = "Segoe UI, 11" })); $y += 34 }
$f.Controls.Add($s); $f.Controls.Add((New-Object System.Windows.Forms.Label -Property @{ Text = "Nothing selected"; Left = 470; Top = 200; AutoSize = $true; Font = "Segoe UI, 12"; ForeColor = "Gray" }))
[System.Windows.Forms.Application]::Run($f)
'@ | Set-Content $mail
"One line of text.`r`nAnother line." | Set-Content "$env:TEMP\Notes.txt"
$p = Start-Process "$App\bin\GlassDock.exe" -PassThru
Start-Process powershell.exe "-NoProfile -WindowStyle Hidden -File $mail"
Start-Process notepad.exe "$env:TEMP\Notes.txt"; Start-Process explorer.exe "$env:WINDIR"; Start-Process regedit.exe
Start-Process msedge.exe "--no-first-run --no-default-browser-check --new-window about:blank" -ErrorAction SilentlyContinue
Start-Sleep 14
$m = [T]::Find("", "Mail"); $n = [T]::Find("Notepad", ""); $e = [T]::Find("CabinetWClass", ""); $r = [T]::Find("RegEdit_RegEdit", ""); $c = [T]::Find("Chrome_WidgetWin_1", "")
$places = @(@($m, 80, 120, 860, 480), @($n, 980, 120, 860, 480), @($r, 80, 620, 560, 340), @($e, 670, 620, 600, 340), @($c, 1290, 620, 560, 340))
foreach ($q in $places) { if ($q[0] -ne 0) { [T]::ShowWindow($q[0], 9) | Out-Null; [T]::MoveWindow($q[0], $q[1], $q[2], $q[3], $q[4], $true) | Out-Null; [T]::SetForegroundWindow($q[0]) | Out-Null; Start-Sleep 1 } }
if ($m -ne 0) { [T]::SetForegroundWindow($m) | Out-Null }
[T]::Go(960, 600); Start-Sleep 4
[T]::Lift(); [T]::Shot("$Out\1-all.png"); [T]::List() | Set-Content "$Out\windows.txt"; Start-Sleep 9
[U]::Dump(); Copy-Item "$data\lights.txt" "$Out\lights.txt" -ErrorAction SilentlyContinue; Get-Content "$data\lights.txt" -ErrorAction SilentlyContinue
foreach ($q in @("mail", $m), @("notepad", $n), @("regedit", $r), @("explorer", $e), @("edge", $c)) { "$($q[0]) $($q[1]): $([U]::Say($q[1]))" }

# resizing by the edges, with and without the cover
foreach ($edge in 1, 2, 4) {
  # (the window is 80 + 860 wide, 7 of it the invisible border)
  $a = [U]::Frame($m); [U]::Drag(933 - $edge, 370, 50, 0); $b = [U]::Frame($m); "RESIZE by the right edge, {0} px in: {1}  [{2}]" -f $edge, (($b.Rt - $a.Rt) -gt 30), [U]::Say($m)
  [T]::MoveWindow($m, 80, 120, 860, 480, $true) | Out-Null; Start-Sleep 1
}
if ($MacTop -eq "True" -and $m -ne 0) {
  function Step($what, $ok) { "CHECK {0} {1}  [{2}]" -f $(if ($ok) { "ok " } else { "BAD" }), $what, [U]::Say($m) }
  $a = [U]::Frame($m); [U]::Drag($a.Rt - 60, $a.T + 15, 70, 30); $b = [U]::Frame($m)
  Step "drag where Windows' buttons are" (($b.L - $a.L) -gt 40 -and ($b.T - $a.T) -gt 15)
  $a = $b; [U]::Drag($a.L + 400, $a.T + 15, -70, -30); $b = [U]::Frame($m)
  [U]::Dump(); Get-Content "$data\lights.txt" | Select-String "^$m "
  Step "drag the middle of the title bar" (($a.L - $b.L) -gt 40)
  "TIME $(Get-Date -Format HH:mm:ss.fff) beside"; $a = $b; [U]::Drag($a.L + 84, $a.T + 24, 60, 20); $b = [U]::Frame($m)
  Step "drag beside the lights" (($b.L - $a.L) -gt 30)
  "@@@"; Get-Content "$data\trace.txt" | Select-Object -Last 60 | ForEach-Object { "TRACE $_" }; Stop-Process -Name GlassDock -Force; exit
  [U]::Click($b.Rt - 60, $b.T + 15, 2); Step "double-click where the buttons are: maximized" ([U]::IsZoomed($m))
  [T]::Go(960, 700); Start-Sleep 2; [T]::Lift(); [T]::Shot("$Out\2-maximized.png"); Start-Sleep 9
  $b = [U]::Frame($m); [U]::Click($b.L + 500, $b.T + 12, 2); Step "double-click in the middle: restored" (-not [U]::IsZoomed($m))
  $b = [U]::Frame($m); [T]::Go($b.L + 41, $b.T + 16); Start-Sleep 1; [T]::Lift(); [T]::Shot("$Out\3-pointer-on-lights.png"); Start-Sleep 9
  [U]::Click($b.L + 62, $b.T + 16, 1); Step "green light: maximized" ([U]::IsZoomed($m)); Start-Sleep 1
  $b = [U]::Frame($m); [U]::Click($b.L + 62, $b.T + 16, 1); Step "green light again: restored" (-not [U]::IsZoomed($m)); Start-Sleep 1
  $b = [U]::Frame($m); [U]::Click($b.L + 41, $b.T + 16, 1); Step "yellow light: minimized" ([U]::IsIconic($m))
  [T]::ShowWindow($m, 9) | Out-Null; Start-Sleep 2
  if ($n -ne 0) { [T]::SetForegroundWindow($n) | Out-Null; Start-Sleep 1; $b = [U]::Frame($n); [U]::Click($b.L + 30, $b.T + 42, 1); [T]::Lift(); [T]::Shot("$Out\4-notepad-menu.png"); [T]::Key(0x1B, $false); [T]::Key(0x1B, $true); Start-Sleep 9 }
  # dragging: a picture while the window is on its way
  $b = [U]::Frame($m); [T]::SetForegroundWindow($m) | Out-Null; Start-Sleep 2; [T]::Lift(); [T]::Go($b.L + 400, $b.T + 15); Start-Sleep -m 200; [T]::Down()
  for ($i = 1; $i -le 40; $i++) { [T]::Go($b.L + 400 + 12 * $i, $b.T + 15 + 4 * $i); Start-Sleep -m 8; if ($i -eq 30) { [T]::Shot("$Out\5-while-dragging.png") } }
  [T]::Up(); Start-Sleep 9
  # out of the Dock's picture and back: the corners and the bar right after
  [T]::ShowWindow($m, 6) | Out-Null; Start-Sleep 2; [T]::ShowWindow($m, 9) | Out-Null; Start-Sleep 2; [T]::SetForegroundWindow($m) | Out-Null; Start-Sleep 2; [T]::Lift(); [T]::Shot("$Out\7-back-from-minimized.png"); Start-Sleep 9
  $before = [U]::Say($m); [U]::Dump(); Get-Content "$data\lights.txt" | Select-String "^$m "
  # GlassDock gone without a goodbye, started again, and quit: every window as Windows draws it
  if ($p.HasExited) { "GLASSDOCK EXITED EARLY: $($p.ExitCode)" }
  Get-Process GlassDock -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 4; [T]::Shot("$Out\6-glassdock-killed.png")
  $p = Start-Process "$App\bin\GlassDock.exe" -PassThru; Start-Sleep 14; "restarted: $([U]::Say($m)) / $([U]::Say($n))"; [T]::SetForegroundWindow($m) | Out-Null; Start-Sleep 3; [T]::Lift(); [T]::Shot("$Out\9-after-restart.png"); Start-Sleep 9; [U]::Dump(); Get-Content "$data\lights.txt"; "restarted, later: $([U]::Say($m)) / $([U]::Say($n))"; Get-Content "$data\error.log" -ErrorAction SilentlyContinue | Select-Object -First 30
  Start-Process "$App\bin\GlassDock.exe" "--quit" -Wait; Start-Sleep 5; "after quitting: mail $([U]::Say($m)) / notepad $([U]::Say($n)) / regedit $([U]::Say($r))"; [T]::Shot("$Out\8-after-quitting.png")
  "after the kill: $([U]::Say($m)) (before: $before)"
}
if (Test-Path "$data\error.log") { "error.log:"; Get-Content "$data\error.log" | Select-Object -First 40; Copy-Item "$data\error.log" "$Out\error.log" }
Get-Process GlassDock, notepad, regedit, msedge -ErrorAction SilentlyContinue | Stop-Process -Force
# the pictures in the log as well, for reading them back without the download
foreach ($f in Get-ChildItem $Out -Include *.jpg, windows.txt -Recurse) {
  "@@begin $($f.Name)"
  $b = [Convert]::ToBase64String([IO.File]::ReadAllBytes($f.FullName))
  for ($i = 0; $i -lt $b.Length; $i += 8000) { "@@" + $b.Substring($i, [Math]::Min(8000, $b.Length - $i)) }
  "@@end"
}
exit 0
