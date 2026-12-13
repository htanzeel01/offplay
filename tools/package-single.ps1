# Builds OffPlay for Windows as ONE program file: dist\OffPlay-v<Version>-single\OffPlay.exe.
# Everything is inside it: the player, the .NET runtime, libmpv, and the analysis tools (ffmpeg,
# ffprobe, fpcalc). The background analysis runs as a second copy of the same file
# (see WorkerMode.cs), so there is no separate worker program.
#
# On its first start the file unpacks its contents once into %TEMP%\.net\OffPlay\<id> (a few
# seconds); later starts reuse them. It keeps its data where the installed copy does
# (%APPDATA%\OffPlay, or OFFPLAY_DATA_DIR), and it does not update itself.
param(
    [string]$Version = '1.0.2'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$publish = Join-Path $root 'src\OffPlay.Shell\bin\single-publish'
$out = Join-Path $root ('dist\OffPlay-v' + $Version + '-single')

foreach ($tool in 'lib\ffmpeg\bin\ffmpeg.exe', 'lib\ffmpeg\bin\ffprobe.exe', 'lib\chromaprint\fpcalc.exe', 'lib\mpv\libmpv-2.dll') {
    if (-not (Test-Path (Join-Path $root $tool))) { throw ('missing ' + $tool + ' (see lib\README.md)') }
}

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
& dotnet publish (Join-Path $root 'src\OffPlay.Shell\OffPlay.Shell.csproj') -c Release -r win-x64 `
    -p:OffPlaySingleFile=true -p:DebugType=none "-p:Version=$Version" -o $publish --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

# Debug symbols (.pdb) are left beside the program by some packages; they are not needed to run.
$built = Get-ChildItem $publish -File | Where-Object Extension -ne '.pdb'
if ($built.Count -ne 1) { throw ('expected one file, got: ' + (($built | ForEach-Object Name) -join ', ')) }

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force -Path $out | Out-Null
$exe = Join-Path $out 'OffPlay.exe'
Copy-Item $built[0].FullName $exe
Remove-Item $publish -Recurse -Force

Write-Host ('one-file program ready: ' + $exe + ' (' + [math]::Round((Get-Item $exe).Length / 1MB, 1) + ' MB)')
