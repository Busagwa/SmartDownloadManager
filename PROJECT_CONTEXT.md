# PROJECT_CONTEXT.md: SmartDownloadManager (NovaDM)

> Handoff document, last updated 2026-11-27. Written so GitHub Copilot (Chat, Agent mode, inline) and any new developer can continue the project in Visual Studio without the original chat history.
>
> **Copilot tip:** keep this file in the repository root, and copy the section "Rules for Copilot" into `.github/copilot-instructions.md` so Copilot loads it automatically on every request. In Copilot Chat you can also reference it with `#file:PROJECT_CONTEXT.md`.

---

## 0. CURRENT STATE - read this first

**Last session end:** 2026-11-30, version **0.8.0** (Chromium extension 0.4.0, Firefox 0.4.2). MSIX packaging works.

| | |
|---|---|
| Shareable artifacts | `build\dist\NovaDM-Setup-0.7.2.exe` (149.7 MB, self-contained). Rebuild the slim variant with `-Slim` when needed |
| Installed on this machine | 0.7.2 at `%LOCALAPPDATA%\Programs\NovaDM`, Chrome/Edge/Firefox registered, `--verify` 17/17 |
| App/browser round trip | **Working in Chromium, Opera and Firefox** - in-page button → app floating prompt |
| Download capture | **Working**: a download started in the browser is cancelled and queued in NovaDM **automatically** (no prompt); HLS/DASH streams on any site are detected |
| In-app help | Toolbar **"Browser extension"** button: load steps, resolved folder path, Copy path, open-folder buttons, live registration status |
| Store packages | `build\Package-Extensions.ps1` writes `build\dist\extensions\NovaDM-Chromium-<v>.zip` (MV3) and `NovaDM-Firefox-<v>.zip` (MV2); listing copy and screenshots are in `docs/store/` |
| Tools updater | Settings -> **Update video tools**: fetches the latest yt-dlp, verifies the release's published SHA-256, replaces the binary in place. Verified: 2026.10.26 -> 2026.11.23 |

**Build and install rule (the user relies on this to see what changed)**

Every change is delivered as a **clean install of a bumped version**: stop the app, uninstall the previous
version, delete any leftovers, install the new `NovaDM-Setup-<version>.exe`, then run `--verify` and the
browser tests. The version is bumped for every delivered build so the Windows app list and the
`NovaDM.exe` file version prove which build is running (`0.7.2.0` today).

**The extension is a separate version (0.4.0) and Chrome does not hot-reload it.** After installing a new
build, the already-loaded unpacked extension keeps running the OLD code until the browser restarts or the
card is reloaded in `chrome://extensions`. This cost a confusing round: 0.2.0 only observed downloads, so
"takeover does not work" was really "the old extension is still loaded".

**What works end to end**

- Segmented HTTP download with resume, adaptive segment scaling, speed limit, queue, SQLite history.
- Media download through `yt-dlp` + FFmpeg (quality picker, audio-only, merge), including YouTube, X, Instagram, Facebook, TikTok, Vimeo, Reddit via a pasted or copied link.
- Clipboard detection with the floating prompt.
- **Generic capture** on any site: `webRequest` observation collects `.m3u8`/`.mpd`/`.mp4` per tab; `downloads.onCreated` takes a browser download over (asks NovaDM first, and leaves the browser download alone when the app is not running).
- A failed analyze reports the real reason (exit code + last yt-dlp line) and writes the full output to `%LOCALAPPDATA%\NovaDM\logs\media-tools.log`.
- Optional code signing in the build (`-PfxPath` / `-CertificateThumbprint`), using `Set-AuthenticodeSignature` so no Windows SDK is required.

**Verified on the machine (not just "it compiles")**

| Area | Evidence |
|---|---|
| Native host registration | `--verify` = 17 passed, 0 failed; `--status --json` shows chrome/edge/firefox Registered |
| Chromium | Chrome for Testing 158: real pointer move showed the button, click returned `Sent to NovaDM` |
| Opera 140 | same extension, same result |
| Firefox 161 | temporary add-on via geckodriver + Marionette: button shown, click returned `Sent to NovaDM` (after the XPI packaging fix) |
| **Download takeover** | started a 10 MB download in Chrome: browser saved **0 files**, NovaDM's prompt showed `Download this file - 10Mb.dat - proof.ovh.net` |
| **Media detection** | on todaytvseries1.com the sniffer recorded the page's media and the badge showed `1` |
| In-app extension window | driven by UI Automation: opens, resolves the installed folder, shows all three browsers Registered, closes |
| Installer | clean uninstall then install of every version, no leftovers, `--verify` 17/17 afterwards |
| IPC robustness | with a stalled client connected, `Health` still answers in 124 ms |

**The six things most likely to bite the next person**

1. **Do not run NovaDM elevated while testing the browser.** A high-integrity pipe rejects the browser host (`UnauthorizedAccessException` → the button reports `request_failed`).
2. **The extension must be loaded from the installed folder** (`{app}\BrowserExtension\Chromium`). A copy elsewhere has no `key`, gets a different extension ID, and the host refuses it.
3. **Chrome 137+ and Edge block `--load-extension`**; only Chrome for Testing or a manual "Load unpacked" works.
4. **Never build an XPI with `ZipFile.CreateFromDirectory`** - it writes `content\overlay.js` with a backslash and Firefox silently never runs the content script.
5. **An MV3 listener must be attached synchronously during start-up.** One attached after an `await` never sees the event; that is why takeover initially did nothing.
6. **A running browser caches the native-messaging allow-list.** Re-running `--register` while Edge or Chrome is open does not affect that session: the browser keeps the list it read at start-up and answers "Access to the specified native messaging host is forbidden" for an id the manifest already lists. Always fully quit the browser (`Get-Process msedge | Stop-Process`) and reopen it after registering or after adding a store id. This cost a debugging round the day the Edge store listing went live - the manifest was rewritten at 22:36 while the Edge session had started at 21:58, so the 22:48 test still saw the old list.

**Open work, in priority order**

1. **Ad-heavy pages pollute detection.** todaytvseries1.com opened an ad tab and the only capture was the ad's intro `.mp4`. The overlay therefore only auto-sends manifests (`.m3u8`/`.mpd`); everything else goes through the popup list, which is honest but needs a better ranking (size, duration, whether a `<video>` consumed it).
2. **DRM and obfuscated players** cannot be captured at all; detect that case and say so instead of showing nothing.
3. **Probe payload size** - `-J` returns every caption track (~30 MB measured), slow on a weak link and a risk for the 45 s dialog timeout.
4. Remaining IPC/UX items: D2 (exit/logout crash chain), D3 (`AddUrl` still opens a modal dialog and always times out for the extension), and the `desktop_timeout` label should say "NovaDM is not running".
5. IDM parity features: scheduler/queues/priorities, per-host and per-download limits, proxy and HTTP auth, playlists, checksums, FTP.



---

## 1. Project goal

Build a modern, high-performance **Windows desktop download manager** in C# / .NET 10 that replicates and improves on **Internet Download Manager (IDM)**:

- Multi-threaded segmented HTTP downloads (up to 16 segments) with pause / resume / speed limit, surviving app restarts.
- Video and stream downloading (YouTube and similar sites, HLS / DASH) through **yt-dlp** and **FFmpeg**, with resolution selection.
- A Windows 11 Fluent UI (WPF-UI) with dark and light mode, category sidebar, toolbar and a detailed download grid with segmented progress bars.
- System tray integration, clipboard link detection and a floating "Download this video" popup.
- A cross-browser extension (Chrome, Edge, Opera, Firefox; Manifest V3) that intercepts browser downloads, sniffs media streams, injects a "Download this video" overlay and talks to the desktop app through Native Messaging.

**Naming:** the Visual Studio project / GitHub repo is "SmartDownloadManager". All code uses the root namespace **`NovaDM`**. If your VS project uses a different root namespace, rename it or adjust the `x:Class` attributes in XAML.

---

## 2. Tech stack

| Item | Value |
|---|---|
| Framework | .NET 10, WPF, `net10.0-windows`, C# latest, `Nullable` and `ImplicitUsings` enabled |
| UI library | **WPF-UI (Lepoco) 4.x**: `Wpf.Ui.Controls.FluentWindow`, `ui:Button`, `ui:TextBox`, `ui:SymbolIcon`, `ui:ToggleSwitch`, `ui:ProgressRing`, `Wpf.Ui.Appearance.ApplicationThemeManager` |
| Database | `Microsoft.Data.Sqlite` (WAL mode), file `%LOCALAPPDATA%\NovaDM\downloads.db` |
| Tray | `Hardcodet.NotifyIcon.Wpf` (`Hardcodet.Wpf.TaskbarNotification.TaskbarIcon`) |
| External tools | `Tools\yt-dlp.exe` and `Tools\ffmpeg.exe` in the project, set to "Copy if newer" |
| MVVM toolkit | **None.** Code-behind plus `DownloadCoordinator` service (see rules) |
| Other NuGet | None. JSON uses `System.Text.Json`; process handling uses `System.Diagnostics` |

---

## 3. Current architecture

```
                        +----------------------------------------------+
                        |  WPF UI layer                                |
                        |  MainWindow  AddDownloadWindow  SettingsWindow|
                        |  FloatingPopupWindow  SegmentedProgressBar   |
                        +--------------------+-------------------------+
                                             |
        +------------------------------------v-----------------------------------+
        |  Services layer                                                         |
        |  DownloadCoordinator  (single entry point for the UI)                   |
        |  LinkPromptService <- ClipboardMonitor      TrayService  ThemeService   |
        +---------------+-----------------------------------+---------------------+
                        |                                   |
        +---------------v--------------+     +--------------v------------------+
        |  Engine (direct HTTP files)  |     |  Media (video and streams)      |
        |  DownloadManager (queue)     |     |  YtDlpService  FfmpegService    |
        |  DownloadJob (worker pool)   |     |  ProcessRunner  ToolLocator     |
        |  RateLimiter  HttpSupport    |     +---------------------------------+
        +---------------+--------------+
                        |
        +---------------v--------------+
        |  Data: DownloadRepository    |   SQLite: downloads, segments, settings
        +------------------------------+
```

### Key design decisions

1. **One list, two engines.** Both direct files and video jobs are `DownloadItem` rows in the same `ObservableCollection` (`DownloadManager.Downloads`). `DownloadCoordinator` decides who runs an item: media items are those with a saved `MediaJobSpec`; everything else goes to `DownloadManager`.
2. **Media job parameters live in the `settings` table** under the key `media:{downloadId}` (JSON `MediaJobSpec`: url, maxHeight, audioOnly, audioFormat). This avoided a schema change. An empty string means "deleted".
3. **Adaptive segmented downloader.** `DownloadJob` plans segments (min 512 KB each, max 16), then runs a worker pool over a segment queue. A shared concurrency ceiling shrinks when the server shows per-IP connection limits (HTTP 429/503, connection refused/reset, or a timeout before any byte arrives); surviving workers absorb the requeued segments. The lowered ceiling is saved to `DownloadItem.MaxSegments` so resumes start at the number the server accepted.
4. **Resume safety.** On resume the engine trusts `min(bytes on disk, bytes confirmed in SQLite)` per segment, uses `If-Range` with the ETag, and restarts if size / range support / ETag changed. Chunks are written to `<file>.novadm\NN.part`, merged to `<file>.merge`, size-verified, then moved atomically.
5. **Probe with `GET Range: bytes=0-0`** (not HEAD), because many servers reject HEAD.
6. **Threading model.** Workers raise `PropertyChanged` from thread-pool threads; WPF bindings marshal these automatically. `ObservableCollection` is only modified on the UI thread (`DownloadManager.RunOnUi`). Hot path `DownloadSegment.AddBytes` uses `Interlocked` and raises **no** notifications; `DownloadJob.MonitorAsync` publishes progress every 500 ms and checkpoints SQLite every ~2 s.
7. **Shutdown semantics.** App starts with `ShutdownMode.OnExplicitShutdown`; closing the window hides it to the tray (setting `close_to_tray`). "Exit" in the tray runs `MainWindow.ExitAsync` -> `DownloadCoordinator.ShutdownAsync` (cancels jobs: HTTP jobs saved as `Queued`, media jobs as `Paused`). On startup interrupted items come back as `Paused` (`autoResumeInterrupted: false`).
8. **Link detection pipeline.** `ClipboardMonitor` (message-only `HwndSource` + `AddClipboardFormatListener`, no polling) -> `LinkPromptService` -> `UrlClassifier` -> (for video pages: yt-dlp probe first, popup only when the link is confirmed downloadable) -> `FloatingPopupWindow`. The same service exposes `PromptAsync(..., force: true)` as the entry point for the future browser extension.

### Settings keys (SQLite `settings` table)

`speed_limit` (bytes/s), `max_concurrent`, `default_segments`, `download_dir`, `theme` (`dark`/`light`), `close_to_tray`, `notify_complete`, `monitor_clipboard`, `media:{id}`.

### Database schema

```sql
downloads(id INTEGER PK AUTOINCREMENT, url, file_name, save_dir, total_bytes, downloaded_bytes, status,
          supports_ranges, max_segments, etag, last_modified, referer, cookie, user_agent,
          error_message, date_added, date_completed)
segments(download_id, idx, start_byte, end_byte, downloaded_bytes, PRIMARY KEY(download_id, idx))
settings(key PRIMARY KEY, value)
```

---

## 4. Implementation status by phase

| Phase | Scope | Status |
|---|---|---|
| 1 | HTTP engine, SQLite state manager | **Done**, compiled and tested (multi-segment download, resume) |
| 1.1 | Per-IP connection limit handling (adaptive pool, Retry-After, probe retries) | **Delivered**, project compiles. Not re-verified against `proof.ovh.net` that originally stalled at 25% with 8 segments |
| 2 | yt-dlp / FFmpeg wrapper (probe, progress, merge) | **Done**, live-tested (YouTube probe: title, duration, 49 formats, 2160p to 144p; download works) |
| 3A | Fluent shell, dark/light toggle, sidebar, toolbar, grid, segmented progress, Add URL + quality picker, settings, tray, video downloads in the grid | **Done**, compiled and running |
| 3B | Clipboard monitor, floating popup, tray "Monitor clipboard" toggle | **Completed and Verified** |
| 4A | Single-instance named pipe and desktop IPC | **Complete** |
| 4B | NativeHost, browser manifests, registration, and browser extensions | **Complete for capture** - host + registration + in-page button verified on Chromium and Opera; Firefox add-on loads but its content script does not run yet |
| 4C | Architecture hardening, in-page overlay, Windows installer | **Sprints 1-3 done** (N1/N2 registration, installer + slim variant, overlay + IPC hardening). Still open: D2, D3, Firefox content script, takeover, sniffing |

### Implemented features

- Segmented HTTP download, up to 16 segments, adaptive concurrency, retries with backoff (6 per segment, budget resets on progress), 30 s read-stall detection, 20 s header timeout.
- Pause / Resume / Stop (Stop and Pause both keep partial data; only the shown status differs), Delete (optionally with files), queue with `MaxConcurrentDownloads`.
- Global speed limiter (token bucket, live adjustable) for HTTP downloads; `--limit-rate` per yt-dlp process.
- Persistent history, queue and byte-range state in SQLite; downloads survive restarts.
- Auto file naming from `Content-Disposition` / URL, safe-name sanitizing, unique names (`name (1).ext`).
- yt-dlp: metadata and format probe, resolution picker (`bv*[height<=H]+ba/b[height<=H]/b`), audio-only (mp3 / m4a), live progress via `--progress-template`, overall percent across video + audio streams, merge/post-process stage detection, final path via `--print after_move:`.
- FFmpeg: HLS / DASH / direct stream copy with progress (`-progress pipe:1`), video + audio merge, safe temp-file-then-move output.
- UI: Windows 11 Fluent (Mica), dark/light toggle (persisted), category sidebar (All, Video, Music, Documents, Compressed, Programs), toolbar (Add URL, Resume, Pause, Stop, Delete, Settings, search), data grid (file name + icon, size, status, segmented progress bar, rate, time left), context menu (open file / folder, copy link, resume, pause, delete), Delete key, double-click to open.
- Add URL dialog: debounced auto-analysis, direct vs. video detection, quality list with size estimates, folder picker, connection count, "Download now / later".
- Settings dialog: folder, connections, simultaneous downloads, speed limit, tray behaviour, notifications, clipboard watching.
- Tray: minimize / close to tray, context menu (Open, Add URL, Pause all, Monitor clipboard, Exit), balloon notifications on completion / failure, live tooltip speed.
- Clipboard monitoring and floating popup (Download / Options / dismiss, auto-close, never steals focus, duplicate and self-copy suppression).

### Pending features

**Phase 4B (browser integration)**
- `NovaDM.NativeHost` console project (stdio native messaging protocol) forwarding JSON to the app's pipe.
- Registry registration of the native host for Chrome, Edge, Opera (Chromium) and Firefox, with generated host manifest JSON.
- MV3 extension: intercept browser downloads, media sniffing, floating overlay button on pages, popup UI, cookie / referer / user-agent forwarding.

**Planned after Phase 4**
- Download scheduler and queues with priorities; "shut down / sleep when done".
- Per-category default folders; batch / site grabber; playlist support (currently a playlist link is rejected with a message).
- Proxy and authentication settings, FTP, checksum verification.
- Real app icon (.ico) and installer; start with Windows; update checker; yt-dlp self-update UI (`YtDlpService.UpdateAsync` already exists).
- Localization (Arabic support is a reasonable first target), accessibility pass, unit tests, CI.

### Phase 4A

**Status:** Complete

**Completed**

**Milestone 1:**
- IPC contracts
- Frame codec
- Serialization

**Milestone 2:**
- Single-instance mutex
- Secondary-instance rejection

**Milestone 3:**
- `PipeSecurity`
- `NamedPipeServer`
- `NamedPipeClient`

**Milestone 4:**
- `IpcApplicationBridge`
- `PipeRequestDispatcher`

Dispatches `Activate`, `Health`, and `AddUrl` through the application bridge.

**Milestone 5:**
- Primary-instance named-pipe server startup
- Secondary-instance IPC handoff
- Startup readiness and shutdown cleanup

The primary instance hosts the named-pipe transport. Secondary launches forward `Activate` or `AddUrl` requests and exit. NativeHost, browser integration, cookies, and registry changes remain deferred.

**Milestone 6:**
- Dispatcher-safe UI activation and AddUrl routing
- Activation restores the main window from minimized and tray-hidden states
- Direct download and media URLs route through the existing Add URL dialog
- Duplicate Add URL dialog requests are ignored while a dialog is open
- IPC activation and AddUrl operations are fully awaited through the WPF dispatcher

**Milestone 7:**
- Graceful, idempotent IPC shutdown through `NamedPipeServer.StopAsync` / `DisposeAsync`
- New pipe connections are rejected once shutdown begins
- Active pipe waits, frame operations, and application handlers receive cancellation
- Application shutdown awaits pipe disposal before releasing `InstanceMutex`
- Normal tray Exit, session ending, and startup-failure cleanup use the same IPC shutdown path
- Existing close-to-tray, download shutdown, and clipboard monitoring behavior is preserved

**Verified:**
- Builds successfully
- IPC request dispatch builds successfully
- Primary and secondary startup integration builds successfully
- Existing download pipeline unaffected
- Tray integration unaffected
- Single-instance behavior verified manually
- IPC UI routing implementation builds successfully
- Manual verification remains required for minimized/tray activation, direct/media URL routing, and duplicate dialog suppression
- Graceful IPC shutdown implementation builds successfully
- Manual verification remains required for active IPC cancellation and mutex release during exit

**Milestone 8: Phase 4A validation and hardening:**
- Reviewed IPC contracts, framing, serialization, request dispatch, named-pipe client/server lifecycle, startup handoff, shutdown cleanup, timeout behavior, and mutex ownership.
- Confirmed frame and message size limits, protocol/version checks, request ID requirements, HTTP/HTTPS URL validation, sanitized dispatcher failures, cancellation propagation, and bounded secondary connection retries.
- Hardened `NamedPipeServer` so it rejects startup after shutdown begins.
- Hardened secondary startup handoff so it rejects mismatched response IDs instead of accepting an unrelated response.
- No changes were required to download persistence, resume behavior, tray behavior, or clipboard monitoring.

**Phase 4A validation report:**
- Build: passed after Milestone 8 changes.
- Previously verified manually: large media completion, persistence and resume across restart, single-instance behavior, tray activation, IPC startup, UI activation, URL routing, and named-pipe communication.
- Residual manual checks: stop the application while a secondary IPC request is active, confirm the request is cancelled or fails cleanly, confirm a new secondary launch can acquire the mutex after exit, and confirm tray/clipboard behavior remains available after normal startup and shutdown cycles.
- Deferred by scope: NativeHost, browser integration, cookie handling, and registry changes.

Phase 4A is complete for the implemented desktop IPC and single-instance scope.

### Phase 4B

**Status:** In Progress

**Milestone 1: NativeHost Foundation — Complete**
- Added the standalone `NovaDM.NativeHost` .NET 10 console project.
- Added versioned browser native-messaging request and response contracts.
- Added bounded 4-byte little-endian stdin/stdout framing.
- Added JSON validation for protocol version, request IDs, message types, and HTTP/HTTPS AddUrl values.
- No desktop IPC, browser manifests, registry registration, browser extension, cookie forwarding, or download interception was added in this milestone.

**Verified:**
- Full solution build succeeds.
- NativeHost source diagnostics are clean.

**Milestone 2: NativeHost to NovaDM IPC Bridge — Complete**
- Reused the Phase 4A `NamedPipeClient`, frame codec, contracts, serializer, and pipe names.
- Forwarded `Health`, `Activate`, and `AddUrl` through the existing desktop IPC layer.
- Handled `Hello` locally and returned sanitized timeout and desktop-unavailable responses.

**Milestone 3: Browser Manifest and Registration Foundation — Corrected in Phase 4C Sprint 1**
- Added manifest generation for Chromium `allowed_origins` and Firefox `allowed_extensions`.
- Added explicit per-user `HKCU` registration and unregistration for Chrome, Edge, Opera, and Firefox.
- Kept registration side-effect-free until explicitly invoked; no elevation or system-wide installation is used.
- **Correction (Phase 4C Sprint 1):** the code above was a library with **no entry point** — `Main()` took no
  arguments and nothing called the registration types, so the feature was unreachable. The only manifests that
  existed were hand-written `*.template.json` files containing a placeholder origin
  (`REPLACE_WITH_CHROMIUM_EXTENSION_ID`) and a path escaped twice, so the decoded value contained doubled
  separators. Chrome therefore reported "Specified native messaging host not found".
  Phase 4C Sprint 1 added the CLI, made manifest generation the only writer, and added a verification gate.
  See "Phase 4C Sprint 1" below.

**Milestone 4: Chromium Extension Foundation — Complete**
- Added a shared Manifest V3 extension foundation for Chrome, Edge, and Opera.
- Added service-worker initialization for the NativeHost connection.
- Added basic Hello and Health requests.
- Added a basic Open NovaDM context-menu foundation.
- Added a basic popup UI with Hello and Health actions.
- Added placeholder SVG icons.
- Deliberately excluded download interception, media detection, cookie forwarding, authentication, URL capture, and download routing.

**Verified:**
- Full .NET solution build succeeds after Milestone 4.
- Manifest JSON parsed successfully and all referenced assets exist.
- JavaScript syntax validation was not run because Node.js is unavailable in the build environment.

**Milestone 5: Firefox Extension Foundation — Complete**
- Added a Firefox manifest foundation using `allowed_extensions` and the Firefox `browser` API namespace.
- Added a Firefox background script with NativeHost initialization and a basic context-menu Hello action.
- Added a Firefox popup UI with shared Hello and Health actions.
- Added a Firefox native messaging connection layer matching the Chromium request shape.
- Added placeholder SVG icons.
- Deliberately excluded download interception, media detection, cookie forwarding, authentication, URL capture, and download routing.

**Verified:**
- Full .NET solution build succeeds after Milestone 5.
- Firefox manifest JSON parsed successfully and all referenced assets exist.
- Firefox scripts use compatible classic loading for the Manifest V2 background and popup foundation.

**Download Interception 1: Observe and Approve — Complete**
- Added browser download creation observation for Chrome, Edge, Opera, and Firefox.
- Normalized HTTP(S) download metadata to URL, filename, browser, and browser download ID.
- Added explicit popup actions: `Send to NovaDM` and `Ignore`.
- Approved downloads send `AddUrl` through the existing NativeHost-to-IPC-to-NovaDM path.
- Browser downloads are never canceled or modified.
- Media detection, cookie forwarding, authentication, URL capture, and automatic routing remain deferred.

**Verified:**
- Chromium and Firefox manifest JSON and interception asset references validated successfully.
- Full .NET solution build succeeds after Download Interception 1.

**Remaining Milestones:**
- Later browser integration work: media detection and security-reviewed cookie forwarding.
- Phase 4C (architecture hardening) still open: D1 (pipe fault kills IPC), D2 (exit/logoff crash chain),
  D3 (AddUrl acknowledges only after a modal dialog), B2 (MV3 worker loses pending downloads), B3 (no
  request/response correlation), B4 (native messaging never rejects on disconnect).

---

### Phase 4C Sprint 1: Native messaging host registration (N1 + N2) — Complete

**Status:** Complete and verified on this machine (Chrome 158, Edge 158; Firefox not installed).

**The problem this fixed**

`NovaDM.NativeHost.exe --register` did not exist. Registration was a library with no caller, so
`HKCU\Software\Google\Chrome\NativeMessagingHosts\com.novadm.nativehost` was never created and Chrome
reported *"Specified native messaging host not found"*. The only manifests available were
`*.template.json` files with a placeholder extension id and a double-escaped host path.

**What exists now**

The host executable is a CLI. With no command it speaks the native messaging protocol on stdin/stdout
exactly as before; browsers launch it that way.

| Command | Purpose |
|---|---|
| `--register` | Generate the manifest for each browser and write the per-user `HKCU` key. Idempotent. |
| `--unregister` | Remove the registry keys (and the generated manifests). Idempotent. |
| `--status` | Report what each browser would find right now: `NotRegistered`, `ManifestMissing`, `ManifestInvalid`, `HostPathMissing`, `Stale`, `Registered`. |
| `--verify` | Pass/fail gate. Re-reads every manifest from disk, re-reads every registry value the way the browser does, and launches the host in stdio mode to prove it answers. Exits `4` on any failure. |

Options: `--browsers chrome,edge,opera,firefox`, `--extension-id`, `--firefox-id`, `--host-exe`,
`--output`, `--json`, `--quiet`, `--skip-handshake`, `--keep-manifests`, and `--registry-root`
(testing only: redirects registration under an HKCU subkey so tests never touch real browser keys).
Exit codes: `0` success, `2` usage, `3` precondition, `4` verification/registration failure, `5` unexpected.

**Layout**

| Item | Location |
|---|---|
| Host executable | `%LOCALAPPDATA%\NovaDM\NativeHost\NovaDM.NativeHost.exe` (self-contained) |
| Generated manifests | `%LOCALAPPDATA%\NovaDM\NativeHost\com.novadm.nativehost.<browser>.json` |
| Registry (Chrome) | `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.novadm.nativehost` |
| Registry (Edge) | `HKCU\Software\Microsoft\Edge\NativeMessagingHosts\com.novadm.nativehost` |
| Registry (Opera) | `HKCU\Software\Opera Software\Opera Stable\NativeMessagingHosts\com.novadm.nativehost` |
| Registry (Firefox) | `HKCU\Software\Mozilla\NativeMessagingHosts\com.novadm.nativehost` |

Each registry key's default value is the absolute path of the generated manifest.

**Publishing and registering**

```
dotnet publish NovaDM.NativeHost/NovaDM.NativeHost.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=false -o "%LOCALAPPDATA%\NovaDM\NativeHost"

"%LOCALAPPDATA%\NovaDM\NativeHost\NovaDM.NativeHost.exe" --register
"%LOCALAPPDATA%\NovaDM\NativeHost\NovaDM.NativeHost.exe" --verify
```

**The Chromium extension id is pinned**

`BrowserExtension/Chromium/manifest.json` now carries a `key`, so an unpacked load gets a stable id on
every machine instead of a path-derived one:

`aabmcjpnkjpibbpdfkagnojbjjhiklcc`

That ID is hard-coded in `BrowserIntegrationDefaults.ChromiumExtensionId` and is what
`allowed_origins` declares. Derivation: SHA-256 of the DER `SubjectPublicKeyInfo` of that `key`, first
16 bytes, each nibble mapped to `'a' + nibble`. **The manifest `key` is the source of truth**: rotating it
requires re-deriving the constant, or Chromium will refuse to launch the host. Use `--extension-id` to
override for a one-off test.

Because the id changed from the previous path-derived one, **an already-loaded unpacked extension must be
reloaded once** (`chrome://extensions` -> Reload) so it adopts the pinned id.

**Rules that must not regress**

- Manifests are **generated**, never hand-written or checked in. `NativeHostManifestBuilder` is the only writer.
- The host path is passed to the JSON writer exactly once; nothing pre-escapes it.
- Wildcard identities (`*`) and non-`a`-`p` id shapes are rejected before anything is written.
- Host mode must stay the default for any argument that is not an explicit management command: Chromium
  passes the caller origin and `--parent-window=<handle>`, and Firefox appends the extension id.
- `--register` never registers a path that does not exist, and never falls back to `dotnet.exe`.

**Verification performed (2026-11-26)**

- `--verify` -> `17 passed, 0 failed` on the real registration (Chrome, Edge, Firefox).
- Registry keys exist exactly where Chrome looks; each default value resolves to an existing manifest.
- Generated path round-trips exactly: the JSON escapes each separator once, and the decoded value equals
  the real executable path (the defect being fixed produced 40 backslashes for 10 separators).
- Negative paths: hand-edited identity -> `Stale` and `--verify` exits 4; manifest pointing at a missing
  executable -> `HostPathMissing`; registry pointing at a deleted manifest -> `ManifestMissing`;
  `--register --extension-id '*'` -> exit 3; `--unregister` twice -> exit 0 twice.
- Host mode accepts every browser launch shape (origin + `--parent-window`, bare id, Firefox gecko id,
  no arguments) and answers `Hello` with the request id echoed.
- Registration is byte-identical across repeated runs.
- **End-to-end through a real Chrome:** Chrome for Testing 158.0.8127.88 loaded
  `BrowserExtension/Chromium`, adopted the pinned id `aabmcjpnkjpibbpdfkagnojbjjhiklcc` (proving the
  `key` -> id derivation and that `allowed_origins` matches), and `chrome.runtime.connectNative` from the
  extension's service worker returned:
  - `Hello` -> `{ success: true, requestId: <echoed>, payload: { protocolVersion: 1 } }`
  - `Health` -> `{ success: true, payload: { ready: true } }`
  `Health` is answered by the desktop app, so that reply proves the whole path:
  Chrome -> extension -> `NovaDM.NativeHost.exe` -> named pipe -> NovaDM. Chrome only launches the host when
  the calling origin appears in `allowed_origins`, so the origin check is proven by Chrome itself.

**Browser-side limitation to be aware of**

Chrome 137+ removed the `--load-extension` switch from branded builds; `chrome.dll` contains
`--load-extension is not allowed in Google Chrome, ignoring` and there is no feature flag that re-enables it.
The same restriction applies to Edge 158. To reproduce the end-to-end check, use Chrome for Testing
(`https://storage.googleapis.com/chrome-for-testing-public/<version>/win64/chrome-win64.zip`):

```
chrome.exe --user-data-dir=<temp> --load-extension="<repo>\BrowserExtension\Chromium" ^
           --remote-debugging-port=9300 --no-first-run --headless=new about:blank
```

Then call `chrome.runtime.connectNative("com.novadm.nativehost")` from the extension target over CDP.
For the user's normal Chrome, load the extension once through `chrome://extensions` -> *Load unpacked* ->
`BrowserExtension\Chromium`, **restart Chrome** so it re-reads the registry, then use the popup's
Hello/Health and "Send to NovaDM".

---

### Phase 4C Sprint 2: Windows installer (Inno Setup) — Complete

**Status:** Complete and verified by install, upgrade-over-install, silent uninstall and leftover checks.

**Build**

```
powershell -ExecutionPolicy Bypass -File build\Build-Installer.ps1
```

Produces `build\dist\NovaDM-Setup-<version>.exe` (~150 MB). The script publishes the app and the native
host, generates the icon when missing, runs ISCC, and prints the artifact's SHA-256. It resolves a usable
dotnet SDK by probing `--list-sdks`, so a damaged machine-wide SDK does not stop the build.

| File | Purpose |
|---|---|
| `build\Build-Installer.ps1` | One-command build: publish app + host, then compile the installer. |
| `build\NovaDM.iss` | Inno Setup 6 script: files, shortcuts, autostart, host registration, uninstall. |
| `build\Generate-Icon.ps1` | Writes `SmartDownloadManager\Assets\NovaDM.ico` (16 to 256, DIB frames) from the same geometry `IconFactory` draws at runtime. |
| `SmartDownloadManager\Assets\NovaDM.ico` | Generated icon, referenced by `<ApplicationIcon>`. |

**What the installer does**

- Per-user install to `%LOCALAPPDATA%\Programs\NovaDM`. No elevation: the browser integration is HKCU-only, so an all-users install would register the host for the installing user alone.
- Installs the app (self-contained, 64-bit), `Tools\yt-dlp.exe` and `Tools\ffmpeg.exe`, the native host under `{app}\NativeHost`, and the extension sources under `{app}\BrowserExtension` for the one-time "Load unpacked" step.
- Runs `NovaDM.NativeHost.exe --register --host-exe … --output "{app}\NativeHost"`, which writes the three manifests and the Chrome/Edge/Firefox keys.
- Optional Start-with-Windows (`HKCU\…\Run`), Start-menu and desktop shortcuts, standard uninstall entry.
- Uninstall runs `--unregister`, removes files, then asks whether to delete `%LOCALAPPDATA%\NovaDM` (default **No**). Downloaded files are never touched. A post-uninstall backstop re-deletes `{app}\NativeHost`, because a host process still releasing its image can make Inno skip it.

**A rule you must know: integrity levels**

A named pipe created by an elevated NovaDM carries a High mandatory label, and a browser's native
messaging host runs at Medium, so the host is denied access (`UnauthorizedAccessException`) and the
extension reports `request_failed`. **NovaDM and the browser must run at the same integrity level.**
Launch NovaDM normally (Start menu or Explorer); never start it from an elevated shell while testing the
browser integration. This caused a long false negative during Sprint 2 testing.

**Known reliability gap (scheduled for Phase 4C)**

The desktop pipe server accepts one connection at a time and has no read timeout (review items D1/D5). A
browser host killed mid-frame leaves the loop blocked, after which every later request times out until
NovaDM restarts. Observed directly: `Health` returning `{ready:true}` repeatedly, then
`TaskCanceledException` in `PipeFrameCodec.ReadExactlyAsync` once a stale connection was left behind.
Restarting the app clears it. Fixing it is D1 (contain per-client faults) plus D5 (per-connection read
timeout, concurrent accept).

**How to verify a build**

1. `"%LOCALAPPDATA%\Programs\NovaDM\NativeHost\NovaDM.NativeHost.exe" --verify` → expects `17 passed, 0 failed`.
2. Launch NovaDM from the Start menu (not elevated), load `{app}\BrowserExtension\Chromium` via `chrome://extensions` → *Load unpacked*, then restart the browser.
3. The popup's **Check health** should succeed. To test without that manual step, use Chrome for Testing, because Chrome 137+ blocks `--load-extension`:

```
chrome.exe --user-data-dir=<temp> --load-extension="{app}\BrowserExtension\Chromium" ^
           --remote-debugging-port=9300 --no-first-run --headless=new about:blank
```

then call `chrome.runtime.connectNative("com.novadm.nativehost")` from the extension's service worker over CDP.

---

### Phase 4C Sprint 3: In-page download overlay + IPC hardening — Complete

**What the browser now does**

A floating "Download with NovaDM" button appears over any `<video>` on YouTube, X/Twitter, Instagram,
Facebook, TikTok, Vimeo and Reddit (declared in `content_scripts` + `host_permissions`). Clicking it sends
the **page URL** — never the element's `src` — to the app, which shows its own floating prompt with the
resolved title and a one-click download. The page URL is what matters: on those sites the `<video>` is a
MediaSource blob or a signed, short-lived CDN URL, and `yt-dlp` resolves the page.

| Piece | Detail |
|---|---|
| `content/overlay.js` | One shadow-DOM button in a fixed layer, shown through a delegated `pointerover`. Falls back to **geometry hit-testing** because a poster or play-button div usually sits over the `<video>`. Rebuilds itself when the SPA replaces `document.body` (an `isConnected` check) — without that the button dies for the rest of the session after YouTube re-renders. Sets `<html data-novadm-overlay="loaded|hover|error:...">` for support. |
| New IPC message `PromptUrl` / native `Prompt` | Fast, non-modal, answered immediately: the overlay must never open a dialog or wait on a `yt-dlp` probe. |
| `nativeMessaging.js` (both browsers) | Rewritten: one port, one listener, a pending map keyed by `requestId`, and every request settles exactly once (reply, 15 s timeout, disconnect, or postMessage failure). |

**Bugs fixed on the way (all pre-existing)**

1. **IPC payloads were deserialized with default JSON options.** The wire format is camelCase and the
   defaults are case-sensitive, so `url` never bound to `Url` and every payload arrived empty. This is why
   `AddUrl` never worked ("The AddUrl payload must contain a URL."). `PipeMessageSerializer` now exposes its
   options and the dispatcher uses them.
2. **The pipe server was serial with no read timeout.** A browser host killed mid-frame blocked the single
   accept loop forever and every later request timed out until the app restarted (measured repeatedly).
   Each connection is now served on its own task (bounded to 8), with a 15 s per-request timeout and
   per-client failure containment. Regression test: with a client connected and never writing, a Health
   request still answers in **124 ms**.
3. **The content script never recovered after `document.body` was replaced** (see above).
4. **Duplicate `contextMenus.create` on update** (Chromium) now removes first.
5. **The Firefox background aborted at load** — `importScripts` is worker-only and an MV2 background page is
   a document. Scripts are now listed in `background.scripts`, and the manifest uses
   `browser_specific_settings` instead of the deprecated `applications` key.

**Verified**

| Browser | Method | Result |
|---|---|---|
| Chromium (Chrome for Testing 158) | fixture page on a matched origin, real pointer move, real click | **PASS** — button shown, click returned `Sent to NovaDM` |
| Opera 140 | same extension over CDP | **PASS** — same result |
| Chrome (installed build) | `Prompt` round trip through the installed host and app | **PASS** |
| Firefox 161 | geckodriver + Marionette temporary add-on | **Not verified** — the add-on installed as `novadm@example.com`, but `data-novadm-overlay` stayed `null`, so the content script did not run on the fixture. Next task. |

**A `desktop_timeout` label on the button means the desktop app was not running** — the host's pipe connect
is 2 s. It should become an explicit "NovaDM is not running" message.

**Verification harness** (kept outside the repo, in the DSH workspace): `novadm-overlay-page.js` (fixture
server), `novadm-overlay-test.js` (hover + click assertion), `novadm-prompt-test.js` (Prompt path through
the service worker), `novadm-firefox-test.ps1` (geckodriver). The fixture is served on `http://localhost`
with a test-only manifest copy that adds that match; the product manifest stays https-only.

---



## 5. Files and classes

Root namespace `NovaDM`; folder name = sub-namespace (`NovaDM.Engine`, `NovaDM.Media`, ...).

### App shell
| File | Contents |
|---|---|
| `App.xaml`, `App.xaml.cs` | Theme + controls dictionaries, `ShutdownMode=OnExplicitShutdown`, **no StartupUri**. `OnStartup` creates `DownloadCoordinator`, initializes it, applies saved theme, shows `NovaDM.MainWindow` (fully qualified because `Application.MainWindow` is also a property name). `OnSessionEnding` shuts the coordinator down. |
| `MainWindow.xaml`, `.cs` | `FluentWindow`: toolbar, category `ListBox`, `DataGrid`, status bar. Owns `TrayService`, `LinkPromptService`, `ICollectionView` filter (category + search), status timer, close-to-tray logic. Public hooks: `ShowAddDialogAsync(string? url)`, `ShowFromTray()`, `ExitAsync()`. |

### Helpers
| File | Contents |
|---|---|
| `Helpers/AppPaths.cs` | `DataDirectory` (`%LOCALAPPDATA%\NovaDM`), `DefaultDownloadDirectory` |
| `Helpers/BrowserExtensionHelper.cs` | `FindExtensionRoot()` (installed and development layouts), `GetChromiumPath()`, `GetFirefoxPath()`, `OpenFolder(path)`, `ReadRegistrationAsync()` (runs the native host `--status --json`) |
| `Helpers/ByteFormat.cs` | `Size`, `Speed`, `Duration` formatting |
| `Helpers/FileNameHelper.cs` | `Sanitize`, `GetUniqueName(directory, name, isTakenByOthers)` |
| `Helpers/FileCategoryHelper.cs` | `FileCategory` enum (Other, Video, Music, Documents, Compressed, Programs), `FromFileName` |
| `Helpers/IconFactory.cs` | Draws the app / tray icon in code (`Create(size)`) |
| `Helpers/UrlClassifier.cs` | `UrlKind` enum (Invalid, DirectFile, MediaStream, MediaPage, Unknown), `Classify(url)`; known video hosts and direct-file extensions |

### Models
| File | Contents |
|---|---|
| `Models/ObservableBase.cs` | `INotifyPropertyChanged` base with `SetField` |
| `Models/DownloadStatus.cs` | Queued, Connecting, Downloading, Paused, Stopped, Merging, Completed, Error |
| `Models/DownloadSegment.cs` | One byte range; `AddBytes` / `SetDownloaded` (internal, interlocked), `RaiseProgressChanged` |
| `Models/DownloadItem.cs` | Persisted fields (Id, Url, SaveDirectory, SupportsRanges, MaxSegments, ETag, LastModified, Referer, Cookie, UserAgent, dates) + observable fields (FileName, TotalBytes, DownloadedBytes, Status, Speed, TimeLeft, ErrorMessage, Segments, **MediaPercent**) + computed (FullPath, TempDirectory, Category, ProgressPercent, IsActive, CanResume, SizeText, SpeedText, TimeLeftText). `ProgressPercent` prefers `MediaPercent` when it is >= 0. |

### Data
| File | Contents |
|---|---|
| `Data/DownloadRepository.cs` | All SQLite access: `InitializeAsync`, `LoadAllAsync`, `InsertAsync`, `SaveAsync` (item + segments in one transaction), `DeleteAsync`, `Get/SetSettingAsync`. Write lock via `SemaphoreSlim`. |

### Engine (direct HTTP)
| File | Contents |
|---|---|
| `Engine/RateLimiter.cs` | Shared token-bucket throttle |
| `Engine/HttpSupport.cs` | `ProbeResult`, `DownloadHttpException`, `HttpRequestFactory` (headers, Range, If-Range, Accept-Encoding: identity), `HttpProber` |
| `Engine/DownloadJob.cs` | One download: probe (with retries), plan segments, adaptive worker pool (`WorkerAsync`, `RegisterFailure`, `Classify`), progress monitor, merge, finish. Nested `ServerBusyException` carries Retry-After. |
| `Engine/DownloadManager.cs` | Queue, shared `HttpClient` (`SocketsHttpHandler`, HTTP/1.1, no auto-decompression, no cookie jar), settings load/save, `AddAsync`, `Start/Resume/Pause/Stop/PauseAll/DeleteAsync`, `ShutdownAsync`, `RegisterExternalAsync`, `Repository`, `DownloadFinished` event, `AddDownloadRequest` record |

### Media (yt-dlp / FFmpeg)
| File | Contents |
|---|---|
| `Media/ToolLocator.cs` | Finds `yt-dlp.exe` / `ffmpeg.exe` in `Tools\`, app dir, `%LOCALAPPDATA%\NovaDM\Tools`, then PATH |
| `Media/ProcessRunner.cs` | `RunAsync` (line-streaming, kills process tree on cancel), `RunCaptureAsync`, `CapturedOutput` |
| `Media/MediaModels.cs` | `MediaToolException`, `MediaNetworkOptions`, `MediaFormat`, `MediaInfo`, `MediaStage`, `MediaProgress`, `MediaDownloadRequest`, `MediaDownloadResult` |
| `Media/YtDlpService.cs` | `GetVersionAsync`, `UpdateAsync`, `ProbeAsync` (`-J --no-playlist --flat-playlist`), `DownloadAsync` with parsed progress |
| `Media/FfmpegService.cs` | `GetVersionAsync`, `DownloadStreamAsync` (stream copy), `MergeAsync` |

### Services
| File | Contents |
|---|---|
| `Services/DownloadCoordinator.cs` | **UI entry point.** Wraps `DownloadManager` + yt-dlp jobs; `AddAsync(AddDownloadResult)`, `Resume/Pause/Stop/PauseAll/DeleteAsync`, app settings properties (`DefaultDirectory`, `DefaultSegments`, `MaxConcurrentDownloads`, `SpeedLimitBytesPerSecond`, `DarkTheme`, `CloseToTray`, `NotifyOnComplete`, `MonitorClipboard`), `YtDlp`, `DownloadFinished`. Also defines `AddDownloadResult`, `MediaJobSpec`, `InlineProgress<T>`. |
| `Services/ThemeService.cs` | `IsDark`, `Apply(bool dark)` via `ApplicationThemeManager` |
| `Services/TrayService.cs` | `TaskbarIcon`, context menu, balloon, "Monitor clipboard" check item |
| `Services/ClipboardMonitor.cs` | `AddClipboardFormatListener` message-only window, retries clipboard read |
| `Services/LinkPromptService.cs` | Link detection to popup logic; `PromptAsync(url, referer, cookie, userAgent, force)`, `IgnoreOnce`, `Enabled` |

### UI pieces
| File | Contents |
|---|---|
| `Controls/SegmentedProgressBar.cs` | Custom `FrameworkElement`; binds to a `DownloadItem`, draws per-segment fill, status colours, repaints throttled to the UI thread |
| `Converters/FileGlyphConverter.cs` | `FileCategory` to Segoe Fluent Icons glyph |
| `Views/AddDownloadWindow.xaml/.cs` | Add URL dialog + `QualityOption` record; returns `AddDownloadResult` |
| `Views/SettingsWindow.xaml/.cs` | Settings dialog |
| `Views/FloatingPopupWindow.xaml/.cs` | Transparent, topmost, non-activating toast; events `DownloadClicked`, `OptionsClicked`; methods `SetBusy`, `ShowSuccess`, `ShowError`, `CloseAnimated` |

### Native host (`NovaDM.NativeHost`, namespace `NovaDM.NativeHost`)

| File | Contents |
|---|---|
| `Program.cs` | Entry point. No command -> host mode on stdin/stdout; otherwise dispatch to the management CLI. |
| `HostLoop.cs` | The stdio frame loop (4-byte little-endian length prefix, UTF-8 JSON) and per-request error mapping. Nothing but frames may reach stdout. |
| `NovaDmBridge.cs` | Answers `Hello` locally; forwards `Health` / `Activate` / `AddUrl` to the desktop named pipe. |
| `NativeMessageContracts.cs` | Versioned browser-facing request/response contracts and validation. |
| `Cli/HostInvocationParser.cs` | Command-line parsing. **Host mode is the default for anything that is not a management command**, because Chromium passes the caller origin and `--parent-window=<handle>` and Firefox appends the extension id. |
| `Cli/HostOptions.cs`, `Cli/ManagementRunner.cs` | Shared options, exit codes, `--help`, and the single place that resolves the host executable (never falls back to `dotnet.exe`). |
| `Cli/RegisterCommand.cs` | `--register`: generate manifests and write HKCU keys, then read both back. |
| `Cli/UnregisterCommand.cs` | `--unregister`: remove the registry keys and the generated manifests. Idempotent. |
| `Cli/StatusCommand.cs` | `--status`: what each browser would find (`NotRegistered`, `ManifestMissing`, `ManifestInvalid`, `HostPathMissing`, `Stale`, `Registered`). |
| `Cli/VerifyCommand.cs` | `--verify`: pass/fail gate; re-reads manifests and registry values independently and launches the host to prove the protocol. |
| `Cli/ConsoleReporter.cs` | Human and `--json` output. Never used in host mode. |
| `BrowserIntegrationDefaults.cs` | Host name, pinned Chromium extension id, Firefox gecko id, default browsers, output directory. |
| `NativeHostManifestBuilder.cs` | **The only writer of manifests.** Validates the host path and the extension identities, and passes the path to the JSON writer exactly once. |
| `BrowserIntegrationOptions.cs` | Resolved inputs shared by the builder, the registry writer and the verifier. |
| `BrowserRegistry.cs` | Per-user HKCU registration for Chrome, Edge, Opera and Firefox, plus a `--registry-root` override used only by tests. |
| `BrowserRegistrationService.cs` | Register / unregister / evaluate. Every write is read back. |
| `RegistrationStatus.cs`, `BrowserTarget.cs` | Registration state model and browser identity enum. |
| `HostHandshake.cs` | Spawns the published host in stdio mode, exchanges one `Hello` frame, and checks the echoed request id and a clean exit. |

---

## 6. Known bugs, limitations and risks

Open items only. Everything under "Fixed in Phase 4C" further down was a real defect that is now gone.

**Browser integration**

1. **The probe downloads a very large JSON.** `-J` includes every caption track: a YouTube video measured about 30 MB here. On a weak connection that is slow and can trip the Add dialog's 45 s timeout. A targeted `--print` of only the fields `ParseInfo` needs would fix it. (The generic "yt-dlp could not read this link." message that hid failures is gone - see the fixed list.)
2. **Ads pollute media detection.** These sites open ad tabs/frames whose `.mp4` is sniffed like any other. The overlay only auto-sends `.m3u8`/`.mpd` for that reason; the popup lists everything and the ranking needs work (duration, whether a `<video>` consumed the URL, size).
3. **DRM and fully obfuscated players cannot be captured.** Nothing to sniff and no extractor. The UI currently shows an empty list instead of saying "this site is protected".
4. **Chrome does not hot-reload an unpacked extension.** After installing a new build the browser keeps running the previous extension until it restarts or the card is reloaded. Write the extension version into the popup so this is visible.
5. **A stale extension copy silently breaks the host.** Without the manifest `key` the extension gets a path-derived id and Chrome reports "Specified native messaging host not found". Documented in the read-me; it is the single most common support question.
6. **Firefox and Opera are registered unconditionally** even when the browser is not installed. Harmless, but `--status` shows `Registered` for a browser the user does not have.

**IPC / shell**

6. **D2 - exit and logout chain.** `MainWindow.ExitAsync` awaits `app.ShutdownIpcAsync()` without a guard, and `StopCoreAsync` can surface a faulted server task, so an exit-path exception can skip `Application.Shutdown()`. The exit path is now much safer (per-client faults are contained, so the fault source is largely gone) but the chain itself is still unguarded.
7. **D3 - `AddUrl` always times out for the extension.** The pipe handler awaits the modal Add dialog, so the reply cannot arrive inside the host's 2 s budget. The overlay avoids this entirely by using `Prompt`, but the extension's "Send to NovaDM" button still uses `AddUrl`.
8. **`desktop_timeout` is a poor message.** It means "NovaDM is not running"; the overlay should say so.
9. **The app and the browser must share an integrity level.** An elevated NovaDM creates a high-integrity pipe that the browser host cannot open.

**Engine / data**

10. **`MaxSegments` is lowered permanently** for an item after any "limit suspected" event. A one-off blip can cost speed on that item; there is no re-probe that raises it again.
11. **Cookies are stored in plain text** in the `cookie` column. Revisit before the extension forwards real session cookies (DPAPI via `ProtectedData`, or do not persist).
12. **Deleting a media item leaves** yt-dlp `.part` / `.ytdl` fragments behind.
13. **Merge needs about 2x the file size** of free disk space; no pre-check.
14. **Pause == Stop** except for the label.
15. **Speed limit is not global across engines:** the `RateLimiter` covers HTTP only; each yt-dlp process gets `--limit-rate`.
16. **Playlists are rejected** with a message.
17. **Media `MediaPercent` is not persisted**, so a media item shows a byte-derived percent after a restart.
18. **Category filter refreshes** on `DownloadFinished` and category change, not on every property change.
19. **WPF cannot decode WebP**, so some thumbnails in the Add dialog stay blank (harmless).
20. **Phase 1.1 is still not verified against a real per-IP-limited server** (the `proof.ovh.net` case that originally stalled at 25 % with 8 segments). The code path exists; the field test does not.

**Build / packaging**

20. **The installer is unsigned** - SmartScreen shows "Unknown publisher". Needs a code-signing certificate.
21. **Switching installer variants in place leaves the old variant's files behind**, because Inno only removes what its own uninstall log recorded. Uninstall first when switching full ↔ slim.
22. **No automated tests.** Verification is a set of scripts in `build\verify\` plus manual steps; there is no CI.
23. **Assumptions to re-check if they break:** WPF-UI is 4.x (3.x puts `SymbolRegular` and friends in a different namespace); Hardcodet's namespace is `Hardcodet.Wpf.TaskbarNotification`.

**Fixed in Phase 4C (do not reintroduce)**

- IPC payloads were deserialized with default JSON options, so camelCase `url` never bound to `Url` and every payload arrived empty - this is why `AddUrl` never worked.
- The pipe server accepted one connection at a time with no read timeout, so a browser host killed mid-frame blocked IPC until the app restarted (D1/D5).
- The overlay layer was never re-attached after a single-page app replaced `document.body`.
- `contextMenus.create` was called twice on extension update (duplicate id).
- The Firefox background used `importScripts`, which does not exist in an MV2 background page, aborting the whole script.
- Native host registration had no entry point at all (N1) and the only manifests were broken templates with a placeholder origin and a doubly escaped path (N2).
- `AddUrl`/`Prompt` acknowledged nothing useful; `Prompt` now replies immediately and never opens a modal.
- **The Firefox extension looked broken but was not.** The add-on installed and the host accepted it, yet no button appeared. Cause: the harness built the test XPI with `ZipFile.CreateFromDirectory`, which on .NET Framework names entries `content\overlay.js` with a backslash; Firefox could not resolve the content script, while the root-level background scripts still loaded. Fixed by writing forward-slash entries; Firefox 161 now passes end to end. The shipping extension was never affected because it is installed as files, not as a package.
- **A failed analyze threw away the reason.** Any yt-dlp failure without an `ERROR:` prefix (a Python traceback, a bot check, a geo block) became "yt-dlp could not read this link." The message now carries the exit code and the last stderr line, and the full output is appended to `%LOCALAPPDATA%\NovaDM\logs\media-tools.log` (arguments are not logged, because they can carry a Cookie header).
- **There was no in-app path to load the extension.** The toolbar now has a "Browser extension" button (`BrowserExtensionWindow`) with the steps for Chromium and Firefox, the resolved folder path, Copy path, open-folder buttons, and live `--status` output.

---

## 7. Next steps (in order)

1. **Rank detected media better.** Takeover and sniffing both work, but on ad-heavy sites the first `.mp4` sniffed is an advertisement. Rank by whether a `<video>` element actually consumed the URL, then by duration/size, and show the site's own title next to each candidate.
2. **Say "protected" when nothing is captured.** A DRM or obfuscated player yields an empty list; the popup should distinguish "nothing yet, start the video" from "this page cannot be captured".
3. **Shrink the probe JSON.** Replace `-J` with `--print` of just the fields `ParseInfo` reads. Measured 30 MB for one YouTube video; that is the main remaining cause of a slow or timed-out analyze on a poor connection.
4. **Buy and wire a code-signing certificate** (see section 12). The signing pipeline is implemented and smoke-tested; what is missing is the certificate itself, which is a purchase and identity-verification step no build can substitute for.
5. **D3: get the modal dialog out of the IPC path.** The overlay already avoids it with `Prompt`; introduce a request broker so `AddUrl` can reply "accepted" immediately and the UI drains a queue. Until then the extension's "Send to NovaDM" button always times out.
5. **D2: guard the exit path.** Wrap `MainWindow.ExitAsync` and `App.OnSessionEnding` so a failed shutdown step can never skip `Application.Shutdown()`, and release the instance mutex on its owning thread.
6. **Diagnostics polish.** Replace the `desktop_timeout` button label with "NovaDM is not running", and add a shortcut from the Browser extension window to the two log files.
7. **IDM feature set**, roughly in value order: scheduler and queues with priorities, per-download and per-host connection limits, proxy and HTTP authentication, playlists, per-category folders, checksum verification, FTP.
8. **Tests and CI.** The engine needs a local HTTP fixture server (ranges, 429 + Retry-After, ETag change, non-range servers, connection aborts). `build\verify\*` covers the browser path and the extension window only, and needs Chrome for Testing - document that as a CI prerequisite.
9. **Installer polish.** Code-signing certificate (removes the SmartScreen warning), then store listings for the extension.

### Native messaging protocol (implemented, plus the draft)

What the extension and the host speak today (`NativeMessageType`, string enum over stdio):

```jsonc
{ "protocolVersion": 1, "requestId": "<uuid>", "messageType": "Hello" }      // answered locally by the host
{ "protocolVersion": 1, "requestId": "<uuid>", "messageType": "Health" }     // forwarded to the app
{ "protocolVersion": 1, "requestId": "<uuid>", "messageType": "Activate" }
{ "protocolVersion": 1, "requestId": "<uuid>", "messageType": "AddUrl",
  "payload": { "url": "https://...", "startImmediately": true } }
{ "protocolVersion": 1, "requestId": "<uuid>", "messageType": "Prompt",      // used by the in-page overlay
  "payload": { "url": "https://...", "referer": "...", "userAgent": "...", "cookie": null } }
```

`Prompt` is answered in milliseconds and shows the app's floating prompt; `AddUrl` still opens the modal
Add dialog and therefore always exceeds the host's 2 s pipe budget (D3). Replies are
`{ success, errorCode, errorMessage, payload }` with the request id echoed; the host rejects a mismatch.

Not implemented yet - the shape to use when cookie forwarding is approved:

```jsonc
// extension -> app
{ "type": "download", "url": "...", "referer": "...", "userAgent": "...", "cookie": "k=v; ...", "fileName": "optional", "silent": false }
{ "type": "media",    "pageUrl": "...", "streamUrl": "...", "title": "...", "referer": "...", "userAgent": "...", "cookie": "..." }
```

---

## 8. Roadmap

- **v0.4 (Phase 4A):** single-instance desktop IPC (complete). **Phase 4B:** NativeHost, manifests, registry registration, browser extension, overlay button, and download interception.
- **v0.5:** scheduler and queues, category folders, playlist and batch downloads, proxy / auth, shutdown-when-done.
- **v0.6:** installer (MSIX or Inno Setup) bundling `Tools\`, auto-start with Windows, update checker, yt-dlp update UI, real icon.
- **v1.0:** localization (including Arabic / RTL), accessibility, unit and integration tests (engine with a local test HTTP server), CI build, extension store listings.
- **Later:** FTP / SFTP, torrent-less "mirror" fallback, checksum verification, antivirus hand-off, speed graph and statistics, cloud-sync of history.

---

## 9. Verification checklist (copy results into the PR or issue)

**Phase 3B**
- [PASS] Clipboard monitoring: copying a `.zip` / `.exe` link shows the popup immediately; **Download** adds a row and the popup says "Added to downloads". Copying a YouTube link shows the popup after the probe, with title, uploader and duration. **Options...** opens the Add URL dialog prefilled.
- [PASS] Floating popup: popup actions work and colours are readable in both dark and light themes.
- [PASS] Tray integration: tray "Monitor clipboard" and the Settings toggle stay in sync and persist.
- [PASS] Duplicate suppression: copying the same link again within 90 s, or using "Copy link" in the grid, shows no popup; copying a normal article URL shows nothing.
- [PASS] Settings persistence: the clipboard-monitor setting persists and is restored correctly.

**Phase 1.1**
- [ ] Against a per-IP-limited server, the job finishes instead of stalling; `max_segments` for the item in SQLite drops to the accepted value.

## 9.1 Media completion Unicode filename bug fix

**Issue:** Media downloads completed successfully but showed Error with progress stuck at 99%.

**Root Cause:** Unicode filename corruption in the yt-dlp output path handling caused `File.Exists(path)` validation to fail.

**Fix:** Corrected Unicode output-path handling so filenames containing characters such as `°` and Chinese characters are preserved correctly.

**Verification:**
- YouTube downloads complete successfully.
- Unicode filenames complete successfully.
- Chinese filenames complete successfully.
- Status reaches Completed.
- Progress reaches 100%.

---

## 10. Rules for Copilot (put these in `.github/copilot-instructions.md`)

**Project:** NovaDM / SmartDownloadManager, a WPF download manager (IDM clone) on .NET 10, C# latest, nullable enabled, file-scoped namespaces, 4-space indent, braces on new lines, `_camelCase` private fields, `Async` suffix for async methods.

**Always**
- Produce **complete** implementations. No `// TODO`, no placeholders, no truncated methods.
- Put UI logic in code-behind or services. **Do not introduce an MVVM toolkit or new NuGet packages** unless asked.
- Route all UI actions through `DownloadCoordinator`. Never call `DownloadManager`, `YtDlpService` or `DownloadRepository` directly from windows (the add dialogs may call `YtDlpService.ProbeAsync` for analysis only).
- All SQLite access goes through `DownloadRepository` (keep the write lock). Schema changes need an additive migration (`ALTER TABLE ... ADD COLUMN` guarded by try/catch).
- `DownloadItem` properties may change on worker threads; UI code must not assume the UI thread inside `PropertyChanged` handlers (marshal with `Dispatcher.BeginInvoke`). The `ObservableCollection` is modified **only** on the UI thread.
- Keep the hot path in `DownloadJob.StreamSegmentAsync` allocation-free: rent buffers from `ArrayPool<byte>`, no notifications per read, no logging per read.
- Pass process arguments with `ProcessStartInfo.ArgumentList`, never concatenated strings. Always kill the whole process tree on cancel.
- Use `System.Windows.MessageBox` fully qualified in files that import `Wpf.Ui.Controls` (name clash).
- Use `Segoe Fluent Icons, Segoe MDL2 Assets` glyphs for icons that are not in WPF-UI; for toolbar icons use `<ui:SymbolIcon Symbol="..."/>`.
- Use theme brushes via `DynamicResource` (for example `AccentFillColorDefaultBrush`, `ControlStrokeColorDefaultBrush`); a transparent window needs opaque brushes set in code (see `FloatingPopupWindow.ApplyTheme`).

**Never**
- Never block the UI thread (`.Result`, `.Wait()`, `GetAwaiter().GetResult()` on UI paths).
- Never store secrets in logs; cookies are sensitive (see bug 3).
- Never add auto-decompression to the download `HttpClient` (byte ranges must map 1:1 to the file).
- Never change `DownloadSegment.AddBytes` / `SetDownloaded` visibility or add notifications to them.

### Example prompts for Copilot Chat / Agent mode

- "Using `#file:PROJECT_CONTEXT.md`, implement Phase 4A: a single-instance mutex and a named-pipe server `IpcServer` in `Services/` that raises `DownloadRequested` and `MediaRequested` events on the UI thread, and wire it to `LinkPromptService.PromptAsync(..., force: true)` in `MainWindow`."
- "Create the `NovaDM.NativeHost` console project: read length-prefixed JSON from stdin, forward to pipe `NovaDM.Ipc`, write the reply to stdout using the 4-byte little-endian length prefix. Follow the draft protocol in section 7."
- "Add a `NativeHostRegistrar` class that writes the Chrome, Edge and Firefox native messaging registry keys under HKCU and generates the host manifest JSON files next to the host exe."
- "Write xUnit tests for `DownloadJob` using a local `HttpListener` server that supports ranges, then one that returns 429 for connections beyond the second, and assert the download completes and `MaxSegments` shrinks."
- "Add an additive SQLite migration for a `cookie` encryption flag and encrypt cookies with DPAPI in `DownloadRepository`."
- "Add playlist support: `YtDlpService.ProbeAsync` should list entries with `--flat-playlist`, and `AddDownloadWindow` should show a checklist of entries."

---

## 11. Build and run

### From source (development)

1. Open the solution in Visual Studio (.NET 10 SDK installed).
2. Make sure `Tools\yt-dlp.exe` and `Tools\ffmpeg.exe` exist in the project with **Copy to Output Directory = Copy if newer**.
3. Press **F5**. The first run creates `%LOCALAPPDATA%\NovaDM\downloads.db`; downloads go to the user's `Downloads` folder by default.
4. If the app seems not to start, check `App.xaml` has **no `StartupUri`** (the app creates `MainWindow` itself after initializing the coordinator).
5. Sanity tests: direct file (`https://proof.ovh.net/files/100Mb.dat`), a YouTube link, close mid-download and relaunch to confirm resume.

Launch the app from Explorer or the Start menu when testing the browser integration - **not** from an
elevated shell (see the integrity-level rule in section 0).

### Build the installer

```
powershell -ExecutionPolicy Bypass -File build\Build-Installer.ps1          # full, ~150 MB, self-contained
powershell -ExecutionPolicy Bypass -File build\Build-Installer.ps1 -Slim    # ~5 MB, needs .NET 10 Desktop Runtime
```

Output lands in `build\dist\`. Prerequisites: a .NET SDK (the script probes `--list-sdks` rather than
trusting `dotnet` on PATH) and Inno Setup 6, per-user at `%LOCALAPPDATA%\InnoSetup6`. Both variants share
one AppId; uninstall before switching between them, because Inno only removes what its own log recorded.

### Verify the browser integration

```
"%LOCALAPPDATA%\Programs\NovaDM\NativeHost\NovaDM.NativeHost.exe" --verify     # expect 17 passed, 0 failed
"%LOCALAPPDATA%\Programs\NovaDM\NativeHost\NovaDM.NativeHost.exe" --status      # per-browser state
"%LOCALAPPDATA%\Programs\NovaDM\NativeHost\NovaDM.NativeHost.exe" --register    # rewrite manifests + keys
```

### Verify end to end (real browser)

`build\verify\` holds the harness. It needs **Chrome for Testing** at `%TEMP%\cft\chrome-win64\chrome.exe`
(the branded Chrome cannot load an unpacked extension from the command line) and, for Firefox,
`geckodriver` at `%TEMP%\geckodriver\geckodriver.exe`.

```
powershell -File build\verify\prepare-test-extension.ps1                # test copies + Firefox XPI
node build\verify\novadm-overlay-page.js 8080                     # fixture page on http://localhost:8080
chrome --user-data-dir=%TEMP%\p --load-extension=<test-ext> --remote-debugging-port=9540 ^
       --no-first-run --window-size=1400,900 about:blank
node build\verify\novadm-overlay-test.js 9540 http://localhost:8080/   # expects "Sent to NovaDM"
node build\verify\novadm-prompt-test.js  9540 https://www.youtube.com/watch?v=aqz-KE-bpKQ
powershell -File build\verify\novadm-firefox-test.ps1                  # temporary add-on via Marionette
powershell -File build\verify\novadm-ui-browser-extension.ps1           # drives the in-app button via UIA
```

`novadm-ui-browser-extension.ps1` needs the app already running. It finds the "Browser extension" toolbar
button through UI Automation, opens the window, prints every text it contains, screenshots it to
`%TEMP%\novadm-browser-extension-window.png`, and closes it. Run it after any XAML change: symbol and
resource names are resolved at load time, so a typo only fails at runtime.

The fixture is served on `http://localhost`, which the product manifest does not match, so the test uses a
copy of the extension whose manifest adds that one match (the `key` is kept, so the extension id and the
registered origin still line up).

---

## 12. Publisher name, code signing and SmartScreen

**Why Windows says "Unknown publisher".** The setup executable has no Authenticode signature, so Windows
has no publisher to name. SmartScreen is separate: it is a reputation service that blocks files it has
never seen from publishers it does not recognise. Renaming the file, zipping it, or building it "as admin"
changes nothing.

**A self-signed certificate does not help.** It removes "unknown publisher" only on machines that trust that
root; everyone else sees an even scarier warning. It is useful for testing the pipeline and nothing else.

**What actually works, cheapest first**

| Option | Rough cost | Publisher name | SmartScreen |
|---|---|---|---|
| **Azure Trusted Signing** | ~$10/month + one-time identity validation | Yes, your verified legal name | Trusted immediately once the certificate is issued |
| **OV code-signing certificate** | ~$200-400/year (now usually HSM/token based) | Yes | Reputation builds as downloads accumulate; warnings fade over weeks |
| **EV code-signing certificate** | ~$300-600/year | Yes | Immediate trust (on Microsoft's EV list) |
| **Microsoft Store (MSIX)** | $19 one-time individual account | Store-signed as the publisher | No SmartScreen warning for Store installs; requires certification and an MSIX packaging change |

For a project at this stage, **Azure Trusted Signing** is the pragmatic choice: it is the cheapest path to a
real publisher name, works from CI, and needs no USB token.

**Signing is already wired into the build**

```
powershell -ExecutionPolicy Bypass -File build\Build-Installer.ps1 -PfxPath .\novadm-codesign.pfx -PfxPassword 'secret'
powershell -ExecutionPolicy Bypass -File build\Build-Installer.ps1 -CertificateThumbprint <thumbprint>
```

`Build-Installer.ps1` signs `NovaDM.exe`, `NovaDM.NativeHost.exe` and the finished setup with
`Set-AuthenticodeSignature` (SHA-256, timestamped), so **no Windows SDK or signtool is required** - neither is
installed on this machine. The script prints the resulting signature status and fails if signing fails.

**Until a certificate exists**

- Friends: right-click the setup exe -> Properties -> **Unblock**, then SmartScreen *More info* -> *Run anyway*.
- Publish the **SHA-256** next to the download so they can confirm the file (`Get-FileHash`).
- The uninstaller inside the setup is not signed even when the setup is (Inno signs it only through its own
  `SignTool` directive); that is cosmetic and can be closed later with the Windows SDK installed.

---

## 13. Diagnostics: what gets recorded, and where

Everything lives under `%LOCALAPPDATA%\NovaDM\logs` and **Settings -> Open logs folder** opens it.

| File | Written by | Contains |
|---|---|---|
| `novadm.log` | `Services/AppLog.cs` | App start with version and OS, every completed/failed download (name, bytes, error, URL without its query string), every IPC failure with the message type and exception, and all three unhandled-exception hooks (dispatcher, AppDomain, unobserved task). Rotates at 2 MB to `novadm.log.1`. |
| `media-tools.log` | `Media/MediaToolLog.cs` | yt-dlp / FFmpeg failures: exit code, the last stderr lines, full output truncated at 20 KB. |
| `nativehost.log` | `NovaDmBridge` / host | Native-messaging failures only (browser could not launch the host, pipe timeout, protocol mismatch). |

Deliberate rules: cookies and `Authorization:` values are replaced with `<redacted>`, URLs are logged
without their query string (signed tokens live there), and logging can never throw into a download.

This is local-only by design - nothing is uploaded. A tester sends `novadm.log` (plus `media-tools.log`
when a video failed) and the cause is usually visible in one glance. Automatic upload would need a
consent screen and an endpoint, which is a product decision rather than a logging one.
---

## 14. Publishing the extension (store-ready)

`build\Package-Extensions.ps1` produces both store zips with forward-slash entries and
`manifest.json` at the root (the same trap that broke the Firefox XPI). Listing copy, permission
justifications, data-usage answers and the review notes live in `docs/store/`:

| File | Purpose |
|---|---|
| `chromium-edge-listing.md` | Name, 132-character short description, full description, single-purpose statement, per-permission justifications, privacy answers |
| `firefox-listing.md` | AMO variant plus the two things to fix before submitting (a real gecko id, and the MV2 -> MV3 note) |
| `PUBLISHING.md` | The upload checklist, the pre-submission items that cause rejections, and the desktop-app signing routes |
| `screenshots/` | `01` 1280x800 (button over a video), `02`/`03` 640x400 (popup). Reproduce with `build\verify\novadm-store-screenshots.js` against `build\verify\novadm-shot-page.js` |

The Chromium manifest keeps its `key`, so a store install keeps the id
`aabmcjpnkjpibbpdfkagnojbjjhiklcc` and the installed native host accepts it without changes.

**Known pre-submission items:** the Firefox gecko id is `novadm@example.com` (change to a real domain
before submitting, then update `BrowserIntegrationDefaults` and re-run `--register`), and the Chrome
Web Store needs a one-time $5 developer fee while Edge Add-ons and AMO are free.
---

## 15. Store extension ids (no rebuild needed since 0.7.3)

The side-load build pins id `aabmcjpnkjpibbpdfkagnojbjjhiklcc` through the manifest `key`. Store builds
cannot: **Edge rejects the `key` field**, and the Chrome Web Store assigns its own id anyway.

Since 0.7.3 the host reads extra ids from `%LOCALAPPDATA%\NovaDM\extension-origins.json` (a JSON array of
origins) at `--register` time, merged with the pinned id. Adding a store id is therefore a data change:

```
powershell -ExecutionPolicy Bypass -File build\Add-StoreOrigin.ps1 -ExtensionId <store-extension-id>
```

That script writes the file, re-runs `--register`, and prints `--verify`. `build\Add-StoreOrigin.ps1 -List`
shows what is trusted right now. The file lives in the per-user data folder, so it survives reinstalls and
the installer's own `--register` keeps honouring it.

**State: the Edge listing is PUBLISHED (2026-11-28) and its id is wired correctly.**
CRX ID `jnhbajgddgkieijjkckialhifdofobia` (Store ID `0RDCKC00XFN0`), store page
<https://microsoftedge.microsoft.com/addons/detail/jnhbajgddgkieijjkckialhifdofobia>. It is in
`%LOCALAPPDATA%\NovaDM\extension-origins.json`; both Chrome and Edge manifests list it and `--verify`
reports 17/17.

**Never read an extension id off a screenshot.** The first attempt wired
`jnhbajgddkgiekijkckialhifdofobia` - four characters transposed at positions 9, 10, 13 and 14 - which
produced "Access to the specified native messaging host is forbidden" in Edge for two debugging rounds.
The authoritative source is Edge's own installed folder name:
`%LOCALAPPDATA%\Microsoft\Edge\User Data\Default\Extensions\<id>\<version>_0`. Note that Edge's store
build injects its own `key` into the shipped manifest, which is why the store id is stable but differs
from our side-load id.

**Distribution is live.** GitHub Release `v0.7.3` (published 2026-11-28) carries
`NovaDM-Setup-0.7.3.exe` (156,969,145 bytes) and its `.sha256.txt`; the asset hash matches the local
build (`4EC8EDD9…8D8B80`). `https://github.com/Busagwa/SmartDownloadManager/releases/latest` answers 200
and redirects to the tag, so the GET THE APP link in every listing resolves. Future releases inherit the
link automatically because it uses `/latest`.
### Firefox gecko id (permanent since 0.7.4)

The add-on id is `novadm@users.noreply.github.com` (was the placeholder `novadm@example.com`). It is
declared in `BrowserExtension/Firefox/manifest.json`, mirrored in
`NovaDM.NativeHost/BrowserIntegrationDefaults.FirefoxExtensionId`, and therefore written into the
registered host manifest on `--register`. Verified end to end with geckodriver: the temporary add-on
installs under the new id and the in-page button reaches NovaDM.

AMO treats the id as the add-on's identity: changing it after the first upload creates a *new* listing,
so it is frozen from the first submission onward.
---

## 16. MSIX packaging for the Microsoft Store (working, not yet submitted)

`build\Build-Msix.ps1` produces `build\dist\NovaDM-<version>-x64.msix`. Built and install-tested at
0.8.0: **188.9 MB**, `makeappx` validated the manifest, `Add-AppxPackage` succeeded, and the packaged app
provisioned itself correctly.

**Tooling without the Windows SDK.** makeappx/makepri/signtool are not installed on this machine, so the
script uses `build\tools\sdk` - extracted from the `Microsoft.Windows.SDK.BuildTools` NuGet package. Every
file in that folder must be extracted, not just the exes: the exes fail with "side-by-side configuration
is incorrect" without their sibling DLLs.

**Three things the manifest must get right, all of which fail silently otherwise:**

1. `runFullTrust` - a WPF app that spawns yt-dlp and uses a named pipe cannot run in the container.
2. **Write virtualization must be disabled**, in `<Properties>` (not as an extension - the extension form
   fails with `The attribute 'Category' with value 'windows.fileSystemWriteVirtualization' failed to
   parse`):
   ```xml
   <desktop6:FileSystemWriteVirtualization>disabled</desktop6:FileSystemWriteVirtualization>
   <desktop6:RegistryWriteVirtualization>disabled</desktop6:RegistryWriteVirtualization>
   ```
   paired with `<rescap:Capability Name="unvirtualizedResources"/>`. Without this, the native-messaging
   registration lands in the package's virtual HKCU and no browser can see it.
3. `Identity/Publisher` must equal the Partner Center value at submission (CN=&lt;guid&gt;), and the
   certificate subject at local test time.

**First-run provisioning** (`Services/PackagedProvisioning.cs`, no-op outside a package): copies
`NativeHost`, `Tools` and `BrowserExtension` from the package into `%LOCALAPPDATA%\NovaDM`, then registers
the host **from that stable path**. Verified: after installing the MSIX, all three registry entries point
at `%LOCALAPPDATA%\NovaDM\NativeHost\NovaDM.NativeHost.exe` rather than the versioned `WindowsApps`
folder, with the side-load, Edge-store and Firefox ids all preserved and `--verify` at 17/17.

`ToolLocator` now prefers `%LOCALAPPDATA%\NovaDM\Tools`, and `BrowserExtensionHelper` prefers the stable
extension copy - both needed because the package folder is read-only and changes on every update.

**Local install test recipe** (self-signed): `Build-Msix.ps1 -SelfSign` creates a code-signing certificate
with the manifest subject and trusts it for the current user. An **elevated** `Add-AppxPackage` still
validated against the machine store and failed with `0x800B0109` until the certificate was also added to
`LocalMachine\Root` and `LocalMachine\TrustedPeople`.

**Remaining before submission:** reserve the app name in Partner Center, copy its `Publisher` value,
rebuild with `-Publisher "CN=<guid>"` (no `-SelfSign`), upload the .msix, and provide the Store listing
art (the 300x300 logo and screenshots already exist). Store review will ask why `unvirtualizedResources`
is needed - the answer is the native-messaging registration.
### Store identity (reserved 2026-11-30)

| Field | Value |
|---|---|
| Package/Identity/Name | `Busagwa.NovaDM` |
| Package/Identity/Publisher | `CN=0909CC74-8D7D-496A-9BA5-834D6F6274DD` |
| PublisherDisplayName | `Busagwa` |
| Store ID | `9P5CH1WTWSQW` |
| Store page | <https://apps.microsoft.com/detail/9P5CH1WTWSQW> |

Build the submission package with those exact values and **no** `-SelfSign` (the Store signs it):

```
powershell -ExecutionPolicy Bypass -File build\Build-Msix.ps1 `
  -Version 0.8.0.0 -IdentityName "Busagwa.NovaDM" `
  -Publisher "CN=0909CC74-8D7D-496A-9BA5-834D6F6274DD" -PublisherDisplayName "Busagwa" -SkipPublish
```

Verified inside the produced package: Name and Publisher match Partner Center, `runFullTrust` and
`unvirtualizedResources` are declared, and both write virtualizations are disabled. The `.msix` is
unsigned, which is what the Store expects.
**Trap found on first Store upload:** the manifest patch used
`-replace 'Version="[0-9.]+..."'`, which also matched the substring `Version="..."` inside
`MinVersion="..."` and rewrote the minimum Windows version to the package version. Partner Center then
rejected the upload with *"You cannot upload packages that targets Windows MinVersion <= 10.0.17134.0"*.
The script now edits `AppxManifest.xml` as XML (set `Identity/@Name`, `@Publisher`, `@Version` and
`Properties/PublisherDisplayName`), prints the resulting `MinVersion`, and throws if it is not above
`10.0.17134.0`. Always rebuild through the script; never hand-patch the manifest with a regex.

Store submission also needs the **Windows 10/11 Desktop** device family checked, or the product is
unavailable to customers. The restricted-capability warning for `runFullTrust` and
`unvirtualizedResources` is expected: approval happens during certification, and the Notes for
certification text in `docs/store/ms-store-listing.md` answers both.
### Firefox AMO is live (2026-12-02)

- Listing: <https://addons.mozilla.org/addon/novadm-download-assistant/>
- Version **0.4.2**, GUID `novadm@users.noreply.github.com`, status `public`
- Approved by Mozilla's automated screening without a manual-review round; the email notes that a human
  reviewer may still look at the version later.
- The GUID is what the native host trusts, so no further registration step was needed - install from AMO
  and the button works immediately.
- Rejected on the way there, for the record: 0.4.0 (missing `data_collection_permissions`) and 0.4.1
  (same). Version numbers on AMO are permanent once uploaded, so a fix always needs a new number.
**Verified end-to-end from the AMO install (2026-12-02).** Installed the published 0.4.2 from
<https://addons.mozilla.org/addon/novadm-download-assistant/>, opened
<https://www.w3schools.com/html/html5_video.asp>, and the injected button appeared over the player; clicking
it queued `stream.mp4` in NovaDM, which completed at 3.47 MB. No extra registration step was needed because
the gecko GUID is permanent - unlike Chrome, Edge and Opera, which each get a store-assigned id that has to
be added with `build\Add-StoreOrigin.ps1` after approval.
### Toolbar badge semantics (fixed in Firefox 0.4.3, Chromium 0.4.1)

The badge counts **downloadable media found on the current tab**, not videos per se. It used to read "25"
on any player page because segmented streams (HLS/DASH) fetch hundreds of chunks named `seg-14.ts`,
`chunk_0031.m4s`, `1080p_00042.mp4`; each fragment was stored as its own entry, so the map hit
`MAX_PER_TAB = 25` and the badge showed the cap. Fragments are now skipped entirely - the manifest is the
correct target - and the display is capped at `9+` because two digits do not fit in the badge.

### AMO listing icon shows the default puzzle piece (upstream bug)

`manifest.json` declares PNG icons at 16/32/48/64/96/128, the files are in the signed XPI, and Firefox
renders them in `about:addons`, but the AMO API returns the placeholder:

```
"icons": { "32": ".../addon-icons/default-32.png", "64": ".../default-64.png", "128": ".../default-128.png" }
icon_url:  https://addons.mozilla.org/static-server/img/addon-icons/default-64.png
```

This is an AMO-side extraction failure, reported by other developers with the identical symptom
(<https://discourse.mozilla.org/t/listing-icon-stays-as-default-placeholder-after-approval-always-translate-1-1-5-1-1-9/149606>).
0.4.3 adds 64 and 96 px slots in case the extractor wants them; if the icon is still default after that
version is approved, the next step is AMO support with the API output above, since only they can regenerate
an add-on's icon blob.
### Obfuscated embed players: why a page looks like it has a video but offers none (Firefox 0.4.4, Chromium 0.4.2)

Site pattern (Goojara, and the same shape as many others): the watch page contains **no `<video>` element at
all**, only a cross-origin iframe such as
`https://web.wootly.ch/e/<token>/<expiry>/<id>/18GFEEE4`. Loaded directly, that URL returns `text/html`,
one obfuscated script (`netmin.js`), and **no media request whatsoever** - the player builds its stream at
runtime (MediaSource), after a gesture and presumably with a signed URL. There is nothing to sniff until it
plays, and possibly nothing usable afterwards.

Two NovaDM bugs made this worse:

1. The embed URL was offered as if it were the video, so NovaDM downloaded a 1.5 KB HTML page named after
   the last path segment (`18GFEE4`). Extension matching ran against the **whole** URL, so a `.mp4` in a
   query string counted.
2. There was no resource-type filter, so `Document`/`sub_frame` responses could be candidates at all.

Fixed in both sniffers: extension matching uses **path only** (query and fragment stripped), `main_frame`,
`sub_frame`, `document`, `stylesheet`, `script`, `image`, `font`, `ping`, `manifest` and `csp_report` are
never candidates, and a `text/*`, JSON or JavaScript response is rejected unless its path is a media
extension. Covered by `build\verify\sniffer-logic-test.js`, which encodes the Goojara URL as a regression
case and runs with plain Node.

**What still cannot be done:** a tokenized MediaSource/DASH stream delivered to an obfuscated player (and
especially anything EME/DRM) is not downloadable by a generic sniffer. The honest UX is to say so instead
of offering a broken file - that is the "this page cannot be captured" item on the backlog.
---

## 17. Release discipline (agreed 2026-12-02)

**Every change goes on the todo list first. Nothing is shipped for a single edit.** See
`RELEASE-DISCIPLINE.md` for the full rule; the essentials:

- Batch per component: **browser extension** ships to four stores and cuts at **10 items** (next tag
  `0.5.0`); **desktop app** ships through GitHub and the Store and cuts at **10 items** (next tag `0.9.0`).
- Report to the user when either batch reaches ten, and whenever an item is added that is genuinely urgent.
- Immediate ship is allowed only for: a security/privacy defect; wrong output the user keeps (corrupt or
  junk files); something blocking a submission already in review; data loss or a startup crash.
- "It is a small fix" is not a reason to ship.
- Release notes are written from the queued user-visible lines, grouped Added / Changed / Fixed, at the
  moment the batch is cut.
- An item is only done when the package carrying it is uploaded to **every** store that lists it. Code
  committed but not shipped stays on the list as "built, waiting".

Why this exists: the project reached five distribution channels, and every extension change costs four
uploads plus four reviews. Batching ten changes per release buys coherent release notes and a tenth of the
review churn. The user asked for this after doing 0.4.2 → 0.4.3 → 0.4.4 in a single evening.
### Store certification: unvirtualizedResources denied, then found unnecessary (2026-12-04)

Certification failed with one finding (10.6.3 Capabilities): `unvirtualizedResources` was **denied**, with the
suggestion to remove it and resubmit. The report listed exactly what a reconsideration would need: technical
necessity, manifest configuration, registry/file-system scope, install/removal behaviour, testing evidence,
and whether selective exclusions were evaluated.

Two findings decided the response:

1. **Selective exclusions do not avoid the capability.** Microsoft's flexible-virtualization documentation
   still pairs `virtualization:ExcludedKeys`/`ExcludedDirectories` with
   `<rescap:Capability Name="unvirtualizedResources"/>`, so the narrower mechanism was not a way out.
2. **The capability was not doing anything for this app.** With it removed and the virtualization overrides
   gone, a packaged install still registered the host in the real
   `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.novadm.nativehost`, and the extension's `Hello` and
   `Health` messages both succeeded (`ready:true`). Evidence and the resubmission cover note:
   `docs\store\ms-certification-resubmission.md`.

So 0.8.1.0 removes the capability and both virtualization declarations, keeps only `runFullTrust`, and raises
`MinVersion` to 10.0.22000 (Windows 11) because that is where the behaviour was verified. Windows 10 stays
served by the standalone installer, which is unpackaged and never needed the capability.

**Bug found while producing that evidence, worth remembering:** provisioning aborted with
`IOException: The process cannot access the file '...NativeHost\NovaDM.NativeHost.exe' because it is being
used by another process` whenever a browser was holding the host open - which is exactly the state during a
Store update. It now skips identical files, tolerates locked ones, and writes the completion marker only after
the host exists and registered. Without that fix every update with a browser running would have silently
broken browser integration.

**Test-harness lesson:** the `Prompt` message opens a UI dialog and waits for a human, so it times out and
cannot serve as A/B evidence. Use `novadm-hello-health-test.js` (Hello + Health) for that; it needs no UI.
### All five channels are now live or submitted (2026-12-04)

| Channel | State |
|---|---|
| Microsoft Edge Add-ons | Live (0.4.0) |
| Firefox AMO | Live (0.4.4 approved or in review; icon issue is AMO-side) |
| Opera add-ons | In moderation (0.4.2) |
| Chrome Web Store | In review (0.4.0) |
| **Microsoft Store** | **Published 2026-12-04, version 0.8.1.0, `runFullTrust` only, Windows 11** |

Store publishing was the goal that motivated MSIX: Microsoft signs the package, so installs carry no
SmartScreen warning and update automatically. The restricted capability was dropped rather than argued for -
testing proved it was unnecessary on Windows 11, and Microsoft's finding pointed at exactly that.
### Browser clicks now start the app (2026-12-05)

Clicking the download button with NovaDM closed used to return `desktop_timeout`, which read as a broken
extension. The native host now starts the app when nothing is listening on the pipe, waits for it, and
retries the request.

- `ApplicationLauncher` resolves the target in order: the hint file `%LOCALAPPDATA%\NovaDM\launch.txt`
  (`aumid:` for a Store install, `exe:` otherwise), then `..\NovaDM.exe` next to the host, then
  `%LOCALAPPDATA%\Programs\NovaDM\NovaDM.exe`.
- An MSIX app cannot be started by path, so first-run provisioning writes the AUMID it derived from the
  package full name (`<Name>_<Version>_<Arch>__<PublisherId>` -> `<Name>_<PublisherId>!NovaDM`).
- `NovaDmBridge` catches the connect timeout, starts the app and retries with backoff for up to 14 s, then
  reports `app_not_running` - a code the overlay turns into "NovaDM is not running - open it once, then click
  again".
- Verified by speaking real native messaging to the host with the app closed: response
  `{"success":true,"payload":{"ready":true}}` and the app running afterwards.

**Related fix:** provisioning used to write its completion marker even when the native host could not be
replaced because a browser had it loaded, which left a stale host in place forever. A failed host refresh now
skips the marker so the next launch retries.
### Batch progress (2026-12-05)

Extension batch (both browsers, verified by `node --check`, the sniffer unit test and the Firefox harness):

- **Element ranking** - sources reported by the content script outrank sniffed requests, so a playing
  `<video>` beats an ad frame; tiny or very short elements are deliberately not promoted.
- **Signed-URL dedupe** - entries key on `origin + pathname`.
- **Kind labels** - `Video` / `Stream` / `File` in the popup.
- **Uncapturable-page explanations** - MediaSource players and embedded-player pages now say why nothing can
  be offered instead of "nothing detected".
- **Page entry, shortcut, best match** - "Send this page to NovaDM (let NovaDM resolve it)" in the context
  menu, `Alt+Shift+D`, and a one-click "Download the best match" button.
- Firefox's popup gained a media list; it previously showed only pending browser downloads.

App batch, in progress:

- **JS-free page rejection** - `HttpProber` now throws `NotAFileException` when a response is
  `text/html`/`xhtml` and the URL does not name a page, so pasting a page URL fails with
  "That link is a web page, not a file..." instead of saving a 1.5 KB HTML file. Compiles clean; the
  end-to-end confirmation is blocked because the AddUrl IPC reply is generic ("NovaDM could not complete the
  request"), so the item's own `error_message` still needs to be surfaced to the caller.

**Remaining:** size/duration per candidate (HEAD + cache), per-site takeover toggle, and the rest of the app
batch (probe payload, duplicates, connection override, folder per type, import/export, Store-aware first
run, scheduler, proxy/auth, playlists).
### APP 1 and APP 2 verified with a headless harness (2026-12-05)

`NovaDM.exe --selftest-url <url>` runs the real prober with no window and writes `%TEMP%\novadm-selftest.json`,
exiting 0 (file), 2 (rejected for a reason the user can act on) or 3 (unexpected). It exists because these
rules could previously only be checked by clicking through the UI, which is how a broken one went unnoticed.
It must run on the thread pool: blocking the UI thread deadlocked the probe's continuations.

Results:

| URL | Outcome |
|---|---|
| `https://example.com/` | `not_a_file`, `contentType: text/html`, message "That link is a web page, not a file..." |
| `.../mov_bbb.mp4` | ok, 788,493 bytes, ranges supported |
| GitHub `master.zip` | ok, chunked (-1 bytes), filename from Content-Disposition |

`--selftest-media <url>` probes the same link twice to prove the new probe cache: **10,922 ms then 0 ms**.

**APP 2 was re-scoped by measurement.** The backlog said the `-J` payload could reach 30 MB; measuring the
bundled yt-dlp showed 8 KB (generic page) and 152 KB (YouTube, 53 formats). The real cost is latency, 8-13 s
per probe, so the fix is a 10-minute cache of probe results rather than a smaller payload.
### APP 7 was already implemented; APP 6 added and verified (2026-12-05)

- **APP 7 (per-download connections)** already existed: `AddDownloadWindow` offers 1/2/4/8/16, the choice is
  passed as `Segments`, `DownloadManager.AddAsync` clamps it to `MaxSegments`, and the default persists as
  `default_segments`. The backlog item was stale - check before building.
- **APP 6 (duplicates)** is new: `AddAsync` refuses a URL that is already in the list (anything not in Error)
  and throws `DuplicateDownloadException`, whose message is passed through the IPC reason channel
  ("Already in the list: mov_bbb.mp4 (Paused) in ..."). Verified with `--selftest-duplicate`: first add
  accepted, second rejected.
- **Headless mode** was required for that test: `RunOnUi` marshals to the WPF dispatcher, and a self-test
  blocking the UI thread deadlocked waiting for itself. `DownloadManager.Headless` now runs UI callbacks
  inline.
### APP 8: folders by file type (2026-12-05)

`DownloadManager.CategoryDirectories` maps `FileCategory` to a folder; `ResolveDirectory(fileName)` uses the
type-specific folder when one is configured and the default otherwise. Routing happens **after** the probe,
because the real file name is only known then, and only when the caller did not pass a folder (the Add
dialog does, the browser does not).

Settings persist as `dir_video`, `dir_music`, `dir_documents`, `dir_compressed`, `dir_programs`; the Settings
window has a "Folders by type (optional)" group with a Browse button per row.

Verified by `--selftest-folders`, which points a throwaway database at a temp folder set:

```
mp4GoesTo : ...\videos
zipGoesTo : ...\general
ok        : true
```
### APP 9: download-list backup (2026-12-05)

`DownloadManager.ExportListAsync` writes a flat JSON list (url, fileName, saveDirectory, totalBytes,
status, dates) and `ImportListAsync` re-adds anything not already present, **paused** - importing never
starts a download. Settings has "Export download list..." / "Import download list...".

Verified by `--selftest-list` against two throwaway databases: exported 2, imported 2, and a second import
of the same file adds 0 (skips 2). One bug found by the test: the reader was case-sensitive while the export
writes lower-case keys, so every row looked empty; deserialization is now case-insensitive so a hand-edited
backup still loads.

**Batch boundary reached.** The app batch is complete: APP 1, 2, 6, 7 (already existed), 8, 9, 10. APP 3
(scheduler/priority), APP 4 (proxy/auth) and APP 5 (playlists) are deliberately left for the next release -
each is a new engine concept plus UI, not an edit.
### Two user reports diagnosed and fixed (2026-12-06)

**1. "yt-dlp failed (exit code -1): Could not load PyInstaller's embedded PKG archive".** That is a damaged
`%LOCALAPPDATA%\NovaDM\Tools\yt-dlp.exe` - a truncated copy, a disk problem, or antivirus rewriting the file.
Because the per-user copy outranks the packaged one (it must, so updates can replace it in an MSIX install), a
damaged user copy shadowed a perfectly good package copy and every video download failed.

- `ToolRepair` rejects implausible files by size (yt-dlp >= 1 MB, ffmpeg >= 5 MB), so a truncated file can no
  longer shadow a good copy, and restores the packaged copy over the user copy atomically (temp + move).
- `YtDlpService` recognises the damaged-executable signature, repairs, and retries once. If the retry still
  fails the message names the fix: Settings -> "Update video tools", or delete the file and reopen.
- Verified by `--selftest-toolrepair`: broken copy rejected, good copy accepted, repair restored 1,200,000 bytes.

**2. Extension toast "NovaDM: Specified native messaging host not found."** The browser could not find the
native host at all: NovaDM is not installed, or has never been opened (the host is registered on first run).
No retry can fix that, so both overlays and both popups now say: "NovaDM is not installed, or has not been
opened yet - install it and start it once". The `forbidden` case says to restart the browser.

### Donations: policy answer recorded (docs/store/donations.md)

Store policy 10.8.1 requires the Microsoft payment request API **or a secure third-party purchase API** for
voluntary donations, and the in-product purchase API if anything digital is given in return. A bare hyperlink
to a donation page fits neither. Decision: **no donation UI in the Store build** (keeps certification valid
and the account non-trader); a "Support NovaDM" link appears in Settings **only for the standalone build**,
with a note that donations never unlock anything. Accepting donations without profit intent is not commercial
activity, so the non-trader declaration stands; charging for features would require switching to trader.
### Batch cut: app 0.9.0 and extension 0.5.0 (2026-12-11)

**App 0.9.0** - `NovaDM-Setup-0.9.0.exe` (149.7 MB, sha256 `735BEAD0...`) and
`NovaDM-0.9.0.0-x64.msix` (189 MB, `runFullTrust` only, MinVersion 10.0.22000). Contains the seven app batch
items plus the damaged-tool repair, duplicate refusal, HTML rejection, probe cache, host auto-start and the
Store-aware first run. Verified individually by `--selftest-*`; see `docs/store/RELEASE-NOTES-0.9.0.md`.

**Extension 0.5.0** - `NovaDM-Chromium-0.5.0.zip`, `-sideload.zip`, `-opera.zip`, `NovaDM-Firefox-0.5.0.zip`.
Contains EXT 1/2/4/6/7/8/9/10, the per-site takeover toggle and the actionable native-host message. Verified by
the Firefox harness (`Sent to NovaDM`) and the sniffer logic test.

**EXT 5 (size/duration per candidate) did not ship**: it needs HEAD requests per candidate plus popup layout,
which is real work rather than an edit, so it moves to the next extension batch.

Still waiting on: Opera (no contact at all - check the Conversation tab), the Edge listing description update,
and the AMO icon.
### EXT 5 done: duration and size in the popup (extension 0.5.1, built and held)

- **Duration** comes from the `<video>` element the content script already reports, so it costs nothing: the
  sniffer stores it with the entry and the popup renders `Video: 3:42 · name.mp4`.
- **Size** is asked with a `HEAD` request per item (no body transferred), cached per URL for the popup's
  lifetime; a server that blocks HEAD simply shows no size.

Both browsers built as **0.5.1** and verified with the Firefox harness and the sniffer logic test. **Deliberately
not uploaded yet**: 0.5.0 went into Edge, Chrome and AMO review on the same day, and stacking a second
submission behind the first wastes the reviewers' queue. Upload 0.5.1 once 0.5.0 is approved - or use it for
Opera, whose 0.5.0 upload failed with the recurring server-side 500.

### Opera's 500 is back (2026-12-11)

The 0.5.0 upload failed with `Upload error has occured: 500 Internal Server Error`, exactly as 0.4.2 did on
30 November. That is Opera's backend, not the package: the same zip uploads and validates at Microsoft and
Google. Opera still shows 0.4.2 awaiting moderation and has never replied in the Conversation tab, so the
account is stuck on their side. Keep retrying at intervals and escalate through their published add-ons
support channel if it stays stuck; a Conversation message asking them to reset the submission is already sent.
### APP 5 (playlists): design approved, model + parser done (2026-12-11)

Design is `docs/design/playlists.md`. Implemented so far:

- `MediaPlaylistEntry` (id, title, absolute url, duration) and `MediaInfo.PlaylistEntries` /
  `PlaylistSkippedCount`.
- `YtDlpService.ParseInfo` fills the entries for a `_type: playlist` dump; `ResolveEntryUrl` prefers
  `webpage_url`, accepts `url` only when it parses as absolute http(s) (a YouTube flat dump puts a bare id
  there), and reports anything else as skipped.
- `--selftest-playlist <fixture.json>` parses `build/verify/fixtures/playlist-flat.json` offline. Result:
  declared 4, usable 2, skipped 2, durations 125/90, URLs resolved correctly.

**Still to build:** the selection dialog in `AddDownloadWindow` and `DownloadManager.AddManyAsync` (insert
items paused without probing - `DownloadJob.PrepareAsync` already probes when each download starts), plus the
200-entry ceiling and the "Download now (N)" label.

**Order decision for the deferred batch:** playlists first, then proxy/auth, then scheduler. Rationale in the
design doc: playlists touch a new path and cannot break single downloads; proxy is contained to
`HttpRequestFactory`; the scheduler changes queue semantics for every existing user and needs its own plan.
### APP 5 playlists: feature complete (2026-12-11)

Built on top of the parsed entries:

- `DownloadManager.AddManyAsync` inserts picks **paused and without probing** (a 100-entry playlist would
  otherwise mean 100 yt-dlp processes); duplicates - already queued or repeated inside the batch - are skipped,
  and each name is made unique on disk.
- Dialog: `PlaylistCard` with a checkbox per entry (title + duration), *Select all / none / First 10*, first ten
  checked by default, a live "N of M selected" line and a `Download now (N)` label. More than 100 selected
  disables both buttons and explains why.
- `AddDownloadResult.Batch` carries the picks; `DownloadCoordinator.AddAsync` queues them and, when the user
  asked to start now, starts exactly those items.
- The panel only appears for `IsPlaylist`; a single video or a direct file behaves exactly as before, and
  switching the URL back to a normal link hides the panel again.

Verified end to end offline by `--selftest-playlist` on `build/verify/fixtures/playlist-flat.json`:
parse (4 declared / 2 usable / 2 skipped) **and** queue (`queued 2`, statuses `Paused`). `--selftest-addmany`
covers the batch rules separately (duplicates and invalid URLs skipped).

**Not yet verified:** the dialog's appearance with a real playlist URL - needs a live playlist or a manual
look. Everything below the UI is proven.

**Next in this batch:** proxy/auth (APP 4), then the scheduler (APP 3) with its own design doc.
### APP 4 proxy support: core done and proven (2026-12-11)

Design: `docs/design/proxy-auth.md`.

- `ProxyOptions` (enabled, url, user name, session-only password) + `ProxyRuntime.Current` so the media layer uses
  the same route without the engine reaching into Media.
- `DownloadManager.CreateHttpClient` applies `WebProxy` (`BypassProxyOnLocal` so loopback is never proxied) and
  credentials; `ApplyProxy` swaps the shared client live and disposes the old one.
- Settings: `proxy_enabled`, `proxy_url`, `proxy_username` are persisted; **the password never is** - it lives in
  memory for the session, which is also why a stolen downloads.db cannot leak it.
- `YtDlpService.AddNetworkArgs` adds `--proxy <url with credentials>` so video downloads obey the same policy.
- Settings window has a Proxy group (enable, URL, user name, password, with a note about the session-only password).

Verified by `--selftest-proxy`, which starts an in-process TCP proxy and downloads from a host that cannot
resolve:

```
probeTotalBytes 15 · status Completed · proxyRequests 3 · content NOVADM-PROXY-OK
control without proxy: HttpRequestException "No such host is known"
```

The control run proves the proxy was the only possible route.

**Still to do (second half of APP 4):** site authentication - 401/407 detection, a credential prompt, and a
retry that keeps the password in memory only. The design covers it; not implemented yet.
### Brave support (2026-12-11)

Brave is Chromium, so there is **no separate extension and no Brave store**: Brave users install the Chrome Web
Store listing (same id `cjfbmfigiapboicbadnhghadiechfeme`), which the host manifest already allowed. The only
missing piece was the native host registration, because Brave reads its own registry tree rather than Chrome's.

- `BrowserTarget.Brave` added; `IsChromium`, `ToCliName`, `TryParse` and `All` include it.
- `BrowserRegistry.BraveRoot = Software\BraveSoftware\Brave-Browser\NativeMessagingHosts`.
- The CLI message now says "chrome, edge, opera, brave or firefox", and `--register --browsers brave` works.

Registered on this machine against the installed host:
`HKCU\Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\com.novadm.nativehost` ->
`%LOCALAPPDATA%\NovaDM\NativeHost\com.novadm.nativehost.brave.json`, whose `allowed_origins` lists the sideload,
Edge, Opera and Chrome ids.

**Trap recorded:** a PowerShell edit that re-reads the file inside `WriteAllText` (instead of writing the edited
string) silently discards the change. Any "applied" edit must be read back and asserted.

Brave Beta/Dev/Nightly use different registry roots (`Brave-Browser-Beta`, ...); only Stable is registered today.
### Brave is a first-class browser (2026-12-11)

- `BrowserIntegrationDefaults.DefaultTargets` now includes Brave, so first run registers it automatically.
- The in-app instructions name Brave and `brave://extensions`; the Store note lists it as a store option.
- `build/verify/novadm-brave-test.ps1` loads the test copy into Brave, drives the overlay over CDP and asserts
  "Sent to NovaDM". Verified on Brave 159.1.101.63: **PASS**.

Development target list is now Chrome, Edge, Opera, Brave, Firefox.
### APP 4 second half: site sign-in (2026-12-11)

- `AuthenticationRequiredException` (host, status, realm) replaces "Server returned 401" for both 401 and 407;
  `HttpProber` raises it before anything else looks at the response.
- `SessionCredentials` keeps host -> credential **in memory only**. `HttpRequestFactory.Create` attaches a Basic
  Authorization header when one exists for that host, so the probe, every segment and the retry all inherit it.
  Nothing is persisted, so a copied database cannot leak a password and a restart asks again.
- UI: `Views/CredentialsPrompt` (code-built window) is shown by the Add dialog when a 401 arrives; on success the
  credentials are registered and the add is retried once.
- Verified by `--selftest-auth` against a local TCP server that answers 401 until the right Basic header arrives:

```
askedForSignIn true · askedHost 127.0.0.1 · status Completed · content NOVADM-AUTH-OK · ok true
```

**Not implemented:** yt-dlp has no --username/--password yet (media downloads from a password-protected site),
and NTLM/Negotiate/client certificates are out of scope by design. The proxy password path is separate and done.
### Version label in the sidebar (from 0.10.0)

The left panel shows `Version 0.10.0  ·  Standalone` (or `· Microsoft Store` in a packaged build) under the
category list. It is read from the assembly's informational version with any `+commit` metadata stripped, so it
answers "did the update actually install?" without an About box. Clicking it copies the text.

Verified by UI Automation on the running build: the element's name is exactly `Version 0.10.0  ·  Standalone`.

**Observation while testing:** at 150% scaling this 1180x680 window is taller than a 1280x800 screen, so the
bottom of the sidebar falls off-screen. Not new, but worth a look when the window chrome is next touched.
### APP 4 finished + APP 3 policy done (2026-12-11)

**yt-dlp credentials:** `AddNetworkArgs` now appends `--username/--password` from `SessionCredentials` for the
target host, so a password-protected video site behaves like a password-protected file. Verified inside
`--selftest-auth`, which now also asserts the argument list:
`--username mediauser --password mediapass` for the matching host, empty for another host.

**Scheduler (policy only, wiring next):**
- `DownloadStatus.Scheduled` (8), `DownloadItem.Priority` (0/1/2) and `ScheduledAt` (UTC).
- `ScheduleWindow` (local-time daily range, handles crossing midnight) and `DownloadScheduler.ComputeEligible`
  - pure, no timers - ordering High -> Normal -> Low then oldest first. `Queued` items are hand-started and
  ignore the window; `Scheduled` items need their time plus an open window.
- Verified by `--selftest-schedule`. First version of the test was **timezone-fragile** (built its clock in UTC
  while the window is local) and failed at +03:00; it now builds every instant from `TimeZoneInfo.Local`.

Still to do for 0.10.0: persistence columns + migration, the scheduler timer in the manager, priority/schedule
UI, settings for the window, then cut the release.
### Scheduler: storage and pump done (2026-12-11)

- Columns `priority` and `scheduled_at` are in the schema and in the projection, with an in-place migration
  (`PRAGMA table_info` then `ALTER TABLE ADD COLUMN`) so an existing database upgrades without losing its list.
- `DownloadManager.Schedule(item, when)` marks an item Scheduled and persists it; `PumpSchedule()` starts whatever
  is due and allowed. A `Timer` runs the pump every 5 s from `InitializeAsync` and is disposed in `ShutdownAsync`.
  `Start()` is idempotent and already enforces `MaxConcurrentDownloads`, so the pump never oversubscribes.
- Window settings persist as `schedule_enabled`, `schedule_start`, `schedule_end` (HH:mm, defaults 02:00-06:00).

Verified by `--selftest-schedule-pump` against a database built with the **old** schema:

```
migrated true · existingPriority 1 · reloadedPriority 2 · reloadedScheduled true
reloadedStatus Scheduled · afterPumpStatus Connecting · ok true
```

Two test bugs were found and fixed on the way: adding an unreachable URL through `AddAsync` failed at the probe
(use `AddManyAsync`, which does not probe), and reading the item's status *after* the pump had started the very
same object produced a false failure - the status is now snapshotted before pumping.

Still to do: the UI (priority menu, Schedule... dialog, window times in Settings, Scheduled in the grid), then cut
0.10.0.
### Scheduler: UI complete (2026-12-11)

- Right-click menu: **Priority** (High/Normal/Low, applies to every selected row) and **Schedule...**.
- `Views/SchedulePrompt` - code-built date + 24h time picker; the chosen local time is converted with
  `TimeZoneInfo.Local` before being stored as UTC.
- Settings has a **Download window** group (enable, from/to as HH:mm) with the explicit note that running
  downloads are never stopped when the window closes.
- A `Scheduled` row shows as "Scheduled" because the grid binds the enum directly; priority is persisted but not
  shown as a column yet (deliberate: the menu is enough for now, a column can come with the next UI pass).

Full suite after the change - all eight pass:

```
toolrepair ok · addmany ok · list ok · folders ok · schedule ok · proxy ok · auth ok · schedule-pump ok
```

Pending before the Friday release: manual look at the playlist dialog, the schedule dialog and the version label
in a Store build; then build 0.10.0 (installer + MSIX), write the notes, upload extension 0.5.1.
### 0.10.0 built (2026-12-11)

- `build\dist\NovaDM-Setup-0.10.0.exe` - 149.7 MB, sha256 `154AFC5B...78E3F` (+ `.sha256.txt`).
- `build\dist\NovaDM-0.10.0.0-x64.msix` - 189 MB, `runFullTrust` only, MinVersion 10.0.22000, validated.
- Notes: `docs/store/RELEASE-NOTES-0.10.0.md`. Extension 0.5.1 packages were built earlier and are held until
  0.5.0 clears in the stores.
- Priority is now also a **column** in the grid (converter shows High/Normal/Low), not just a context menu.

Not yet done: push tag `v0.10.0`, GitHub release, and the four store uploads (operator actions).
### Settings window: scroll + pinned footer (2026-12-11)

`SizeToContent="Height"` with no scroll meant that at 150% scaling the form grew past the screen and the
Save/Cancel row sat under the taskbar with no way to reach it. Now: fixed 640 height capped to
`SystemParameters.WorkArea.Height - 40`, a `ScrollViewer` body and a pinned footer (Open logs / Cancel / Save)
that is always visible. Verified by screenshot: scrollbar present, footer on screen, and the sidebar shows
`Version 0.10.0 · Standalone`.

Artifacts were rebuilt after this fix: installer sha256 `BD40FAA9...916775`, MSIX 0.10.0.0 rebuilt and
validated (runFullTrust only). Tag `v0.10.0` force-updated to the commit containing the fix.

**Trap recorded again:** `$t = $t.Replace(a,b) | ForEach-Object { ... }` reports the loop body even when the
replace matched nothing. Assert with `.Contains` after writing, not with the pipeline.
### 0.10.1 - playlist picks were not media items (2026-12-18)

Found while preparing the manual checks for 0.10.0, before any user tested a playlist:

1. `DownloadCoordinator.AddAsync`'s batch branch used `_manager.AddManyAsync`, which inserts **plain** items with
   no `MediaJobSpec`. `Resume` then fell through to the HTTP engine, which fetched the YouTube watch page and
   raised NotAFileException ("That link is a web page, not a file"). The offline test only proved queueing, not
   starting. Fix: each pick is registered like a single video - `RegisterExternalAsync` + spec in `_specs` +
   persisted `media:<id>` setting - and the playlist title becomes the file name (`AddDownloadWindow` now passes
   `FileName = entry.Title`).
2. The scheduler pump called `_manager.Start(item)` directly, which would send a due **media** item to the HTTP
   engine too. Fix: `DownloadManager.StartInterceptor` - PumpSchedule asks it first and the coordinator returns
   true after `StartMedia`. PumpSchedule now only pumps items with status `Scheduled` (Queued items are already
   on their way).
3. Covered: `--selftest-schedule-pump` now asserts the interceptor is called and the item stays Scheduled until
   the router takes it. All self-tests green.

Version bumped to **0.10.1**; `NovaDM-Setup-0.10.1.exe` sha256 `AFD5E8DF...416E2E`; `NovaDM-0.10.1.0-x64.msix`
rebuilt and validated (runFullTrust only). 0.10.0 assets were already published to GitHub and submitted to the
Store before the bug was found: they must be replaced by 0.10.1.
### 0.10.2 - the dialog still refused playlists (2026-12-18)

First real manual test on 0.10.1 pasted a genuine YouTube playlist URL and got
"This link is a playlist. Paste the link of a single video." That guard lives in
`AddDownloadWindow.AnalyzeAsync` (written before the picker existed) and returned before `ShowMedia` could ever
show the panel. The parser/queue tests never went through the dialog, so they could not see it.

Fix: a playlist with usable entries calls `ShowMedia` (which already shows PlaylistCard); empty/unusable
playlists get their own message. `MediaCard` (quality picker) is hidden for playlists.

Version 0.10.2 built: installer sha256 `82A9E53B...FAE8A1`, MSIX 0.10.2.0 runFullTrust only.
Lesson: test the entry point the user actually uses (paste -> Analyze), not just the functions below it.
### 0.10.3 - video jobs now obey "Simultaneous downloads" (2026-12-18)

First successful playlist run showed the picker working (100 entries, Download now (100)) but 8 active yt-dlp
jobs with the setting at 3, and the media-tools.log filled with `HTTP Error 403: Forbidden`. The
MaxConcurrentDownloads gate only existed in DownloadManager.ProcessQueue (HTTP jobs); StartMedia never checked it.

- `DownloadManager.RunningJobCount` exposes the running HTTP count.
- Coordinator: `_mediaQueue` + `_mediaPumpTimer` (1 s) + `PumpMediaQueue()`; StartMedia queues the item
  (Status Queued) when `_mediaRuns.Count + RunningJobCount >= MaxConcurrentDownloads`. Pump on run finish and on
  the timer; Interrupt/Delete/PauseAll remove waiting items.
- Connections per download never applies to video jobs (yt-dlp, MaxSegments = 1) - by design.

Installer 0.10.3 sha256 `1D905415...8DD127D`; MSIX 0.10.3.0 built. Note: first Inno build failed with
EndUpdateResource 110 (file locked by antivirus/scan); retry after 5 s succeeded.
### 0.10.4 - automatic retry for transient video errors (2026-12-18)

User report after the concurrency gate: with Simultaneous = 5 and 100 playlist videos, some items were left as
Error until reselected and resumed. media-tools.log shows two things:

1. `ERROR: unable to download video data: HTTP Error 403: Forbidden` (many) - YouTube rejecting a stream
   mid-download.
2. `WARNING: [youtube] No supported JavaScript runtime could be found. Only deno is enabled by default ...` on
   every run. yt-dlp 2026.10.26 warns YouTube extraction wants a JS runtime (Deno); none is installed
   (`%LOCALAPPDATA%\Programs\NovaDM\Tools` has only yt-dlp.exe and ffmpeg.exe). Likely contributes to 403s.

Implemented: `IsTransientMediaError` (403, 429, HTTP 5xx, timeouts, connection resets) + `_mediaAttempts`;
RunMediaAsync schedules up to 2 automatic retries after 8 s and 16 s; manual Resume resets the counter.
Pending design: bundle Deno and pass `--js-runtimes deno:<path>` (installer grows by the runtime size).
### NEXT BATCH (deferred by the user, 2026-12-18)

- **Bundle Deno with NovaDM and pass `--js-runtimes deno:<path>` to yt-dlp.** Removes the
  "No supported JavaScript runtime could be found" warning that yt-dlp prints before every YouTube download and
  should reduce the 403s seen on large batches. Estimate: +30-40 MB on the installer; needs its own verification.
  Deliberately deferred - not part of 0.10.4.