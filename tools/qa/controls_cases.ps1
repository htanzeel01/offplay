# QA: the player controls and the folder flow, on a running OffPlay.Shell.exe.
# Buttons are pressed through UI Automation; the mouse and keyboard cases use real input.
# Windows PowerShell 5.1.
#
#   .\controls_cases.ps1 -Folder <series folder> -Out <evidence folder> [-Exe <OffPlay.Shell.exe>]
#                         [-Only buttons,mouse,...] [-IntroEnd 110.5] [-CreditsStart 1354.75] [-DataDir <folder>]
#                         [-Chain 5] [-IntroStart 118] [-AfterCredits 17]
#
# Sections: firstkey, buttons, mouse, keys, menus, hide, skip, series, store, chain, cancel, library,
# polish, app, drop, rows. The rows section (1.0) covers the QA checklist rows the others do not:
# closing mid-analysis, detection load and caching, a switch flipped mid-episode, the first-episode
# rule, a hand-marked intro, auto-next off, the countdown length, Still watching?, and every
# setting across a restart. The app section (build 0.9) opens a second file into the running player, saves
# an error report, kills the player once on purpose to see the crash offer, and plays a file of
# random bytes it writes into -DataDir\junk. The drop section opens an Explorer window on -Folder,
# places it beside the player, and drags a video onto the player with the real pointer and button.
# The folder needs at least 6 videos, each longer than two minutes. For the skip section its
# episodes must share an opening and credits; give -IntroEnd and -CreditsStart (seconds, measured
# by hand) to have the landing points checked against them. That only suits a series whose
# opening sits at the same place in every episode. For one that starts each episode with a scene
# before the opening, leave -IntroEnd out and give -IntroStart for the middle file of the folder
# (the one the section opens): the section seeks there first. -AfterCredits is how many seconds
# of episode follow the credits (a preview of the next one, say); Up next is expected that much later.
#
# -Chain is how many episodes the chain section lets play to the end of the folder (default 5;
# 24 is the plan's Phase 1 gate). Each is started a few seconds before its end, so 24 take
# about seven minutes; it is the hand-over from one episode to the next that is exercised, not
# twenty-four whole episodes.
#
# The player is started with OFFPLAY_DATA_DIR set to -DataDir (default: %TEMP%\offplay-qa-data),
# so the run has its own store and log and never touches the viewer's own in %APPDATA%\OffPlay.
#
# WARNING: it plays video with sound, moves the mouse pointer, clicks and types on the live
# desktop for about six minutes. Clicks and keys are only sent while the player is under the
# pointer / in front; if another window takes over, the step is skipped and says so. Leave the
# machine alone while it runs. The sections skip, chain and cancel send no clicks or keys except
# one N key at the very end of cancel; series sends one U key and store none.
#
# The series section copies the folder's two smallest videos into -DataDir\media, renames that
# copy while the player is closed, and deletes it afterwards. The library section cuts six
# 45-second clips from the folder's first video into -DataDir\library (two series, one of them
# with two seasons), drives the home screen with them, and deletes them afterwards; it sends two
# H keys. -Folder itself is only read.
param(
    [Parameter(Mandatory)] [string]$Folder,
    [Parameter(Mandatory)] [string]$Out,
    [string]$Exe = (Join-Path $PSScriptRoot '..\..\src\OffPlay.Shell\bin\Debug\net10.0\OffPlay.Shell.exe'),
    [string[]]$Only,
    [double]$IntroEnd = 0,
    [double]$CreditsStart = 0,
    [int]$Chain = 5,
    [double]$IntroStart = 0,
    [double]$AfterCredits = 0,
    [string]$DataDir = (Join-Path $env:TEMP 'offplay-qa-data')
)
New-Item -ItemType Directory -Force $DataDir | Out-Null
$env:OFFPLAY_DATA_DIR = (Resolve-Path $DataDir).Path   # inherited by the player and by store.py
# The one-file build (tools\package-single.ps1) is OffPlay.exe; its analysis runs as a second,
# windowless copy of that same file, and its tools are unpacked under %TEMP%\.net.
$exePath = (Resolve-Path $Exe).Path
$playerName = [IO.Path]::GetFileNameWithoutExtension($exePath)
$singleFile = -not (Test-Path -LiteralPath (Join-Path (Split-Path $exePath) 'OffPlay.Shell.dll'))
function Workers {
    if ($singleFile) { @(Get-Process $playerName -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exePath -and $_.MainWindowHandle -eq [IntPtr]::Zero -and -not ($script:p -and -not $script:p.HasExited -and $_.Id -eq $script:p.Id) }) }
    else { @(Get-Process OffPlay.Worker -ErrorAction SilentlyContinue | Where-Object { $_.Path -like ((Split-Path $exePath) + '\*') }) }
}
$ErrorActionPreference = 'Continue'
Add-Type -Namespace OffPlayQa -Name Input -ReferencedAssemblies System.Drawing -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern bool GetCursorPos(out System.Drawing.Point p);
[DllImport("user32.dll")] public static extern System.IntPtr WindowFromPoint(System.Drawing.Point p);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(System.IntPtr h, out uint pid);
[DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, int data, System.UIntPtr extra);
[DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr hwnd, out RECT rect);
[DllImport("user32.dll")] public static extern bool GetCursorInfo(ref CURSORINFO ci);
[DllImport("user32.dll")] public static extern System.IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr hwnd);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(System.IntPtr h, System.Text.StringBuilder s, int n);
[StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
[StructLayout(LayoutKind.Sequential)] public struct CURSORINFO { public int cbSize; public int flags; public System.IntPtr hCursor; public int x; public int y; }
'@
$N = [OffPlayQa.Input]
[void]$N::SetProcessDPIAware()   # window rectangles and the pointer in real pixels
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
$Invoke = [System.Windows.Automation.InvokePattern]::Pattern; $Range = [System.Windows.Automation.RangeValuePattern]::Pattern
$Toggle = [System.Windows.Automation.TogglePattern]::Pattern; $Select = [System.Windows.Automation.SelectionItemPattern]::Pattern

$store = Join-Path $PSScriptRoot 'store.py'
$ffmpeg = Join-Path $PSScriptRoot '..\..\lib\ffmpeg\bin\ffmpeg.exe'
$files = @(Get-ChildItem -LiteralPath $Folder -File | Where-Object { $_.Extension -in '.mkv', '.mp4', '.avi', '.m4v', '.mov', '.webm' } | Sort-Object Name)
if ($files.Count -lt 6) { throw "Need at least 6 videos in $Folder" }
if ($Chain -lt 2 -or $Chain -gt $files.Count) { throw "-Chain must be between 2 and the number of videos ($($files.Count))" }
$count = $files.Count
$start = [int][Math]::Floor($count / 2)      # 0-based index of the file the control cases open
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path   # .NET saves screenshots relative to its own folder, not PowerShell's
$script:clicks = 0; $script:pass = 0; $script:fail = 0

function Setting($k, $v) { python $store setting $k $v | Out-Null }
function Tops { $c = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $script:p.Id); @($AE::RootElement.FindAll($TS::Children, $c)) }
function Find($id) { $c = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id); foreach ($t in Tops) { $e = $t.FindFirst($TS::Descendants, $c); if ($e) { return $e } }; $null }
function Press($id) { $e = Find $id; if (-not $e) { return $false }; $e.GetCurrentPattern($Invoke).Invoke(); $true }
function Txt($id) { $e = Find $id; if ($e) { $e.Current.Name } else { $null } }
function Val($id) { $e = Find $id; if ($e) { $e.GetCurrentPattern($Range).Current.Value } else { $null } }
function WakeTo($id) {   # the control bar hides itself; this brings it back and waits until the element is there
    $e = Find $id; $end = (Get-Date).AddSeconds(5)
    while (-not $e -and (Get-Date) -lt $end) { Wake; Start-Sleep -Milliseconds 300; $e = Find $id }
    $e
}
function SetVal($id, $v) { (WakeTo $id).GetCurrentPattern($Range).SetValue($v) }
function Flip($id) { (Find $id).GetCurrentPattern($Toggle).Toggle(); Start-Sleep -Milliseconds 600 }
function IsOn($id) { $e = Find $id; [bool]$e -and ("$($e.GetCurrentPattern($Toggle).Current.ToggleState)" -eq 'On') }
function Choose($id) { (Find $id).GetCurrentPattern($Select).Select(); Start-Sleep -Milliseconds 500 }
function Enabled($id) { $e = Find $id; [bool]$e -and $e.Current.IsEnabled }
function Sql($q) { @(python $store sql $q) }
function LogHas($pattern) { [bool](Get-Content (Join-Path $DataDir 'offplay.log') -ErrorAction SilentlyContinue | Where-Object { $_ -match $pattern } | Select-Object -Last 1) }
function LogCount($pattern) { @(Get-Content (Join-Path $DataDir 'offplay.log') -ErrorAction SilentlyContinue | Where-Object { $_ -match $pattern }).Count }
function OpenSettings { [void](Front); Wake; [void](Press 'SettingsPill'); Start-Sleep -Milliseconds 900 }
function Rect { $r = New-Object OffPlayQa.Input+RECT; [void]$N::GetWindowRect($script:h, [ref]$r); $r }
function Mine([IntPtr]$w) { $wp = 0; [void]$N::GetWindowThreadProcessId($w, [ref]$wp); $wp -eq $script:p.Id }
function Front { if (-not (Mine ($N::GetForegroundWindow()))) { [void]$N::SetForegroundWindow($script:h); Start-Sleep -Milliseconds 300 }; Mine ($N::GetForegroundWindow()) }
function OverPlayer { $c = New-Object System.Drawing.Point; [void]$N::GetCursorPos([ref]$c); Mine ($N::WindowFromPoint($c)) }
# Moves the pointer over the picture, which brings the control bar up.
function Wake { $r = Rect; $x = [int](($r.Left + $r.Right) / 2); $y = [int](($r.Top + $r.Bottom) / 2) - 60; [void]$N::SetCursorPos($x, $y); Start-Sleep -Milliseconds 80; [void]$N::SetCursorPos($x + 9, $y + 5); Start-Sleep -Milliseconds 350 }
function Click {
    if (-not (OverPlayer)) { [void](Front); Start-Sleep -Milliseconds 200 }
    if (OverPlayer) { $N::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); $N::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); $script:clicks++ }
    else { '  (click skipped: the player is not under the pointer)' }
}
function ClickOn($id) {
    [void](Front); Wake; $e = Find $id; if (-not $e) { "  ($id is not on screen)"; return }
    $b = $e.Current.BoundingRectangle; [void]$N::SetCursorPos([int]($b.X + $b.Width / 2), [int]($b.Y + $b.Height / 2)); Start-Sleep -Milliseconds 250; Click
}
function Key($k) { if (Front) { [System.Windows.Forms.SendKeys]::SendWait($k) } else { "  (key $k skipped: the player is not in front)" }; Start-Sleep -Milliseconds 700 }
function Pos { Wake; $t = Txt 'PositionText'; if (-not $t) { return -1 }; $s = 0; foreach ($x in ($t -split ':')) { $s = $s * 60 + [int]$x }; $s }
function Moving { $a = Pos; Start-Sleep -Milliseconds 1700; $b = Pos; $b -gt $a }
# "18 of 35" from the title strip: which file of the folder is playing.
function Place { Wake; $t = Txt 'TitleDetailText'; if ($t -match '^(\d+) of (\d+)') { [int]$Matches[1] } else { -1 } }
function Title { $sb = New-Object System.Text.StringBuilder 300; [void]$N::GetWindowText($script:h, $sb, 300); $sb.ToString() }
function Shot($name, [switch]$AsIs) {
    if (-not $AsIs) { [void](Front); Wake }
    $r = Rect; $w = $r.Right - $r.Left; $ht = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $ht); $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $ht))); $bmp.Save((Join-Path $Out $name)); $g.Dispose(); $bmp.Dispose()
}
function Check($name, $ok, $detail) {
    if ($script:p -and $script:p.HasExited -and -not $script:goneSaid) { '  *** the player is no longer running: it closed or crashed before this check ***'; $script:goneSaid = $true }
    if ($ok) { $script:pass++ } else { $script:fail++ }; '{0}  {1}  {2}' -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $detail
}
function Run($n) { -not $Only -or ($Only -contains $n) }
function MenuItems {
    $c = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, '')))
    @(foreach ($t in Tops) { $t.FindAll($TS::Descendants, $c) })
}
function Start-PlayerOn([string]$Path, [switch]$KeepMark) {
    # A forced kill in an earlier check leaves the running mark; only the crash check wants it.
    if (-not $KeepMark) { Remove-Item -LiteralPath (Join-Path $DataDir 'running.mark') -ErrorAction SilentlyContinue }
    $script:p = Start-Process (Resolve-Path $Exe) -ArgumentList ('"' + $Path + '"') -PassThru
    Start-Sleep -Seconds 6
    $script:h = $script:p.MainWindowHandle; $script:goneSaid = $false
}
function Start-Player([int]$Index) { Start-PlayerOn $files[$Index].FullName }
function Stop-Player {
    if ($script:p -and -not $script:p.HasExited) { [void]$script:p.CloseMainWindow(); if (-not $script:p.WaitForExit(8000)) { Stop-Process -Id $script:p.Id -Force; 'FORCED KILL' } }
}

Setting volume 8; Setting muted False; Setting auto_next True; Setting up_next_at_credits False
Setting still_watching_enabled False; Setting up_next_countdown_seconds 3

if ((Run 'firstkey') -or (Run 'buttons') -or (Run 'mouse') -or (Run 'keys') -or (Run 'menus') -or (Run 'hide')) {
python $store clear-progress $Folder | Out-Null
Start-Player $start
$r = Rect; $work = [System.Windows.Forms.Screen]::FromHandle($script:h).WorkingArea
"window $($r.Left),$($r.Top) - $($r.Right),$($r.Bottom); working area bottom $($work.Bottom) (DIPs)"
Check 'opens the file that was chosen' ((Place) -eq ($start + 1)) "$(Title) | $(Txt 'TitleDetailText')"

if (Run 'firstkey') {
'--- keyboard before any click'
Key ' '; Check 'Space pauses straight after opening' (-not (Moving)) "button says '$(Txt 'PlayPauseButton')'"
Key ' '; Check 'Space resumes' (Moving) "pos $(Pos)"
}

if (Run 'buttons') {
'--- bar buttons'
Check 'plays on open' (Moving) "pos $(Pos), button says '$(Txt 'PlayPauseButton')'"
[void](Press 'PlayPauseButton'); Start-Sleep -Milliseconds 500
Check 'pause button pauses' (-not (Moving)) "pos $(Pos), button says '$(Txt 'PlayPauseButton')'"; Shot 'control-bar-paused.png'
[void](Press 'PlayPauseButton'); Start-Sleep -Milliseconds 500
Check 'pause button resumes' (Moving) "pos $(Pos)"
$a = Pos; [void](Press 'Forward10Button'); Start-Sleep -Milliseconds 900; $b = Pos
Check 'forward 10' (($b - $a) -ge 10 -and ($b - $a) -le 13) "$a -> $b"
$a = Pos; [void](Press 'Back10Button'); Start-Sleep -Milliseconds 900; $b = Pos
Check 'back 10' (($a - $b) -ge 7 -and ($a - $b) -le 10) "$a -> $b"
$target = [int][Math]::Floor((Find 'Timeline').GetCurrentPattern($Range).Current.Maximum * 0.4)
SetVal 'Timeline' $target; Start-Sleep -Milliseconds 1200; $b = Pos
Check 'timeline seeks' ($b -ge $target -and $b -le ($target + 4)) "asked for $target, at $b ($(Txt 'PositionText') / $(Txt 'DurationText'))"
SetVal 'VolumeSlider' 14; Start-Sleep -Milliseconds 600
Check 'volume slider' ((Val 'VolumeSlider') -eq 14) "slider $(Val 'VolumeSlider')"
[void](Press 'MuteButton'); Start-Sleep -Milliseconds 500; Wake
Check 'mute button' ((Txt 'MuteButton') -eq 'Unmute' -and (Val 'VolumeSlider') -eq 0) "button says '$(Txt 'MuteButton')', slider $(Val 'VolumeSlider')"
[void](Press 'MuteButton'); Start-Sleep -Milliseconds 500; Wake
Check 'unmute restores the volume' ((Val 'VolumeSlider') -eq 14) "slider $(Val 'VolumeSlider')"
[void](Press 'NextButton'); Start-Sleep -Seconds 3
Check 'next button' ((Place) -eq ($start + 2)) (Title)
Check 'next starts at the beginning' ((Pos) -ge 0 -and (Pos) -le 6) "pos $(Pos)"
[void](Press 'PreviousButton'); Start-Sleep -Seconds 3
Check 'previous button, pressed near the start, goes back one' ((Place) -eq ($start + 1)) (Title)
$b = Pos; Check 'going back resumes where that episode was left' ($b -ge ($target - 2) -and $b -le ($target + 14)) "pos $b"
[void](Press 'PreviousButton'); Start-Sleep -Seconds 3
Check 'previous in the middle of an episode goes back one and offers Undo' ((Place) -eq $start -and (Txt 'UndoButton') -eq 'Undo' -and (Txt 'UndoToastTitle') -like 'Previous episode: *') "$(Title) / '$(Txt 'UndoToastTitle')'"
[void](Press 'UndoButton'); Start-Sleep -Seconds 3; $c = Pos
Check 'Undo goes back to the episode left, where it was left' ((Place) -eq ($start + 1) -and $c -ge ($b - 2) -and $c -le ($b + 10)) "$(Title) pos $c (left at $b)"
}

if (Run 'mouse') {
'--- mouse on the picture'
Wake; Click; Start-Sleep -Milliseconds 700
Check 'click pauses' (-not (Moving)) "button says '$(Txt 'PlayPauseButton')'"
Wake; Click; Start-Sleep -Milliseconds 700
Check 'click resumes' (Moving) "pos $(Pos)"
$v = Val 'VolumeSlider'; Wake; if (OverPlayer) { $N::mouse_event(0x0800, 0, 0, 120, [UIntPtr]::Zero) }; Start-Sleep -Milliseconds 500
Check 'wheel up raises the volume' ((Val 'VolumeSlider') -gt $v) "$v -> $(Val 'VolumeSlider')"
if (OverPlayer) { $N::mouse_event(0x0800, 0, 0, -120, [UIntPtr]::Zero) }; Start-Sleep -Milliseconds 400
$r0 = Rect; Wake; Click; Start-Sleep -Milliseconds 110; Click; Start-Sleep -Milliseconds 1200; $r1 = Rect
Check 'double-click goes fullscreen' (($r1.Right - $r1.Left) -gt ($r0.Right - $r0.Left)) "$($r0.Right - $r0.Left)x$($r0.Bottom - $r0.Top) -> $($r1.Right - $r1.Left)x$($r1.Bottom - $r1.Top)"
Check 'still playing after the double-click' (Moving) "pos $(Pos)"
Key '{ESC}'; Start-Sleep -Milliseconds 800; $r2 = Rect
Check 'Esc leaves fullscreen' (($r2.Right - $r2.Left) -eq ($r0.Right - $r0.Left)) "$($r2.Right - $r2.Left)x$($r2.Bottom - $r2.Top)"
}

if (Run 'keys') {
'--- keyboard'
Key 'k'; Check 'K pauses' (-not (Moving)) "pos $(Pos)"
Key 'k'
$a = Pos; Key '{RIGHT}'; $b = Pos; Check 'Right +10' (($b - $a) -ge 10 -and ($b - $a) -le 13) "$a -> $b"
$a = Pos; Key '{LEFT}'; $b = Pos; Check 'Left -10' (($a - $b) -ge 7 -and ($a - $b) -le 10) "$a -> $b"
$a = Pos; Key '+{RIGHT}'; $b = Pos; Check 'Shift+Right +60' (($b - $a) -ge 60 -and ($b - $a) -le 64) "$a -> $b"
$v = Val 'VolumeSlider'; Key '{UP}'; Check 'Up raises the volume' ((Val 'VolumeSlider') -gt $v) "$v -> $(Val 'VolumeSlider')"
$v = Val 'VolumeSlider'; Key '{DOWN}'; Check 'Down lowers the volume' ((Val 'VolumeSlider') -lt $v) "$v -> $(Val 'VolumeSlider')"
Key 'm'; Wake; Check 'M mutes' ((Txt 'MuteButton') -eq 'Unmute') "button says '$(Txt 'MuteButton')'"; Key 'm'
$half = (Find 'Timeline').GetCurrentPattern($Range).Current.Maximum / 2
Key '5'; $b = Pos; Check '5 jumps to half way' ($b -ge ($half - 2) -and $b -le ($half + 5)) "half is $([int]$half), at $b"
Key ']'; Wake; Check '] speeds up' ((Txt 'SpeedButton') -like '*1.25*') (Txt 'SpeedButton'); Key '{BACKSPACE}'
$r0 = Rect; Key 'f'; Start-Sleep -Milliseconds 800; $r1 = Rect
Check 'F goes fullscreen' (($r1.Right - $r1.Left) -gt ($r0.Right - $r0.Left)) "$($r1.Right - $r1.Left)x$($r1.Bottom - $r1.Top)"
Key 'f'; Start-Sleep -Milliseconds 800; $r2 = Rect
Check 'F leaves fullscreen' (($r2.Right - $r2.Left) -eq ($r0.Right - $r0.Left)) "$($r2.Right - $r2.Left)x$($r2.Bottom - $r2.Top)"
Key 'n'; Start-Sleep -Seconds 3; Check 'N plays the next episode' ((Place) -eq ($start + 2)) (Title)
Start-Sleep -Seconds 5
Key 'p'; Start-Sleep -Seconds 3; Check 'P a few seconds in goes straight to the previous episode' ((Place) -eq ($start + 1)) (Title)
Check 'no Undo when nothing was left behind' (-not (Find 'UndoButton')) "'$(Txt 'UndoToastTitle')'"
$was = Pos
Key 'p'; Start-Sleep -Seconds 3
Check 'P in the middle of an episode goes back one and offers Undo' ((Place) -eq $start -and (Txt 'UndoButton') -eq 'Undo' -and (Txt 'UndoToastTitle') -like 'Previous episode: *') "$(Title) / '$(Txt 'UndoToastTitle')'"
Key 'u'; Start-Sleep -Seconds 3; $b = Pos
Check 'U goes back to the episode left, where it was left' ((Place) -eq ($start + 1) -and $b -ge ($was - 2) -and $b -le ($was + 10)) "$(Title) pos $b (left at $was)"
Key '{HOME}'; Start-Sleep -Milliseconds 900
Check 'Home starts the episode over' ((Place) -eq ($start + 1) -and (Pos) -le 4) "$(Title) pos $(Pos)"
}

if (Run 'menus') {
'--- menus (real clicks on the bar)'
foreach ($b in 'SpeedButton', 'AudioButton', 'SubtitlesButton', 'EpisodesButton') {
    ClickOn $b; Start-Sleep -Milliseconds 900
    $items = MenuItems
    Check "$b opens a menu" ((Txt 'MenuTitle') -and $items.Count -gt 0) ("'$(Txt 'MenuTitle')' $($items.Count) items: " + (($items | Select-Object -First 5 | ForEach-Object { $_.Current.Name }) -join ' / '))
    Shot "menu-$b.png" -AsIs
    if ($b -eq 'SpeedButton') {
        $items[4].GetCurrentPattern($Invoke).Invoke(); Start-Sleep -Milliseconds 700; Wake
        Check 'choosing 1.5x sets the speed and closes the menu' ((Txt 'SpeedButton') -like '*1.5*' -and -not (Find 'MenuTitle')) (Txt 'SpeedButton')
        Key '{BACKSPACE}'
    } elseif ($b -eq 'AudioButton' -and $items.Count -gt 1) {
        $items[1].GetCurrentPattern($Invoke).Invoke(); Start-Sleep -Milliseconds 900
        ClickOn $b; Start-Sleep -Milliseconds 700; $again = MenuItems
        Check 'second audio track selected' ($again[1].Current.Name -like '*(selected)') (($again | ForEach-Object { $_.Current.Name }) -join ' / ')
        Key '{ESC}'; Check 'Esc closes the menu' (-not (Find 'MenuTitle')) ''
    } elseif ($b -eq 'SubtitlesButton' -and $items.Count -gt 1) {
        $items[0].GetCurrentPattern($Invoke).Invoke(); Start-Sleep -Milliseconds 700
        ClickOn $b; Start-Sleep -Milliseconds 700; $again = MenuItems
        Check 'subtitles switched off' ($again[0].Current.Name -eq 'Off (selected)') (($again | ForEach-Object { $_.Current.Name }) -join ' / ')
        Wake; $r = Rect; [void]$N::SetCursorPos($r.Left + 300, $r.Top + 300); Start-Sleep -Milliseconds 200; $before = Txt 'PlayPauseButton'; Click; Start-Sleep -Milliseconds 600
        Check 'a click outside closes the menu without pausing' (-not (Find 'MenuTitle') -and (Txt 'PlayPauseButton') -eq $before) "button says '$(Txt 'PlayPauseButton')'"
    } elseif ($b -eq 'EpisodesButton' -and $items.Count -eq $count) {
        $items[$start + 2].GetCurrentPattern($Invoke).Invoke(); Start-Sleep -Seconds 3
        Check 'the episode list jumps to the chosen episode' ((Place) -eq ($start + 3)) (Title)
    } else { Key '{ESC}' }
}
Key 'f'; Start-Sleep -Milliseconds 900
[void](Front); Wake; [void](Press 'SettingsPill'); Start-Sleep -Milliseconds 900; Shot 'settings-fullscreen.png' -AsIs
foreach ($id in 'AutoNextToggle', 'AutoSkipIntroToggle', 'AutoSkipCreditsToggle', 'SkipIntroFirstEpisodeToggle', 'StillWatchingToggle', 'UpNextCountdownInput', 'StillWatchingAfterInput') {
    $e = Find $id; if (-not $e) { "  $id MISSING"; continue }
    $pt = $null; $tv = ''; if ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pt)) { $tv = $pt.Current.ToggleState }
    if ($e.TryGetCurrentPattern($Range, [ref]$pt)) { $tv = "$($pt.Current.Value) (range $($pt.Current.Minimum)-$($pt.Current.Maximum))" }
    "  $id = $tv enabled=$($e.Current.IsEnabled)"
}
Key '{ESC}'; Start-Sleep -Milliseconds 500
Check 'Esc closes settings' (-not (Find 'CloseSettingsButton')) ''
Key 'f'; Start-Sleep -Milliseconds 900
}

if (Run 'hide') {
'--- auto-hide'
[void](Front); Wake; Start-Sleep -Seconds 5
$ci = New-Object OffPlayQa.Input+CURSORINFO; $ci.cbSize = [Runtime.InteropServices.Marshal]::SizeOf($ci); [void]$N::GetCursorInfo([ref]$ci)
Check 'the bar hides when idle' (-not (Find 'PlayPauseButton')) ''
Check 'the pointer hides when idle' ((OverPlayer) -and ($ci.hCursor -eq [IntPtr]::Zero -or $ci.flags -eq 0)) "cursor flags $($ci.flags), over the player: $(OverPlayer)"
}
Stop-Player
}

if (Run 'skip') {
'--- skip intro and credits, on a folder this store has never seen'
Get-ChildItem -LiteralPath $DataDir -Filter 'offplay.db*' | Remove-Item -Force
Setting volume 8; Setting muted False; Setting auto_next True; Setting up_next_at_credits False
Setting still_watching_enabled False; Setting up_next_countdown_seconds 3
Setting auto_skip_intro False; Setting auto_skip_credits False
Start-Player $start
$sw = [Diagnostics.Stopwatch]::StartNew()
if ($IntroStart -gt 0) { Wake; SetVal 'Timeline' ($IntroStart + 4) }   # the bar, and with it the timeline, is only there while the pointer moves
while ($sw.Elapsed.TotalSeconds -lt 40 -and -not (Find 'SkipButton')) { Start-Sleep -Milliseconds 300 }
$waited = 6 + $sw.Elapsed.TotalSeconds; $a = Pos
Check 'Skip Intro appears on a first open, long before the folder is analysed' ((Txt 'SkipButton') -eq 'Skip Intro' -and $waited -le 30) ('after {0:F0} s, at position {1} s' -f $waited, $a)
Shot 'skip-intro.png' -AsIs
[void](Press 'SkipButton'); Start-Sleep -Milliseconds 1800; $b = Pos
if ($IntroEnd -gt 0) { Check 'Skip Intro lands at the end of the opening' ($b -ge ($IntroEnd - 8) -and $b -le ($IntroEnd + 3)) "$a -> $b (the opening ends at $IntroEnd)" }
else { Check 'Skip Intro jumps forward' (($b - $a) -ge 15) "$a -> $b" }
Start-Sleep -Seconds 2
Check 'Skip Intro goes away after the skip' (-not (Find 'SkipButton')) "pos $(Pos)"
$max = (Find 'Timeline').GetCurrentPattern($Range).Current.Maximum
$credits = if ($CreditsStart -gt 0) { $CreditsStart } else { $max - 60 }
if ($CreditsStart -gt 0) {
    SetVal 'Timeline' ($credits - 25); Start-Sleep -Seconds 3
    Check 'no Skip Credits before the credits' (-not (Find 'SkipButton')) "at $(Pos), credits start at $credits"
}
SetVal 'Timeline' ($credits + 20); Start-Sleep -Seconds 3
Check 'Skip Credits is offered inside the credits' ((Txt 'SkipButton') -eq 'Skip Credits') "at $(Pos) of $([int]$max)"
Shot 'skip-credits.png' -AsIs
[void](Press 'SkipButton')
$end = (Get-Date).AddSeconds(4 + $AfterCredits); while ((Get-Date) -lt $end -and -not (Find 'PlayNowButton')) { Start-Sleep -Milliseconds 100 }
Check $(if ($AfterCredits -gt 0) { 'Skip Credits goes to what follows the credits, then Up next' } else { 'Skip Credits goes straight to Up next' }) ([bool](Find 'PlayNowButton')) "'$(Txt 'UpNextFileName')'"
Check 'no Skip or Undo is left on screen once the episode has ended' (-not (Find 'SkipButton') -and -not (Find 'UndoButton')) ''
Start-Sleep -Seconds 7
Check 'the next episode then starts by itself' ((Place) -eq ($start + 2)) (Title)
Stop-Player

Setting auto_skip_intro True
Start-Player ($start + 2)
$end = (Get-Date).AddSeconds($(if ($IntroStart -gt 0) { 240 } else { 30 })); while ((Get-Date) -lt $end -and -not (Find 'UndoButton')) { Start-Sleep -Milliseconds 200 }
$title = Txt 'UndoToastTitle'; $b = Pos
if ($IntroEnd -gt 0) { Check 'with auto-skip on, the intro is skipped and Undo is offered' ($title -eq 'Intro skipped' -and $b -ge ($IntroEnd - 8) -and $b -le ($IntroEnd + 12)) "'$title', pos $b" }
else { Check 'with auto-skip on, the intro is skipped and Undo is offered' ($title -eq 'Intro skipped' -and $b -ge 15) "'$title', pos $b" }
Shot 'intro-skipped.png' -AsIs
[void](Press 'UndoButton'); Start-Sleep -Seconds 2; $c = Pos
if ($IntroStart -gt 0) { Check 'Undo goes back to the start of the intro' (($b - $c) -ge 15) "pos $b -> $c" }
else { Check 'Undo goes back to the start of the intro' ($c -ge 0 -and $c -le 8) "pos $c" }
Start-Sleep -Seconds 6; $d = Pos
Check 'after Undo the intro is not skipped a second time, and Skip Intro is offered' ($d -gt $c -and $d -le ($c + 14) -and (Txt 'SkipButton') -eq 'Skip Intro') "pos $d, button '$(Txt 'SkipButton')'"
Stop-Player
Setting auto_skip_intro False
'  store, the episodes that were opened:'
python $store markers $Folder | Select-Object -Skip $start -First 3 | ForEach-Object { "    $_" }
'  log:'
Get-Content (Join-Path $DataDir 'offplay.log') | Where-Object { $_ -match 'Detection|Skip markers: [1-9]' } | Select-Object -Last 6 | ForEach-Object { "    $_" }
}

if (Run 'series') {
'--- the Undo key; settings for one series and for one session; a renamed folder'
Get-ChildItem -LiteralPath $DataDir -Filter 'offplay.db*' | Remove-Item -Force
Setting volume 8; Setting muted False; Setting auto_next True; Setting up_next_at_credits False
Setting still_watching_enabled False; Setting up_next_countdown_seconds 3
Setting auto_skip_intro True; Setting auto_skip_credits False
Start-Player $start
$end = (Get-Date).AddSeconds(40); while ((Get-Date) -lt $end -and (Txt 'UndoToastTitle') -ne 'Intro skipped') { Start-Sleep -Milliseconds 200 }
$b = Pos
Check 'on a first open the intro is skipped by itself' ((Txt 'UndoToastTitle') -eq 'Intro skipped') "pos $b"
Key 'u'; Start-Sleep -Seconds 2; $c = Pos
Check 'U takes the skip back' ($c -ge 0 -and $c -lt $b -and $c -le 15 -and -not (Find 'UndoButton')) "pos $b -> $c"
Stop-Player
Setting auto_skip_intro False

$media = Join-Path $DataDir 'media'; if (Test-Path -LiteralPath $media) { Remove-Item -LiteralPath $media -Recurse -Force }
$seriesA = Join-Path $media 'Series A'; New-Item -ItemType Directory -Force $seriesA | Out-Null
$files | Sort-Object Length | Select-Object -First 2 | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $seriesA }
$copy = @(Get-ChildItem -LiteralPath $seriesA -File | Sort-Object Name)
$log = Join-Path $DataDir 'offplay.log'
$finished = @(Select-String -LiteralPath $log -Pattern 'Detection finished' -ErrorAction SilentlyContinue).Count
Start-PlayerOn $copy[0].FullName
OpenSettings
Check 'the card writes to All series unless told otherwise' ((Find 'ScopeAllRadio').GetCurrentPattern($Select).Current.IsSelected) ''
Choose 'ScopeSeriesRadio'; Flip 'AutoSkipIntroToggle'
$rows = @(Sql "select value from series_settings where key = 'auto_skip_intro'"); $all = @(Sql "select value from global_settings where key = 'auto_skip_intro'")
Check 'a change under This series is stored for the series only' ($rows.Count -eq 1 -and $rows[0] -eq 'True' -and $all[0] -eq 'False') "series: $rows | all series: $all"
Check 'the card says the series has its own settings' ((Txt 'SeriesOwnSettingsText') -like '*has its own settings') "'$(Txt 'SeriesOwnSettingsText')'"
Shot 'settings-this-series.png' -AsIs
Choose 'ScopeSessionRadio'
Check 'under This session only the three switches can be changed' ((Enabled 'AutoNextToggle') -and (Enabled 'AutoSkipIntroToggle') -and (Enabled 'AutoSkipCreditsToggle') -and -not (Enabled 'UpNextCountdownInput') -and -not (Enabled 'SkipIntroFirstEpisodeToggle') -and -not (Enabled 'StillWatchingToggle')) ''
Flip 'AutoNextToggle'
$stored = Sql "select value from global_settings where key = 'auto_next' union all select value from series_settings where key = 'auto_next'"
Check 'a change under This session is not stored' (-not (IsOn 'AutoNextToggle') -and ($stored -join ',') -eq 'True') "switch on: $(IsOn 'AutoNextToggle'); stored: $stored"
Shot 'settings-this-session.png' -AsIs
[void](Press 'CloseSettingsButton')
$end = (Get-Date).AddSeconds(90); while ((Get-Date) -lt $end -and @(Select-String -LiteralPath $log -Pattern 'Detection finished').Count -le $finished) { Start-Sleep -Milliseconds 500 }
Stop-Player
Rename-Item -LiteralPath $seriesA -NewName 'Series A (renamed)'
Start-PlayerOn (Join-Path (Join-Path $media 'Series A (renamed)') $copy[1].Name)
OpenSettings
Check 'after the folder is renamed the series keeps its own setting, opened on an episode never played' ((IsOn 'AutoSkipIntroToggle') -and [bool](Find 'SeriesOwnSettingsText')) "auto-skip intro on: $(IsOn 'AutoSkipIntroToggle')"
Check 'the session-only change did not outlive the session' (IsOn 'AutoNextToggle') ''
[void](Press 'ResetSeriesButton'); Start-Sleep -Milliseconds 700
$rows = @(Sql "select value from series_settings where key = 'auto_skip_intro'")
Check 'Use the general ones removes the series own setting' (-not (IsOn 'AutoSkipIntroToggle') -and $rows.Count -eq 0 -and -not (Find 'SeriesOwnSettingsText')) "auto-skip intro on: $(IsOn 'AutoSkipIntroToggle'); stored for the series: $($rows.Count)"
[void](Press 'CloseSettingsButton')
Stop-Player
Remove-Item -LiteralPath $media -Recurse -Force
}

if (Run 'store') {
'--- a data file that cannot be opened'
Get-ChildItem -LiteralPath $DataDir -Filter 'offplay.db*' | Remove-Item -Force
[IO.File]::WriteAllText((Join-Path $DataDir 'offplay.db'), ('this is not a database ' * 400))
Start-Player $start
$toast = Txt 'UndoToastTitle'
Check 'the viewer is told that history is off' ($toast -like 'Watch history is off*') "'$toast'"
Shot 'store-warning.png' -AsIs
Check 'the video still plays' (Moving) "pos $(Pos)"
OpenSettings
Check 'the settings card says why' ((Txt 'StoreWarningText') -like '*could not open its data file*') ''
Check 'This series cannot be chosen when nothing can be stored' ((Enabled 'ScopeAllRadio') -and -not (Enabled 'ScopeSeriesRadio')) ''
[void](Press 'CloseSettingsButton')
Stop-Player
Get-ChildItem -LiteralPath $DataDir -Filter 'offplay.db*' | Remove-Item -Force
Setting volume 8; Setting muted False; Setting auto_next True; Setting up_next_at_credits False
Setting still_watching_enabled False; Setting up_next_countdown_seconds 3
}

if (Run 'chain') {
"--- open file $($count - $Chain + 1) of $count and touch nothing: $Chain episodes to the end of the folder"
python $store seed-tail $Folder --before-end 8 | Out-Null
Start-Player ($count - $Chain)
$sw = [Diagnostics.Stopwatch]::StartNew(); $last = ''; $sawStill = $false; $upNext = 0; $seen = New-Object System.Collections.ArrayList
while ($sw.Elapsed.TotalSeconds -lt (30 * $Chain)) {
    $t = Title; $up = [bool](Find 'PlayNowButton'); $still = [bool](Find 'ContinueButton'); $idle = [bool](Find 'IdleReplayButton')
    if ($still) { $sawStill = $true }
    $line = "$t | upnext=$up still=$still idle=$idle"
    if ($line -ne $last) { '  {0,5:F1}s  {1}' -f $sw.Elapsed.TotalSeconds, $line; $last = $line; if ($up) { $upNext++ } }
    if (-not $seen.Contains($t)) { [void]$seen.Add($t) }
    if ($idle) { break }
    Start-Sleep -Milliseconds 400
}
Check "$Chain episodes play to the end of the folder, untouched" ($seen.Count -eq $Chain -and [bool](Find 'IdleReplayButton')) ('{0} episodes, {1} Up next cards, {2:F0} s' -f $seen.Count, $upNext, $sw.Elapsed.TotalSeconds)
# The order they played in: the number after "E" where the title has one ("S01 E031"), else its first number.
$numbers = @($seen | ForEach-Object { if ($_ -match '\bE(\d{1,4})\b') { [int]$Matches[1] } elseif ($_ -match '(\d{2,4})') { [int]$Matches[1] } })
if ($numbers.Count -eq $seen.Count -and $seen.Count -gt 1) {
    $inOrder = $true; for ($i = 1; $i -lt $numbers.Count; $i++) { if ($numbers[$i] -ne $numbers[$i - 1] + 1) { $inOrder = $false } }
    Check 'they played in episode order, none skipped or repeated' $inOrder "$($numbers[0]) to $($numbers[-1])"
} else { '  (episode order not checked: no episode number in the window titles)' }
Check "no Still watching prompt in $($Chain - 1) auto-plays" (-not $sawStill) ''
Check 'after the last episode: Play again and Previous are offered, Next is not' ((Find 'IdleReplayButton') -and (Find 'IdlePreviousButton') -and -not (Find 'IdleNextButton')) "'$(Txt 'IdleTitle')' / '$(Txt 'IdleMessage')'"
[void](Front); Shot 'idle-after-last-episode.png' -AsIs
[void](Press 'IdleReplayButton'); Start-Sleep -Seconds 3
Check 'Play again restarts the last episode from 0:00' ((Place) -eq $count -and (Pos) -ge 0 -and (Pos) -le 6) "$(Title) pos $(Pos)"
Stop-Player
}

if (Run 'cancel') {
'--- Cancel on Up next'
python $store seed-tail $Folder --before-end 8 | Out-Null
Start-Player ($count - 2)
$end = (Get-Date).AddSeconds(25); while ((Get-Date) -lt $end -and -not (Find 'CancelButton')) { Start-Sleep -Milliseconds 300 }
Check 'Up next card appears' ([bool](Find 'CancelButton')) "'$(Txt 'UpNextFileName')' '$(Txt 'UpNextCountdown')'"
$before = Title
[void](Press 'CancelButton'); Start-Sleep -Seconds 6
[void](Front); Shot 'idle-after-cancel.png' -AsIs
Check 'after Cancel: nothing auto-plays, and Next episode is offered' ((Title) -eq $before -and (Find 'IdleNextButton') -and (Find 'IdleReplayButton')) "'$(Txt 'IdleTitle')' / '$(Txt 'IdleMessage')'"
Key 'n'; Start-Sleep -Seconds 3
Check 'N from the idle card plays the next episode' ((Place) -eq $count) (Title)
Stop-Player
'--- Play now on Up next (AN-03, added for 1.0)'
Setting up_next_countdown_seconds 10
python $store seed-tail $Folder --before-end 8 | Out-Null
Start-Player ($count - 3)
$end = (Get-Date).AddSeconds(25); while ((Get-Date) -lt $end -and -not (Find 'PlayNowButton')) { Start-Sleep -Milliseconds 200 }
$sw = [Diagnostics.Stopwatch]::StartNew(); [void](Press 'PlayNowButton')
while ($sw.Elapsed.TotalSeconds -lt 8 -and (Place) -ne ($count - 1)) { Start-Sleep -Milliseconds 100 }
Check 'Play now starts the next episode at once, not when a 10-second countdown ends (AN-03)' ((Place) -eq ($count - 1) -and $sw.Elapsed.TotalSeconds -lt 4) ('{0:F1} s, {1}' -f $sw.Elapsed.TotalSeconds, (Title))
Stop-Player
Setting up_next_countdown_seconds 3
if ($CreditsStart -gt 0) {
'--- auto-skip credits (SK-06, added for 1.0)'
Setting auto_skip_credits True
python $store clear-progress $Folder | Out-Null
Start-Player $start
Wake; SetVal 'Timeline' ($CreditsStart - 8)
$end = (Get-Date).AddSeconds(25); while ((Get-Date) -lt $end -and -not (Find 'PlayNowButton')) { Start-Sleep -Milliseconds 200 }
Check 'with auto-skip credits on, the credits are skipped and Up next follows (SK-06)' ([bool](Find 'PlayNowButton')) "'$(Txt 'UpNextFileName')'"
Stop-Player
Setting auto_skip_credits False
}
}

if (Run 'library') {
'--- the library: home screen, continue watching, a second series, seasons'
$script:goneSaid = $true   # no player is running yet: the first check below is about files
# A small library of its own, cut from the folder's first video: 45-second clips, so nothing
# here waits for a whole episode. Show One has two seasons; Show Two is a plain folder with a
# poster.jpg of its own.
$ffmpeg = Join-Path $PSScriptRoot '..\..\lib\ffmpeg\bin\ffmpeg.exe'
$lib = Join-Path $DataDir 'library'; if (Test-Path -LiteralPath $lib) { Remove-Item -LiteralPath $lib -Recurse -Force }
$clips = @(
    @{ Dir = 'Show One\Season 1'; Name = 'Show One - S01E01.mkv'; At = 300 },
    @{ Dir = 'Show One\Season 1'; Name = 'Show One - S01E02.mkv'; At = 400 },
    @{ Dir = 'Show One\Season 2'; Name = 'Show One - S02E01.mkv'; At = 500 },
    @{ Dir = 'Show One\Season 2'; Name = 'Show One - S02E02.mkv'; At = 600 },
    @{ Dir = 'Show Two'; Name = 'Show Two - 01.mkv'; At = 700 },
    @{ Dir = 'Show Two'; Name = 'Show Two - 02.mkv'; At = 800 })
foreach ($c in $clips) {
    $dir = Join-Path $lib $c.Dir; New-Item -ItemType Directory -Force $dir | Out-Null
    & $ffmpeg -y -hide_banner -loglevel error -ss $c.At -t 45 -i $files[0].FullName -map 0:v:0 -map 0:a:0 -c copy (Join-Path $dir $c.Name)
}
& $ffmpeg -y -hide_banner -loglevel error -ss 5 -i (Join-Path $lib 'Show Two\Show Two - 01.mkv') -frames:v 1 -vf scale=480:-2 (Join-Path $lib 'Show Two\poster.jpg')
Check 'the test library was cut' (@(Get-ChildItem -LiteralPath $lib -Recurse -Filter *.mkv | Where-Object Length -gt 200000).Count -eq 6) "$lib"

Get-ChildItem -LiteralPath $DataDir -Filter 'offplay.db*' | Remove-Item -Force
$posters = Join-Path $DataDir 'posters'; if (Test-Path -LiteralPath $posters) { Remove-Item -LiteralPath $posters -Recurse -Force }
Setting volume 8; Setting muted False; Setting auto_next True; Setting up_next_at_credits False
Setting still_watching_enabled False; Setting up_next_countdown_seconds 3
function Start-PlayerBare { Remove-Item -LiteralPath (Join-Path $DataDir 'running.mark') -ErrorAction SilentlyContinue; $script:p = Start-Process (Resolve-Path $Exe) -PassThru; Start-Sleep -Seconds 5; $script:h = $script:p.MainWindowHandle; $script:goneSaid = $false }
function WaitFor($id, $seconds) { $end = (Get-Date).AddSeconds($seconds); while ((Get-Date) -lt $end -and -not (Find $id)) { Start-Sleep -Milliseconds 300 }; [bool](Find $id) }
function WaitGone($id, $seconds) { $end = (Get-Date).AddSeconds($seconds); while ((Get-Date) -lt $end -and (Find $id)) { Start-Sleep -Milliseconds 300 }; -not (Find $id) }
function Search($text) { (Find 'HomeSearchBox').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 700 }

Start-PlayerBare
Check 'started with no file, the player opens on the library, and says it is empty' ((Find 'HomeEmptyAddFolder') -and (Find 'HomeEmptyOpen') -and -not (Find 'IdleReplayButton')) "heading '$(Txt 'HomeHeading')'"
[void](Front); Shot 'library-empty.png' -AsIs
Stop-Player

Start-PlayerOn $lib
[void](WaitFor 'HomeSeries1' 20)
Check 'a folder given to the player becomes two series, by name' ((Txt 'HomeSeries0') -eq 'Show One' -and (Txt 'HomeSeries1') -eq 'Show Two' -and -not (Find 'HomeSeries2')) "'$(Txt 'HomeSeries0')', '$(Txt 'HomeSeries1')'"
Check 'nothing to continue before anything was played' (-not (Find 'HomeContinue0')) ''
$end = (Get-Date).AddSeconds(25); while ((Get-Date) -lt $end -and @(Sql "select count(*) from library_series where poster_path is not null")[0] -ne '2') { Start-Sleep -Milliseconds 500 }
$art = @(Sql "select name || '|' || coalesce(poster_path, '') from library_series order by name")
Check 'a poster.jpg in the folder is used; a series without one gets a frame of its first episode' (($art[1] -like '*Show Two\poster.jpg') -and ($art[0] -like '*\posters\*.jpg') -and (Test-Path -LiteralPath ($art[0] -split '\|')[1])) ($art -join ' ; ')
Start-Sleep -Seconds 2; [void](Front); Shot 'library-grid.png' -AsIs

'--- a second series is two clicks away'
[void](Press 'HomeSeries1'); Start-Sleep -Milliseconds 900
Check 'the series page offers Play' ([bool](Find 'HomeSeriesPlay') -and (Txt 'HomeSeriesPlay') -like 'Play *') "'$(Txt 'HomeSeriesPlay')'"
[void](Press 'HomeSeriesPlay'); Start-Sleep -Seconds 4
Check 'the second click plays its first episode' ((Place) -eq 1 -and (Title) -like '*Show Two*' -and -not (Find 'HomeHeading')) "$(Title) | $(Txt 'TitleDetailText')"
$end = (Get-Date).AddSeconds(30); while ((Get-Date) -lt $end -and (Pos) -lt 14) { Start-Sleep -Milliseconds 400 }
$left = Pos
Key 'h'; Start-Sleep -Seconds 2
Check 'H goes back to the series page, which now offers Resume' ((Txt 'HomeSeriesPlay') -like 'Resume *' -and -not (Find 'PositionText')) "'$(Txt 'HomeSeriesPlay')', left at $left s"
[void](Press 'HomeBackButton'); Start-Sleep -Milliseconds 900
Check 'on the library the episode waits under Continue watching' ((Txt 'HomeContinue0') -like 'Continue Show Two:*') "'$(Txt 'HomeContinue0')'"
Stop-Player

'--- the gate: started with no file, the last episode is one click away, at the right second'
Start-PlayerBare
Check 'a cold start shows Continue watching' ([bool](WaitFor 'HomeContinue0' 10)) "'$(Txt 'HomeContinue0')'"
Start-Sleep -Seconds 2; [void](Front); Shot 'library-continue.png' -AsIs
[void](Press 'HomeContinue0'); Start-Sleep -Seconds 4
$now = Pos
Check 'one click resumes it where it was left' ((Place) -eq 1 -and (Title) -like '*Show Two*' -and $now -ge ($left - 2) -and $now -le ($left + 8)) "left at $left s, playing at $now s"

'--- seasons, and what follows a season'
Key 'h'; Start-Sleep -Seconds 2
[void](Press 'HomeSeries0'); Start-Sleep -Milliseconds 900
Check 'a series of season folders lists its seasons' ((Txt 'HomeSeason0') -like 'Season 1*' -and (Txt 'HomeSeason1') -like 'Season 2*' -and [bool](Find 'HomeEpisode0')) "'$(Txt 'HomeSeason0')', '$(Txt 'HomeSeason1')'"
[void](Front); Shot 'library-series-page.png' -AsIs
[void](Press 'HomeEpisode1'); Start-Sleep -Seconds 4
Check 'an episode row plays that episode' ((Place) -eq 2 -and (Txt 'TitleDetailText') -like '*Season 1') "$(Title) | $(Txt 'TitleDetailText')"
Wake; SetVal 'Timeline' 40
Check 'after a season''s last episode the next season is offered' ([bool](WaitFor 'IdleNextSeasonButton' 20) -and (Txt 'IdleMessage') -like '*Next: Season 2') "'$(Txt 'IdleMessage')'"
Start-Sleep -Seconds 1; [void](Front); Shot 'library-next-season.png' -AsIs
[void](Press 'IdleNextSeasonButton'); Start-Sleep -Seconds 4
Check 'Next season plays the next season''s first episode' ((Place) -eq 1 -and (Txt 'TitleDetailText') -like '*Season 2') "$(Title) | $(Txt 'TitleDetailText')"
Stop-Player

Setting continue_into_next_season_folder True
Start-PlayerOn (Join-Path $lib 'Show One\Season 1\Show One - S01E02.mkv')
Wake; SetVal 'Timeline' 40
$card = [bool](WaitFor 'PlayNowButton' 20); $name = Txt 'UpNextFileName'
[void](WaitGone 'PlayNowButton' 12); Start-Sleep -Seconds 4
Check 'with the setting on, the next season follows by itself' ($card -and $name -like 'Season 2*' -and (Place) -eq 1 -and (Txt 'TitleDetailText') -like '*Season 2') "Up next '$name' -> $(Title) | $(Txt 'TitleDetailText')"
Stop-Player
Setting continue_into_next_season_folder False

'--- badges in the player, search, and removing a series'
Start-PlayerOn (Join-Path $lib 'Show One\Season 1\Show One - S01E01.mkv')
Wake; [void](Press 'EpisodesButton'); Start-Sleep -Milliseconds 900
$rows = @(MenuItems | ForEach-Object { $_.Current.Name })
$tick = [string][char]0x2713
Check 'the episode list marks the episode already watched' (@($rows | Where-Object { $_ -like '2. *' -and $_.Contains($tick) }).Count -eq 1) ($rows -join ' ; ')
Shot 'library-episode-badges.png' -AsIs
[void](Press 'EpisodesButton'); Start-Sleep -Milliseconds 500
[void](Press 'LibraryButton'); Start-Sleep -Seconds 2
Check 'the Library button on the control bar goes back to the library' ([bool](Find 'HomeSeries0') -and -not (Find 'PositionText')) ''
Search 'two'
Check 'search narrows the series by name' ((Txt 'HomeSeries0') -eq 'Show Two' -and -not (Find 'HomeSeries1') -and -not (Find 'HomeContinue0')) "'$(Txt 'HomeSeries0')'"
Search 'zzz'
Check 'a search that matches nothing shows no series' (-not (Find 'HomeSeries0')) ''
Search ''
[void](Press 'HomeSeries1'); Start-Sleep -Milliseconds 900
[void](Press 'HomeSeriesRemove'); Start-Sleep -Milliseconds 900
Check 'Remove from library takes the series off the home screen and says the files are untouched' ((Txt 'HomeSeries0') -eq 'Show One' -and -not (Find 'HomeSeries1') -and (Txt 'UndoToastTitle') -like 'Removed from the library*') "'$(Txt 'UndoToastTitle')'"
Check 'the files are still there' (@(Get-ChildItem -LiteralPath (Join-Path $lib 'Show Two') -Filter *.mkv).Count -eq 2) ''
[void](Press 'UndoButton'); Start-Sleep -Milliseconds 900
Check 'Undo brings it back' ((Txt 'HomeSeries1') -eq 'Show Two') ''

'--- build 0.7: arrow keys, a name and a poster of one''s own, settings for the whole series'
function Selected { foreach ($t in Tops) { $e = $t.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::HelpTextProperty, 'selected'))); if ($e) { return $e.Current.AutomationId } }; '' }
function FileDialog {   # Windows lists a dialog under the window that owns it
    foreach ($t in Tops) { if ($t.Current.ClassName -eq '#32770') { return $t }; $d = $t.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, '#32770'))); if ($d) { return $d } }
    $null
}
function SetText($id, $text) { (Find $id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep -Milliseconds 400 }
[void](Front)
Key '{DOWN}'; $first = Selected
$tries = 0; while ((Selected) -notlike 'HomeSeries*' -and $tries -lt 8) { Key '{DOWN}'; $tries++ }
while ((Selected) -like 'HomeSeries*' -and (Selected) -ne 'HomeSeries0' -and $tries -lt 16) { Key '{LEFT}'; $tries++ }
$a = Selected; Key '{RIGHT}'; $b = Selected; Key '{LEFT}'; $c = Selected
Check 'the arrow keys move over the cards of the library' ($first -and $a -eq 'HomeSeries0' -and $b -eq 'HomeSeries1' -and $c -eq 'HomeSeries0') "first '$first'; then '$a' -> '$b' -> '$c'"
[void](Front); Shot 'library-arrow-keys.png' -AsIs
Key '{ENTER}'; Start-Sleep -Milliseconds 900
Check 'Enter opens the card the arrows are on' ((Txt 'HomeSeriesName') -eq 'Show One' -and [bool](Find 'HomeSeriesPlay')) "'$(Txt 'HomeSeriesName')'"
Key '{DOWN}'; $onPage = Selected
Check 'and the arrows go on inside the series page' ($onPage -like 'HomeSeries*' -or $onPage -like 'HomeSeason*' -or $onPage -like 'HomeEpisode*') "'$onPage'"

[void](Press 'HomeSeriesRename'); Start-Sleep -Milliseconds 800
SetText 'HomeSeriesNameBox' 'Saiyan Stories'
[void](Press 'HomeSeriesNameSave'); Start-Sleep -Milliseconds 900
Check 'Rename gives the series a name of the viewer''s choosing' ((Txt 'HomeSeriesName') -eq 'Saiyan Stories' -and "$(Sql 'select title from series_looks')" -eq 'Saiyan Stories') "'$(Txt 'HomeSeriesName')'"

$picture = Join-Path $DataDir 'chosen-poster.png'
$bmp = New-Object System.Drawing.Bitmap(640, 360); $g = [System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::FromArgb(240, 56, 123)); $g.Dispose(); $bmp.Save($picture, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
[void](Press 'HomeSeriesPoster')
$dialog = $null; $end = (Get-Date).AddSeconds(10); while (-not $dialog -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 400; $dialog = FileDialog }
if (-not $dialog) { Check 'Choose poster opens a file dialog' $false 'no dialog appeared' }
else {
    # The dialog opens with the keyboard in its File name box: type the path there, as a person would.
    Start-Sleep -Milliseconds 800; Key ($picture -replace '([+^%~(){}\[\]])', '{$1}'); Start-Sleep -Milliseconds 500; Key '{ENTER}'
    $end = (Get-Date).AddSeconds(8); while ((Get-Date) -lt $end -and -not (Find 'HomeSeriesPosterReset')) { Start-Sleep -Milliseconds 300 }
    $own = "$(Sql 'select poster_path from series_looks')"
    Check 'Choose poster takes a picture and keeps a copy of it with the player''s data' ($own -like '*\posters\own-*.png' -and (Test-Path -LiteralPath $own) -and [bool](Find 'HomeSeriesPosterReset')) "'$own'"
}
Start-Sleep -Seconds 1; [void](Front); Shot 'library-own-name-and-poster.png' -AsIs
[void](Press 'HomeBackButton'); Start-Sleep -Milliseconds 900
Check 'the library lists the series under its new name' ((Txt 'HomeSeries0') -eq 'Saiyan Stories' -and (Txt 'HomeSeries1') -eq 'Show Two') "'$(Txt 'HomeSeries0')', '$(Txt 'HomeSeries1')'"
Stop-Player

[void](Sql "delete from series_settings where key = 'sub_delay'" 2>$null)
Start-PlayerOn (Join-Path $lib 'Show One\Season 1\Show One - S01E01.mkv')
Start-Sleep -Seconds 2; Key 'x'; Start-Sleep -Milliseconds 700; $one = Txt 'UndoToastTitle'
Stop-Player
Start-PlayerOn (Join-Path $lib 'Show One\Season 2\Show One - S02E01.mkv')
Start-Sleep -Seconds 2; Key 'x'; Start-Sleep -Milliseconds 700; $two = Txt 'UndoToastTitle'
Check 'what is set for the series in one season holds in the next' ($one -eq 'Subtitle delay +0.1 s' -and $two -eq 'Subtitle delay +0.2 s') "season 1: '$one'; season 2: '$two'"
[void](Sql "delete from series_settings where key = 'sub_delay'" 2>$null)
Key 'h'; Start-Sleep -Seconds 2
if (-not (Find 'HomeSeriesName')) { [void](Press 'HomeSeries0'); Start-Sleep -Milliseconds 900 }
Check 'the name and the poster are still there after a restart' ((Txt 'HomeSeriesName') -eq 'Saiyan Stories' -and [bool](Find 'HomeSeriesPosterReset')) "'$(Txt 'HomeSeriesName')'"
[void](Press 'HomeSeriesPosterReset'); Start-Sleep -Milliseconds 1200
Check 'Automatic poster takes the chosen picture away again' (-not (Find 'HomeSeriesPosterReset') -and "$(Sql 'select count(*) from series_looks where poster_path is not null')" -eq '0' -and @(Get-ChildItem -LiteralPath (Join-Path $DataDir 'posters') -Filter 'own-*').Count -eq 0) ''
[void](Press 'HomeSeriesRename'); Start-Sleep -Milliseconds 800
SetText 'HomeSeriesNameBox' ''
[void](Press 'HomeSeriesNameSave'); Start-Sleep -Milliseconds 900
Check 'an empty name gives the series its folder''s name back' ((Txt 'HomeSeriesName') -eq 'Show One' -and "$(Sql 'select count(*) from series_looks')" -eq '0') "'$(Txt 'HomeSeriesName')'"
Stop-Player

'--- build 0.9: a series split into its seasons, and one series added to another'
function HomeNames { @(for ($i = 0; $i -lt 6; $i++) { $t = Txt "HomeSeries$i"; if ($t) { $t } }) }
function WaitNames($want, $seconds) { $end = (Get-Date).AddSeconds($seconds); while ((Get-Date) -lt $end -and ((HomeNames) -join ' | ') -ne $want) { Start-Sleep -Milliseconds 500 }; ((HomeNames) -join ' | ') -eq $want }
function BackHome { if (Find 'HomeBackButton') { [void](Press 'HomeBackButton'); Start-Sleep -Milliseconds 900 } }
$dot = [string][char]0x00B7
Start-PlayerBare
[void](WaitFor 'HomeSeries1' 15)
[void](Press 'HomeSeries0'); Start-Sleep -Milliseconds 900
Check 'a series of two season folders offers to be split' ([bool](Find 'HomeSeriesSplit') -and -not (Find 'HomeSeriesJoin')) "'$(Txt 'HomeSeriesName')'"
[void](Press 'HomeSeriesSplit'); Start-Sleep -Seconds 2; BackHome
$want = "Show One $dot Season 1 | Show One $dot Season 2 | Show Two"
Check 'Split makes one series per season' (WaitNames $want 15) ((HomeNames) -join ' | ')
Check 'the split is kept in the store, the folders are untouched' ("$(Sql "select kind from series_arrangement")" -eq 'split' -and (Test-Path -LiteralPath (Join-Path $lib 'Show One\Season 2\Show One - S02E01.mkv'))) ''
Start-Sleep -Seconds 1; [void](Front); Shot 'library-split.png' -AsIs
[void](Press 'HomeSeries1'); Start-Sleep -Milliseconds 900
Check 'a season split off offers to join the seasons again' ([bool](Find 'HomeSeriesJoin')) "'$(Txt 'HomeSeriesName')'"
[void](Press 'HomeSeriesJoin'); Start-Sleep -Seconds 2; BackHome
Check 'Join brings the series back as it was' (WaitNames 'Show One | Show Two' 15) ((HomeNames) -join ' | ')
[void](Press 'HomeSeries1'); Start-Sleep -Milliseconds 900
Check 'a series offers to take in another series of the same folder' ([bool](Find 'HomeSeriesMerge')) "'$(Txt 'HomeSeriesName')'"
[void](Press 'HomeSeriesMerge'); Start-Sleep -Milliseconds 900
Check 'it lists the other series to choose from' ((Txt 'HomeMergeCandidate0') -eq 'Show One' -and [bool](Find 'HomeMergeCancel')) "'$(Txt 'HomeMergeCandidate0')'"
[void](Press 'HomeMergeCandidate0'); Start-Sleep -Seconds 3
$end = (Get-Date).AddSeconds(15); while ((Get-Date) -lt $end -and -not (Find 'HomeSeason2')) { Start-Sleep -Milliseconds 500 }
$seasons = @(for ($i = 0; $i -lt 4; $i++) { $t = Txt "HomeSeason$i"; if ($t) { $t } })
Check 'the merged series lists its own episodes, then the other series as seasons' ($seasons.Count -eq 3 -and $seasons[1] -like "Show One $dot Season 1*" -and $seasons[2] -like "Show One $dot Season 2*" -and [bool](Find 'HomeSeriesSeparate')) ($seasons -join ' ; ')
Start-Sleep -Seconds 1; [void](Front); Shot 'library-merged.png' -AsIs
BackHome
Check 'the library shows one series where there were two' (WaitNames 'Show Two' 10) ((HomeNames) -join ' | ')
[void](Press 'HomeSeries0'); Start-Sleep -Milliseconds 900
[void](Press 'HomeSeriesSeparate'); Start-Sleep -Seconds 2; BackHome
Check 'Separate takes the merge back' ((WaitNames 'Show One | Show Two' 15) -and "$(Sql 'select count(*) from series_arrangement')" -eq '0') ((HomeNames) -join ' | ')
Stop-Player

'--- a video that is no series'
$loose = Join-Path $DataDir 'loose'; if (Test-Path -LiteralPath $loose) { Remove-Item -LiteralPath $loose -Recurse -Force }
New-Item -ItemType Directory -Force $loose | Out-Null
& $ffmpeg -y -hide_banner -loglevel error -ss 900 -t 45 -i $files[0].FullName -map 0:v:0 -map 0:a:0 -c copy (Join-Path $loose 'Lone Film.mkv')
Start-PlayerOn (Join-Path $loose 'Lone Film.mkv')
$end = (Get-Date).AddSeconds(30); while ((Get-Date) -lt $end -and (Pos) -lt 10) { Start-Sleep -Milliseconds 400 }
$left = Pos
[void](Press 'LibraryButton'); Start-Sleep -Seconds 2
Check 'a single video is listed under Recent files, not as a series' ((Txt 'HomeRecent0') -eq 'Play Lone Film' -and -not (Find 'HomeSeries2')) "'$(Txt 'HomeRecent0')'"
[void](Front); Shot 'library-recent.png' -AsIs
[void](Press 'HomeRecent0'); Start-Sleep -Seconds 4
$now = Pos
Check 'and plays on from where it was left' ((Title) -like '*Lone Film*' -and $now -ge ($left - 2) -and $now -le ($left + 8)) "left at $left s, playing at $now s"
Stop-Player
Remove-Item -LiteralPath $loose -Recurse -Force
Remove-Item -LiteralPath $lib -Recurse -Force
Get-ChildItem -LiteralPath $DataDir -Filter 'offplay.db*' | Remove-Item -Force
Setting volume 8; Setting muted False; Setting auto_next True; Setting up_next_at_credits False
Setting still_watching_enabled False; Setting up_next_countdown_seconds 3
}

if (Run 'polish') {
'--- build 0.7: timeline pictures and sections, Up next at the credits, adjustments, mini player, sleep timer'
Add-Type -Namespace OffPlayQa -Name More -MemberDefinition @'
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr h, uint msg, System.IntPtr w, System.IntPtr l);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern System.IntPtr FindWindow(string cls, string title);
[DllImport("user32.dll")] public static extern int GetWindowLong(System.IntPtr h, int index);
[DllImport("user32.dll")] public static extern bool MoveWindow(System.IntPtr h, int x, int y, int w, int ht, bool repaint);
'@
$M = [OffPlayQa.More]
function Help($id) { $e = Find $id; if ($e) { $e.Current.HelpText } else { $null } }
function PointAt($fraction) {   # the real pointer onto the timeline, with a little movement so it counts
    [void](Front); Wake; $b = (Find 'Timeline').Current.BoundingRectangle
    $x = [int]($b.X + 12 + ($b.Width - 24) * $fraction); $y = [int]($b.Y + $b.Height / 2)
    [void]$N::SetCursorPos($x - 6, $y); Start-Sleep -Milliseconds 120; [void]$N::SetCursorPos($x, $y); Start-Sleep -Milliseconds 500
}
function Seconds($t) { $s = 0; foreach ($x in (($t -split ' ')[0] -split ':')) { $s = $s * 60 + [int]$x }; $s }
function PressNamed($name) { $e = MenuItems | Where-Object { $_.Current.Name -like $name } | Select-Object -First 1; if (-not $e) { return $false }; $e.GetCurrentPattern($Invoke).Invoke(); Start-Sleep -Milliseconds 600; $true }
$minus = [string][char]0x2212

Remove-Item -LiteralPath (Join-Path $DataDir 'window.json') -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $DataDir 'screenshots') -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $DataDir 'offplay.log') -Force -ErrorAction SilentlyContinue
python $store clear-progress $Folder | Out-Null
[void](Sql "delete from series_settings where key in ('sub_delay','audio_delay','sub_scale','sub_raise')" 2>$null)
[void](Sql "delete from recaps" 2>$null)
Setting volume 8; Setting muted False; Setting auto_next True; Setting up_next_at_credits True
Setting still_watching_enabled False; Setting up_next_countdown_seconds 8
Setting auto_skip_intro False; Setting auto_skip_credits False
Start-Player $start

'--- the timeline'
$end = (Get-Date).AddSeconds(90); while ((Get-Date) -lt $end -and (Txt 'Timeline') -notmatch 'Intro.*Credits') { Wake; Start-Sleep -Milliseconds 700 }
Check 'intro and credits are marked on the timeline' ((Txt 'Timeline') -match '^Timeline\. Intro \d+:\d\d-\d+:\d\d; (Recap \d+:\d\d-\d+:\d\d; )?Credits \d+:\d\d-\d+:\d\d$') "'$(Txt 'Timeline')'"
$end = (Get-Date).AddSeconds(90); while ((Get-Date) -lt $end -and -not (LogHas 'Timeline pictures: \d+')) { Start-Sleep -Milliseconds 700 }
Check 'the pictures for the timeline were made in the background' (LogHas 'Timeline pictures: \d{2,} in') "$((Get-Content (Join-Path $DataDir 'offplay.log') | Where-Object { $_ -match 'Timeline pictures' } | Select-Object -Last 1) -replace '^\S+\s+', '')"
$max = (WakeTo 'Timeline').GetCurrentPattern($Range).Current.Maximum
$before = Pos
PointAt 0.5
$shown = Txt 'SeekPreviewTime'
Check 'the pointer over the timeline shows that place: a picture and its time' ($shown -and [Math]::Abs((Seconds $shown) - $max / 2) -le 25 -and (Help 'SeekPreviewTime') -eq 'picture') "'$shown' ($(Help 'SeekPreviewTime')), half of the file is $([int]($max / 2)) s"
Shot 'polish-seek-preview.png' -AsIs
Check 'looking is not seeking' ([Math]::Abs((Seconds (Txt 'PositionText')) - $before) -le 6) "was at $before s, now $(Seconds (Txt 'PositionText')) s"
if ($IntroEnd -gt 20) { PointAt (($IntroEnd / 2) / $max); Check 'over the opening the preview says so' ((Txt 'SeekPreviewTime') -like '*Intro') "'$(Txt 'SeekPreviewTime')'" }
Wake; Start-Sleep -Milliseconds 600
Check 'the preview goes when the pointer leaves the timeline' (-not (Find 'SeekPreviewTime')) ''

'--- subtitle and audio adjustments'
Wake; [void](Press 'SubtitlesButton'); Start-Sleep -Milliseconds 700
1..3 | ForEach-Object { [void](Press 'AdjustMore0'); Start-Sleep -Milliseconds 250 }
[void](Press 'AdjustMore1'); Start-Sleep -Milliseconds 250
[void](Press 'AdjustMore2'); Start-Sleep -Milliseconds 250
Check 'the Subtitles menu changes delay, size and height in steps' ((Txt 'AdjustValue0') -eq '+0.3 s' -and (Txt 'AdjustValue1') -eq '110%' -and (Txt 'AdjustValue2') -eq '5%') "'$(Txt 'AdjustValue0')' '$(Txt 'AdjustValue1')' '$(Txt 'AdjustValue2')'"
Shot 'polish-subtitle-menu.png' -AsIs
Key '{ESC}'
Key '+x'
Check 'Shift+X moves the sound later, and says so' ((Txt 'UndoToastTitle') -eq 'Audio delay +0.1 s') "'$(Txt 'UndoToastTitle')'"
Key 'z'
Check 'Z moves the subtitles earlier' ((Txt 'UndoToastTitle') -eq 'Subtitle delay +0.2 s') "'$(Txt 'UndoToastTitle')'"
$kept = "$(Sql "select group_concat(key || '=' || value, ' ') from (select key, value from series_settings where key in ('sub_delay','audio_delay','sub_scale','sub_raise') order by key)")"
Check 'the adjustments are stored with the series' ($kept -eq 'audio_delay=0.1 sub_delay=0.2 sub_raise=5 sub_scale=1.1') "$kept"

'--- frame step, screenshot'
Key '.'; Start-Sleep -Milliseconds 400; $a = Seconds (Txt 'PositionText'); Start-Sleep -Milliseconds 1500; $b = Seconds (Txt 'PositionText')
Check 'the full-stop key steps one frame and leaves the picture still' ((Txt 'PlayPauseButton') -eq 'Play' -and $b -eq $a) "button '$(Txt 'PlayPauseButton')', $a s then $b s"
Key ' '
Key '^s'
# A full-size PNG can take longer than a second to write on a busy machine: wait for it rather than guess.
$end = (Get-Date).AddSeconds(10)
do { Start-Sleep -Milliseconds 500; $png = @(Get-ChildItem -LiteralPath (Join-Path $DataDir 'screenshots') -Filter *.png -ErrorAction SilentlyContinue) } while ((Get-Date) -lt $end -and -not ($png.Count -eq 1 -and $png[0].Length -gt 20000))
Check 'Ctrl+S saves the frame as a picture' ($png.Count -eq 1 -and $png[0].Length -gt 20000 -and (Txt 'UndoToastTitle') -eq 'Screenshot saved') "$($png | ForEach-Object { '{0} ({1:N0} bytes)' -f $_.Name, $_.Length }) '$(Txt 'UndoToastTitle')'"
# The picture is written off the window's thread: the controls answer at once while it is saved.
[void](Front); [System.Windows.Forms.SendKeys]::SendWait('^s'); $sw = [Diagnostics.Stopwatch]::StartNew(); [void](Txt 'PositionText'); $answer = $sw.ElapsedMilliseconds
Check 'the player answers at once while a screenshot is written' ($answer -lt 400) "$answer ms"

'--- mini player'
$wide = (Rect).Right - (Rect).Left
Key 'i'; Start-Sleep -Seconds 1
$r = Rect; $work = [System.Windows.Forms.Screen]::FromHandle($script:h).WorkingArea; $top = ($M::GetWindowLong($script:h, -20) -band 8) -ne 0
Check 'I makes a small window that stays on top, in the lower right corner' (($r.Right - $r.Left) -lt 760 -and $top -and ($work.Right - $r.Right) -le 40 -and ($work.Bottom - $r.Bottom) -le 40) "$($r.Right - $r.Left) x $($r.Bottom - $r.Top), topmost $top, $($work.Right - $r.Right) px from the right edge"
Wake
Check 'it keeps play, next, the timeline and More' ((Find 'PlayPauseButton') -and (Find 'NextButton') -and (Find 'Timeline') -and (Find 'MoreButton') -and -not (Find 'VolumeSlider') -and -not (Find 'EpisodesButton')) ''
Check 'and goes on playing' (Moving) "at $(Pos) s"
Shot 'polish-mini-player.png' -AsIs
Key 'i'; Start-Sleep -Seconds 1
$r = Rect; $top = ($M::GetWindowLong($script:h, -20) -band 8) -ne 0
Check 'I again puts the window back as it was' (($r.Right - $r.Left) -eq $wide -and -not $top) "$($r.Right - $r.Left) px wide (was $wide), topmost $top"

'--- media keys while another window is in front'
$shell = $M::FindWindow('Shell_TrayWnd', $null); [void]$N::SetForegroundWindow($shell); Start-Sleep -Milliseconds 500
$hook = $M::RegisterWindowMessage('SHELLHOOK'); $was = Txt 'PlayPauseButton'
if (Mine ($N::GetForegroundWindow())) { '  (skipped: the taskbar could not be brought in front)' }
else {
    [void]$M::PostMessage($script:h, $hook, [IntPtr]12, [IntPtr](14 -shl 16)); Start-Sleep -Milliseconds 900
    $now = Txt 'PlayPauseButton'
    Check 'a play/pause media key passed on by Windows pauses the player in the background' ($was -eq 'Pause' -and $now -eq 'Play' -and (LogHas 'Media key from the background: 14')) "'$was' -> '$now'"
    [void]$M::PostMessage($script:h, $hook, [IntPtr]12, [IntPtr](14 -shl 16)); Start-Sleep -Milliseconds 900
    Check 'and the next press plays again' ((Txt 'PlayPauseButton') -eq 'Pause') "'$(Txt 'PlayPauseButton')'"
}
[void](Front)

'--- the media overlay of Windows'
$session = $null; $seen = ''
try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $asTask = @([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
    function Await($operation, [Type]$type) { $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation)); [void]$task.Wait(5000); $task.Result }
    $managerType = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager,Windows.Media.Control,ContentType=WindowsRuntime]
    $propsType = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties,Windows.Media.Control,ContentType=WindowsRuntime]
    $manager = Await ($managerType::RequestAsync()) $managerType
    $all = @($manager.GetSessions()); $seen = ($all | ForEach-Object { $_.SourceAppUserModelId }) -join ', '
    $session = @($all | Where-Object { $_.SourceAppUserModelId -like '*OffPlay*' })[0]
} catch { "  (the list of media sessions could not be read: $($_.Exception.Message))" }
Check 'the player has joined the media overlay of Windows' ([bool]$session -and (LogHas 'Windows media overlay: joined')) "sessions: $seen"
if ($session) {
    Wake; $shown = Txt 'TitleText'
    $props = Await ($session.TryGetMediaPropertiesAsync()) $propsType
    $info = $session.GetPlaybackInfo()
    Check 'the overlay shows the episode, as playing, with next and previous' ($props.Title -eq $shown -and "$($info.PlaybackStatus)" -eq 'Playing' -and $info.Controls.IsNextEnabled -and $info.Controls.IsPreviousEnabled -and $info.Controls.IsPauseEnabled) "'$($props.Title)' / '$($props.Subtitle)', $($info.PlaybackStatus)"
    [void](Await ($session.TryPauseAsync()) ([bool])); Start-Sleep -Milliseconds 1200; [void](WakeTo 'PlayPauseButton')
    Check 'Pause in the overlay pauses the player, and the overlay says so' ((Txt 'PlayPauseButton') -eq 'Play' -and "$($session.GetPlaybackInfo().PlaybackStatus)" -eq 'Paused' -and (LogHas 'Media overlay button: 47')) "button '$(Txt 'PlayPauseButton')', overlay $($session.GetPlaybackInfo().PlaybackStatus)"
    [void](Await ($session.TryPlayAsync()) ([bool])); Start-Sleep -Milliseconds 1200; [void](WakeTo 'PlayPauseButton')
    Check 'and Play plays again' ((Txt 'PlayPauseButton') -eq 'Pause' -and "$($session.GetPlaybackInfo().PlaybackStatus)" -eq 'Playing') "button '$(Txt 'PlayPauseButton')', overlay $($session.GetPlaybackInfo().PlaybackStatus)"
}

'--- sleep timer'
Wake; [void](Press 'MoreButton'); Start-Sleep -Milliseconds 700
$rows = @(MenuItems | ForEach-Object { $_.Current.Name })
Check 'More offers the mini player, a screenshot and the sleep timer' (($rows -like 'Mini player*') -and ($rows -like 'Take a screenshot*') -and ($rows -contains 'Never (selected)') -and ($rows -contains 'After this episode') -and ($rows -contains 'In 30 minutes')) ($rows -join ' | ')
Shot 'polish-more-menu.png' -AsIs
[void](PressNamed 'After this episode')
Wake
Check 'the title strip says the player will stop' ((Txt 'TitleDetailText') -like '*stops after this episode') "'$(Txt 'TitleDetailText')'"
$credits = if ($CreditsStart -gt 0) { $CreditsStart } else { $max - 60 }
Wake; SetVal 'Timeline' ($credits + 5); Start-Sleep -Seconds 4
Check 'with the timer set, Up next is not offered at the credits' (-not (Find 'PlayNowButton')) "at $(Pos) s"
Wake; SetVal 'Timeline' ($max - 4)
$end = (Get-Date).AddSeconds(20); while ((Get-Date) -lt $end -and -not (Find 'IdleNextButton')) { Start-Sleep -Milliseconds 300 }
Start-Sleep -Seconds 2
Check 'after the episode nothing follows: the timer stopped the player' ((Find 'IdleNextButton') -and -not (Find 'PlayNowButton') -and (Txt 'UndoToastTitle') -eq 'Sleep timer: stopped after this episode') "'$(Txt 'IdleMessage')' / '$(Txt 'UndoToastTitle')'"

'--- skip recap'
[void](Press 'IdleNextButton'); Start-Sleep -Seconds 5
$episode = [regex]::Escape($files[(Place) - 1].Name)
$end = (Get-Date).AddSeconds(200); while ((Get-Date) -lt $end -and -not (LogHas "Recap: .* in $episode")) { Start-Sleep -Seconds 1 }
$line = "$((Get-Content (Join-Path $DataDir 'offplay.log') | Where-Object { $_ -match "Recap: .* in $episode" } | Select-Object -Last 1) -replace '^\S+\s+', '')"
if ($line -like 'Recap: none*') { "  (this episode has no recap: nothing to press)  $line" }
else {
    $from = 0.0; $to = 0.0
    if ($line -match 'Recap: ([\d.]+)-([\d.]+) s') { $from = [double]$Matches[1]; $to = [double]$Matches[2] }
    Check 'the recap was found by comparing the episode with the one before' ($to -gt $from + 15) $line
    Wake; SetVal 'Timeline' ($from + 12); Start-Sleep -Seconds 2
    Check 'inside the recap the player offers Skip Recap, and the timeline marks it' ((Txt 'SkipButton') -eq 'Skip Recap' -and (Txt 'Timeline') -match 'Recap \d+:\d\d-\d+:\d\d') "button '$(Txt 'SkipButton')', '$(Txt 'Timeline')'"
    Wake; Shot 'polish-skip-recap.png' -AsIs
    [void](Press 'SkipButton'); Start-Sleep -Seconds 2
    $at = Pos
    Check 'Skip Recap goes to the end of the recap, and the button goes' ([Math]::Abs($at - $to) -le 5 -and (Txt 'SkipButton') -ne 'Skip Recap') "at $at s; the recap ends at $to s"
    Shot 'polish-after-recap.png' -AsIs
}

'--- Up next when the credits start'
$end = (Get-Date).AddSeconds(90); while ((Get-Date) -lt $end -and (Txt 'Timeline') -notmatch 'Credits') { Wake; Start-Sleep -Milliseconds 700 }
$here = Place
SetVal 'Timeline' ($credits + 3)
$end = (Get-Date).AddSeconds(6); while ((Get-Date) -lt $end -and -not (Find 'PlayNowButton')) { Start-Sleep -Milliseconds 200 }
$p1 = Seconds (Txt 'PositionText'); Start-Sleep -Milliseconds 1600; $p2 = Seconds (Txt 'PositionText')
Check 'Up next appears when the credits start, while they play' ((Find 'PlayNowButton') -and (Txt 'CancelButton') -eq 'Watch credits' -and $p2 -gt $p1 -and $p2 -lt ($max - 20)) "'$(Txt 'UpNextFileName')' '$(Txt 'UpNextCountdown')', '$(Txt 'CancelButton')', at $p2 of $([int]$max) s"
Check 'Skip Credits steps aside for it' (-not (Find 'SkipButton')) ''
[void](Front); Shot 'polish-up-next-at-credits.png' -AsIs
$end = (Get-Date).AddSeconds(14); while ((Get-Date) -lt $end -and (Place) -eq $here) { Start-Sleep -Milliseconds 400 }
Check 'the countdown runs out and the next episode starts' ((Place) -eq ($here + 1)) (Title)
$name = $files[$here - 1].Name.Replace("'", "''")
$w = "$(Sql "select count(*) from watched w join file_paths f on f.file_hash = w.file_hash where f.path like '%$name'")"
$rs = "$(Sql "select count(*) from resume_positions r join file_paths f on f.file_hash = r.file_hash where f.path like '%$name'")"
Check 'the episode left at its credits counts as watched, with no place to resume' ($w -eq '1' -and $rs -eq '0') "watched $w, resume points $rs"

$end = (Get-Date).AddSeconds(90); while ((Get-Date) -lt $end -and (Txt 'Timeline') -notmatch 'Credits') { Wake; Start-Sleep -Milliseconds 700 }
$here = Place
SetVal 'Timeline' ($credits + 3)
$end = (Get-Date).AddSeconds(6); while ((Get-Date) -lt $end -and -not (Find 'CancelButton')) { Start-Sleep -Milliseconds 200 }
[void](Press 'CancelButton'); Start-Sleep -Seconds 2
Check 'Watch credits takes the card away and the credits play on, with Skip Credits back' (-not (Find 'PlayNowButton') -and (Txt 'SkipButton') -eq 'Skip Credits' -and (Moving) -and (Place) -eq $here) "button '$(Txt 'SkipButton')', at $(Pos) s"
Start-Sleep -Seconds 9
Check 'and nothing starts while they do' ((Place) -eq $here -and -not (Find 'PlayNowButton')) (Title)
Wake; SetVal 'Timeline' ($max - 4)
$end = (Get-Date).AddSeconds(20); while ((Get-Date) -lt $end -and -not (Find 'PlayNowButton')) { Start-Sleep -Milliseconds 300 }
Check 'after the last frame the usual Up next follows' ((Find 'PlayNowButton') -and (Txt 'CancelButton') -eq 'Cancel') "'$(Txt 'UpNextFileName')', '$(Txt 'CancelButton')'"
[void](Press 'CancelButton'); Start-Sleep -Seconds 1

'--- what is remembered: the adjustments for the series, and the window'
Stop-Player
Start-Player ($start + 3)
Wake; [void](Press 'SubtitlesButton'); Start-Sleep -Milliseconds 700
Check 'another episode of the series opens with the same subtitle adjustments' ((Txt 'AdjustValue0') -eq '+0.2 s' -and (Txt 'AdjustValue1') -eq '110%' -and (Txt 'AdjustValue2') -eq '5%') "'$(Txt 'AdjustValue0')' '$(Txt 'AdjustValue1')' '$(Txt 'AdjustValue2')'"
1..2 | ForEach-Object { [void](Press 'AdjustLess0'); Start-Sleep -Milliseconds 250 }
[void](Press 'AdjustLess1'); [void](Press 'AdjustLess2'); Start-Sleep -Milliseconds 300
Key '{ESC}'; Key '+z'
[void]$M::MoveWindow($script:h, 140, 90, 1000, 640, $true); Start-Sleep -Seconds 1
$left = Rect
Stop-Player
Start-Player ($start + 3)
$r = Rect
Check 'the window reopens where it was left, at the size it had' ($r.Left -eq $left.Left -and $r.Top -eq $left.Top -and [Math]::Abs(($r.Right - $r.Left) - ($left.Right - $left.Left)) -le 2 -and [Math]::Abs(($r.Bottom - $r.Top) - ($left.Bottom - $left.Top)) -le 2) "left $($left.Left),$($left.Top) $($left.Right - $left.Left)x$($left.Bottom - $left.Top); now $($r.Left),$($r.Top) $($r.Right - $r.Left)x$($r.Bottom - $r.Top)"
Stop-Player
Remove-Item -LiteralPath (Join-Path $DataDir 'window.json') -Force -ErrorAction SilentlyContinue
Check 'no timeline pictures are left behind when the player closes' (@(Get-ChildItem -LiteralPath (Join-Path $DataDir 'thumbs') -Recurse -File -ErrorAction SilentlyContinue).Count -eq 0) ''
'  log:'
Get-Content (Join-Path $DataDir 'offplay.log') | Where-Object { $_ -match 'Timeline pictures|Up next at the credits|Sleep timer|Screenshot|Mini player|Media key|failed|Unhandled' } | Select-Object -Last 14 | ForEach-Object { "    $_" }
Setting volume 8; Setting muted False; Setting auto_next True; Setting up_next_at_credits False
Setting still_watching_enabled False; Setting up_next_countdown_seconds 3
}

if (Run 'app') {
'--- build 0.9: one player for every file opened, the OffPlay part of settings, an error report, a crash'
Start-Player $start
Start-Process $exePath -ArgumentList ('"' + $files[$start + 1].FullName + '"')
$end = (Get-Date).AddSeconds(12); while ((Get-Date) -lt $end -and (Place) -ne ($start + 2)) { Start-Sleep -Milliseconds 500 }
$all = @(Get-Process $playerName -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exePath -and $_.MainWindowHandle -ne [IntPtr]::Zero })
Check 'a file opened while the player runs goes to the same window' ($all.Count -eq 1 -and (Place) -eq ($start + 2) -and (LogHas 'Opened from outside')) "players: $($all.Count); $(Title)"
if ($singleFile -or (Test-Path -LiteralPath (Join-Path (Split-Path $exePath) 'worker\OffPlay.Worker.exe'))) {
    $end = (Get-Date).AddSeconds(20); while ((Get-Date) -lt $end -and -not (LogHas 'Detection process \d+ started')) { Start-Sleep -Milliseconds 500 }
    $w = Workers
    Check 'detection runs in a process of its own, at low priority' ((LogHas 'Detection process \d+ started') -and ($w.Count -eq 0 -or "$($w[0].PriorityClass)" -eq 'BelowNormal')) "$(@(Get-Content (Join-Path $DataDir 'offplay.log') | Where-Object { $_ -match 'Detection process' } | Select-Object -Last 1)); running: $($w.Count)"
}

'--- the subtitle and audio track chosen are kept for the next episode'
ClickOn 'SubtitlesButton'; Start-Sleep -Milliseconds 900; $items = @(MenuItems)
$subOther = @($items | Where-Object { $_.Current.Name -notlike '*(selected)' })
if ($items.Count -ge 2 -and $subOther.Count -ge 1) {
    # Whatever is not chosen now: Off when subtitles show, a track when they are off.
    $pick = $subOther[$subOther.Count - 1].Current.Name
    $subOther[$subOther.Count - 1].GetCurrentPattern($Invoke).Invoke(); Start-Sleep -Milliseconds 700
    ClickOn 'AudioButton'; Start-Sleep -Milliseconds 900; $aud = @(MenuItems)
    $audOther = @($aud | Where-Object { $_.Current.Name -notlike '*(selected)' })
    $apick = if ($audOther.Count -ge 1) { $audOther[$audOther.Count - 1].Current.Name } else { '' }
    if ($audOther.Count -ge 1) { $audOther[$audOther.Count - 1].GetCurrentPattern($Invoke).Invoke(); Start-Sleep -Milliseconds 900 } else { Key '{ESC}' }
    [void](Press 'NextButton'); Start-Sleep -Seconds 4
    ClickOn 'SubtitlesButton'; Start-Sleep -Milliseconds 900
    $now = @(MenuItems | ForEach-Object { $_.Current.Name } | Where-Object { $_ -like '*(selected)' })
    Shot 'track-remembered.png' -AsIs
    Key '{ESC}'
    ClickOn 'AudioButton'; Start-Sleep -Milliseconds 900
    $anow = @(MenuItems | ForEach-Object { $_.Current.Name } | Where-Object { $_ -like '*(selected)' })
    Key '{ESC}'
    Check 'the next episode starts with the same subtitles and sound' ((Place) -eq ($start + 3) -and $now.Count -eq 1 -and $now[0] -eq "$pick (selected)" -and ($apick -eq '' -or $anow[0] -eq "$apick (selected)")) "chose '$pick' / '$apick'; next episode has '$($now -join ',')' / '$($anow -join ',')'"
} else { Key '{ESC}'; "  (this folder has no subtitle choice to make: not checked)" }

'--- the OffPlay part of settings'
OpenSettings
$exeVersion = ((Get-Item -LiteralPath $Exe).VersionInfo.ProductVersion -split '\+')[0]
Check 'settings show the version, how updates work for this copy, and the data folder' ((Txt 'AppVersionText') -like "Version $exeVersion*" -and (Txt 'UpdateStatusText') -and (Txt 'DataFolderText') -like "*$(Split-Path $DataDir -Leaf)*") "'$(Txt 'AppVersionText')' | '$(Txt 'UpdateStatusText')' | '$(Txt 'DataFolderText')'"
if (Enabled 'CheckUpdatesToggle') {
    $was = IsOn 'CheckUpdatesToggle'; Flip 'CheckUpdatesToggle'
    $stored = "$(Sql "select value from global_settings where key = 'check_for_updates'")"
    Check 'looking for updates can be switched off' ($was -and -not (IsOn 'CheckUpdatesToggle') -and $stored -eq 'False') "stored '$stored'"
    Flip 'CheckUpdatesToggle'
} else {
    Check 'a copy that was not installed does not update, and says so' ((Txt 'UpdateStatusText') -like '*not installed*' -and -not (Enabled 'UpdateNowButton')) "'$(Txt 'UpdateStatusText')'"
}
Check 'the buttons for the data folder, a report and the default player are there' ((Find 'DataFolderButton') -and (Find 'ErrorReportButton') -and (Find 'DefaultPlayerButton')) ''
# The OffPlay part is at the foot of the card: wheel down to it for the picture.
$b = (Find 'AutoNextToggle').Current.BoundingRectangle; [void]$N::SetCursorPos([int]($b.X - 120), [int]($b.Y + 40)); Start-Sleep -Milliseconds 200
1..10 | ForEach-Object { $N::mouse_event(0x0800, 0, 0, -120, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }; Start-Sleep -Milliseconds 500
Shot 'settings-offplay.png' -AsIs
$reports = Join-Path $DataDir 'reports'; if (Test-Path -LiteralPath $reports) { Remove-Item -LiteralPath $reports -Recurse -Force }
[void](Press 'ErrorReportButton'); Start-Sleep -Milliseconds 1500
$rep = @(Get-ChildItem -LiteralPath $reports -Filter *.txt -ErrorAction SilentlyContinue)
$head = if ($rep.Count -eq 1) { @(Get-Content -LiteralPath $rep[0].FullName -TotalCount 4) } else { @() }
Check 'Save an error report writes a text file with the version, Windows and the log' ($rep.Count -eq 1 -and ($head -join ' ') -match ('Version: ' + [regex]::Escape($exeVersion)) -and ($head -join ' ') -match 'Windows:' -and (Txt 'UndoToastTitle') -eq 'Error report saved') "$($rep.Name) | $($head[1]) | '$(Txt 'UndoToastTitle')'"
[void](Press 'CloseSettingsButton')

'--- after a crash, the next start offers a report'
Stop-Process -Id $script:p.Id -Force; Start-Sleep -Seconds 2
Check 'a crash leaves the player''s running mark behind' (Test-Path -LiteralPath (Join-Path $DataDir 'running.mark')) ''
Start-PlayerOn $files[$start].FullName -KeepMark
$end = (Get-Date).AddSeconds(10); while ((Get-Date) -lt $end -and (Txt 'UndoToastTitle') -ne 'OffPlay closed unexpectedly last time') { Start-Sleep -Milliseconds 300 }
Check 'the next start says so and offers to save a report' ((Txt 'UndoToastTitle') -eq 'OffPlay closed unexpectedly last time' -and (LogHas 'The last run did not close normally')) "'$(Txt 'UndoToastTitle')'"
Shot 'crash-offer.png' -AsIs
Stop-Player
Check 'a normal close leaves no running mark' (-not (Test-Path -LiteralPath (Join-Path $DataDir 'running.mark'))) ''

'--- a file that cannot be played'
$junk = Join-Path $DataDir 'junk'; if (Test-Path -LiteralPath $junk) { Remove-Item -LiteralPath $junk -Recurse -Force }
New-Item -ItemType Directory -Force $junk | Out-Null
$bytes = New-Object byte[] 400000; (New-Object Random 7).NextBytes($bytes); [IO.File]::WriteAllBytes((Join-Path $junk 'Junk - 01.mkv'), $bytes)
& $ffmpeg -y -hide_banner -loglevel error -ss 300 -t 30 -i $files[0].FullName -map 0:v:0 -map 0:a:0 -c copy (Join-Path $junk 'Junk - 02.mkv')
Start-PlayerOn (Join-Path $junk 'Junk - 01.mkv')
$end = (Get-Date).AddSeconds(10); while ((Get-Date) -lt $end -and (Txt 'UndoToastTitle') -notlike "Can't play*") { Start-Sleep -Milliseconds 200 }
$said = Txt 'UndoToastTitle'
Shot 'cannot-play.png' -AsIs
Check 'the player says the file cannot be played' ($said -like "Can't play*" -and (LogHas 'Could not play')) "'$said'"
$end = (Get-Date).AddSeconds(15); while ((Get-Date) -lt $end -and (Title) -notlike '*Junk - 02*') { Start-Sleep -Milliseconds 400 }
Check 'and goes on to the next episode instead of stopping' ((Title) -like '*Junk - 02*') (Title)
Stop-Player
Remove-Item -LiteralPath $junk -Recurse -Force
}

if (Run 'drop') {
'--- a video dragged from an Explorer window onto the player (the real pointer and button)'
Add-Type -Namespace OffPlayQa -Name Win -MemberDefinition '[DllImport("user32.dll")] public static extern bool MoveWindow(System.IntPtr h, int x, int y, int w, int ht, bool repaint); [DllImport("user32.dll")] public static extern bool ShowWindow(System.IntPtr h, int cmd);'
$target = $files[$start + 4]
Start-Player $start
$work = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
[void][OffPlayQa.Win]::ShowWindow($script:h, 9); Start-Sleep -Milliseconds 300   # SW_RESTORE
[void][OffPlayQa.Win]::MoveWindow($script:h, $work.Left + [int]($work.Width * 0.45), $work.Top + 40, [int]($work.Width * 0.5), [int]($work.Height * 0.6), $true)
$before = @($AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'CabinetWClass'))) | ForEach-Object { $_.Current.NativeWindowHandle })
Start-Process explorer.exe ('/select,"' + $target.FullName + '"')
$win = $null; $end = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $end -and -not $win) {
    Start-Sleep -Milliseconds 500
    $win = @($AE::RootElement.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'CabinetWClass'))) | Where-Object { $before -notcontains $_.Current.NativeWindowHandle }) | Select-Object -First 1
}
if (-not $win) { Check 'an Explorer window opened on the folder' $false '' }
else {
    [void][OffPlayQa.Win]::ShowWindow([IntPtr]$win.Current.NativeWindowHandle, 9); Start-Sleep -Milliseconds 300   # Explorer may open maximised
    [void][OffPlayQa.Win]::MoveWindow([IntPtr]$win.Current.NativeWindowHandle, $work.Left + 10, $work.Top + 40, [int]($work.Width * 0.42), [int]($work.Height * 0.6), $true)
    [void](Front); [void]$N::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle)
    Start-Sleep -Seconds 2
    $item = $null; $end = (Get-Date).AddSeconds(8)
    while ((Get-Date) -lt $end -and -not $item) { Start-Sleep -Milliseconds 400; $item = $win.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $target.Name))) }
    if (-not $item) { $item = $win.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $target.BaseName))) }
    if (-not $item) { Check 'the video is listed in the Explorer window' $false $target.Name }
    else {
        $b = $item.Current.BoundingRectangle; $x0 = [int]($b.X + [Math]::Min(60, $b.Width / 2)); $y0 = [int]($b.Y + $b.Height / 2)
        $r = Rect; $x1 = [int](($r.Left + $r.Right) / 2); $y1 = [int](($r.Top + $r.Bottom) / 2)
        $eb = $win.Current.BoundingRectangle
        if ($eb.Right -gt $x1) { "  (the Explorer window reaches over the player's middle: $([int]$eb.Left)..$([int]$eb.Right) vs $x1; the drop would land in Explorer)" }
        [void]$N::SetCursorPos($x0, $y0); Start-Sleep -Milliseconds 300
        $N::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 300
        for ($i = 1; $i -le 30; $i++) { [void]$N::SetCursorPos([int]($x0 + ($x1 - $x0) * $i / 30), [int]($y0 + ($y1 - $y0) * $i / 30)); Start-Sleep -Milliseconds 40 }
        Start-Sleep -Milliseconds 500
        if (-not (OverPlayer)) { "  (another window covers the player where the video is dropped)" }
        $N::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
        $end = (Get-Date).AddSeconds(10); while ((Get-Date) -lt $end -and (Place) -ne ($start + 5)) { Start-Sleep -Milliseconds 400 }
        Check 'a video dropped on the player plays, in its place in the folder' ((Place) -eq ($start + 5)) "$(Title) | $(Txt 'TitleDetailText')"
        Shot 'dropped.png' -AsIs
    }
    $wp = $null; if ($win.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$wp)) { $wp.Close() }
}
Stop-Player
# The player remembers the half-screen window it was given here; the other sections need their usual one.
Remove-Item -LiteralPath (Join-Path $DataDir 'window.json') -Force -ErrorAction SilentlyContinue
}

if (Run 'rows') {
'--- QA checklist rows the sections above do not cover (added for 1.0): DT-01..03, RB-01, SK-10, SK-04, SK-09, AN-09, ST-02, AN-06, ST-01'
$log = Join-Path $DataDir 'offplay.log'
function Helpers {
    $tools = @(Get-Process ffmpeg, ffprobe, fpcalc -ErrorAction SilentlyContinue | Where-Object {
        $_.Path -and ($_.Path -like ((Split-Path $exePath -Parent) + '*') -or $_.Path -like ((Join-Path $env:TEMP '.net') + '\*')) })
    @(Workers) + $tools
}
function Finished { @(Select-String -LiteralPath $log -Pattern 'Detection finished' -ErrorAction SilentlyContinue).Count }
function Fresh {
    Get-ChildItem -LiteralPath $DataDir -Filter 'offplay.db*' | Remove-Item -Force
    Setting volume 8; Setting muted False; Setting auto_next True; Setting up_next_at_credits False
    Setting still_watching_enabled False; Setting up_next_countdown_seconds 3
    Setting auto_skip_intro False; Setting auto_skip_credits False; Setting skip_intro_first_episode_of_season False
}
Fresh

'--- DT-02 / RB-01: close the player while the folder is being analysed'
Start-Player $start
Start-Sleep -Seconds 14
$at = Pos
Stop-Player; Start-Sleep -Seconds 2
$kept = [int]((Sql 'select count(*) from analysis_done') | Select-Object -First 1)
$left = Helpers
$fh = (python $store hashes $Folder | Select-Object -Skip $start -First 1) -split '\s+' | Select-Object -First 1
$resume = @(Sql "select round(position_seconds) from resume_positions where file_hash like '$fh%'")
Check 'closing during playback keeps the place (RB-01)' ($resume.Count -eq 1 -and [math]::Abs([double]$resume[0] - $at) -le 5) "closed at $at s, stored $resume"
Check 'and leaves no worker, ffmpeg or fpcalc behind (RB-01)' ($left.Count -eq 0) (($left | ForEach-Object { "$($_.Name) $($_.Id)" }) -join ', ')
Check 'what was analysed before the close is kept (DT-02)' ($kept -gt 0) "$kept analysis rows kept"

'--- DT-01 / DT-03: open again; the rest is analysed while the episode plays'
$n0 = Finished
Start-Player $start
$a = Pos; $cpu = @(); $t0 = Get-Date
1..12 | ForEach-Object { $cpu += (Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 1 -MaxSamples 1).CounterSamples[0].CookedValue }
$b = Pos; $span = ((Get-Date) - $t0).TotalSeconds
$busy = [math]::Round(($cpu | Measure-Object -Average).Average)
Check 'the episode plays on at normal speed while the folder is analysed (DT-01)' (($b - $a) -ge ($span - 3) -and ($b - $a) -le ($span + 3)) ('{0} s of video in {1:F0} s; all cores busy {2}% on average' -f ($b - $a), $span, $busy)
$end = (Get-Date).AddSeconds(240); while ((Get-Date) -lt $end -and (Finished) -le $n0) { Start-Sleep -Seconds 1 }
$fin = Get-Content -LiteralPath $log | Where-Object { $_ -match 'Detection finished' } | Select-Object -Last 1
$idle = @(); 1..6 | ForEach-Object { $idle += (Get-Counter '\Processor(_Total)\% Processor Time' -SampleInterval 1 -MaxSamples 1).CounterSamples[0].CookedValue }
"  CPU with the episode playing and analysis done: $([math]::Round(($idle | Measure-Object -Average).Average))%"
Check 'the second open does not analyse again what the first kept (DT-02)' ($fin -match 'already done (\d+)' -and [int]$Matches[1] -ge $kept) $fin
Stop-Player
$n0 = Finished
Start-Player $start
$end = (Get-Date).AddSeconds(20); while ((Get-Date) -lt $end -and (Finished) -le $n0) { Start-Sleep -Milliseconds 500 }
$fin = Get-Content -LiteralPath $log | Where-Object { $_ -match 'Detection finished' } | Select-Object -Last 1
Check 'a third open analyses nothing (DT-03)' ($fin -match 'analysed 0, already done') $fin

if ($IntroEnd -gt 0) {
'--- SK-10: switch auto-skip on while the opening plays'
Wake; SetVal 'Timeline' 8; Start-Sleep -Seconds 2
OpenSettings; Flip 'AutoSkipIntroToggle'; [void](Press 'CloseSettingsButton')
$end = (Get-Date).AddSeconds(8); while ((Get-Date) -lt $end -and (Txt 'UndoToastTitle') -ne 'Intro skipped') { Start-Sleep -Milliseconds 200 }
$b = Pos
Check 'the switch takes effect on the episode playing (SK-10)' ((Txt 'UndoToastTitle') -eq 'Intro skipped' -and $b -ge ($IntroEnd - 8)) "'$(Txt 'UndoToastTitle')', pos $b"
}
Stop-Player
Setting auto_skip_intro False

if ($CreditsStart -gt 0) {
'--- RW-02 (1.0): leaving an episode inside its credits counts it as watched'
python $store clear-progress $Folder | Out-Null
Start-Player $start
Start-Sleep -Seconds 4
Wake; SetVal 'Timeline' ($CreditsStart + 15); Start-Sleep -Seconds 1   # Next before the 5-second save comes round, as a viewer would
[void](WakeTo 'NextButton'); [void](Press 'NextButton'); Start-Sleep -Seconds 3
$w = @(Sql "select count(*) from watched where file_hash like '$fh%'"); $rr = @(Sql "select count(*) from resume_positions where file_hash like '$fh%'")
Check 'Next from inside the credits counts the episode as watched, with no place to resume (RW-02)' ($w[0] -eq '1' -and $rr[0] -eq '0' -and (Place) -eq ($start + 2)) "watched $w, resume rows $rr, now $(Title)"
Stop-Player
}

if ($IntroEnd -gt 0) {
'--- SK-04: the first episode of a season'
Setting auto_skip_intro True
python $store clear-progress $Folder | Out-Null
Start-Player 0
$end = (Get-Date).AddSeconds(25); while ((Get-Date) -lt $end -and -not (Find 'SkipButton')) { Start-Sleep -Milliseconds 300 }
Start-Sleep -Seconds 3
Check 'episode 1 is not skipped by itself; the button is offered (SK-04)' ((Txt 'SkipButton') -eq 'Skip Intro' -and (Txt 'UndoToastTitle') -ne 'Intro skipped' -and (Pos) -lt 60) "button '$(Txt 'SkipButton')', pos $(Pos)"
Stop-Player
Setting skip_intro_first_episode_of_season True
python $store clear-progress $Folder | Out-Null
Start-Player 0
$end = (Get-Date).AddSeconds(25); while ((Get-Date) -lt $end -and (Txt 'UndoToastTitle') -ne 'Intro skipped') { Start-Sleep -Milliseconds 200 }
Check 'with the rule switched on, it is (SK-04)' ((Txt 'UndoToastTitle') -eq 'Intro skipped') "pos $(Pos)"
Stop-Player
Setting skip_intro_first_episode_of_season False; Setting auto_skip_intro False
}

'--- SK-09: mark an intro by hand; the next episode offers it'
python $store clear-progress $Folder | Out-Null
Start-Player 1
Wake; SetVal 'Timeline' 300; Start-Sleep -Seconds 2
OpenSettings; [void](Press 'MarkIntroStartButton'); Start-Sleep -Milliseconds 600; [void](Press 'CloseSettingsButton')
Wake; SetVal 'Timeline' 330; Start-Sleep -Seconds 2
OpenSettings; [void](Press 'MarkIntroEndButton'); Start-Sleep -Milliseconds 800
$said = Txt 'UndoToastTitle'; [void](Press 'CloseSettingsButton')
Check 'the hand-marked intro is saved for the series' ($said -like 'intro saved for this series*' -and (LogHas 'Manual intro mark saved')) "'$said'"
Key 'n'; Start-Sleep -Seconds 3
Wake; SetVal 'Timeline' 296
$end = (Get-Date).AddSeconds(12); while ((Get-Date) -lt $end -and (Txt 'SkipButton') -ne 'Skip Intro') { Start-Sleep -Milliseconds 200 }
$a = Pos; [void](Press 'SkipButton'); Start-Sleep -Milliseconds 1500; $b = Pos
Check 'the next episode offers it, and the skip lands at its end (SK-09)' ((Place) -eq 3 -and $a -ge 296 -and $a -le 331 -and $b -ge 328 -and $b -le 336) "$(Title): $a -> $b"
OpenSettings; [void](Press 'MarkIntroClearButton'); Start-Sleep -Milliseconds 700
Check 'Clear takes the mark away again' ((Txt 'UndoToastTitle') -like 'intro mark cleared*') "'$(Txt 'UndoToastTitle')'"
[void](Press 'CloseSettingsButton')
Stop-Player

'--- AN-09: auto-next off'
Setting auto_next False
python $store seed-tail $Folder --before-end 8 | Out-Null
Start-Player ($count - 2); $before = Title; $sawUp = $false
$end = (Get-Date).AddSeconds(22); while ((Get-Date) -lt $end) { if (Find 'PlayNowButton') { $sawUp = $true }; Start-Sleep -Milliseconds 300 }
Check 'with auto-next off the episode ends and nothing follows (AN-09)' (-not $sawUp -and (Title) -eq $before -and (Find 'IdleNextButton')) "$(Title) | idle '$(Txt 'IdleTitle')'"
Stop-Player
Setting auto_next True

'--- ST-02: the Up next countdown runs for the seconds set'
Setting up_next_countdown_seconds 6
python $store seed-tail $Folder --before-end 8 | Out-Null
Start-Player ($count - 2); $before = Title
$end = (Get-Date).AddSeconds(25); while ((Get-Date) -lt $end -and -not (Find 'PlayNowButton')) { Start-Sleep -Milliseconds 100 }
$sw = [Diagnostics.Stopwatch]::StartNew(); $shown = Txt 'UpNextCountdown'
while ($sw.Elapsed.TotalSeconds -lt 15 -and (Title) -eq $before) { Start-Sleep -Milliseconds 100 }
Check 'a 6-second countdown starts the next episode after about 6 seconds (ST-02)' ($sw.Elapsed.TotalSeconds -ge 5 -and $sw.Elapsed.TotalSeconds -le 8 -and (Place) -eq $count) ('{0:F1} s, card said ''{1}''' -f $sw.Elapsed.TotalSeconds, $shown)
Stop-Player
Setting up_next_countdown_seconds 3

'--- AN-06: Still watching? after two auto-plays; Continue, then Stop'
Setting still_watching_enabled True; Setting still_watching_after_n 2
python $store seed-tail $Folder --before-end 8 | Out-Null
Start-Player ($count - 7)
$seen = New-Object System.Collections.ArrayList; $end = (Get-Date).AddSeconds(90)
while ((Get-Date) -lt $end -and -not (Find 'ContinueButton')) { $t = Title; if (-not $seen.Contains($t)) { [void]$seen.Add($t) }; Start-Sleep -Milliseconds 300 }
Check 'the prompt comes after two episodes played by themselves (AN-06)' ([bool](Find 'ContinueButton') -and $seen.Count -eq 3) "$($seen.Count) episodes, then '$(Txt 'StillWatchingNextName')'"
Shot 'still-watching.png' -AsIs
$before = Title; [void](Press 'ContinueButton'); Start-Sleep -Seconds 3
Check 'Continue goes on with the next episode' ((Title) -ne $before -and (Place) -eq ($count - 3)) (Title)
$end = (Get-Date).AddSeconds(60); while ((Get-Date) -lt $end -and -not (Find 'StopButton')) { Start-Sleep -Milliseconds 300 }
$before = Title; [void](Press 'StopButton'); Start-Sleep -Seconds 6
Check 'Stop ends the chain there (AN-06)' ((Title) -eq $before -and -not (Find 'PlayNowButton') -and -not (Find 'ContinueButton')) "$(Title) | idle '$(Txt 'IdleTitle')'"
Stop-Player
Setting still_watching_enabled False

'--- ST-01: change every switch and number on the card, restart, read them back'
python $store clear-progress $Folder | Out-Null
Start-Player $start
OpenSettings
# auto-next last: other switches may only be open while it is on
$ids = 'UpNextAtCreditsToggle', 'AutoSkipIntroToggle', 'SkipIntroFirstEpisodeToggle', 'AutoSkipCreditsToggle', 'StillWatchingToggle'
$want = @{}; foreach ($id in $ids) { if (Enabled $id) { $want[$id] = -not (IsOn $id); Flip $id } else { "  $id is not enabled" } }
(Find 'UpNextCountdownInput').GetCurrentPattern($Range).SetValue(7); Start-Sleep -Milliseconds 500
(Find 'StillWatchingAfterInput').GetCurrentPattern($Range).SetValue(4); Start-Sleep -Milliseconds 500
$want['AutoNextToggle'] = -not (IsOn 'AutoNextToggle'); Flip 'AutoNextToggle'
[void](Press 'CloseSettingsButton'); Start-Sleep -Milliseconds 800
Stop-Player
Start-Player $start
OpenSettings
$bad = @(foreach ($id in $want.Keys) { if ((IsOn $id) -ne $want[$id]) { $id } })
$cd = (Find 'UpNextCountdownInput').GetCurrentPattern($Range).Current.Value; $sa = (Find 'StillWatchingAfterInput').GetCurrentPattern($Range).Current.Value
Check 'every setting on the card is the same after a restart (ST-01)' ($want.Count -eq 6 -and $bad.Count -eq 0 -and $cd -eq 7 -and $sa -eq 4) "switches $($want.Count), changed back: $($bad -join ',') | countdown $cd | still watching after $sa"
Shot 'settings-after-restart.png' -AsIs
[void](Press 'CloseSettingsButton')
Stop-Player
Fresh
}

"=== $script:pass passed, $script:fail failed ($script:clicks clicks sent)"
