# Release notes: NovaDM 0.9.0 + extension 0.5.0

Two batches cut together. The app is a GitHub release and a Store update; the extension goes to four stores.

---

# NovaDM 0.9.0

## Added

- **Folders by type.** Settings can send videos, music, documents, compressed files and programs to their own
  folders; empty means the default folder. Routing uses the real file name, so it happens after the probe.
- **Export and import the download list.** Settings → "Export download list…" writes a JSON backup; "Import…"
  re-adds anything missing, **paused**. Importing never starts a download, and re-importing the same file adds
  nothing.

## Changed

- **Reopening a video link is instant.** Probe results are cached for ten minutes. Measured on the same link:
  **10.9 s → 0 s**. The probe is 8–150 KB, so the cost was never bandwidth; it was latency.
- **Store installs are told the extension is optional** and pointed at the browser stores instead of Developer
  mode. Windows 10 users are pointed at this installer.

## Fixed

- **A damaged `yt-dlp.exe` no longer breaks every video download.** The error was
  *"Could not load PyInstaller's embedded PKG archive"*: a truncated or antivirus-modified file in
  `%LOCALAPPDATA%\NovaDM\Tools` shadowed the good bundled copy. NovaDM now ignores implausible tool files
  (yt-dlp < 1 MB, ffmpeg < 5 MB), restores the packaged copy automatically, and retries once. If repair is
  impossible the message says exactly what to do.
- **Duplicate links are refused** instead of downloading twice and saving `file (1).mp4`:
  *"Already in the list: mov_bbb.mp4 (Paused) in …"*.
- **A web page is never saved as a file.** Pasting a page URL used to store a 1.5 KB HTML document as a
  successful download; it now fails with *"That link is a web page, not a file…"*.
- **Clicks start the app.** If NovaDM was closed, the browser button now launches it, waits for it to be ready
  and completes the request, instead of failing with a timeout code.
- **Updates survive a running browser.** First-run provisioning no longer records success when the native host
  could not be replaced, so a locked host is retried on the next launch instead of staying stale forever.

## Downloads

- `NovaDM-Setup-0.9.0.exe` — Windows 10/11 x64, self-contained. Verify with `…exe.sha256.txt`.
- Microsoft Store: <https://apps.microsoft.com/detail/9P5CH1WTWSQW> (Windows 11 package).
