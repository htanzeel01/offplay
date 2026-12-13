# QA: short end-to-end cases on the packaged player, driven through UI Automation.
# Covers checklist IDs AN-03, AN-04, AN-07, AN-09, SK-03, SK-04, SK-09, ST-01.
# Windows PowerShell 5.1.
#
# Written for v0.3.0. Later builds have a control bar and a "Still watching?" switch: use
# controls_cases.ps1 for those, and expect the still0 and cancel cases here to read differently.
#
#   .\player_cases.ps1 -Folder <series folder> -Out <evidence folder> [-Only cancel,playnow,...]
#
# The cases assume the folder has been analysed, that its first episode is S01E01 and that
# its second episode has an auto-skippable intro marker starting at -SkipMarkerStart seconds.
#
# WARNING: this rewrites resume, watched, settings and manual marks in the live store
# (%APPDATA%\OffPlay\offplay.db). Copy that file away first and put it back afterwards.
param(
    [Parameter(Mandatory)] [string]$Folder,
    [Parameter(Mandatory)] [string]$Out,
    [string]$Exe = (Join-Path $PSScriptRoot '..\..\dist\OffPlay-v0.3.0-win-x64\OffPlay.Shell.exe'),
    [double]$SkipMarkerStart = 197.6,
    [string[]]$Only
)
$ErrorActionPreference = 'Continue'
Import-Module (Join-Path $PSScriptRoot 'OffPlayQa.psm1') -Force
$store = Join-Path $PSScriptRoot 'store.py'
$episodes = @(Get-ChildItem -LiteralPath $Folder -File | Sort-Object Name)
$first = $episodes[0].FullName
$secondName = $episodes[1].Name
New-Item -ItemType Directory -Force $Out | Out-Null

function Sql { python $store sql @args }
function Seed { python $store seed-tail $Folder --before-end 8 | Out-Null }
function Clear-Progress { python $store clear-progress $Folder | Out-Null }
function Setting($k, $v) { python $store setting $k $v | Out-Null }
function Playhead([string]$Name) { Sql 'select round(r.position_seconds,1) from resume_positions r join files f on f.file_hash = r.file_hash where f.display_name = ?' $Name }
function Title {
    try {
        $root = Get-OffPlayRoot
        $c = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'mpv')
        $m = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
        if ($m) { $m.Current.Name } else { '(none)' }
    } catch { '(error)' }
}
function Controls {
    try {
        (Get-OffPlayUi | ForEach-Object {
            $x = $_.Type + ':' + $_.Id + ':' + $_.Name
            if ($_.Toggle) { $x += '=' + $_.Toggle }
            if ($null -ne $_.Value) { $x += '=' + $_.Value }
            $x
        }) -join ' ; '
    } catch { '(error)' }
}
function Summary { try { Get-OffPlayUiSummary } catch { $null } }
function Start-Player { $script:p = Start-Process (Resolve-Path $Exe) -ArgumentList ('"' + $first + '"') -PassThru; $script:sw = [Diagnostics.Stopwatch]::StartNew() }
function Stop-Player {
    if ($script:p -and -not $script:p.HasExited) {
        [void]$script:p.CloseMainWindow()
        if (-not $script:p.WaitForExit(8000)) { Stop-Process -Id $script:p.Id -Force; 'FORCED KILL' }
    }
}
function T { '{0,5:F1}s' -f $script:sw.Elapsed.TotalSeconds }
function Wait-For([scriptblock]$Test, [double]$Seconds) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) { $s = Summary; if ($s -and (& $Test $s)) { return $s }; Start-Sleep -Milliseconds 300 }
    $null
}
function Watch([double]$Seconds) {
    $end = (Get-Date).AddSeconds($Seconds); $last = ''
    while ((Get-Date) -lt $end) {
        $s = Summary
        $line = (Title) + ' | upnext=' + $s.UpNext + ' still=' + $s.StillWatching + ' skip=' + $s.SkipButton + ' toast=' + $s.Toast
        if ($line -ne $last) { "  $(T)  $line"; $last = $line }
        Start-Sleep -Milliseconds 400
    }
}
function Run($name) { -not $Only -or ($Only -contains $name) }
function Seed-BeforeMarker {
    Seed
    Sql 'update resume_positions set position_seconds = ? where file_hash in (select file_hash from files where display_name = ?)' ($SkipMarkerStart - 10) $secondName
}

Setting up_next_countdown_seconds 3
Setting still_watching_after_n 3
Setting auto_next True
Setting auto_skip_intro True
Setting skip_intro_first_episode_of_season False

if (Run 'cancel') {
    '=== AN-04  Cancel on Up next'
    Seed; Start-Player
    $s = Wait-For { param($s) $s.UpNext } 25
    "  $(T)  up next shown: $([bool]$s)  [$($s.Texts)]"
    Start-Sleep -Milliseconds 700; [void](Invoke-OffPlayButton 'CancelButton'); "  $(T)  clicked Cancel"
    Start-Sleep -Seconds 8
    "  $(T)  video: $(Title)"
    "  controls on screen: $(Controls)"
    [void](Save-OffPlayShot (Join-Path $Out 'after-cancel.png'))
    Stop-Player
}

if (Run 'playnow') {
    '=== AN-03  Play now'
    Seed; Start-Player
    $s = Wait-For { param($s) $s.UpNext } 25
    "  $(T)  up next shown: $([bool]$s)"
    Start-Sleep -Milliseconds 500; $c = [Diagnostics.Stopwatch]::StartNew(); [void](Invoke-OffPlayButton 'PlayNowButton')
    $end = (Get-Date).AddSeconds(6); while ((Get-Date) -lt $end -and (Title) -notlike ($secondName + '*')) { Start-Sleep -Milliseconds 100 }
    '  next episode on screen after {0:F1}s: {1}' -f $c.Elapsed.TotalSeconds, (Title)
    Stop-Player
}

if (Run 'autonextoff') {
    '=== AN-09  Auto-next off'
    Setting auto_next False; Seed; Start-Player
    Watch 24
    "  controls on screen: $(Controls)"
    Stop-Player; Setting auto_next True
}

if (Run 'still0') {
    '=== AN-07  still_watching_after_n = 0 written straight to the store'
    Setting still_watching_after_n 0; Seed; Start-Player
    Watch 50
    Stop-Player
    Setting still_watching_after_n 3

    '--- and set to 0 from the settings card'
    Start-Player; Start-Sleep -Seconds 6
    [void](Invoke-OffPlayButton 'SettingsPill'); Start-Sleep -Milliseconds 800
    try { [void](Set-OffPlayNumber 'StillWatchingAfterInput' 0) } catch { "  refused: $($_.Exception.Message)" }
    Start-Sleep -Milliseconds 600
    $rv = (Find-OffPlayElement 'StillWatchingAfterInput').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current
    "  control shows $($rv.Value); declared range $($rv.Minimum)-$($rv.Maximum)"
    [void](Invoke-OffPlayButton 'CloseSettingsButton'); Start-Sleep -Milliseconds 800
    Stop-Player
    "  store: $(Sql "select value from global_settings where key = 'still_watching_after_n'")"
    Setting still_watching_after_n 3
}

if (Run 'skip') {
    "=== SK-03  Auto-skip on the second episode (marker starts at $SkipMarkerStart s), reached from the first"
    Setting still_watching_after_n 10
    Seed-BeforeMarker; Start-Player
    $s = Wait-For { param($s) $s.Toast } 45
    "  $(T)  toast shown: $([bool]$s)  [$($s.Texts)]  video: $(Title)"
    [void](Save-OffPlayShot (Join-Path $Out 'auto-skip-toast.png'))
    $c = [Diagnostics.Stopwatch]::StartNew(); $gone = $null
    while ($c.Elapsed.TotalSeconds -lt 15) { $x = Summary; if ($x -and -not $x.Toast) { $gone = $c.Elapsed.TotalSeconds; break }; Start-Sleep -Milliseconds 300 }
    '  toast stayed for about {0:F1}s' -f $gone
    Start-Sleep -Seconds 6
    "  playhead in store: $(Playhead $secondName)"
    Stop-Player

    '--- same again, pressing Undo'
    Seed-BeforeMarker; Start-Player
    $s = Wait-For { param($s) $s.Toast } 45
    "  $(T)  toast shown: $([bool]$s)"
    Start-Sleep -Milliseconds 800; "  undo clicked: $(Invoke-OffPlayButton 'UndoButton')"
    Watch 22
    "  playhead in store: $(Playhead $secondName)"
    Stop-Player
    Setting still_watching_after_n 3
}

if (Run 'settings') {
    '=== ST-01  Settings card: change, restart, read back'
    Clear-Progress; Start-Player; Start-Sleep -Seconds 6
    "  open card: $(Invoke-OffPlayButton 'SettingsPill')"; Start-Sleep -Seconds 1
    "  card: $(Controls)"
    [void](Save-OffPlayShot (Join-Path $Out 'settings-card.png'))
    [void](Set-OffPlayToggle 'AutoSkipIntroToggle' $false); [void](Set-OffPlayToggle 'SkipIntroFirstEpisodeToggle' $true)
    try { [void](Set-OffPlayNumber 'UpNextCountdownInput' 7) } catch { "  countdown 7 refused: $($_.Exception.Message)" }
    try { [void](Set-OffPlayNumber 'StillWatchingAfterInput' 5) } catch { "  still-watching 5 refused: $($_.Exception.Message)" }
    Start-Sleep -Milliseconds 600
    [void](Invoke-OffPlayButton 'CloseSettingsButton'); Start-Sleep -Milliseconds 800
    Stop-Player
    "  store after close: $(python $store setting x)"
    Start-Player; Start-Sleep -Seconds 6
    [void](Invoke-OffPlayButton 'SettingsPill'); Start-Sleep -Seconds 1
    "  card after restart: $(Controls)"
    Stop-Player
    Setting auto_skip_intro True; Setting skip_intro_first_episode_of_season False
    Setting up_next_countdown_seconds 3; Setting still_watching_after_n 3
}

if (Run 'mark') {
    '=== SK-09  Mark intro start and end on the first episode'
    Clear-Progress; Start-Player; Start-Sleep -Seconds 9
    [void](Invoke-OffPlayButton 'SettingsPill'); Start-Sleep -Milliseconds 800
    "  $(T)  Intro: Start here -> $(Invoke-OffPlayButton 'MarkIntroStartButton')"; Start-Sleep -Seconds 12
    "  $(T)  Intro: End here -> $(Invoke-OffPlayButton 'MarkIntroEndButton')"; Start-Sleep -Milliseconds 600
    "  card says: $(((Summary).Texts -split ' \| ')[-1])"
    [void](Invoke-OffPlayButton 'CloseSettingsButton'); Start-Sleep -Seconds 1
    Stop-Player
    "  series_markers: $(Sql 'select * from series_markers')"

    '=== SK-04  Reopen from 0:00, auto-skip intro on, first-episode rule at its default (do not skip)'
    Clear-Progress; Start-Player; Watch 32; "  playhead: $(Playhead $episodes[0].Name)"; Stop-Player

    '--- same, with "Skip intro in a season''s first episode" on'
    Setting skip_intro_first_episode_of_season True
    Clear-Progress; Start-Player; Watch 20; "  playhead: $(Playhead $episodes[0].Name)"; Stop-Player
    Setting skip_intro_first_episode_of_season False
    Sql 'delete from series_markers where series_id = ?' $Folder | Out-Null
}
'=== done'
