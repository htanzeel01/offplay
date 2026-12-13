param(
    [string]$Out = (Join-Path $PSScriptRoot '..\test-library')
)

# Generates the plan's test library: 3 series with messy file names.
#   Signal S01    - shared pink-noise intro across episodes (tier-3 positives)
#   Chaptered S01 - MKV chapters Opening/Story/Ending (tier-1 positives); no shared audio
#   Quiet Show    - control series: nothing shared at all (tier-3 negatives)
#
# Design notes (calibrated on real chromaprint output, MaxBitDifference = 8):
#   shared pink noise, seed 42      ~0.2 bits/frame apart   -> true match
#   brown noise, different seeds    ~10.3 avg, ~24% frames <= 8 -> never sustains a run
#   pink noise, different seeds     ~9.1 avg, ~40% <= 8     -> weaker margin, avoided
#   sine tones (any pitch)          ~3 bits apart           -> all match; never use
#   violet ~= white (0.09 bits)                               -> colors are not identity
# Episodes are 360s so the credits window (last 270s) is disjoint from the
# intro window (first 25%); shorter files would make the windows overlap and
# re-detect the intro as credits. Video is 12fps to keep generation light.
# Output is gitignored; safe to regenerate any time.

$ffmpeg = Join-Path $PSScriptRoot '..\lib\ffmpeg\bin\ffmpeg.exe'
if (-not (Test-Path $ffmpeg)) { throw "ffmpeg not found at $ffmpeg - see lib\README.md" }

# Series 1: shared intro (tier-3 detection target). Identical pink noise
# intro (seed 42), then per-episode unrelated brown-noise bodies.
$series1 = Join-Path $Out 'Signal S01'
New-Item -ItemType Directory -Force -Path $series1 | Out-Null

$episodes = @(
    @{ Name = 'Signal s01e01 - pilot 480p.mp4';     Seed = 101 },
    @{ Name = 'Signal.S01E02.the.one.x264.mp4';     Seed = 102 },
    @{ Name = 'signal 1x03 - the test [1080p].mp4'; Seed = 103 }
)

foreach ($ep in $episodes) {
    & $ffmpeg -y -hide_banner -loglevel error `
        -f lavfi -i 'anoisesrc=color=pink:seed=42:duration=40' `
        -f lavfi -i ('anoisesrc=color=brown:seed=' + $ep.Seed + ':duration=320') `
        -f lavfi -i 'testsrc=size=640x360:rate=12:duration=360' `
        -filter_complex '[0:a][1:a]concat=n=2:v=0:a=1,volume=0.8[a]' `
        -map '[a]' -map '2:v' -pix_fmt yuv420p `
        -c:v libx264 -preset ultrafast -crf 36 -c:a aac -shortest `
        (Join-Path $series1 $ep.Name)
    Write-Host ('generated ' + $ep.Name)
}

# Series 2: chapters (tier-1). No shared audio - skip markers come from the
# MKV chapter metadata alone; each episode is unrelated brown noise.
$series2 = Join-Path $Out 'Chaptered S01'
New-Item -ItemType Directory -Force -Path $series2 | Out-Null

$chaptered = @(
    @{ Name = 'CHAP s01e01 [x264].mkv';     Seed = 201 },
    @{ Name = 'Chaptered.S01E02.720p.mkv';  Seed = 202 },
    @{ Name = 'chap 1x03 final.mkv';       Seed = 203 }
)

$meta = Join-Path $env:TEMP ('offplay-chapters-' + [guid]::NewGuid().ToString('N') + '.txt')
@"
;FFMETADATA1
[CHAPTER]
TIMEBASE=1/1000
START=0
END=30000
title=Opening
[CHAPTER]
TIMEBASE=1/1000
START=30000
END=300000
title=Story
[CHAPTER]
TIMEBASE=1/1000
START=300000
END=360000
title=Ending
"@ | Set-Content -Path $meta -Encoding ascii

foreach ($ep in $chaptered) {
    & $ffmpeg -y -hide_banner -loglevel error `
        -f lavfi -i ('anoisesrc=color=brown:seed=' + $ep.Seed + ':duration=360') `
        -f lavfi -i 'testsrc=size=640x360:rate=12:duration=360' `
        -i $meta -map_metadata 2 -map_chapters 2 `
        -map 0:a -map 1:v -pix_fmt yuv420p `
        -c:v libx264 -preset ultrafast -crf 36 -c:a aac -shortest `
        (Join-Path $series2 $ep.Name)
    Write-Host ('generated ' + $ep.Name)
}
Remove-Item $meta

# Series 3 (control): nothing shared at all.
$series3 = Join-Path $Out 'Quiet Show'
New-Item -ItemType Directory -Force -Path $series3 | Out-Null

$control = @(
    @{ Name = 'quiet e01.mp4'; Seed = 311 },
    @{ Name = 'quiet e02.mp4'; Seed = 415 }
)

foreach ($ep in $control) {
    & $ffmpeg -y -hide_banner -loglevel error `
        -f lavfi -i ('anoisesrc=color=brown:seed=' + $ep.Seed + ':duration=360') `
        -f lavfi -i 'testsrc=size=640x360:rate=12:duration=360' `
        -pix_fmt yuv420p -c:v libx264 -preset ultrafast -crf 36 -c:a aac -shortest `
        (Join-Path $series3 $ep.Name)
    Write-Host ('generated ' + $ep.Name)
}

# Series 4 (tier-4 fixture): unique brown bodies per episode; each episode has a
# mid-file 30s blackout (must be IGNORED - not trailing) and a trailing 60s black +
# silent section (the tier-4 credits target). No shared audio, so tier 3 stays silent.
$series4 = Join-Path $Out 'Fade Show'
New-Item -ItemType Directory -Force -Path $series4 | Out-Null

$fade = @(
    @{ Name = 'fade s01e01.mp4';       Seed = 501 },
    @{ Name = 'Fade.S01E02.1080p.mp4'; Seed = 502 },
    @{ Name = 'FADE 1x03 [final].mp4'; Seed = 503 }
)

$fadeFilter = '[0:a]asplit=2[na][nb],[na]atrim=0:120,asetpts=PTS-STARTPTS,aformat=channel_layouts=mono:sample_fmts=fltp[a1],[1:a]atrim=0:30,asetpts=PTS-STARTPTS,aformat=channel_layouts=mono:sample_fmts=fltp[a2],[nb]atrim=150:300,asetpts=PTS-STARTPTS,aformat=channel_layouts=mono:sample_fmts=fltp[a3],[1:a]atrim=100:160,asetpts=PTS-STARTPTS,aformat=channel_layouts=mono:sample_fmts=fltp[a4],[a1][a2][a3][a4]concat=n=4:v=0:a=1[outa],[2:v]trim=0:120,setpts=PTS-STARTPTS,format=yuv420p[v1],[3:v]trim=0:30,setpts=PTS-STARTPTS,format=yuv420p[v2],[2:v]trim=150:300,setpts=PTS-STARTPTS,format=yuv420p[v3],[3:v]trim=100:160,setpts=PTS-STARTPTS,format=yuv420p[v4],[v1][v2][v3][v4]concat=n=4:v=1:a=0[outv]'

foreach ($ep in $fade) {
    & $ffmpeg -y -hide_banner -loglevel error `
        -f lavfi -i ('anoisesrc=color=brown:seed=' + $ep.Seed + ':duration=325') `
        -f lavfi -i 'anullsrc=channel_layout=mono' `
        -f lavfi -i 'testsrc=size=640x360:rate=12:duration=360' `
        -f lavfi -i 'color=c=black:s=640x360:r=12' `
        -filter_complex $fadeFilter `
        -map '[outa]' -map '[outv]' -pix_fmt yuv420p `
        -c:v libx264 -preset ultrafast -crf 36 -c:a aac `
        (Join-Path $series4 $ep.Name)
    Write-Host ('generated ' + $ep.Name)
}

Write-Host "Test library ready at $Out"
