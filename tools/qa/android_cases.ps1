<#
OffPlay for Android: on-device regression, run against an emulator (or a phone) over adb.

It installs the APK, copies test videos to the device, then drives the real app with real
touch input (adb shell input) and checks what happened in the app's own log (logcat tag
"OffPlay") and its once-a-second state line ("OffPlayState"), plus screenshots: a check that
the picture is not black and that it moves proves the video is really drawn.

  & tools\qa\android_cases.ps1 -Apk <path to .apk> [-Only install,browser,...] [-Out <folder>]

Sections, in order:
  install    install the APK, grant storage access, copy the test videos
  browser    the folder list: storage, folders, episodes in playing order; open one
  playback   the opened episode plays, at the opened file, with picture and sound output
  controls   tap to show controls, pause and play, +/-10 s buttons, double taps, timeline
  swipe      a sideways swipe seeks, up and down on the right sets the media volume, on the
             left the brightness; a swipe is no tap
  skip       Skip Intro from the file's chapters
  upnext     Up next when the credits start; Play now; watched mark
  autonext   Watch credits, the end of the file, the countdown plays the next episode
  resume     leave mid-episode, open it again: it resumes there; Start over
  autoskip   settings: skip intros automatically; Undo
  endfolder  the last episode ends with the end-of-folder message
  marks      hand-marked intro for a series without chapters (real episodes)
  detect     the phone finds intros and credits by itself (-Detect folder) and auto-skips them
  recap      the phone finds the recap of an episode (-Recap folder, -RecapEpisode n: that file and
             the one before it are copied, alone) and offers Skip Recap over it
  real       real episodes: 1080p, several audio tracks, ASS subtitles, chapters
  lifecycle  Home during playback pauses; back in, the picture returns
  openwith   a video opened from outside the app (VIEW intent) plays in its folder

The script is ASCII only. Test videos: -Media (generated sample show) and -Real (folders copied
read-only from the PC). Nothing on the PC is changed; on the device, the app's data is cleared
at install.
#>
param(
    [string]$Apk,
    [string[]]$Only = @('install', 'browser', 'playback', 'controls', 'swipe', 'skip', 'upnext', 'autonext', 'resume', 'autoskip', 'subtitles', 'endfolder', 'marks', 'detect', 'recap', 'real', 'lifecycle', 'openwith'),
    [string]$Media,
    [string[]]$Real = @(),
    [int]$RealCount = 2,
    [string]$Detect = '',
    [string]$Recap = '',
    [int]$RecapEpisode = 2,
    [double]$RecapStart = 110.5,
    [double]$RecapEnd = 179,
    [double]$IntroEnd = 110.5,
    [double]$CreditsStart = 1354.75,
    [string]$Out = (Join-Path $env:TEMP 'offplay-android-qa'),
    [string]$Device = ''
)

$ErrorActionPreference = 'Stop'
# "-Only a,b" arrives as one string when the script is started with -File: split it.
$Only = @($Only | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$Real = @($Real | ForEach-Object { $_ -split ';' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$Sdk =Join-Path $env:LOCALAPPDATA 'Android\Sdk'
$AdbExe = Join-Path $Sdk 'platform-tools\adb.exe'
$Pkg = 'app.offplay.player'
$MainActivity = "$Pkg/app.offplay.player.MainActivity"
$PlayerActivity = "$Pkg/app.offplay.player.PlayerActivity"
$DevRoot = '/sdcard/Movies/OffPlayQA'
$Sample = "$DevRoot/Sample Show"
New-Item -ItemType Directory -Force $Out | Out-Null
$LogFile = Join-Path $Out 'offplay-logcat.txt'
Set-Content -LiteralPath $LogFile -Value "OffPlay Android QA run $(Get-Date -Format s)" -Encoding utf8
Get-ChildItem -LiteralPath $Out -Filter '*.png' | Remove-Item -Force   # pictures of this run only

$script:passed = 0
$script:failed = 0

# ---- adb --------------------------------------------------------------------------------

function Adb {
    $all = @()
    if ($Device) { $all += @('-s', $Device) }
    $all += $args
    # adb reports progress on stderr; Windows PowerShell turns that into errors under 'Stop'.
    $saved = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $output = & $AdbExe @all 2>&1 }
    finally { $ErrorActionPreference = $saved }
    return ($output | ForEach-Object { "$_" })
}

function Shell([string]$command) { return Adb shell $command }

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { $script:passed++; Write-Output "PASS  $name  $detail" }
    else { $script:failed++; Write-Output "FAIL  $name  $detail"; [void](Screenshot ("fail-" + ($name -replace '[^A-Za-z0-9]+', '-'))) }
}

function Note([string]$text) { Write-Output "      $text" }

# ---- the app's log ----------------------------------------------------------------------

# Keeps what the app said so far in the evidence file, then starts the log afresh.
function ClearLog {
    $lines = Adb logcat -d -v time -s 'OffPlay:I' | Where-Object { $_ -and $_ -notmatch '^-+ beginning of' }
    if ($lines) { Add-Content -LiteralPath $LogFile -Value $lines -Encoding utf8 }
    [void](Adb logcat -c)
}

function AppLines {
    return Adb logcat -d -v raw -s 'OffPlay:I' | Where-Object { $_ -and $_ -notmatch '^-+ beginning of' }
}

function WaitLog([string]$pattern, [double]$seconds = 15) {
    $end = (Get-Date).AddSeconds($seconds)
    do {
        $hit = AppLines | Where-Object { $_ -match $pattern } | Select-Object -Last 1
        if ($hit) { return $hit }
        Start-Sleep -Milliseconds 400
    } while ((Get-Date) -lt $end)
    return $null
}

function State {
    # (-t counts lines before the tag filter, so it cannot pick out the last state line)
    $line = Adb logcat -d -v raw -s 'OffPlayState:D' | Where-Object { $_ -match '^load=' } | Select-Object -Last 1
    $s = @{ raw = $line; taps = @{} }
    if (-not $line) { return $s }
    foreach ($part in ($line -split '\|')) {
        $eq = $part.IndexOf('=')
        if ($eq -lt 0) { continue }
        $s[$part.Substring(0, $eq)] = $part.Substring($eq + 1)
    }
    if ($s['taps']) {
        $taps = @{}
        foreach ($t in ($s['taps'] -split ';')) {
            if ($t -match '^(.+)@(\d+),(\d+)(?:,(\d+),(\d+))?$') { $taps[$Matches[1]] = @([int]$Matches[2], [int]$Matches[3], [int]$Matches[4], [int]$Matches[5]) }
        }
        $s['taps'] = $taps
    } else { $s['taps'] = @{} }
    return $s
}

function Num($value) { return [double]::Parse("$value", [Globalization.CultureInfo]::InvariantCulture) }

function WaitState([scriptblock]$condition, [double]$seconds = 15) {
    $end = (Get-Date).AddSeconds($seconds)
    do {
        $s = State
        if ($s.raw -and (& $condition $s)) { return $s }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $end)
    return $null
}

# ---- touch ------------------------------------------------------------------------------

function ScreenSize {
    $size = (Shell 'wm size') -join ' '
    if ($size -match '(\d+)x(\d+)') { $a = [int]$Matches[1]; $b = [int]$Matches[2]; return @([Math]::Max($a, $b), [Math]::Min($a, $b)) }
    return @(1920, 1080)
}

function TapAt([int]$x, [int]$y) { [void](Shell "input tap $x $y") }

# A tap on the picture, away from every control: shows or hides the controls.
function TapPicture {
    $w, $h = ScreenSize
    TapAt ([int]($w * 0.5)) ([int]($h * 0.3))
    Start-Sleep -Milliseconds 1000   # a single tap counts only after the double-tap window; then the state shows it
}

function DoubleTapPicture([double]$fx) {
    $w, $h = ScreenSize
    $x = [int]($w * $fx); $y = [int]($h * 0.35)
    [void](Shell "input tap $x $y; input tap $x $y")
    Start-Sleep -Milliseconds 400
}

# The buttons on the controls panel, which hide by themselves while playing.
$ControlLabels = @('Pause', 'Play', 'Previous episode', 'Next episode', 'Back 10 seconds', 'Forward 10 seconds', 'Settings', 'Back', 'Timeline')

# Presses the control with this label; shows the controls first when it is on them. A control is
# pressed only while it will stay up long enough (the app says how long: hidein, in ms), so a tap
# never lands just as the controls fade and falls through to the picture.
function Press([string]$label, [double]$seconds = 8) {
    $end = (Get-Date).AddSeconds($seconds)
    $onControls = $ControlLabels -contains $label
    do {
        $s = State
        $lasting = (-not $onControls) -or ($s.controls -eq 'True' -and [int]$s.hidein -ge 1500)
        if ($s.taps.ContainsKey($label) -and $lasting) {
            $xy = $s.taps[$label]
            TapAt $xy[0] $xy[1]
            Start-Sleep -Milliseconds 400
            return $true
        }
        if ($onControls -and $s.controls -eq 'False') { TapPicture }
        Start-Sleep -Milliseconds 300   # (controls about to fade: let them go, then show them again)
    } while ((Get-Date) -lt $end)
    Note "no '$label' on screen; taps: $(($s.taps.Keys | Sort-Object) -join ', ')"
    return $false
}

# Seeks by dragging the timeline's thumb from where it is to a fraction of the bar, a real drag.
function SeekToFraction([double]$fraction) {
    # As Press: only while the controls will stay up for the drag.
    $end = (Get-Date).AddSeconds(8)
    do {
        $s = State
        if ($s.taps.ContainsKey('Timeline') -and [int]$s.hidein -ge 1500) { break }
        if ($s.controls -eq 'False') { TapPicture }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $end)
    if (-not ($s.taps.ContainsKey('Timeline') -and [int]$s.hidein -ge 1500)) { Note 'no timeline on screen'; return }
    $bar = $s.taps['Timeline']
    $left = $bar[2]; $width = $bar[3]
    $from = [int]($left + $width * ((Num $s.pos) / [Math]::Max(1, (Num $s.dur))))
    $to = [int]($left + $width * $fraction)
    [void](Shell "input swipe $from $($bar[1]) $to $($bar[1]) 500")
    Start-Sleep -Milliseconds 800
}

function Back { [void](Shell 'input keyevent 4'); Start-Sleep -Milliseconds 800 }

# ---- the screen as a picture ------------------------------------------------------------

function Screenshot([string]$name) {
    $file = Join-Path $Out "$name.png"
    [void](Shell 'screencap -p /sdcard/offplay-qa.png')
    [void](Adb pull /sdcard/offplay-qa.png $file)
    return $file
}

# Mean brightness and spread of the middle of the picture, and how much it differs from another one.
function PictureStats([string]$file, [string]$other = '', [string]$region = 'middle') {
    $py = @'
import sys
from PIL import Image, ImageChops, ImageStat
a = Image.open(sys.argv[1]).convert('L')
w, h = a.size
region = sys.argv[3] if len(sys.argv) > 3 else 'middle'
if region == 'bottom':   # where subtitles go
    box = (int(w * .2), int(h * .72), int(w * .8), int(h * .97))
else:
    box = (int(w * .2), int(h * .2), int(w * .8), int(h * .8))
s = ImageStat.Stat(a.crop(box))
diff = -1
if len(sys.argv) > 2 and sys.argv[2]:
    b = Image.open(sys.argv[2]).convert('L')
    diff = ImageStat.Stat(ImageChops.difference(a.crop(box), b.crop(box))).mean[0]
print(f"{s.mean[0]:.1f} {s.stddev[0]:.1f} {diff:.1f}")
'@
    # Windows PowerShell drops the quotes in a native argument, so the script goes through a file.
    $pyFile = Join-Path $Out 'picture_stats.py'
    Set-Content -LiteralPath $pyFile -Value $py -Encoding ascii
    if (-not $other) { $other = $file }
    $result = (python -I $pyFile $file $other $region) -split ' '
    return @{ mean = (Num $result[0]); spread = (Num $result[1]); diff = (Num $result[2]) }
}

# ---- the app ----------------------------------------------------------------------------

function StartBrowser { [void](Shell "am start -W -n $MainActivity"); Start-Sleep -Seconds 1 }

function StopApp { [void](Shell "am force-stop $Pkg"); Start-Sleep -Milliseconds 500 }

function PlayFile([string]$devicePath) {
    [void](Adb shell am start -W -n $PlayerActivity --es path "'$devicePath'")
}

# Opens an episode and makes sure it plays from its beginning: an episode seen before resumes
# where it was left (as it should), which a test of the opening must undo with Start over.
function OpenFromStart([string]$devicePath) {
    $file = Split-Path $devicePath -Leaf
    # The player's load count now; the new playing gets a higher one. A stopped app starts its
    # count again, so then the last state line (of the process that is gone) says nothing.
    $before = if ("$(Shell "pidof $Pkg")".Trim()) { (State).load } else { $null }
    ClearLog
    PlayFile $devicePath
    [void](WaitLog ('Identified ' + [regex]::Escape($file)) 20)
    [void](WaitLog ('Playing ' + [regex]::Escape($file)) 20)
    $s = WaitState { param($s) $s.file -eq $file -and $s.load -ne $before -and $s.loading -eq 'False' -and (Num $s.dur) -gt 0 } 20
    Start-Sleep -Milliseconds 1200   # a resume lands just after the start
    $s = State
    if ($s -and (Num $s.pos) -gt 3) {
        if (-not (Press 'Start over' 4)) { SeekToFraction 0 }
        [void](WaitState { param($s) (Num $s.pos) -lt 3 } 5)
    }
    ClearLog   # what follows is about this playing only
}

# The browser's rows are found with Android's own screen reader tree (the browser is still).
function UiNodes {
    # The dump waits for a still screen; over playing video it can give up, so it is tried again.
    for ($try = 0; $try -lt 3; $try++) {
        [void](Shell 'rm -f /sdcard/offplay-ui.xml; uiautomator dump /sdcard/offplay-ui.xml')
        $xmlText = (Adb shell cat /sdcard/offplay-ui.xml) -join "`n"
        $start = $xmlText.IndexOf('<?xml')
        if ($start -ge 0) {
            [xml]$doc = $xmlText.Substring($start)
            return $doc.SelectNodes('//node')
        }
        Start-Sleep -Milliseconds 500
    }
    return @()
}

# Taps the element with this text or description; a '*' in it matches like -like does.
function TapNode([string]$description) {
    foreach ($node in (UiNodes)) {
        if ($node.'content-desc' -like $description -or $node.text -like $description) {
            if ($node.bounds -match '\[(\d+),(\d+)\]\[(\d+),(\d+)\]') {
                TapAt (([int]$Matches[1] + [int]$Matches[3]) / 2) (([int]$Matches[2] + [int]$Matches[4]) / 2)
                Start-Sleep -Milliseconds 900
                return $true
            }
        }
    }
    Note "no '$description' in the screen tree"
    return $false
}

function Descriptions { return (UiNodes | ForEach-Object { $_.'content-desc' } | Where-Object { $_ }) }

function SetSetting([string]$label, [bool]$on) {
    # Tried again until the app logs the saved settings (a tap can be lost while a dialog opens).
    # Paused first: Android's screen tree is slow to read with video moving behind the dialog.
    if ((State).paused -eq 'False') { [void](Press 'Pause') }
    for ($try = 0; $try -lt 3; $try++) {
        $count = @(AppLines | Where-Object { $_ -match '^Settings: ' }).Count
        [void](Press 'Settings')
        Start-Sleep -Seconds 1
        $found = $false
        $nodes = @(UiNodes)
        if (-not ($nodes | Where-Object { $_.text -eq $label })) {
            # In landscape the list is taller than the screen: scroll it, as a person would.
            [void](Shell 'input swipe 1200 760 1200 260 400')
            Start-Sleep -Milliseconds 700
            $nodes = @(UiNodes)
        }
        foreach ($node in $nodes) {
            if ($node.text -eq $label -and $node.bounds -match '\[(\d+),(\d+)\]\[(\d+),(\d+)\]') {
                $found = $true
                if (($node.checked -eq 'true') -ne $on) {
                    TapAt (([int]$Matches[1] + [int]$Matches[3]) / 2) (([int]$Matches[2] + [int]$Matches[4]) / 2)
                    Start-Sleep -Milliseconds 400
                }
            }
        }
        if ($found) { [void](TapNode 'Done') } else {
            Note ("setting '$label' not on screen (try $($try + 1)); screen has: " + (($nodes | Where-Object { $_.text } | ForEach-Object { $_.text }) -join ' | '))
            CloseDialog
        }
        $end = (Get-Date).AddSeconds(3)
        do {
            if (@(AppLines | Where-Object { $_ -match '^Settings: ' }).Count -gt $count) { return }
            Start-Sleep -Milliseconds 300
        } while ((Get-Date) -lt $end)
    }
}

# ---- sections ---------------------------------------------------------------------------

$sections = [ordered]@{}

$sections['install'] = {
    $devices = Adb devices
    Check 'a device is connected' (($devices | Where-Object { $_ -match '\tdevice$' }).Count -ge 1) (($devices | Select-Object -Skip 1) -join '; ')
    [void](Adb uninstall $Pkg)
    $result = Adb install -r -g $Apk
    Check 'the APK installs' (($result -join ' ') -match 'Success') ($result -join ' ')
    [void](Shell "appops set $Pkg MANAGE_EXTERNAL_STORAGE allow")
    # Android's one-time "Viewing full screen" tip would sit over the video and take the first taps.
    [void](Shell 'settings put secure immersive_mode_confirmations confirmed')
    [void](Shell "mkdir -p '$DevRoot'")
    if ($Media) {
        [void](Adb push $Media "$DevRoot/")
    }
    foreach ($folder in $Real) {
        $name = Split-Path $folder -Leaf
        [void](Shell "mkdir -p '$DevRoot/$name'")
        # Only the first few episodes: a real folder can hold tens of gigabytes.
        foreach ($file in (Get-ChildItem -LiteralPath $folder -File | Where-Object { $_.Extension -match '^\.(mkv|mp4|avi|webm|m4v|mov)$' } | Sort-Object Name | Select-Object -First $RealCount)) {
            [void](Adb push $file.FullName "$DevRoot/$name/$($file.Name)")
        }
    }
    [void](Shell "am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d 'file://$DevRoot'")
    $listing = Shell "ls '$Sample'"
    Check 'the sample episodes are on the device' (($listing | Where-Object { $_ -match 'S01E0' }).Count -eq 4) ($listing -join ', ')
}

$sections['browser'] = {
    StopApp; ClearLog; StartBrowser
    # The browser reads each folder off its screen thread and logs when the list is up.
    [void](WaitLog '^Browser: storage roots shown' 10)
    $seen = Descriptions
    Check 'the first screen lists phone storage' (($seen -contains 'Folder Phone storage')) ($seen -join ', ')
    foreach ($folder in 'Phone storage', 'Movies', 'OffPlayQA', 'Sample Show') {
        $count = @(AppLines | Where-Object { $_ -match '^Browser: /' }).Count
        [void](TapNode "Folder $folder")
        # (Just after the phone starts, its storage can take 10 s to list a folder.)
        $end = (Get-Date).AddSeconds(20)
        while (@(AppLines | Where-Object { $_ -match '^Browser: /' }).Count -le $count -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 300 }
    }
    $rows = @(Descriptions | Where-Object { $_ -like 'Video *' })
    $expected = @(1..4 | ForEach-Object { "Video Sample Show - S01E0$_.mkv" })
    Check 'the folder lists its four episodes in playing order' (($rows -join '|') -eq ($expected -join '|')) ($rows -join ', ')
    [void](Screenshot 'browser-folder')
    [void](TapNode 'Video Sample Show - S01E02.mkv')
    $open = WaitLog 'Open .*S01E02\.mkv \(2 of 4' 10
    Check 'tapping the second episode opens it as 2 of 4' ([bool]$open) "$open"
}

$sections['playback'] = {
    $playing = WaitLog 'Playing Sample Show - S01E02\.mkv: 90\.0 s, 3 chapters' 25
    Check 'the episode starts: 90 s, three chapters' ([bool]$playing) "$playing"
    $surface = WaitLog 'Video surface attached' 5
    Check 'the picture has a surface' ([bool]$surface)
    Check 'picture and sound outputs are running' ("$playing" -match 'output gpu' -and "$playing" -match 'audio (audiotrack|opensles)') "$playing"
    Start-Sleep -Seconds 2
    $a = Screenshot 'playback-1'
    Start-Sleep -Seconds 2
    $b = Screenshot 'playback-2'
    $stats = PictureStats $a $b
    Check 'the picture is drawn (not black, not flat)' ($stats.mean -gt 20 -and $stats.spread -gt 20) ("mean {0} spread {1}" -f $stats.mean, $stats.spread)
    Check 'the picture moves between two screenshots 2 s apart' ($stats.diff -gt 2) ("difference {0}" -f $stats.diff)
    $s1 = State; Start-Sleep -Seconds 3; $s2 = State
    # (Over 3 s; the emulator's stand-in video chip may run below real time on a busy PC, and
    # real-time speed is measured in 'real' with the app's processor decoder.)
    Check 'the position advances while playing' ((Num $s2.pos) - (Num $s1.pos) -gt 1) "$($s1.pos) -> $($s2.pos) in 3 s"
}

# A real finger swipe: "input swipe" moves from one point to another in the given time.
function Swipe([double]$fx1, [double]$fy1, [double]$fx2, [double]$fy2, [int]$ms = 600) {
    $w, $h = ScreenSize
    [void](Shell "input swipe $([int]($w * $fx1)) $([int]($h * $fy1)) $([int]($w * $fx2)) $([int]($h * $fy2)) $ms")
    Start-Sleep -Milliseconds 900
}

function MediaVolume { if ((State).vol -match '^(\d+)/(\d+)$') { return @([int]$Matches[1], [int]$Matches[2]) }; return @(-1, -1) }

$sections['swipe'] = {
    SeekToFraction 0.2
    [void](WaitState { param($s) (Num $s.pos) -lt 25 } 4)
    $s = State
    if ($s.controls -eq 'True') { TapPicture }
    [void](WaitState { param($s) $s.controls -eq 'False' } 8)
    ClearLog
    [void](WaitState { param($s) [bool]$s.pos } 5) # (the next state line, after the log was cleared)

    # 120 s per screen width: a quarter of the screen is 30 s.
    $before = Num (State).pos
    Swipe 0.35 0.45 0.60 0.45
    $after = WaitState { param($s) (Num $s.pos) -ge $before + 26 -and (Num $s.pos) -le $before + 36 } 4
    Check 'a swipe to the right seeks ahead, about 30 s for a quarter of the screen' ([bool]$after) "$before -> $($after.pos); $(AppLines | Where-Object { $_ -match 'Swipe seek' } | Select-Object -Last 1)"
    $s = State
    Check 'a swipe is no tap: the controls stay hidden and it keeps playing' ($s.controls -eq 'False' -and $s.paused -eq 'False') "controls $($s.controls), paused $($s.paused)"
    $before = Num (State).pos
    Swipe 0.60 0.45 0.35 0.45
    $after = WaitState { param($s) (Num $s.pos) -le $before - 24 -and (Num $s.pos) -ge $before - 34 } 4
    Check 'a swipe to the left seeks back' ([bool]$after) "$before -> $($after.pos)"

    # Volume: the phone's own media volume, which Android itself reports.
    Swipe 0.80 0.25 0.80 0.85
    $low, $max = MediaVolume
    Swipe 0.80 0.80 0.80 0.40
    $high, $max = MediaVolume
    $android = "$((Shell 'cmd media_session volume --stream 3 --get') -join ' ')"
    Check 'up and down on the right half lowers and raises the media volume' ($max -gt 0 -and $high -gt $low) "after down $low/$max, after up $high/$max; Android: $($android.Trim())"
    Check 'the volume is the phone''s own' ($android -match "volume is $high\b") $android.Trim()

    # Brightness: this window's only (Android's setting is left as it is).
    $system = "$(Shell 'settings get system screen_brightness')".Trim()
    Swipe 0.20 0.80 0.20 0.55
    $b1 = Num (State).bright
    Swipe 0.20 0.55 0.20 0.80
    $b2 = Num (State).bright
    Check 'up and down on the left half raises and lowers the brightness' ($b1 -gt 0 -and $b2 -lt $b1) "after up $b1, after down $b2; $(AppLines | Where-Object { $_ -match 'Swipe brightness' } | Select-Object -Last 1)"
    Check 'the phone''s own brightness setting is untouched' ("$(Shell 'settings get system screen_brightness')".Trim() -eq $system) "setting $system"

    # A swipe that starts at the screen's edge is Android's (back gesture): no seek.
    $seeks = @(AppLines | Where-Object { $_ -match 'Swipe seek' }).Count
    $before = Num (State).pos
    Swipe 0.005 0.45 0.30 0.45
    Start-Sleep -Milliseconds 600
    $after = Num (State).pos
    Check 'a swipe from the very edge is left to Android' (@(AppLines | Where-Object { $_ -match 'Swipe seek' }).Count -eq $seeks -and [math]::Abs($after - $before) -lt 10) "pos $before -> $after"
    StartBrowser; PlayFile "$Sample/Sample Show - S01E02.mkv"; Start-Sleep -Seconds 2
}

$sections['controls'] = {
    $s = State
    if ($s.controls -eq 'True') { TapPicture }
    $hidden = WaitState { param($s) $s.controls -eq 'False' } 8
    Check 'the controls hide by themselves while playing' ([bool]$hidden)
    TapPicture
    $shown = WaitState { param($s) $s.controls -eq 'True' } 3
    Check 'a tap on the picture shows the controls' ([bool]$shown)
    [void](Screenshot 'controls')
    [void](Press 'Pause')
    $paused = WaitState { param($s) $s.paused -eq 'True' } 3
    Check 'Pause pauses' ([bool]$paused)
    $p1 = Num (State).pos; Start-Sleep -Seconds 2; $p2 = Num (State).pos
    Check 'a paused video stays put' ([Math]::Abs($p2 - $p1) -lt 0.3) "$p1 -> $p2"
    [void](Press 'Play')
    Check 'Play plays again' ([bool](WaitState { param($s) $s.paused -eq 'False' } 3))
    $before = Num (State).pos
    [void](Press 'Forward 10 seconds')
    $after = WaitState { param($s) (Num $s.pos) -ge $before + 8 } 4
    Check 'Forward 10 seconds jumps ahead' ([bool]$after) "$before -> $($after.pos)"
    $before = Num (State).pos
    [void](Press 'Back 10 seconds')
    $after = WaitState { param($s) (Num $s.pos) -le $before - 7 } 4
    Check 'Back 10 seconds jumps back' ([bool]$after) "$before -> $($after.pos)"
    # Each "input tap" starts a small program on the device; on a busy emulator that can take
    # longer than Android's 300 ms double-tap window, and the two taps arrive as two single ones.
    # A finger has no such delay, so a miss is tried once more, and the output says so.
    $before = Num (State).pos
    DoubleTapPicture 0.85
    $after = WaitState { param($s) (Num $s.pos) -ge $before + 8 } 4
    $again = ''
    if (-not $after) { $again = ' (second try)'; Start-Sleep -Seconds 1; $before = Num (State).pos; DoubleTapPicture 0.85; $after = WaitState { param($s) (Num $s.pos) -ge $before + 8 } 4 }
    Check 'a double tap on the right jumps 10 s ahead' ([bool]$after) "$before -> $($after.pos)$again"
    $before = Num (State).pos
    DoubleTapPicture 0.15
    $after = WaitState { param($s) (Num $s.pos) -le $before - 7 } 4
    $again = ''
    if (-not $after) { $again = ' (second try)'; Start-Sleep -Seconds 1; $before = Num (State).pos; DoubleTapPicture 0.15; $after = WaitState { param($s) (Num $s.pos) -le $before - 7 } 4 }
    Check 'a double tap on the left jumps 10 s back' ([bool]$after) "$before -> $($after.pos)$again"
    # Drag the timeline to about half way.
    SeekToFraction 0.5
    $after = WaitState { param($s) (Num $s.pos) -ge 42 -and (Num $s.pos) -le 52 } 4
    Check 'dragging the timeline to the middle seeks there' ([bool]$after) "pos $($after.pos)"
}

$sections['skip'] = {
    # Into the opening: the chapters say 0-20 s.
    OpenFromStart "$Sample/Sample Show - S01E02.mkv"
    $button = WaitState { param($s) $s.skip -eq 'Skip Intro' } 10
    Check 'Skip Intro shows inside the opening' ([bool]$button) $(if ($button) { "at $($button.pos) s" })
    [void](Screenshot 'skip-intro')
    [void](Press 'Skip Intro')
    $after = WaitState { param($s) (Num $s.pos) -ge 19.5 -and $s.skip -eq '-' } 4
    Check 'Skip Intro lands at the end of the opening, and the button goes' ([bool]$after) "pos $($after.pos)"
}

$sections['upnext'] = {
    OpenFromStart "$Sample/Sample Show - S01E02.mkv"
    SeekToFraction 0.82   # about 74 of 90 s: inside the credits
    $up = WaitState { param($s) $s.upnext -like 'AtCredits:*' } 6
    Check 'Up next appears when the credits start' ([bool]$up) "$($up.upnext) at $($up.pos) s"
    [void](Screenshot 'upnext-credits')
    Check 'the card offers Watch credits' ($up -and $up.taps.ContainsKey('Watch credits'))
    [void](Press 'Play now')
    $next = WaitState { param($s) $s.index -eq '2' -and $s.loading -eq 'False' } 15
    Check 'Play now plays the next episode' ([bool]$next) "$($next.file)"
    Check 'the episode left in its credits is marked watched' ([bool](WaitLog 'Watched Sample Show - S01E02\.mkv' 5))
}

$sections['autonext'] = {
    OpenFromStart "$Sample/Sample Show - S01E03.mkv"
    SeekToFraction 0.82
    $up = WaitState { param($s) $s.upnext -like 'AtCredits:*' } 8
    [void](Press 'Watch credits')
    $cancelled = WaitState { param($s) $s.upnext -like 'Cancelled:*' } 4
    Check 'Watch credits keeps the episode playing' ([bool]$cancelled) "pos $($cancelled.pos)"
    # (16 s of video to the end; the emulator's stand-in video chip can run at half speed.)
    $atEnd = WaitState { param($s) $s.upnext -like 'AtEnd:*' } 60
    Check 'at the end of the file Up next counts down' ([bool]$atEnd) "$($atEnd.upnext)"
    $next = WaitState { param($s) $s.index -eq '3' } 15
    Check 'when the count ends the next episode plays by itself' ([bool]$next) "$($next.file)"
    Check 'the log says it was automatic' ([bool](WaitLog 'Next \(auto\): Sample Show - S01E04\.mkv' 3))
}

$sections['resume'] = {
    PlayFile "$Sample/Sample Show - S01E03.mkv"
    [void](WaitState { param($s) $s.file -eq 'Sample Show - S01E03.mkv' -and $s.loading -eq 'False' -and (Num $s.dur) -gt 0 } 15)
    $s = State
    if ((Num $s.pos) -gt 5) { [void](Press 'Start over') }
    SeekToFraction 0.4
    Start-Sleep -Seconds 6   # past one of the 5-second saves
    $left = Num (State).pos
    Back
    StopApp; ClearLog
    PlayFile "$Sample/Sample Show - S01E03.mkv"
    $resumed = WaitLog 'Resumed Sample Show - S01E03\.mkv at ([0-9.]+) s' 20
    $at = if ($resumed -match 'at ([0-9.]+) s') { Num $Matches[1] } else { -1 }
    Check 'the episode resumes where it was left' ($at -gt 0 -and [Math]::Abs($at - $left) -lt 7) "left at $left, resumed at $at"
    $toast = WaitState { param($s) $s.toast -like 'Resumed at*' } 4
    Check 'a notice says so, with Start over' ($toast -and $toast.taps.ContainsKey('Start over')) "$($toast.toast)"
    [void](Press 'Start over')
    $start = WaitState { param($s) (Num $s.pos) -lt 4 } 4
    Check 'Start over goes back to the beginning' ([bool]$start) "pos $($start.pos)"
}

$sections['autoskip'] = {
    # Episode 2 is left paused at its start (so it will not resume past the opening), then the
    # setting is switched on in episode 1: a season's first episode keeps its intro unless that
    # is asked for too (as on Windows), so nothing is skipped there.
    OpenFromStart "$Sample/Sample Show - S01E02.mkv"
    [void](Press 'Pause')
    ClearLog
    PlayFile "$Sample/Sample Show - S01E01.mkv"
    [void](WaitLog 'Playing Sample Show - S01E01\.mkv' 20)
    Start-Sleep -Milliseconds 1500
    if (AppLines | Where-Object { $_ -match '^Resumed ' }) { [void](Press 'Start over') }
    [void](WaitState { param($s) $s.file -eq 'Sample Show - S01E01.mkv' -and (Num $s.pos) -lt 8 } 6)
    [void](Press 'Pause')
    SetSetting 'Skip intros automatically' $true
    Check 'the setting is saved' ([bool](WaitLog 'Settings: .*auto-skip intro=True' 5))
    $first = WaitState { param($s) $s.file -eq 'Sample Show - S01E01.mkv' -and $s.skip -eq 'Skip Intro' } 6
    $auto = AppLines | Where-Object { $_ -match '^Auto-skip intro' }
    Check 'in a season''s first episode the intro is offered, not skipped' ($first -and -not $auto) "pos $($first.pos), skip $($first.skip)"
    # Opening episode 2 now skips its intro by itself.
    ClearLog
    PlayFile "$Sample/Sample Show - S01E02.mkv"
    $skipped = WaitLog 'Auto-skip intro: 0\.0 -> 20\.0 s' 20
    Check 'the intro is skipped by itself' ([bool]$skipped) "$skipped"
    $toast = WaitState { param($s) $s.toast -eq 'Skipped intro' } 4
    Check 'a notice offers Undo' ($toast -and $toast.taps.ContainsKey('Undo'))
    [void](Press 'Undo')
    $back = WaitState { param($s) (Num $s.pos) -lt 5 } 4
    Check 'Undo goes back to the opening' ([bool]$back) "pos $($back.pos)"
    Start-Sleep -Seconds 4
    $still = State
    Check 'and the opening is not skipped a second time' ((Num $still.pos) -lt 12) "pos $($still.pos)"
    SetSetting 'Skip intros automatically' $false
}

function OpenTracksMenu {
    [void](Press 'Settings'); Start-Sleep -Seconds 1
    [void](TapNode 'Audio and subtitles'); Start-Sleep -Seconds 1
    return @(UiNodes | ForEach-Object { $_.text } | Where-Object { $_ -like '*Subtitles:*' -or $_ -like '*Audio:*' })
}

function HideControls {
    if ((State).controls -eq 'True') { TapPicture }
    [void](WaitState { param($s) $s.controls -eq 'False' } 3)
    Start-Sleep -Milliseconds 800   # the fade
}

# Chooses a track in Audio and subtitles (the first entry matching the pattern); tries again
# until the app says it switched. Returns the entry's text.
# Back closes a dialog that is open, and only then (on the player it would leave the video).
function CloseDialog {
    $titles = @(UiNodes | ForEach-Object { $_.text })
    if ($titles -contains 'Audio and subtitles' -or $titles -contains 'Playback' -or $titles -contains 'Mark for the whole series') { Back }
}

function ChooseTrack([string]$pattern, [string]$logPattern) {
    for ($try = 0; $try -lt 3; $try++) {
        $menu = OpenTracksMenu
        $entry = $menu | Where-Object { $_ -like $pattern } | Select-Object -First 1
        if ($entry -and (TapNode $entry) -and (WaitLog $logPattern 4)) { return $entry }
        CloseDialog
        Start-Sleep -Milliseconds 500
    }
    return $null
}

$sections['subtitles'] = {
    # The sample's subtitle runs from 21 to 69 s and carries no font of its own:
    # the phone's font must draw it.
    OpenFromStart "$Sample/Sample Show - S01E01.mkv"
    SeekToFraction 0.4
    [void](WaitState { param($s) (Num $s.pos) -ge 30 -and (Num $s.pos) -le 45 } 4)
    [void](Press 'Pause')
    [void](WaitState { param($s) $s.paused -eq 'True' } 3)
    $menu = OpenTracksMenu
    Check 'Audio and subtitles lists the tracks' ($menu.Count -ge 2) ($menu -join ', ')
    CloseDialog
    # From a known start: off (the series may remember them on from an earlier run).
    [void](ChooseTrack '*Subtitles: off' '^Subtitles: off')
    HideControls
    Start-Sleep -Seconds 2
    $without = Screenshot 'subtitles-off'
    ClearLog
    $on = ChooseTrack '*Subtitles: Track*' '^Subtitles: (?!off)'
    Check 'choosing a subtitle switches it on' ([bool]$on) "$on"
    HideControls
    # The paused picture is drawn again with the subtitle; on a busy PC the emulator's GPU can
    # take a moment, so the screen is read again for a few seconds, and the wait reported.
    $started = Get-Date
    for ($try = 1; $try -le 6; $try++) {
        $with = Screenshot 'subtitles-on'
        $stats = PictureStats $with $without 'bottom'
        if ($stats.diff -gt 1) { break }
        Start-Sleep -Seconds 1
    }
    Check 'the subtitle is drawn (the bottom of the paused picture changes with it)' ($stats.diff -gt 1) ("difference {0}, after {1:F1} s" -f $stats.diff, ((Get-Date) - $started).TotalSeconds)
    ClearLog
    Check 'Subtitles: off switches them off' ([bool](ChooseTrack '*Subtitles: off' '^Subtitles: off'))
    HideControls
    $started = Get-Date
    for ($try = 1; $try -le 6; $try++) {
        $off = PictureStats (Screenshot 'subtitles-off-again') $without 'bottom'
        if ($off.diff -le 1) { break }
        Start-Sleep -Seconds 1
    }
    Check 'and it goes when they are switched off' ($off.diff -le 1) ("difference {0}, after {1:F1} s" -f $off.diff, ((Get-Date) - $started).TotalSeconds)
    # The choice is kept for the series: with the app closed and opened again (so only the
    # stored choice can switch them on), the next episode starts with that subtitle.
    ClearLog
    [void](ChooseTrack '*Subtitles: Track*' '^Subtitles: (?!off)')
    StopApp; ClearLog
    PlayFile "$Sample/Sample Show - S01E02.mkv"
    $kept = WaitLog "Subtitles \(this series' choice\)" 20
    $tracks = WaitLog 'Tracks of Sample Show - S01E02\.mkv' 10
    Check 'after closing the app, the next episode of the series starts with that subtitle' ([bool]$kept -and "$tracks" -match 'subtitles \d+ \((?!none)') "$kept $tracks"
}

$sections['endfolder'] = {
    OpenFromStart "$Sample/Sample Show - S01E04.mkv"
    SeekToFraction 0.85
    $up = WaitState { param($s) $s.upnext -like 'AtCredits:*' } 5
    Check 'no Up next in the last episode''s credits' (-not $up)
    $end = WaitState { param($s) $s.message -eq 'That was the last episode in this folder' } 30
    Check 'the last episode ends with the end-of-folder message' ([bool]$end)
    [void](Screenshot 'end-of-folder')
    [void](Press 'Back to folders')
    Start-Sleep -Seconds 2
    # The player was started straight from adb here, as from another app: the folder must still show.
    $rows = @(Descriptions | Where-Object { $_ -like 'Video *' })
    Check 'Back to folders shows the folder list, even when opened from outside' ($rows -contains 'Video Sample Show - S01E04.mkv') ($rows -join ', ')
}

# Settings > Mark intro or credits > the entry matching the pattern; tried again until the app logs it.
function MarkHere([string]$pattern, [string]$logPattern) {
    for ($try = 0; $try -lt 3; $try++) {
        [void](Press 'Settings'); Start-Sleep -Seconds 1
        if (TapNode 'Mark intro or credits') {
            Start-Sleep -Seconds 1
            $entry = UiNodes | ForEach-Object { $_.text } | Where-Object { $_ -like $pattern } | Select-Object -First 1
            if ($entry -and (TapNode $entry)) {
                $hit = WaitLog $logPattern 4
                if ($hit) { return $hit }
            }
        }
        CloseDialog
        Start-Sleep -Milliseconds 500
    }
    return $null
}

$sections['marks'] = {
    $folder = $Real | Where-Object { (Get-ChildItem -LiteralPath $_ -Filter *.mkv | Measure-Object).Count -ge 2 } | Select-Object -First 1
    if (-not $folder) { Note 'no real folder with two episodes given (-Real)'; return }
    $name = Split-Path $folder -Leaf
    $files = @(Get-ChildItem -LiteralPath $folder -File | Where-Object { $_.Extension -match '^\.(mkv|mp4|avi|webm|m4v|mov)$' } | Sort-Object Name)
    OpenFromStart "$DevRoot/$name/$($files[0].Name)"
    Start-Sleep -Seconds 3
    [void](Press 'Pause')
    [void](WaitState { param($s) $s.paused -eq 'True' } 3)
    Check 'Intro starts here is taken' ([bool](MarkHere 'Intro starts here*' 'Mark start: Intro at'))
    [void](Press 'Forward 10 seconds'); [void](Press 'Forward 10 seconds'); Start-Sleep -Seconds 1
    $saved = MarkHere 'Intro ends here*' 'Manual intro mark saved for series'
    Check 'Intro ends here saves the mark for the series' ([bool]$saved) "$saved"
    ClearLog
    PlayFile "$DevRoot/$name/$($files[1].Name)"
    $used = WaitLog 'Skip markers: .*Intro .*\(Manual, trusted\)' 25
    Check 'the next episode of the series has the hand-marked intro' ([bool]$used) "$used"
    $button = WaitState { param($s) $s.skip -eq 'Skip Intro' } 15
    Check 'and shows Skip Intro inside it' ([bool]$button)
}

# Intro and credits found by the phone itself (no chapters, no hand marks), then skipped by
# itself. -Detect names a folder of real episodes, copied whole; -IntroEnd and -CreditsStart are
# where its opening ends and its credits start, measured by hand (seconds).
$sections['detect'] = {
    if (-not $Detect) { Note 'no folder given (-Detect)'; return }
    $name = Split-Path $Detect -Leaf
    $files = @(Get-ChildItem -LiteralPath $Detect -File | Where-Object { $_.Extension -match '^\.(mkv|mp4|avi|webm|m4v|mov)$' } | Sort-Object Name)
    if ($files.Count -lt 3) { Check 'the detection folder has three episodes or more' $false "$($files.Count)"; return }
    $dev = "$DevRoot/$name"
    $listing = Shell "ls '$dev'"
    if (@($listing | Where-Object { $_ -match '\.(mkv|mp4)$' }).Count -ne $files.Count) {
        [void](Shell "mkdir -p '$dev'")
        foreach ($file in $files) { [void](Adb push $file.FullName "$dev/$($file.Name)") }
    }
    $second = $files[1].Name

    # The settings first, on another folder: opened here, this folder would already be analysed
    # when its episode 2 opens, the intro skipped at once and taken by OpenFromStart for a resume.
    StopApp
    OpenFromStart "$Sample/Sample Show - S01E01.mkv"
    SetSetting 'Skip intros automatically' $true
    SetSetting 'Skip credits automatically' $true
    SetSetting 'Skip the intro in a season''s first episode too' $false
    StopApp

    # Opened straight, not with OpenFromStart: it has never played here, so there is no resume to
    # undo, and OpenFromStart's last log clearing could fall after the auto-skip and erase it.
    ClearLog
    PlayFile "$dev/$second"
    [void](WaitLog ('Playing ' + [regex]::Escape($second)) 20)
    Start-Sleep -Seconds 1
    [void](Press 'Pause')
    [void](WaitState { param($s) $s.paused -eq 'True' } 3)
    $t0 = Get-Date
    # Logged as the episode opened, before OpenFromStart cleared the log into the evidence file.
    $started = @(Get-Content -LiteralPath $LogFile -Encoding utf8) + @(AppLines) | Where-Object { $_ -match 'Detection started at episode 2 of' } | Select-Object -Last 1
    Check 'detection starts with the episode on screen' ([bool]$started) "$started"
    $found = WaitLog ('Detection: sections found for ' + [regex]::Escape($second)) 300
    $took = ((Get-Date) - $t0).TotalSeconds
    Check 'the phone finds the episode''s sections by itself' ([bool]$found) ("after {0:F0} s" -f $took)

    $markers = WaitLog 'Skip markers: .*AudioFingerprint' 10
    Note "$markers"
    $intro = if ("$markers" -match 'Intro ([0-9.]+)-([0-9.]+) \(AudioFingerprint, trusted\)') { @((Num $Matches[1]), (Num $Matches[2])) } else { $null }
    Check 'it is a trusted intro that ends where the opening ends' ($intro -and $intro[0] -le 2 -and [math]::Abs($intro[1] - $IntroEnd) -le 2) ("found {0}; opening ends at {1} s" -f ($(if ($intro) { $intro -join '-' } else { 'none' })), $IntroEnd)

    $skipped = WaitLog 'Auto-skip intro: ' 6
    $s = WaitState { param($s) (Num $s.pos) -ge $IntroEnd - 3 } 6
    Check 'with auto-skip on, the intro is skipped' ([bool]$skipped -and [bool]$s) ("$skipped; position $($s.pos)")
    $t = WaitState { param($s) $s.toast -like 'Skipped intro*' } 3   # shown for 5 s
    Check 'and Undo is offered' ([bool]$t) "toast '$(if ($t) { $t.toast } else { $s.toast })'"

    # The credits are written a moment after the intro; the player then lists its markers again.
    $markers = WaitLog 'Skip markers: .*Credits [0-9.]+-[0-9.]+ \(AudioFingerprint' 120
    Note "$markers"
    $credits = if ("$markers" -match 'Credits ([0-9.]+)-([0-9.]+) \(AudioFingerprint, trusted\)') { @((Num $Matches[1]), (Num $Matches[2])) } else { $null }
    Check 'its credits are found where they start' ($credits -and [math]::Abs($credits[0] - $CreditsStart) -le 2) ("found {0}; credits start at {1} s" -f ($(if ($credits) { $credits -join '-' } else { 'none' })), $CreditsStart)
    if ($credits) {
        # Just before the credits, playing: auto-skip takes the credits, the next episode follows.
        $dur = Num (State).dur
        SeekToFraction (($credits[0] - 8) / $dur)
        [void](Press 'Play')
        $auto = WaitLog 'Auto-skip credits: ' 30
        Check 'with auto-skip on, the credits are skipped' ([bool]$auto) "$auto"
        $next = WaitState { param($s) $s.file -eq $files[2].Name } 30
        Check 'and the next episode follows' ([bool]$next) "$($next.file)"
    }

    $done = WaitLog 'Detection finished in' 600
    Check 'the whole folder is analysed, nothing fails' ($done -and "$done" -match 'failed 0\.' -and -not (AppLines | Where-Object { $_ -match 'Detection failed' })) "$done"

    # The season's first episode: offered, not skipped by itself (the rule is off).
    OpenFromStart "$dev/$($files[0].Name)"
    $first = WaitState { param($s) $s.skip -eq 'Skip Intro' } 15
    Start-Sleep -Seconds 3
    Check 'episode 1 offers Skip Intro and does not skip by itself' ([bool]$first -and -not (AppLines | Where-Object { $_ -match 'Auto-skip intro' })) "position $((State).pos)"
    [void](Press 'Pause')
}

$sections['recap'] = {
    if (-not $Recap) { Note 'no folder given (-Recap)'; return }
    $all = @(Get-ChildItem -LiteralPath $Recap -File | Where-Object { $_.Extension -match '^\.(mkv|mp4|avi|webm|m4v|mov)$' } | Sort-Object Name)
    if ($RecapEpisode -lt 2 -or $all.Count -lt $RecapEpisode) { Check 'the recap folder has the episode and the one before it' $false "$($all.Count) files"; return }
    # The episode and the one before it, alone in a folder of their own (a whole season is too big to copy).
    $files = @($all[$RecapEpisode - 2], $all[$RecapEpisode - 1])
    $dev = "$DevRoot/Recap pair"
    $listing = @(Shell "ls '$dev'")
    if (($listing -join '|') -ne (($files | ForEach-Object { $_.Name }) -join '|')) {
        [void](Shell "rm -rf '$dev'; mkdir -p '$dev'")
        foreach ($file in $files) { [void](Adb push $file.FullName "$dev/$($file.Name)") }
    }
    $episode = $files[1].Name

    # From an empty store, so the pair is really searched (the search is stored once per pair).
    StopApp
    [void](Shell "pm clear $Pkg")
    [void](Shell "appops set $Pkg MANAGE_EXTERNAL_STORAGE allow")

    # Intros are not skipped by themselves here, so the recap right after the opening is reached by playing.
    OpenFromStart "$Sample/Sample Show - S01E01.mkv"
    SetSetting 'Skip intros automatically' $false
    StopApp

    OpenFromStart "$dev/$episode"
    [void](Press 'Pause')
    $t0 = Get-Date
    $found = WaitLog ('Recap: (none in|[0-9.]+-[0-9.]+ s in) ' + [regex]::Escape($episode)) 2400
    $took = ((Get-Date) - $t0).TotalSeconds
    Note "$(AppLines | Where-Object { $_ -match '^Recap (search|pictures)' } | Select-Object -First 3)"
    $span = if ("$found" -match 'Recap: ([0-9.]+)-([0-9.]+) s in') { @((Num $Matches[1]), (Num $Matches[2])) } else { $null }
    Check 'the phone finds the recap by itself, with its own decoders' ([bool]$span) ("{0} (after {1:F0} s)" -f "$found", $took)
    if (-not $span) { return }
    Check 'it starts where the opening ends and ends about where the recap does' ([math]::Abs($span[0] - $RecapStart) -le 5 -and [math]::Abs($span[1] - $RecapEnd) -le 8) ("found {0}-{1} s; recap {2}-{3} s" -f $span[0], $span[1], $RecapStart, $RecapEnd)

    # A little before the recap, playing: the button comes up over it, and nothing skips it.
    $dur = Num (State).dur
    SeekToFraction (($span[0] - 4) / $dur)
    [void](Press 'Play')
    $s = WaitState { param($s) $s.skip -eq 'Skip Recap' } 20
    Check 'Skip Recap is offered over the recap' ([bool]$s) ("position {0}, skip '{1}'" -f $(if ($s) { $s.pos } else { (State).pos }), $(if ($s) { $s.skip } else { (State).skip }))
    Start-Sleep -Seconds 4
    $s = State
    # (-cmatch: the settings line "auto-skip intro=..." is no skip)
    Check 'and the recap is not skipped by itself' ((Num $s.pos) -lt $span[1] - 1 -and $s.skip -eq 'Skip Recap' -and -not (AppLines | Where-Object { $_ -cmatch 'Auto-skip ' })) ("position $($s.pos), skip '$($s.skip)'")
    [void](Press 'Skip Recap')
    $s = WaitState { param($s) (Num $s.pos) -ge $span[1] - 1 } 6
    Check 'pressing it goes to where the recap ends' ([bool]$s -and (Num $s.pos) -lt $span[1] + 5) ("position $(if ($s) { $s.pos } else { (State).pos })")
    [void](Press 'Pause')

    # Stored for the pair: opened again, the button is known at once, without a new search.
    StopApp
    ClearLog
    $from = @(Get-Content -LiteralPath $LogFile -Encoding utf8).Count
    OpenFromStart "$dev/$episode"
    # (OpenFromStart keeps what was logged as the episode opened in the evidence file)
    $since = { @(Get-Content -LiteralPath $LogFile -Encoding utf8 | Select-Object -Skip $from) + @(AppLines) }
    $end = (Get-Date).AddSeconds(25)
    do {
        $known = & $since | Where-Object { $_ -match ('Recap known for ' + [regex]::Escape($episode)) } | Select-Object -Last 1
        $again = & $since | Where-Object { $_ -match ('Recap: ' + [regex]::Escape($episode) + ' was looked at before') } | Select-Object -Last 1
        if ($known -and $again) { break }
        Start-Sleep -Seconds 1
    } while ((Get-Date) -lt $end)
    Check 'the answer is stored: opened again, it is known at once and not looked for again' ([bool]$known -and [bool]$again) "$known"
    [void](Press 'Pause')

    # Opt-in: with "Skip recaps automatically" on, the recap is skipped by itself, with Undo.
    SetSetting 'Skip recaps automatically' $true
    SeekToFraction (($span[0] - 4) / $dur)
    [void](Press 'Play')
    $auto = WaitLog 'Auto-skip recap: ' 20
    $s = WaitState { param($s) (Num $s.pos) -ge $span[1] - 1 } 6
    Check 'switched on, the recap is skipped by itself' ([bool]$auto -and [bool]$s -and (Num $s.pos) -lt $span[1] + 5) ("$auto; position $(if ($s) { $s.pos } else { (State).pos })")
    [void](Press 'Pause')
    SetSetting 'Skip recaps automatically' $false
}

$sections['real'] = {
    foreach ($folder in $Real) {
        $name = Split-Path $folder -Leaf
        $file = Get-ChildItem -LiteralPath $folder -File | Where-Object { $_.Extension -match '^\.(mkv|mp4|avi|webm|m4v|mov)$' } | Sort-Object Name | Select-Object -First 1
        ClearLog
        PlayFile "$DevRoot/$name/$($file.Name)"
        $playing = WaitLog ('Playing ' + [regex]::Escape($file.Name)) 30
        Check "real episode plays: $($file.Name)" ([bool]$playing) "$playing"
        $markers = WaitLog 'Skip markers:' 10
        Note "$markers"
        Note "$(WaitLog 'Tracks of ' 5)"
        Start-Sleep -Seconds 4
        $a = Screenshot ("real-" + ($name -replace '[^A-Za-z0-9]+', '-') + '-1')
        Start-Sleep -Seconds 2
        $b = Screenshot ("real-" + ($name -replace '[^A-Za-z0-9]+', '-') + '-2')
        $stats = PictureStats $a $b
        # (A black or empty surface has a spread near 0; a frame of open sky, about 10.)
        Check "its picture is drawn and moves: $name" ($stats.spread -gt 5 -and $stats.diff -gt 0.5) ("mean {0} spread {1} difference {2}" -f $stats.mean, $stats.spread, $stats.diff)
        # Speed: first with the decoder the file got (on this emulator the "video chip" is a
        # software stand-in on the PC, one thread, so it is only noted), then with the app's own
        # processor decoder, which must keep up: that is the app's pipeline at work.
        $rate = PlaybackRate 8
        Note ("with the decoder it got ({0}): {1:F2} s per second" -f ("$playing" -replace '.*decoder (\S+),.*', '$1'), $rate)
        SetSetting 'Decode video in hardware (faster, saves battery)' $false
        [void](Press 'Play')
        Start-Sleep -Seconds 3
        $rate = PlaybackRate 8
        Check "it plays in real time with the processor decoder: $name" ($rate -gt 0.9) ("{0:F2} s per second" -f $rate)
        SetSetting 'Decode video in hardware (faster, saves battery)' $true
        Check "the hardware decoding setting is saved and switched back" ([bool](WaitLog 'Hardware decoding: on' 5))
        [void](Press 'Play')
    }
}

# Seconds of video per second of wall clock over a stretch of playing.
function PlaybackRate([int]$seconds) {
    $s1 = State; $t1 = Get-Date
    Start-Sleep -Seconds $seconds
    $s2 = State; $t2 = Get-Date
    return ((Num $s2.pos) - (Num $s1.pos)) / ($t2 - $t1).TotalSeconds
}

$sections['lifecycle'] = {
    PlayFile "$Sample/Sample Show - S01E01.mkv"
    [void](WaitState { param($s) $s.file -eq 'Sample Show - S01E01.mkv' -and $s.loading -eq 'False' -and (Num $s.dur) -gt 0 } 15)
    Start-Sleep -Seconds 2
    ClearLog
    [void](Shell 'input keyevent 3')   # Home
    Start-Sleep -Seconds 2
    Check 'leaving for Home lets the picture go' ([bool](WaitLog 'Video surface detached' 4))
    [void](Shell "am start -n $PlayerActivity")
    $back = WaitLog 'Video surface attached' 15
    Check 'coming back gives the picture a surface again' ([bool]$back)
    $s = WaitState { param($s) $s.paused -eq 'True' } 4
    Check 'the video waits, paused, with the controls up' ($s -and $s.controls -eq 'True')
    [void](Press 'Play')
    Start-Sleep -Seconds 2
    $a = Screenshot 'after-home-1'; Start-Sleep -Seconds 2; $b = Screenshot 'after-home-2'
    $stats = PictureStats $a $b
    Check 'and the picture is drawn and moves after Play' ($stats.spread -gt 20 -and $stats.diff -gt 2) ("spread {0} difference {1}" -f $stats.spread, $stats.diff)
}

$sections['openwith'] = {
    StopApp; ClearLog
    $path = "$Sample/Sample Show - S01E03.mkv"
    # No --where: Windows PowerShell would strip its quotes. The list is filtered here instead.
    $rows = Adb shell content query --uri content://media/external/video/media --projection _id:_data
    $row = $rows | Where-Object { $_ -like '*/Sample Show - S01E03.mkv' } | Select-Object -First 1
    $id = if ("$row" -match '_id=(\d+)') { $Matches[1] } else { '' }
    if ($id) {
        [void](Shell "am start -W -a android.intent.action.VIEW -d content://media/external/video/media/$id -t video/x-matroska -n $PlayerActivity")
        $open = WaitLog 'Open .*S01E03\.mkv \(3 of 4' 15
        Check 'a video opened from the gallery plays as 3 of 4 of its folder' ([bool]$open) "$open"
    } else {
        Check 'a video opened from the gallery plays as 3 of 4 of its folder' $false "not in the media store: $row"
    }
}

# ---- run --------------------------------------------------------------------------------

foreach ($name in $sections.Keys) {
    if ($Only -notcontains $name) { continue }
    Write-Output "--- $name"
    try { & $sections[$name] }
    catch { Check "$name ran to its end" $false $_.Exception.Message }
}

Adb logcat -d -v time -s 'OffPlay:I' | Where-Object { $_ -notmatch '^-+ beginning of' } | Add-Content -Encoding utf8 -LiteralPath $LogFile
Write-Output "=== $script:passed passed, $script:failed failed  (evidence in $Out)"
