# Third-party notices

OffPlay is licensed under **GPL-2.0-or-later** (see `LICENSE`). The portable build and the
installer bundle the components below. Because the bundled mpv and FFmpeg builds are themselves GPL, the
combined work is distributed under the GNU GPL; corresponding sources are available from
the upstream projects linked here.

| Component | Bundled as | License | Project |
| --- | --- | --- | --- |
| mpv / libmpv | `libmpv-2.dll` | GPL-2.0-or-later | https://mpv.io |
| FFmpeg | `lib\ffmpeg\bin\ffmpeg.exe`, `ffprobe.exe` | GPL-2.0-or-later build | https://ffmpeg.org |
| Chromaprint | `lib\chromaprint\fpcalc.exe` | LGPL-2.1-or-later | https://acoustid.org/chromaprint |
| Chromaprint (port) | `src\OffPlay.Detection\Chromaprint.cs`: a C# translation of Chromaprint's default fingerprint algorithm and its filter tables, used by the Android app and the engine-based detection | LGPL-2.1-or-later, carried into this GPL-2.0 program as LGPL-2.1 section 3 allows | https://acoustid.org/chromaprint |
| .NET runtime | bundled by self-contained publish | MIT | https://dotnet.microsoft.com |
| Avalonia UI | UI framework (`Avalonia.*.dll`) | MIT | https://avaloniaui.net |
| ANGLE | `av_libglesv2.dll` (OpenGL ES on Direct3D, used by Avalonia) | BSD-3-Clause | https://chromium.googlesource.com/angle/angle |
| MicroCom.Runtime | COM interop, used by Avalonia | MIT | https://github.com/kekekeks/MicroCom |
| Tmds.DBus.Protocol | D-Bus client, used by Avalonia (Linux only; shipped, not used on Windows) | MIT | https://github.com/tmds/Tmds.DBus |
| SkiaSharp / Skia | rendering | MIT / BSD-3-Clause | https://github.com/mono/SkiaSharp |
| HarfBuzzSharp / HarfBuzz | text shaping (`HarfBuzzSharp.dll`, `libHarfBuzzSharp.dll`) | MIT / Old MIT | https://github.com/mono/SkiaSharp, https://harfbuzz.github.io |
| Inter font | via Avalonia.Fonts.Inter | SIL OFL 1.1 | https://rsms.me/inter |
| Microsoft.Data.Sqlite + SQLite | store | MIT / Public Domain | https://sqlite.org |
| SQLitePCLRaw | SQLite bindings (`SQLitePCLRaw.*.dll`, `e_sqlite3.dll`) | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| CommunityToolkit.Mvvm | MVVM helpers | MIT | https://github.com/CommunityToolkit/dotnet |
| Velopack 1.2.161 | `Velopack.dll` (updates); the installer's `Setup.exe` and the installed `Update.exe` | MIT | https://velopack.io |

Notes:

- OffPlay plays DRM-free media only and does not circumvent any technical protection measure.
- Security: crafted media files can exploit native decoder bugs. Keep `lib\` binaries current
  with upstream security releases (mpv, FFmpeg, Chromaprint) and ship app updates promptly.
- Exact build strings: run `ffmpeg -version` and `fpcalc -version` from `lib\`; the libmpv
  download archive is recorded in `lib\README.md`.
- Before OffPlay is handed to anyone else: GPL-2.0 section 3 asks whoever distributes the GPL
  binaries (libmpv, FFmpeg) to ship or offer their exact source, which a link to the upstream
  project does not fully do. Today every copy is the owner's own.
- Full license texts ship with each upstream project; the combined distribution is governed
  by GPL-2.0-or-later as stated in `LICENSE`.
