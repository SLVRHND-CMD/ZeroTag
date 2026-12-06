# ZeroTag

**ZeroTag** is a 100% offline, local-only Windows desktop utility (C# / .NET 8 + WPF) built to inspect and strip AI provenance markers, hidden metadata, document revision histories, invisible Unicode watermarks, and Windows NTFS tracking streams from files — without uploading anything to the cloud or ever modifying your original files.

---

## About ZeroTag

Modern image generators, PDF editors, office suites, and text models embed identifying provenance and tracking data inside everyday files (such as C2PA Content Credentials, Stable Diffusion/ComfyUI prompt chunks, IPTC `DigitalSourceType`, GPS coordinates, Office revision IDs, invisible zero-width Unicode characters, and Windows `Zone.Identifier` download streams).

ZeroTag gives you complete visibility and control locally on your machine:

- **100% Offline & Private:** Zero internet access, zero telemetry, zero external APIs.
- **Originals Are Never Modified or Deleted:** Every sanitized file is written to a separate destination path with canonical non-overwrite enforcement.
- **Safe Local Tool Execution:** External binaries (`exiftool`, `ffmpeg`, `qpdf`) are executed strictly via `UseShellExecute = false` and `ProcessStartInfo.ArgumentList` (no shell interpolation).
- **Color & Orientation Safe:** ICC color profiles and image orientation flags are preserved in **Lossless Scrub** and **Structural Deep Clean** unless **Nuclear Rebuild** is explicitly chosen.
- **Verified Clean Output:** Every cleaned file undergoes an automatic post-clean verification scan and generates an inspectable **Before / After Diff**.

---

## How ZeroTag Works

ZeroTag processes queued files asynchronously off the UI thread through a four-stage local pipeline:

1. **Discovery & Routing (`FileDiscoveryService` & `FileTypeRouter`)**
   - Accepts dropped or browsed single files, multi-file batches, and recursive directory trees.
   - Deduplicates file paths, tracks each dropped folder's root so folder hierarchies can be mirrored on export, and automatically skips configured output folders so cleaned copies are never re-queued.

2. **Deep Local Inspection (`CompositeMetadataInspector`)**
   - Combines fast native zero-dependency parsers with local `exiftool` (when present) and Win32 NTFS stream enumeration (`FindFirstStreamW`):
     - **Images (`.png`, `.jpg`, `.jpeg`, `.webp`, `.avif`, `.tif`, `.tiff`, `.gif`, `.bmp`, `.heic`, `.heif`):** Scans PNG `tEXt`/`zTXt`/`iTXt`/`eXIf`/`caBX`/`c2pa`, JPEG `APP1`/`APP2`/`APP11` (JUMBF/C2PA)/`APP13`/`COM`, WebP RIFF chunks, AVIF/HEIF ISOBMFF boxes, ICC profiles, and trailing bytes appended after PNG `IEND` or JPEG `EOI`.
     - **PDF (`.pdf`):** Detects `/Info` metadata, XMP packets, C2PA/`DigitalSourceType` markers, and multiple `%%EOF` incremental save revisions.
     - **Office OpenXML (`.docx`, `.xlsx`, `.pptx`):** Inspects `docProps/core.xml`, `app.xml`, `custom.xml`, thumbnails, comments, `word/people.xml`, tracked changes (`w:ins`/`w:del`), `w:rsid*` edit-session IDs, and embedded Unicode watermarks.
     - **Video & Audio (`.mp4`, `.mov`, `.mkv`, `.webm`, `.avi`, `.m4v`, `.mp3`, `.wav`, `.flac`, `.m4a`, `.ogg`, `.aac`, `.opus`):** Inspects ISOBMFF boxes (`udta`, `meta`, C2PA `uuid`), MP3 ID3v2 tags, FLAC Vorbis comments, and WAV `LIST`/`iXML` chunks.
     - **Text & Markup (`.txt`, `.md`, `.csv`, `.json`, `.html`, `.xml`, `.rtf`):** Scans for invisible Unicode watermarks (`U+200B`, `U+200C`, non-emoji `U+200D`, non-leading BOM, soft hyphens, Word Joiners, Bidi overrides, orphaned variation selectors, and Unicode Tag block `U+E0000..U+E007F`) while preserving valid emoji ZWJ/VS16 sequences.
     - **Windows NTFS Alternate Data Streams:** Enumerates `Zone.Identifier` (`ZoneId`, `ReferrerUrl`, `HostUrl`) and other non-default streams.

3. **Three Cleaning Modes**

| Category | **Lossless Scrub** *(Default)* | **Structural Deep Clean** | **Nuclear Rebuild** |
|---|---|---|---|
| **Images** | Strips EXIF, GPS, XMP, IPTC, C2PA/JUMBF & prompt chunks without re-encoding (`exiftool`, or native PNG scrubber fallback); preserves ICC & orientation | Lossless Scrub + strips Windows NTFS ADS | Decodes raw RGBA pixel buffer via **SkiaSharp**, bakes EXIF orientation into pixels, and re-encodes fresh PNG/JPEG/WebP wiping all chunks, ICC profiles & trailing bytes + NTFS ADS strip |
| **PDF** | Strips `/Info` & XMP metadata (`exiftool`) | Flattens incremental save history & deleted revisions (`qpdf`) + metadata strip + NTFS ADS strip | Same as Structural Deep Clean |
| **Office OpenXML** | Strips `core.xml`, `app.xml`, `custom.xml`, and thumbnails natively via `ZipArchive`/XML | Lossless + removes comments, `people.xml`, tracked changes (keeps accepted `w:ins` text, deletes `w:del`), `rsid*` attributes, Unicode watermarks & NTFS ADS | Same as Structural Deep Clean |
| **Video / Audio** | Stream-copies without re-encoding (`ffmpeg -map_metadata -1 -map_chapters -1 -c copy`) | Lossless + NTFS ADS strip | Same as Structural Deep Clean |
| **Text / Markup** | Strips invisible Unicode watermarks while keeping valid emoji ZWJ sequences | Lossless + NTFS ADS strip | Same as Structural Deep Clean |

4. **Safe Output Routing & Post-Clean Verification**
   - `OutputPathResolver` writes outputs either to a `Cleaned/` subfolder beside each source file or to a **Custom folder** (with optional subfolder tree preservation and automatic `_2`, `_3` collision numbering).
   - After cleaning completes, ZeroTag automatically re-runs `CompositeMetadataInspector` on the generated output file, marks removed vs. preserved fields (such as `ICC_Profile` and `Orientation`), and displays **Verified Clean** only when zero residual risk traces remain.

---

## Detected Risk Badges

- **`AI / C2PA`** — Content Credentials (`C2PA` / `JUMBF` / `caBX`), IPTC `DigitalSourceType`, `ClaimGenerator`, or known AI generator signatures.
- **`AI Prompt`** — Embedded generation prompts, negative prompts, sampler/seed parameters, or ComfyUI workflow JSON.
- **`GPS / EXIF`** — Camera make/model, GPS coordinates, EXIF/XMP/IPTC author and timestamp tags.
- **`Hidden Revisions`** — PDF incremental save histories, Office comments/tracked changes/`rsid` IDs, custom properties, thumbnails, or trailing bytes after `IEND`/`EOI`.
- **`! Unicode`** — Invisible zero-width, Bidi, or Unicode Tag steganography characters.
- **`ADS`** — Windows NTFS Alternate Data Streams such as `Zone.Identifier`.

---

## How to Use ZeroTag

### 1. Prerequisites
- **OS:** Windows 10 or Windows 11 (x64)
- **Runtime / SDK:** [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (to build/run from source) or .NET 8 Desktop Runtime

### 2. Optional Local CLI Tools (`tools/`)
ZeroTag automatically checks `tools/` (and system `PATH`) at startup and shows green/amber status pills in the top-right header. **The app never crashes if any tool is missing**, and native PNG lossless scrubbing, Office OpenXML deep cleaning, Unicode watermark stripping, SkiaSharp Nuclear Rebuild, and Win32 NTFS ADS stripping all work out of the box without external binaries.

For full format coverage across JPEG/WebP/AVIF/PDF/MP4/MP3, place the Windows binaries under `tools/`:
- `tools/exiftool.exe` (rename `exiftool(-k).exe` to `exiftool.exe`, alongside `exiftool_files/`)
- `tools/ffmpeg.exe`
- `tools/qpdf.exe` (and its companion DLLs)

See [`tools/README.md`](tools/README.md) or run the verification script on Windows:
```powershell
powershell -ExecutionPolicy Bypass -File tools/setup-tools.ps1 -VerifyOnly
```

### 3. Build and Launch
```bash
git clone https://github.com/SLVRHND-CMD/ZeroTag.git
cd ZeroTag
dotnet build ZeroTag.sln
dotnet run --project src/ZeroTag.App/ZeroTag.App.csproj
```

### 4. Step-by-Step Workflow in the App
1. **Choose a Cleaning Mode** in the top header pill bar:
   - Use **Lossless Scrub** (default) for photos and media where you want zero quality loss and preserved ICC color profiles.
   - Use **Structural Deep Clean** for PDFs, Word/Excel/PowerPoint files, or downloaded files with NTFS `Zone.Identifier` streams.
   - Use **Nuclear Rebuild** when you want images completely reconstructed from raw pixels (wipes trailing payloads and unknown binary chunks; shows an amber lossy-recompression notice).
2. **Choose Where Cleaned Files Are Saved** in the **Output** bar:
   - **`Cleaned/ subfolder` (Default):** Creates a `Cleaned/` directory next to each original file.
   - **`Custom folder`:** Click **Browse...** to choose any local destination folder, toggle **Keep folder structure** to mirror dropped directory trees (or uncheck for a flat export folder with safe `_2`/`_3` collision naming), and click **Open** anytime to open the output directory in Explorer. Your preferences are saved automatically in `%LOCALAPPDATA%\ZeroTag\settings.json`.
3. **Add Files or Folders:**
   - Drag and drop individual files, multi-file selections, or entire folders onto the dropzone (or anywhere on the window), or click **Select files** / **Select folder**.
4. **Inspect Detected Traces:**
   - Click any item in the **Queue** (or filter by `All`, `AI Traces`, `Pending`, `Clean`) to view its detected metadata fields and risk badges in the right-hand **Metadata Inspector**.
5. **Clean & Verify:**
   - Click **Clean N files** (you can click **Cancel** at any time during large batches).
   - Once complete, the inspector switches to **Before / After Diff**, displaying a green **Verified Clean** banner, exact `-` removed and `=` preserved fields, and an **Open folder** button pointing directly to the clean output file.

---

## Project Architecture & Development

```text
ZeroTag/
├── LICENSE                 # MIT License
├── ZeroTag.sln             # Visual Studio / .NET 8 solution
├── tools/                  # Optional local CLI tools (exiftool, ffmpeg, qpdf)
├── src/
│   ├── ZeroTag.Core/       # Cross-platform pipeline, routing, native inspectors/scrubbers, SkiaPixelRebuilder
│   └── ZeroTag.App/        # Native dark-mode WPF UI (Untitled UI minimalist style) + CommunityToolkit.Mvvm
└── tests/
    └── ZeroTag.Tests/      # xUnit unit & integration test suite
```

### Verification Commands
```bash
dotnet build ZeroTag.sln
dotnet test ZeroTag.sln
```

---

## License

Released under the [MIT License](LICENSE).
