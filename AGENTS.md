# ZeroTag — Agent Conventions

## Stack
- C# / .NET 8 (`net8.0-windows` for WPF `ZeroTag.App`, `net8.0` for `ZeroTag.Core` and `ZeroTag.Tests`)
- MVVM via `CommunityToolkit.Mvvm`
- Imaging pixel rebuild via `SkiaSharp` (`3.119.4`)
- Bundled local CLI tools live under `tools/` (`exiftool`, `ffmpeg`, `qpdf`)

## Non-Negotiable Rules
1. Never overwrite or delete original user files; always write to a separate output path (`Cleaned/` subfolder next to source or user-chosen custom folder).
2. Never pass unsanitized filenames directly into a shell (`UseShellExecute = false`, use `ProcessStartInfo.ArgumentList`).
3. Keep UI responsive: all file scanning, CLI execution, XML scrubbing, and pixel rebuilding must run asynchronously off the UI thread with `CancellationToken` support.
4. Preserve ICC color profiles and image orientation flags during Lossless Scrub and Structural Deep Clean unless Nuclear Rebuild is explicitly selected.

## Verification Commands
- Build: `dotnet build ZeroTag.sln`
- Test: `dotnet test ZeroTag.sln`
