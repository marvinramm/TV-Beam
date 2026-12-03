# Downloads the newest stable FFmpeg build for Windows from BtbN/FFmpeg-Builds.
#   -Flavor lgpl : shipped with TV Beam (no GPL parts; uses the GPU encoders / Media Foundation)
#   -Flavor gpl  : used by the tests on CI runners, which have no GPU (adds libx264)
param([Parameter(Mandatory)][ValidateSet("lgpl", "gpl")][string]$Flavor, [Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = "Stop"
$names = gh release view latest -R BtbN/FFmpeg-Builds --json assets --jq ".assets[].name"
$pattern = "^ffmpeg-n(\d+\.\d+)-latest-win64-$Flavor-\d+\.\d+\.zip$"
$asset = $names | Where-Object { $_ -match $pattern } |
    Sort-Object { [version]([regex]::Match($_, $pattern).Groups[1].Value) } | Select-Object -Last 1
if (-not $asset) { throw "No $Flavor build found" }
Write-Host "Using $asset"
$tmp = Join-Path $env:RUNNER_TEMP "ffmpeg-$Flavor"
gh release download latest -R BtbN/FFmpeg-Builds -p $asset -D $tmp --clobber
Expand-Archive (Join-Path $tmp $asset) -DestinationPath $tmp -Force
$bin = Get-ChildItem $tmp -Recurse -Filter ffmpeg.exe | Select-Object -First 1
New-Item -ItemType Directory -Force $Destination | Out-Null
Copy-Item (Join-Path $bin.DirectoryName "*.exe") $Destination
Copy-Item (Join-Path $bin.Directory.Parent.FullName "LICENSE.txt") (Join-Path $Destination "FFMPEG-LICENSE.txt") -ErrorAction SilentlyContinue
"$asset" | Set-Content (Join-Path $Destination "FFMPEG-VERSION.txt")
