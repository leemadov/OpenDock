# The real update from the published v0.4.30 to this build, in a scratch folder: v0.4.30's own code picks the release, checks the
# file and hands over; then back again with the new build's code.
param([string]$New, [string]$Tag)
$ErrorActionPreference = "Stop"
$New = (Resolve-Path $New).Path; $dir = "C:\update test"; New-Item -ItemType Directory -Force $dir | Out-Null
[Net.ServicePointManager]::SecurityProtocol = "Tls12"
$old = "$dir\v0.4.30.exe"; Invoke-WebRequest -UseBasicParsing "https://github.com/leemadov/OpenDock/releases/download/v0.4.30/GlassDock.exe" -OutFile $old
function Sha($f) { (Get-FileHash $f -Algorithm SHA256).Hash.ToLower() }
$bad = 0; function Say($ok, $what) { if ($ok) { "RESULT ok: $what" } else { "RESULT FAILED: $what"; $script:bad++ } }
$oldHash = Sha $old; $newHash = Sha $New; Say ($oldHash -eq "11ac18eb82c47d40824ac68ead256f2a4f93ce607781a48128c277f1792917ff") "the published v0.4.30"
$data = "$env:APPDATA\GlassDock"; Remove-Item -Recurse -Force $data -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
@("Appearance=2", "SetupOffered=True", "SetupDone=True", "FirstRun=False", "UpdateBanner=False", "Magnify=False", "pin=Finder|finder", "pin=Notepad|$env:WINDIR\notepad.exe") | Set-Content "$data\settings.txt"
$target = "$dir\GlassDock.exe"; Copy-Item $old $target; $result = "$data\Updates\last-result.txt"; New-Item -ItemType Directory -Force "$data\Updates" | Out-Null
$flags = [Reflection.BindingFlags]"Static,Public,NonPublic"
function Code($file) { [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($file)).GetType("OpenDock.Updater") }
function Call($type, $name, [object[]]$with) { $type.GetMethod($name, $flags).Invoke($null, $with) }
function Hand($type, $file, $running) {
  $bytes = [IO.File]::ReadAllBytes($file); $digest = "sha256:" + (Sha $file)
  $stage = $type.GetMethod("Stage", $flags).Invoke($null, [object[]]@([byte[]]$bytes, [string]$digest, [string]$target))
  $script = $type.GetMethod("HelperScript", $flags).Invoke($null, [object[]]@([int]$running.Id, [string]$stage, [string]$target, [string]$digest, [string]$result))
  $h = Start-Process powershell.exe -PassThru -WindowStyle Hidden -ArgumentList "-NoProfile -NonInteractive -EncodedCommand $([Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script)))"
  Start-Sleep 1; Start-Process $target "--quit" -Wait
  if (-not $h.WaitForExit(45000)) { "helper still running" }
  Start-Sleep 9
  Get-Process | Where-Object { $_.Name -like "*Dock*" } | ForEach-Object { "running: $($_.Id) $($_.Path) since $($_.StartTime)" } | Out-Host
}
function Running { Get-Process GlassDock -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $target } | Select-Object -First 1 }
$p = Start-Process $target -PassThru; Start-Sleep 9
Say (-not $p.HasExited) "v0.4.30 runs"
$before = Code $old
$real = (Invoke-WebRequest -UseBasicParsing "https://api.github.com/repos/leemadov/OpenDock/releases?per_page=30" -Headers @{ Authorization = "Bearer $env:GH_TOKEN" }).Content
$asset = { param($n) '{"name":"' + $n + '","browser_download_url":"https://github.com/leemadov/OpenDock/releases/download/' + $Tag + '/' + $n + '","digest":"sha256:' + $newHash + '","size":' + (Get-Item $New).Length + '}' }
$with = '[{"tag_name":"' + $Tag + '","name":"' + $Tag + '","draft":false,"prerelease":false,"assets":[' + (& $asset "GlassDock.exe") + ',' + (& $asset "OpenDock.exe") + ']},' + $real.TrimStart().Substring(1)
foreach ($preview in $true, $false) { $found = Call $before "SelectRelease" @([string]$with, [bool]$preview, "v0.4.30"); Say ($found -and $found.tag_name -eq $Tag -and $found.Build) "v0.4.30 finds $Tag (previews $preview)" }
Say (-not (Call $before "SelectRelease" @([string]$real, $true, "v0.4.30"))) "and nothing newer without it"
Hand $before $New $p
$n = Running
Say ($n -ne $null) "the new build runs after the update"; Say ((Sha $target) -eq $newHash) "the installed file is this build"; Say ((Sha "$target.previous") -eq $oldHash) "v0.4.30 is kept beside it"
Say ((Get-Item $target).VersionInfo.ProductVersion -eq $Tag) "it says $Tag"; Say ([IO.File]::ReadAllText($result) -like "Update installed*") "the updater's own result: $([IO.File]::ReadAllText($result))"
$s = Get-Content "$data\settings.txt"; Say (($s -contains "Magnify=False") -and ($s -contains "pin=Notepad|$env:WINDIR\notepad.exe" -or ($s -match "^pin=Notepad"))) "settings and pins are kept"
Say (-not (Call (Code $New) "SelectRelease" @([string]$with, $true, $Tag))) "the new build finds nothing newer than itself"
if ($n) { $after = Code $New; Say ((Call $after "Previous" @([string]$target)) -eq "$target.previous") "it can go back to the previous build"
  Hand $after "$target.previous" $n; Say (((Sha $target) -eq $oldHash) -and (Running)) "going back to v0.4.30 works" }
if (Test-Path "$data\error.log") { "error.log:"; Get-Content "$data\error.log" | Select-Object -First 40 }
Start-Process $target "--quit" -Wait; Start-Sleep 2; Get-Process GlassDock -ErrorAction SilentlyContinue | Stop-Process -Force
if ($bad) { exit 1 }
