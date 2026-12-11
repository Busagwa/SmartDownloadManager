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

---

# NovaDM Browser Integration 0.5.0

## Added

- **The video you are watching ranks above network noise.** Sources reported by the page's own `<video>` element
  outrank sniffed requests, and tiny or very short elements (typical pre-roll ads) are not promoted.
- **"Send this page to NovaDM (let NovaDM resolve it)"** in the right-click menu, for pages whose player exposes
  nothing to sniff.
- **Keyboard shortcut** `Alt+Shift+D` to send the current page.
- **"Download the best match"** button at the top of the popup.
- **Per-site takeover toggle**: switch off download takeover for one site without disabling it everywhere.
- **The Firefox popup lists detected media** (it previously showed only pending browser downloads).

## Changed

- **Signed CDN URLs are deduplicated**: one video is listed once, not once per rotating token.
- **Uncapturable pages explain themselves** — a MediaSource player or an embedded player now says why nothing
  can be offered, instead of "nothing detected".

## Fixed

- **"Specified native messaging host not found" now says what to do**: install NovaDM and open it once. The
  `forbidden` case says to restart the browser.
- **The toolbar badge no longer counts HLS/DASH fragments** — a stream's hundreds of chunks made it read "25" on
  any player page. Fragments are ignored and the badge caps at `9+`.

---

## Uploading 0.5.0

| Store | Package |
|---|---|
| Microsoft Edge Add-ons | `NovaDM-Chromium-0.5.0.zip` |
| Chrome Web Store | `NovaDM-Chromium-0.5.0.zip` |
| Opera add-ons | `NovaDM-Chromium-0.5.0-opera.zip` |
| Firefox AMO | `NovaDM-Firefox-0.5.0.zip` |

Existing extension ids are unchanged and already trusted by the native host, so no re-registration is needed.
