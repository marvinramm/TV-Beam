# Builds the Windows packages and tests them for real on the runner:
#   TVBeam-Windows-Setup-<version>.exe     installer (Program Files, Start menu, firewall rule)
#   TVBeam-Windows-Portable-<version>.exe  single exe, no installation
# The installer is installed silently, its app self-tested, its firewall rule checked, and it is
# uninstalled again - all must succeed.
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $FfmpegDir,   # from get-ffmpeg.ps1 (LGPL build)
    [Parameter(Mandatory)] [string] $OutDir
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/../.."
$windows = Join-Path $root 'windows'
$work = Join-Path $env:RUNNER_TEMP 'tvbeam-pkg'
New-Item -ItemType Directory -Force $OutDir, $work | Out-Null
$OutDir = (Resolve-Path $OutDir).Path

function Invoke-SelfTest([string] $exe) {
    $p = Start-Process -FilePath $exe -ArgumentList '--self-test' -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "Self-test of $exe failed with exit code $($p.ExitCode)" }
    Write-Host "Self-test passed: $exe"
}

# FFmpeg + its license go next to the app.
New-Item -ItemType Directory -Force "$windows/ffmpeg/licenses" | Out-Null
Copy-Item "$FfmpegDir/ffmpeg.exe" "$windows/ffmpeg/"
Copy-Item "$FfmpegDir/FFMPEG-*.txt" "$windows/ffmpeg/licenses/"

# 1) Folder for the installer (ReadyToRun, nothing unpacked at start)
$pub = Join-Path $work 'publish'
dotnet publish "$windows/src/TvBeam.Desktop" -c Release -r win-x64 "-p:Version=$Version" -o $pub
if ($LASTEXITCODE) { throw 'publish failed' }
Invoke-SelfTest (Join-Path $pub 'TV Beam.exe')

# 2) Portable single exe
$portable = Join-Path $work 'portable'
dotnet publish "$windows/src/TvBeam.Desktop" -c Release -r win-x64 "-p:Version=$Version" -p:Portable=true -o $portable
if ($LASTEXITCODE) { throw 'portable publish failed' }
$portableExe = Join-Path $OutDir "TVBeam-Windows-Portable-$Version.exe"
Copy-Item (Join-Path $portable 'TV Beam.exe') $portableExe
Invoke-SelfTest $portableExe

# 3) Installer
$iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $iscc)) {
    choco install innosetup -y --no-progress | Out-Host
    if (-not (Test-Path $iscc)) { throw 'Inno Setup could not be installed' }
}
& $iscc "/DAppVersion=$Version" "/DPublishDir=$pub" "/O$OutDir" "$windows/installer/TvBeam.iss"
if ($LASTEXITCODE) { throw 'ISCC failed' }
$setup = Join-Path $OutDir "TVBeam-Windows-Setup-$Version.exe"

# 4) Install silently, test, uninstall
$dir = Join-Path $env:ProgramFiles 'TV Beam'
$p = Start-Process -FilePath $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-' -Wait -PassThru
if ($p.ExitCode -ne 0) { throw "Setup failed with exit code $($p.ExitCode)" }
$installed = Join-Path $dir 'TV Beam.exe'
if (-not (Test-Path $installed)) { throw "Not installed to $dir" }
Invoke-SelfTest $installed
$rule = Get-NetFirewallRule -DisplayName 'TV Beam' -ErrorAction SilentlyContinue
if (-not $rule) { throw 'Firewall rule missing' }
$filter = $rule | Get-NetFirewallAddressFilter
Write-Host "Firewall rule: $($rule.Direction) $($rule.Action), remote $($filter.RemoteAddress)"
if (-not (Get-ChildItem "$env:ProgramData\Microsoft\Windows\Start Menu\Programs" -Filter 'TV Beam.lnk' -Recurse)) {
    throw 'Start menu entry missing'
}

Start-Process -FilePath (Join-Path $dir 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
# The uninstaller re-launches itself from %TEMP%, so wait for the files to disappear.
for ($i = 0; $i -lt 60 -and (Test-Path $installed); $i++) { Start-Sleep -Seconds 1 }
if (Test-Path $installed) { throw 'Uninstall did not remove the app' }
if (Get-NetFirewallRule -DisplayName 'TV Beam' -ErrorAction SilentlyContinue) { throw 'Uninstall left the firewall rule' }
Write-Host 'Install / uninstall test passed'

Get-ChildItem $OutDir | ForEach-Object { Write-Host ("{0}  {1:N1} MB" -f $_.Name, ($_.Length / 1MB)) }
