# Hopeless Water / Hopeless Hydro Torch test: measurements on the Torch host. By David Mulkey (Hopeless Engineering). 2026-10-31.
#   powershell -ExecutionPolicy Bypass -File measure.ps1 -Instance "D:\Torch\Instance" -World "D:\Torch\Instance\Saves\<World>" [-TorchLog "D:\Torch\Logs\Torch-xxxx.log"]
# Writes measure-<yyyyMMdd-HHmm>.txt next to this script:
#   1. every .vx2 voxel file in the world, its size, and the total (the voxel ice changes voxels: the files grow where it is laid);
#   2. the plugins' files in the world (HopelessHydro.hydro, HopelessWater.lakes, the hole and frozen-grid files) and their sizes;
#   3. join time per player: Torch's connection line for his Steam id -> the plugins' "player <id> joined with" line (sent when his world
#      has loaded). Torch's log format varies by version: every Torch line that names the Steam id is printed, and the first one is used.
# Reads only. It changes nothing on the server.
param(
  [Parameter(Mandatory=$true)][string]$Instance,
  [Parameter(Mandatory=$true)][string]$World,
  [string]$TorchLog = ""
)
$ErrorActionPreference = "Continue"
$out = Join-Path $PSScriptRoot ("measure-" + (Get-Date -Format "yyyyMMdd-HHmm") + ".txt")
$lines = New-Object System.Collections.Generic.List[string]
function Say($s) { $lines.Add($s); Write-Host $s }

Say "Hopeless Torch test measurements, $(Get-Date -Format u)"
Say "instance: $Instance"
Say "world:    $World"
Say ""
Say "== 1. voxel files (.vx2)"
$vx = Get-ChildItem -LiteralPath $World -Filter *.vx2 -File -ErrorAction SilentlyContinue | Sort-Object Length -Descending
$total = 0
foreach ($f in $vx) { $total += $f.Length; Say ("{0,14:N0}  {1}  {2}" -f $f.Length, $f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"), $f.Name) }
Say ("{0,14:N0}  total in {1} file(s)" -f $total, @($vx).Count)
Say ""
Say "== 2. the plugins' files in the world"
foreach ($pat in @("HopelessHydro.*", "HopelessWater.*")) {
  Get-ChildItem -LiteralPath $World -Filter $pat -File -Recurse -ErrorAction SilentlyContinue | ForEach-Object { Say ("{0,14:N0}  {1}" -f $_.Length, $_.FullName.Substring($World.Length).TrimStart('\')) }
}
Say ""
Say "== 3. join times"
$wlog = Join-Path $Instance "HopelessWater\HopelessWater.log"
$hlog = Join-Path $Instance "HopelessHydro\HopelessHydro.log"
if ($TorchLog -eq "") {
  $cand = Get-ChildItem -LiteralPath (Join-Path (Split-Path $Instance -Parent) "Logs") -Filter *.log -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
  if ($cand) { $TorchLog = $cand.FullName }
}
Say "torch log: $TorchLog"
$torch = @(); if ($TorchLog -ne "" -and (Test-Path $TorchLog)) { $torch = Get-Content -LiteralPath $TorchLog }
foreach ($log in @($wlog, $hlog)) {
  if (-not (Test-Path $log)) { Say "missing: $log"; continue }
  Say "-- $log"
  foreach ($l in (Get-Content -LiteralPath $log)) {
    if ($l -match '^(\d\d:\d\d:\d\d\.\d+)\s+net: player (\d+) joined with (.*)$') {
      $t1 = [TimeSpan]::Parse($matches[1]); $id = $matches[2]; $what = $matches[3]
      Say "  hello from $id at $($matches[1]): $what"
      $hit = $torch | Where-Object { $_ -match $id } | Select-Object -First 5
      foreach ($h in $hit) { Say "    torch: $h" }
      $first = $hit | Select-Object -First 1
      if ($first -and $first -match '(\d\d:\d\d:\d\d(\.\d+)?)') {
        $t0 = [TimeSpan]::Parse($matches[1]); $d = $t1 - $t0; if ($d.TotalSeconds -lt 0) { $d = $d.Add([TimeSpan]::FromDays(1)) }
        Say ("    JOIN TIME {0:N1} s (Torch's first line for this player -> his plugin's hello)" -f $d.TotalSeconds)
      } else { Say "    join time: no Torch line names this Steam id -- read the Torch log by hand" }
    }
    elseif ($l -match 'WARNING') { Say "  $l" }
  }
}
$lines | Set-Content -LiteralPath $out -Encoding UTF8
Write-Host "written: $out"
