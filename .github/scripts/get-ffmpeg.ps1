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
# The LGPL wants the source of exactly the shipped version: name the commit and keep its source for the release.
$line = (& $bin.FullName -hide_banner -version | Select-Object -First 1)
if ($line -notmatch "version \S*-g([0-9a-f]{7,40})\b") { throw "No commit in the FFmpeg version: $line" }
$commit = $Matches[1]
"$asset", $line, "Source: https://github.com/FFmpeg/FFmpeg/tree/$commit" | Set-Content (Join-Path $Destination "FFMPEG-VERSION.txt")
if ($Flavor -eq "lgpl") {
    Invoke-WebRequest "https://github.com/FFmpeg/FFmpeg/archive/$commit.tar.gz" -OutFile (Join-Path $Destination "FFmpeg-source-$commit.tar.gz")
}
