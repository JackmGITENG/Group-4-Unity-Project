# EOSAT-1 VR - demo PC pre-flight check (Design Day, GNG1103 Artemis 3 - GP4)
#
# Run it from the build folder (next to EOSAT1.exe), on the PC that will run the demo:
#     double-click check_demo_pc.bat      (or: powershell -ExecutionPolicy Bypass -File check_demo_pc.ps1)
# No administrator rights needed. Nothing is installed or changed; it only reads and prints PASS / WARN / FAIL lines,
# and saves the same lines to vr_logs\preflight_<date>.txt (or to the user's temp folder if vr_logs is not writable).

$ErrorActionPreference = "SilentlyContinue"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$lines = New-Object System.Collections.Generic.List[string]
$fails = 0; $warns = 0

function Say([string]$status, [string]$what, [string]$detail) {
    $line = "{0,-5} {1}: {2}" -f $status, $what, $detail
    $script:lines.Add($line)
    switch ($status) {
        "PASS" { Write-Host $line -ForegroundColor Green }
        "WARN" { Write-Host $line -ForegroundColor Yellow; $script:warns++ }
        "FAIL" { Write-Host $line -ForegroundColor Red; $script:fails++ }
        default { Write-Host $line }
    }
}

Write-Host ""
Write-Host "EOSAT-1 VR demo PC check - $(Get-Date -Format 'yyyy-MM-dd HH:mm')" -ForegroundColor Cyan
Write-Host "Folder: $here"
Write-Host ""

# 1. The app itself
if (Test-Path (Join-Path $here "EOSAT1.exe")) { Say "PASS" "App" "EOSAT1.exe found" }
else { Say "FAIL" "App" "EOSAT1.exe not found in this folder - run this script from the build folder" }

$settings = Join-Path $here "eosat1_settings.json"
if (Test-Path $settings) {
    try {
        $j = Get-Content $settings -Raw | ConvertFrom-Json
        Say "INFO" "Settings" ("source={0}  url={1}  language={2}  quality={3}  team={4}" -f $j.source, $j.url, $j.language, $j.quality, $j.team)
    } catch { Say "WARN" "Settings" "eosat1_settings.json is not valid JSON - the app will use its defaults" }
} else { Say "WARN" "Settings" "eosat1_settings.json missing - the app will create one with the defaults" }

# 2. Graphics card
$gpus = Get-CimInstance Win32_VideoController | Where-Object { $_.Name -notmatch "Virtual|Remote|Basic Display|Basic Render|Parsec|DisplayLink" }
$discreteGpus = @($gpus | Where-Object { $_.Name -match "NVIDIA|GeForce|RTX|GTX|Quadro|Radeon RX|Radeon Pro|Arc A|Arc B" })
if ($gpus) {
    foreach ($g in $gpus) {
        $name = $g.Name
        if ($discreteGpus -contains $g) { Say "PASS" "GPU" "$name - dedicated graphics" }
        elseif ($discreteGpus.Count -gt 0) { Say "INFO" "GPU" "$name - integrated graphics also present (hybrid laptop): in Windows Settings > System > Display > Graphics, set EOSAT1.exe to 'High performance' so it uses the dedicated GPU" }
        else { Say "WARN" "GPU" "$name - integrated graphics only: set quality Low (menu > Info > Quality, or quality=low in eosat1_settings.json); PC VR may not run smoothly" }
    }
} else { Say "WARN" "GPU" "could not read the graphics card name" }

# 3. Power (laptops slow down on battery)
$bat = Get-CimInstance Win32_Battery
if ($bat) {
    if ($bat.BatteryStatus -eq 1) { Say "WARN" "Power" ("ON BATTERY ({0} %) - plug the charger in: frame rate drops on battery" -f $bat.EstimatedChargeRemaining) }
    else { Say "PASS" "Power" ("on AC power ({0} %)" -f $bat.EstimatedChargeRemaining) }
} else { Say "INFO" "Power" "no battery found (desktop PC)" }

# 4. Active OpenXR runtime (which program the headset app talks to)
$rt = (Get-ItemProperty "HKLM:\SOFTWARE\Khronos\OpenXR\1" -Name ActiveRuntime).ActiveRuntime
if ($rt) {
    $which = if ($rt -match "oculus|Meta") { "Meta Quest Link" } elseif ($rt -match "steamvr|Steam") { "SteamVR" } elseif ($rt -match "MixedReality|WMR") { "Windows Mixed Reality" } else { "other" }
    if (Test-Path $rt) { Say "PASS" "OpenXR runtime" "$which ($rt)" }
    else { Say "FAIL" "OpenXR runtime" "registered ($rt) but the file is missing - reinstall / repair the headset software" }
} else { Say "FAIL" "OpenXR runtime" "none registered - install Meta Quest Link (or SteamVR) and set it as the OpenXR runtime. Without it the app runs as the desktop view only" }

# 5. Headset software present?
$metaPaths = @("$env:ProgramFiles\Meta Horizon\Support\oculus-runtime", "$env:ProgramFiles\Oculus\Support\oculus-runtime")
$meta = $metaPaths | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($meta) { Say "PASS" "Meta Quest Link app" "installed ($meta)" } else { Say "WARN" "Meta Quest Link app" "not found (needed for Quest over cable or Air Link)" }
$steamPaths = @("${env:ProgramFiles(x86)}\Steam\steamapps\common\SteamVR", "$env:ProgramFiles\Steam\steamapps\common\SteamVR")
$steam = $steamPaths | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($steam) { Say "PASS" "SteamVR" "installed ($steam)" } else { Say "INFO" "SteamVR" "not found (only needed for Steam Link or non-Meta headsets)" }
$ovr = Get-Process -Name "OVRServer_x64" -ErrorAction SilentlyContinue
if ($ovr) { Say "PASS" "Meta runtime service" "OVRServer is running" } elseif ($meta) { Say "WARN" "Meta runtime service" "OVRServer not running - open the Meta Quest Link app before starting EOSAT1" }

# 6. Network: the cloud link (wss://ops.c2o.live) and the ground track page (https://wall.c2o.live)
foreach ($h in @("ops.c2o.live", "wall.c2o.live")) {
    try {
        $r = Invoke-WebRequest -Uri ("https://" + $h + "/") -Method Head -TimeoutSec 8 -UseBasicParsing
        Say "PASS" "HTTPS $h" ("answered (HTTP {0})" -f [int]$r.StatusCode)
    } catch {
        $code = $null
        if ($_.Exception.Response) { $code = [int]$_.Exception.Response.StatusCode }
        if ($code) { Say "PASS" "HTTPS $h" "reachable (HTTP $code - the server answered)" }
        else {
            $tcp = Test-NetConnection -ComputerName $h -Port 443 -WarningAction SilentlyContinue
            if ($tcp.TcpTestSucceeded) { Say "PASS" "HTTPS $h" "port 443 open (no web answer - may be normal when the sim is not running)" }
            else { Say "FAIL" "HTTPS $h" "not reachable - no internet, or this network blocks it. Fall back to vr_stub or the sample file" }
        }
    }
}
$wifi = Get-NetAdapter | Where-Object { $_.Status -eq "Up" } | Select-Object -First 3 Name, InterfaceDescription, LinkSpeed
foreach ($a in $wifi) { Say "INFO" "Network adapter" ("{0} - {1} - {2}" -f $a.Name, $a.InterfaceDescription, $a.LinkSpeed) }
$band = (netsh wlan show interfaces) -match "^\s*(Band|Radio type|Channel)\s*:"
if ($band) { Say "INFO" "Wi-Fi" (($band | ForEach-Object { $_.Trim() }) -join "; ") }

# 7. Write access to the build folder (vr_logs) and free disk space
$logs = Join-Path $here "vr_logs"
try {
    New-Item -ItemType Directory -Force -Path $logs | Out-Null
    $probe = Join-Path $logs ".write_test"
    Set-Content -Path $probe -Value "x" -ErrorAction Stop
    Remove-Item $probe -Force
    Say "PASS" "Write access" "vr_logs can be written ($logs)"
    $out = $logs
} catch {
    Say "WARN" "Write access" "this folder is read-only: the app will save its logs in %USERPROFILE%\AppData\LocalLow\...\vr_logs and say so on screen. Copy the build to the Desktop to avoid this"
    $out = $env:TEMP
}
$drive = (Get-Item $here).PSDrive
$freeGb = [math]::Round($drive.Free / 1GB, 1)
if ($freeGb -ge 2) { Say "PASS" "Disk space" "$freeGb GB free on $($drive.Name):" }
elseif ($freeGb -ge 0.5) { Say "WARN" "Disk space" "only $freeGb GB free on $($drive.Name): (recordings use about 1 MB per minute)" }
else { Say "FAIL" "Disk space" "$freeGb GB free on $($drive.Name): - free some space" }

# 8. Python for the test kit (optional)
$py = Get-Command python -ErrorAction SilentlyContinue
if ($py) { Say "PASS" "Python" "found ($($py.Source)) - vr_kit\vr_stub.py can be used as the fallback data source" }
else { Say "INFO" "Python" "not found - the vr_stub fallback needs Python 3; use the sample file instead" }

Write-Host ""
$summary = if ($fails -gt 0) { "RESULT: $fails FAIL, $warns WARN - fix the FAIL lines before the demo" } elseif ($warns -gt 0) { "RESULT: no FAIL, $warns WARN - read the WARN lines" } else { "RESULT: all PASS" }
$lines.Add(""); $lines.Add($summary)
Write-Host $summary -ForegroundColor $(if ($fails -gt 0) { "Red" } elseif ($warns -gt 0) { "Yellow" } else { "Green" })
$file = Join-Path $out ("preflight_" + (Get-Date -Format "yyyyMMdd_HHmmss") + ".txt")
$lines | Set-Content -Path $file -Encoding UTF8
Write-Host "Saved to $file"
