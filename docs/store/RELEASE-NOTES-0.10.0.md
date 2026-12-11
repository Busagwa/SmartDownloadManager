# NovaDM 0.10.0

## Added

- **Playlist and channel downloads.** Paste a playlist or channel link and the dialog lists what it contains
  (titles and durations). Pick the entries you want - first ten selected by default - and each becomes its own
  download. A link with more than 100 entries needs narrowing: mass-queueing a channel is a batch job, not a
  download. Single-video links behave exactly as before.
- **Proxy support.** Settings -> Proxy takes an `http://`, `https://` or `socks5://` address with an optional
  user name. Downloads, probes, the tool updater **and** yt-dlp all use it. **The password is never written to
  disk** - it lives in memory for the session.
- **Site sign-in.** A server that answers `401` now asks for a user name and password instead of failing with
  "Server returned 401". The credentials are used for that host for the rest of the session and are never
  stored. Password-protected **video** sites work too: yt-dlp receives the same credentials.
- **Scheduler and priorities.** Right-click a download to set **Priority** (High/Normal/Low) or **Schedule...**
  it for a date and time. Settings -> *Download window* can restrict when new downloads may start (for example
  02:00-06:00). Ordering is High before Normal before Low, oldest first, and a slot limit still applies.
- **Brave support.** Brave installs the same extension from the Chrome Web Store, and NovaDM now registers its
  native host automatically on first run. Verified on Brave 159: the overlay appears and the click completes.
- **Version in the sidebar.** The bottom of the left panel shows `Version 0.10.0 · Standalone` (or
  `· Microsoft Store`), so "did the update install?" needs no About box. Clicking it copies the text.
- **A priority column** in the list, so the order the queue will use is visible.

## Changed

- **A damaged video tool repairs itself.** If `yt-dlp.exe` is truncated or modified - the
  *"Could not load PyInstaller's embedded PKG archive"* error - NovaDM ignores implausible files, restores the
  bundled copy and retries once instead of failing every video download.

## Fixed

- **Downloads are ordered deterministically.** Two items of equal priority no longer depend on which one the
  queue mechanism happened to pick.
- **A window that crosses midnight works** (22:00-02:00 is understood as one window).

## Notes

- Downloading **is never stopped** when the window closes; the window only decides when new downloads may
  start. An in-progress file is never interrupted by a schedule.
- Upgrading keeps your list: the new columns are added to the existing database in place.

## Downloads

- `NovaDM-Setup-0.10.0.exe` - Windows 10/11 x64, self-contained. Verify with `…exe.sha256.txt`.
- Microsoft Store: <https://apps.microsoft.com/detail/9P5CH1WTWSQW> (Windows 11 package).

## Extension (0.5.1)

Ships separately: per-item **duration and size** in the popup, plus everything from 0.5.0 (media ranking,
per-site takeover toggle, clearer errors).
