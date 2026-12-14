# split-parts.ps1 -- split a file for transport, for PartAssembler to rejoin.
#
#   powershell -ExecutionPolicy Bypass -File split-parts.ps1 -Path Earth.pcube -MaxBytes 18000000
#
# Writes <name>.part00, .part01, ... plus a <name>.sha256 sidecar.
# Contributed by David Mulkey (Hopeless Engineering), 2026-09-24. Free to use.
param(
  [Parameter(Mandatory=$true)][string]$Path,
  [long]$MaxBytes = 18000000,
  [string]$Out = $null
)
$ErrorActionPreference = "Stop"
$file = Get-Item $Path
if (-not $Out) { $Out = $file.DirectoryName }
New-Item -ItemType Directory -Force -Path $Out | Out-Null

$size  = $file.Length
$n     = [Math]::Max(1, [Math]::Ceiling($size / $MaxBytes))
# Two digits normally, three past 100, so LEXICAL ORDER IS BYTE ORDER.
$width = if ($n -le 100) { 2 } else { 3 }
$chunk = [Math]::Ceiling($size / $n)
$buf   = New-Object byte[] (1MB)

$in = [IO.File]::OpenRead($file.FullName)
try {
  for ($i = 0; $i -lt $n; $i++) {
    $p = Join-Path $Out ("{0}.part{1}" -f $file.Name, $i.ToString("D$width"))
    $o = [IO.File]::Create($p)
    try {
      $left = $chunk
      while ($left -gt 0) {
        $want = [Math]::Min($buf.Length, $left)
        $got  = $in.Read($buf, 0, $want)
        if ($got -le 0) { break }
        $o.Write($buf, 0, $got); $left -= $got
      }
    } finally { $o.Close() }
    Write-Host ("  {0,12:N0}  {1}" -f (Get-Item $p).Length, (Split-Path $p -Leaf))
  }
} finally { $in.Close() }

$hash = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLower()
Set-Content -Path (Join-Path $Out ($file.Name + ".sha256")) -Value "$hash  $($file.Name)"
Write-Host ""
Write-Host ("{0}  {1:N0} bytes  sha256 {2}" -f $file.Name, $size, $hash)
Write-Host "Ship every .part file and the .sha256 sidecar to the same folder."
