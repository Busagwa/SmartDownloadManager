# Microsoft Store listing — NovaDM

Paste-ready for Partner Center → Apps and games → NovaDM → Store listings → English (United States).
Unlike the extension listings, this one must **not** contain a download link: the Store is the download.

## Product name

`NovaDM` (already reserved; do not change)

## Description (paste as-is)

```
NovaDM is a download manager for Windows that does the two things people actually need: fast, resumable file downloads, and video or audio saved from the page you are watching.

FAST, RESUMABLE DOWNLOADS
- Splits a file into up to 16 connections and keeps them in step, so large downloads finish sooner.
- Pause, resume, stop. Partial data is kept, and an interrupted download continues from where it left off, not from zero.
- Automatic retry with backoff, stalled-connection detection, and a global speed limit you can change while a download runs.
- A queue with a configurable number of simultaneous downloads.
- Your history, queue and progress survive a restart.

VIDEO AND AUDIO
- Paste a video link, or copy one anywhere in Windows and NovaDM offers it in a small floating window.
- Picks from the available qualities with an estimated size, downloads video and audio together, and keeps the best result.
- Audio-only extraction to MP3 or M4A.
- Works with YouTube, X, Instagram, Facebook, TikTok, Vimeo and Reddit, and can save detected streams (.m3u8/.mpd) from streaming pages.
- Subtitles and the latest site support come from yt-dlp, and Settings -> "Update video tools" fetches the newest version, verifies its published SHA-256, and installs it only if the hash matches.

BROWSER INTEGRATION (OPTIONAL)
- A companion extension adds a "Download with NovaDM" button over videos, and takes over downloads you start in the browser.
- The extension is optional and free; NovaDM works fully without it.

PRIVACY
- No account, no telemetry, no advertising. Nothing is uploaded anywhere.
- Everything stays on your PC, in %LOCALAPPDATA%\NovaDM. Diagnostics logs you can read live there too, with cookies and URL query strings redacted.

Windows 10 (build 19041) or later, 64-bit. The installer is self-contained: no .NET runtime to install, nothing else to download.
```

## What's new in this version

First submission, so the Store says to leave it blank. If you prefer something explicit:

```
First release: segmented downloads with resume, video and audio downloads with quality selection,
browser integration, and a diagnostics log.
```

## Product features (the bullet list, optional but improves the page)

```
Up to 16 connections per download with resume and retry
Video and audio downloads with quality selection and audio-only mode
Pause, resume and stop without losing partial data
Speed limit and queue that you can change while downloading
Clipboard watcher with a floating prompt for copied links
Optional browser extension: a download button over videos
No account, no telemetry, nothing uploaded
```

## Search terms (max 7, from the Store form)

```
download manager
video downloader
download accelerator
resumable download
media downloader
browser download
mp3 downloader
```

## Category / properties

| Field | Value |
|---|---|
| Category | **Productivity** |
| Subcategory | File management (if offered) |
| Privacy policy URL | the public gist |
| Support contact | `busbenja@hotmail.com` |
| Support website / "More info" | <https://github.com/Busagwa/SmartDownloadManager> |
| System requirements | Windows 10 version 2004 (build 19041) or later; x64; ~400 MB disk |
| Pricing | Free |
| Markets | All |

## Notes for certification (paste in the submission options)

```
NovaDM is a Windows download manager: segmented HTTP downloads with resume, plus video/audio downloads
via bundled yt-dlp and FFmpeg. No account or login is required.

The package declares two capabilities:
- runFullTrust: it is a WPF desktop application that spawns yt-dlp/FFmpeg and talks to browsers over a
  named pipe; it cannot run inside the app container.
- unvirtualizedResources: the app registers a native messaging host under
  HKCU\Software\Google\Chrome\NativeMessagingHosts (and the Edge/Firefox equivalents) so the optional
  browser extension can launch it. With write virtualization enabled that registration would land in the
  package's virtual registry and no browser could see it, so both file-system and registry write
  virtualization are disabled in the manifest.

First run copies the native host, the yt-dlp/FFmpeg tools and the extension folder from the package to
%LOCALAPPDATA%\NovaDM so they survive Store updates, then registers the host from that stable path.

To test without the browser extension: launch NovaDM, paste any direct file URL, and the download starts
with resume. The browser extension is separate and optional.
```
## Additional information (the section further down the form)

| Field | Value | Notes |
|---|---|---|
| **Keywords** | `download manager`, `video downloader`, `download accelerator`, `resumable download`, `media downloader`, `browser download`, `mp3 downloader` | 7 keywords, 14 words total, each well under the 40-character limit and the 21-word cap |
| **Copyright and trademark info** | `© 2026 Busagwa. All rights reserved.` | Shown in the Store listing footer |
| **Additional license terms** | *leave empty* | The Store's Standard Application License Terms apply; only fill this to add or change them |
| **Developed by** | `Busagwa` | Displayed as the developer on the product page |

## Store display images (the 1:1 boxes)

Optional. The Store falls back to the images inside the package, which is why **300×300 is already
populated**. Uploading the other two is cosmetic but free:

| Size | File |
|---|---|
| 300×300 | `docs/store/artwork/store-logo-300.png` (already shown) |
| 150×150 | `docs/store/artwork/store-tile-150.png` |
| 71×71 | `docs/store/artwork/store-tile-71.png` |

## Trailer (optional - not required to publish)

The trailer adds a video block to the product page. Skipping it does not block submission.

| Asset | File | Spec |
|---|---|---|
| Trailer | `build/dist/store/NovaDM-trailer-1920x1080.mp4` | MP4/H.264, 1920×1080, 20 s, silent AAC track, 0.2 MB |
| Thumbnail | `build/dist/store/NovaDM-trailer-thumbnail-1920x1080.png` | PNG, 1920×1080 (required if a trailer is uploaded) |

Regenerate with `build\Generate-StoreTrailer.ps1`; frames are drawn natively at 1920×1080 rather than
upscaled from screenshots, so the text stays sharp.
## Restricted capability justifications (Submission options → the two required boxes)

Partner Center demands one box each for `runFullTrust` and `unvirtualizedResources`. Both must explain what
breaks without the capability.

### Why do you need the runFullTrust capability?

```
NovaDM is a 64-bit WPF desktop application (.NET 10) that downloads files and media. It needs
runFullTrust because it must run as an ordinary desktop Win32 process:

- It runs a background download engine with up to 16 concurrent HTTP connections per file, writing to the
  folder the user chooses (Downloads by default) and keeping partial data across restarts.
- It launches the bundled yt-dlp.exe and ffmpeg.exe from its own Tools folder to resolve and combine video
  and audio streams, and reads their output and exit codes.
- It hosts a local named-pipe server (\\.\pipe\NovaDM.Ipc, current user only) so the optional browser
  extension can hand over a URL.
- It shows a normal window, a tray icon and native file pickers (choose destination, open folder).

None of this is possible inside the app container: the app must spawn child processes from its package
directory, listen on a named pipe, and write to user-selected paths. It runs as the signed-in user, never
requests elevation, and installs no services or drivers.
```

### Why do you need the unvirtualizedResources capability?

```
NovaDM registers a native messaging host so the optional browser extension (Chrome, Edge, Firefox, Opera)
can pass a download URL to the app. Browsers resolve that host entirely outside the app container, by
reading HKCU\Software\Google\Chrome\NativeMessagingHosts\com.novadm.nativehost (and the Microsoft\Edge and
Mozilla\Firefox equivalents) plus a manifest file under %LOCALAPPDATA%\NovaDM\NativeHost.

With MSIX file-system and registry write virtualization enabled, both the registry entry and the copied
host land in the package's private virtual store, where no browser can see them, so native messaging fails
for every packaged install. The manifest therefore sets FileSystemWriteVirtualization and
RegistryWriteVirtualization to disabled and declares this capability.

Unvirtualized writes are limited to:
(a) the three native-messaging registry keys above - registration only; no other registry use;
(b) %LOCALAPPDATA%\NovaDM, which holds the download history (SQLite), settings, diagnostics logs and the
    copied native host and tools, so they survive Store updates.

Nothing is written outside the user's own profile, no system-wide registration happens, and no other
application's data is accessed. The host's --unregister command removes the registry entries, and the
%LOCALAPPDATA%\NovaDM folder is deletable by the user.
```