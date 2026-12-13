# QA: launches the player on one file and records everything a viewer would see, as a
# timeline: each file that starts, each Up next / Still watching? card, skip buttons and
# toasts. Optionally answers the cards the way a viewer would. Windows PowerShell 5.1.
#
#   .\watch_session.ps1 -File <episode> -Out <timeline.json> [-OnStillWatching Continue|Stop|Ignore]
#                       [-OnUpNext Wait|PlayNow|Cancel] [-IdleStopSeconds 40] [-MaxMinutes 20] [-KeepOpen]
param(
    [Parameter(Mandatory)] [string]$File,
    [Parameter(Mandatory)] [string]$Out,
    [string]$Exe = (Join-Path $PSScriptRoot '..\..\dist\OffPlay-v0.3.0-win-x64\OffPlay.Shell.exe'),
    [ValidateSet('Continue', 'Stop', 'Ignore')] [string]$OnStillWatching = 'Continue',
    [ValidateSet('Wait', 'PlayNow', 'Cancel')] [string]$OnUpNext = 'Wait',
    [int]$IdleStopSeconds = 40,
    [double]$MaxMinutes = 20,
    [string]$ShotDir,
    [switch]$KeepOpen
)

Import-Module (Join-Path $PSScriptRoot 'OffPlayQa.psm1') -Force
$ErrorActionPreference = 'Stop'

$events = New-Object System.Collections.Generic.List[object]
$sw = [Diagnostics.Stopwatch]::StartNew()
function Note([string]$Kind, [string]$Detail) {
    $e = [pscustomobject]@{ t = [math]::Round($sw.Elapsed.TotalSeconds, 1); event = $Kind; detail = $Detail }
    $events.Add($e)
    '{0,7:F1}s  {1,-16} {2}' -f $e.t, $Kind, $Detail
}
function Shot([string]$Name) {
    if ($ShotDir) { [void](Save-OffPlayShot (Join-Path $ShotDir ($Name + '.png'))) }
}

$proc = Start-Process -FilePath (Resolve-Path $Exe) -ArgumentList ('"' + $File + '"') -PassThru
Note 'launched' (Split-Path $File -Leaf)

$AE = [System.Windows.Automation.AutomationElement]
$mpvCond = New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'mpv')
$title = $null; $upNext = $false; $still = $false; $skip = $null; $toast = $false
$lastEvent = 0.0; $files = 0; $shots = 0

while ($sw.Elapsed.TotalMinutes -lt $MaxMinutes) {
    Start-Sleep -Milliseconds 400
    if ($proc.HasExited) { Note 'player_exited' "code $($proc.ExitCode)"; break }
    try {
        $root = Get-OffPlayRoot
        if (-not $root) { continue }
        $mpv = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $mpvCond)
        $nowTitle = if ($mpv) { $mpv.Current.Name } else { $null }
        $s = Get-OffPlayUiSummary
    }
    catch { continue }

    if ($nowTitle -ne $title) {
        $title = $nowTitle; $files++; $lastEvent = $sw.Elapsed.TotalSeconds
        Note 'video_title' $title
    }
    if ($s.UpNext -and -not $upNext) {
        $lastEvent = $sw.Elapsed.TotalSeconds; Note 'up_next' $s.Texts; Shot ('upnext-' + $files)
        if ($OnUpNext -eq 'PlayNow') { Start-Sleep -Milliseconds 800; [void](Invoke-OffPlayButton 'PlayNowButton'); Note 'clicked' 'Play now' }
        if ($OnUpNext -eq 'Cancel') { Start-Sleep -Milliseconds 800; [void](Invoke-OffPlayButton 'CancelButton'); Note 'clicked' 'Cancel' }
    }
    if ($s.StillWatching -and -not $still) {
        $lastEvent = $sw.Elapsed.TotalSeconds; Note 'still_watching' $s.Texts; Shot ('stillwatching-' + $files)
        if ($OnStillWatching -eq 'Continue') { Start-Sleep -Milliseconds 800; [void](Invoke-OffPlayButton 'ContinueButton'); Note 'clicked' 'Continue' }
        if ($OnStillWatching -eq 'Stop') { Start-Sleep -Milliseconds 800; [void](Invoke-OffPlayButton 'StopButton'); Note 'clicked' 'Stop' }
    }
    if ($s.SkipButton -ne $skip) {
        $lastEvent = $sw.Elapsed.TotalSeconds
        if ($s.SkipButton) { Note 'skip_button' $s.SkipButton } else { Note 'skip_button_gone' '' }
    }
    if ($s.Toast -and -not $toast) { $lastEvent = $sw.Elapsed.TotalSeconds; Note 'toast' $s.Texts; Shot ('toast-' + $files) }
    $upNext = $s.UpNext; $still = $s.StillWatching; $skip = $s.SkipButton; $toast = $s.Toast

    if (($sw.Elapsed.TotalSeconds - $lastEvent) -gt $IdleStopSeconds -and -not $upNext -and -not $still) {
        Note 'idle_stop' "nothing new for $IdleStopSeconds s; cards visible: none"
        Shot 'final'
        break
    }
}

if (-not $proc.HasExited -and -not $KeepOpen) {
    [void]$proc.CloseMainWindow()
    if (-not $proc.WaitForExit(8000)) { Stop-Process -Id $proc.Id -Force; Note 'forced_kill' '' } else { Note 'closed' "exit code $($proc.ExitCode)" }
}
$events | ConvertTo-Json -Depth 4 | Set-Content -Path $Out -Encoding UTF8
