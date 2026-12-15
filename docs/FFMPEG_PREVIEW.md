# WheelConvt local media preview

For local Windows x64 validation only. Do not distribute this build.
The standard packages do not contain FFmpeg.

This preview includes unmodified ffmpeg.exe and ffprobe.exe from
[FFmpeg-Builds n8.1.4-18-g22b33bc196 win64 LGPL](https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/autobuild-2026-12-12-12-49/ffmpeg-n8.1.4-18-g22b33bc196-win64-lgpl-8.1.zip).
Both report GNU Lesser General Public License version 3 or later.
The archive's license text is included as FFmpeg-LGPL-3.0.txt.
See also the [GNU GPL version 3](https://www.gnu.org/licenses/gpl-3.0.html),
[FFmpeg project](https://ffmpeg.org/) and [build project](https://github.com/FFmpeg-Builds/FFmpeg-Builds).

| File | SHA-256 |
|---|---|
| Original ZIP | 8B43D6BC05E0A33522D25BCB85C8AC850A4D488E129160F4DB833C260FE99066 |
| ffmpeg.exe | 61A0111A02BC5F33E3168098B0CBD96DFFC9C612D928F4D81496C0C78983EE10 |
| ffprobe.exe | 15BEC270232D737853F3C87667649FA744E7EA6E540F9F7809DBAB6F9264254E |

Keep only those two executables in the media folder. WheelConvt verifies their
hashes before use and runs each tool as a separate sandboxed process.

Public release remains blocked pending review of the exact build configuration,
third-party notices, corresponding source and build scripts, replacement policy,
codec licensing and signing. The links above are for identification only.
