# Builds OffPlay for Windows into dist\: self-contained UI + worker, the native analysis tools
# and libmpv mirroring the development lib\ layout, plus licenses and the quick-start guide.
# Produces two things:
#   - a portable zip next to the folder (unzip and run; does not update itself), and
#   - an installer and its update files, made with Velopack (vpk, a local dotnet tool):
#     <UpdateSource>\<PackId>-win-Setup.exe, the full package, and releases.win.json. An
#     installed copy looks for updates in that same folder.
#
# A test install keeps its own name, Start-menu entry and data:
#   tools\package.ps1 -Version 0.9.0 -PackId OffPlayQA -UpdateSource <folder> -DataDir '%TEMP%\offplay-qa-install'
param(
    [string]$Version = '1.0.1',
    [string]$PackId = 'OffPlay',
    [string]$UpdateSource = '',
    [string]$DataDir = '',
    [switch]$NoInstaller
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $UpdateSource) { $UpdateSource = Join-Path $root 'releases' }
$suffix = if ($PackId -eq 'OffPlay') { '' } else { '-' + $PackId }
$stage = Join-Path $root ('dist\OffPlay-v' + $Version + $suffix + '-win-x64')

Write-Host ('staging into ' + $stage)
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

& dotnet publish (Join-Path $root 'src\OffPlay.Shell\OffPlay.Shell.csproj') -c Release -r win-x64 --self-contained true "-p:Version=$Version" -o $stage --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'shell publish failed' }

$worker = Join-Path $stage 'worker'
& dotnet publish (Join-Path $root 'src\OffPlay.Worker\OffPlay.Worker.csproj') -c Release -r win-x64 --self-contained true "-p:Version=$Version" -o $worker --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'worker publish failed' }

# Native tools, mirroring the development lib\ layout that NativeTools resolves by walk-up
# (the worker's own bin folder sits one level below the stage root, so it resolves too).
$libFfmpeg = Join-Path $stage 'lib\ffmpeg\bin'
$libChromaprint = Join-Path $stage 'lib\chromaprint'
New-Item -ItemType Directory -Force -Path $libFfmpeg, $libChromaprint | Out-Null
Copy-Item (Join-Path $root 'lib\ffmpeg\bin\ffmpeg.exe') $libFfmpeg
Copy-Item (Join-Path $root 'lib\ffmpeg\bin\ffprobe.exe') $libFfmpeg
Copy-Item (Join-Path $root 'lib\chromaprint\fpcalc.exe') $libChromaprint

if (-not (Test-Path (Join-Path $stage 'libmpv-2.dll'))) {
    Copy-Item (Join-Path $root 'lib\mpv\libmpv-2.dll') $stage
}

Copy-Item (Join-Path $root 'LICENSE') $stage
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $stage
Copy-Item (Join-Path $root 'docs\quickstart.md') $stage

# Where an installed copy looks for updates, and (test installs only) its own data folder.
[System.IO.File]::WriteAllText((Join-Path $stage 'update-source.txt'), $UpdateSource + "`r`n")
if ($DataDir) { [System.IO.File]::WriteAllText((Join-Path $stage 'datadir.txt'), $DataDir + "`r`n") }

$zip = $stage + '.zip'
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
Write-Host ('portable package ready: ' + $zip)

if ($NoInstaller) { return }

$title = if ($PackId -eq 'OffPlay') { 'OffPlay' } else { 'OffPlay (' + $PackId + ')' }
$shortcuts = if ($PackId -eq 'OffPlay') { 'Desktop,StartMenuRoot' } else { 'StartMenuRoot' }
New-Item -ItemType Directory -Force -Path $UpdateSource | Out-Null
Push-Location $root
try {
    & dotnet vpk pack --skip-updates --yes `
        --packId $PackId --packVersion $Version --packDir $stage --runtime win-x64 `
        --mainExe 'OffPlay.Shell.exe' --packTitle $title --packAuthors 'OffPlay' `
        --icon (Join-Path $root 'src\OffPlay.Shell\Assets\offplay.ico') `
        --shortcuts $shortcuts --outputDir $UpdateSource
    if ($LASTEXITCODE -ne 0) { throw 'vpk pack failed' }
}
finally {
    Pop-Location
}
Write-Host ('installer and update files ready in: ' + $UpdateSource)
