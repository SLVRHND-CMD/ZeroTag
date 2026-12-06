# Local CLI Tools (`tools/`)

ZeroTag executes external CLI tools strictly offline using `UseShellExecute = false` and `ProcessStartInfo.ArgumentList`.
If any tool is missing, ZeroTag displays an inline status pill in the header without crashing, and native scrubbers (PNG lossless scrub, Office OpenXML deep clean, Unicode watermark removal, SkiaSharp Nuclear Rebuild, and Win32 NTFS ADS stripping) remain available.

## Expected Layout on Windows

Place the Windows binaries under `tools/` (either directly in `tools/` or in a named subfolder):

- **ExifTool** (used for lossless image metadata/C2PA scrubbing & JPEG/WebP/PDF metadata removal):
  - `tools/exiftool.exe` + `tools/exiftool_files/` (or `tools/exiftool/exiftool.exe`)
  - Note: Rename `exiftool(-k).exe` from the official Windows distribution to `exiftool.exe`.
- **FFmpeg** (used for lossless video/audio container tag & chapter stripping):
  - `tools/ffmpeg.exe` (or `tools/ffmpeg/ffmpeg.exe`)
- **QPDF** (used for Structural Deep Clean flattening of PDF incremental save history):
  - `tools/qpdf.exe` and its DLLs (or `tools/qpdf/bin/qpdf.exe`)

## Where to Obtain Official Releases
- ExifTool: https://exiftool.org/
- FFmpeg (Windows builds): https://www.gyan.dev/ffmpeg/builds/ or https://github.com/BtbN/FFmpeg-Builds/releases
- QPDF: https://github.com/qpdf/qpdf/releases

You can run `powershell -ExecutionPolicy Bypass -File tools/setup-tools.ps1 -VerifyOnly` on Windows to verify which binaries are detected.
