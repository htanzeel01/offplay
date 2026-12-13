# lib/ — native libraries

This directory holds native binaries that are **downloaded, never committed** (they are large and GPL-distributed).

## libmpv (the playback engine)

OffPlay embeds **libmpv** (mpv as a library) for all video/audio playback.

1. Download the latest **libmpv dev build** for Windows (x86_64) from the official mpv Windows builds:
   https://sourceforge.net/projects/mpv-player-windows/files/libmpv/
   (package names look like `mpv-dev-x86_64-<date>-git-<hash>.7z`)
2. Extract it into this folder (`lib/mpv/`). You should end up with:

```
lib/mpv/libmpv-2.dll      # the engine
lib/mpv/include/client.h  # C API header
lib/mpv/include/render.h
lib/mpv/mpv.def           # linker definitions (not needed for P/Invoke loads)
```

The .NET build copies `libmpv-2.dll` next to the app output automatically
(see the `OffPlay.Engine` project; keep the path structure stable).

## libmpv for Android (the phone app)

The Android app (`src/OffPlay.Android`) uses a prebuilt libmpv for Android, packaged as an AAR
by the Findroid project and published on Maven Central:

1. Download `libmpv-1.1.0.aar` from
   https://repo1.maven.org/maven2/dev/jdtech/mpv/libmpv/1.1.0/libmpv-1.1.0.aar
   (sha1 in the `.aar.sha1` file next to it).
2. Put it at `lib/android/libmpv-1.1.0.aar`.

It holds mpv 0.42.0 and FFmpeg 9.0.2 for arm64-v8a, armeabi-v7a, x86 and x86_64. The build
packs only the jni libraries (`Bind="false"`: no Java code is used); the APK carries arm64
(phones) and x86_64 (the emulator). Building it needs the .NET Android workload
(`dotnet workload install android`, as administrator), a JDK 17 and the Android SDK
(platform 36, build-tools 36.1.0).

## Licensing note

mpv is **GPL-2.0-or-later**; the FFmpeg inside these builds is LGPL with GPL
components. Since OffPlay is GPL-2.0-or-later too, shipping these binaries is
license-compatible. An LGPL-only distribution would require custom builds of
both mpv (`-Dgpl=false`) and FFmpeg — see docs/plan.md → Risks.
