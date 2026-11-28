# NovaDM 0.7.3 — Windows download manager (test build)

NovaDM is a Windows download manager: segmented HTTP downloads with resume, plus video and audio
downloads through yt-dlp and FFmpeg. The browser extension hands downloads from Chrome, Edge, Firefox
and Opera to it.

## Install

1. Download **NovaDM-Setup-0.7.3.exe** below and run it.
   Windows will show "Unknown publisher" because the build is not code-signed yet:
   **More info → Run anyway**.
2. It installs per user to `%LOCALAPPDATA%\Programs\NovaDM` — no administrator password is required.
3. Start **NovaDM** from the Start menu (do not run it as administrator; an elevated app cannot be
   reached by a browser).
4. Load the browser extension:
   - **Edge:** install <https://microsoftedge.microsoft.com/addons/detail/jnhbajgddkgiekijkckialhifdofobia>
   - **Chrome / Opera:** `chrome://extensions` → Developer mode → **Load unpacked** →
     `%LOCALAPPDATA%\Programs\NovaDM\BrowserExtension\Chromium`
   - **Firefox:** `about:debugging#/runtime/this-firefox` → **Load Temporary Add-on** →
     `%LOCALAPPDATA%\Programs\NovaDM\BrowserExtension\Firefox\manifest.json`
5. Restart the browser once, so it re-reads the native-messaging registration.
6. Hover any video and click **Download with NovaDM**.

The in-app **Browser extension** button (puzzle icon) shows these steps, opens the extension folder,
copies the path, and reports whether the native host is registered.

## What's in this build

- Segmented HTTP download with resume, adaptive concurrency, 30 s stall detection, retries with backoff.
- Video and audio through yt-dlp + FFmpeg: quality picker, audio-only, merge, subtitles via the tool's
  own options.
- Clipboard monitor with a floating prompt.
- Browser integration: in-page download button, media detection on any site (HLS/DASH/MP4), take-over
  of downloads you start in the browser, and a popup that lists what was detected.
- Settings → **Update video tools** fetches the latest yt-dlp, verifies the release's published
  SHA-256, and replaces it only if the hash matches.
- Diagnostics in `%LOCALAPPDATA%\NovaDM\logs` (`novadm.log`, `media-tools.log`, `nativehost.log`), with
  cookies and URL query strings redacted. **Settings → Open logs folder**.

## Requirements

Windows 10 or 11, x64. Self-contained: no .NET runtime installation needed. The installer bundles
yt-dlp and FFmpeg.

## Known limitations

- The installer is **not code-signed**, so SmartScreen warns on first run.
- Sites that use DRM cannot be captured.
- Ad frames on streaming sites are sometimes detected instead of the real media; the toolbar popup
  lists every candidate so you can choose.
- Firefox support is Manifest V2 and its add-on id is still the placeholder `novadm@example.com`.

## Verify your download

```
SHA256  4EC8EDD94115DEAC83D66582FBFAD379793E05897717F1227736DF49B37D8B80
```

Compare with `Get-FileHash NovaDM-Setup-0.7.3.exe -Algorithm SHA256`.

## Feedback

Open an issue: <https://github.com/Busagwa/SmartDownloadManager/issues>
Attach `%LOCALAPPDATA%\NovaDM\logs\novadm.log` if something failed — it is the fastest way to diagnose.
