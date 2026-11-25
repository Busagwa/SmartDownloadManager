# PROJECT_CONTEXT.md: SmartDownloadManager (NovaDM)

> Handoff document, last updated 2026-11-20. Written so GitHub Copilot (Chat, Agent mode, inline) and any new developer can continue the project in Visual Studio without the original chat history.
>
> **Copilot tip:** keep this file in the repository root, and copy the section "Rules for Copilot" into `.github/copilot-instructions.md` so Copilot loads it automatically on every request. In Copilot Chat you can also reference it with `#file:PROJECT_CONTEXT.md`.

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
| 4B | NativeHost, browser manifests, registration, and browser extensions | **In Progress** |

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

**Milestone 3: Browser Manifest and Registration Foundation — Complete**
- Added manifest generation for Chromium `allowed_origins` and Firefox `allowed_extensions`.
- Added explicit per-user `HKCU` registration and unregistration for Chrome, Edge, Opera, and Firefox.
- Kept registration side-effect-free until explicitly invoked; no elevation or system-wide installation is used.

**Verified:**
- Full solution build succeeds after Milestone 3.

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

---

## 6. Known bugs, limitations and risks

None of these are crash bugs reported by the user; they are known gaps to fix or consciously accept.

1. **Not yet verified:** Phase 3B on the user's machine, and the Phase 1.1 per-IP scale-down against `proof.ovh.net` (the original stall at 25% with 8 segments).
2. **`MaxSegments` is lowered permanently** for an item after any "limit suspected" event. A one-off network blip with several workers can also trigger it, costing speed on that item. Idea: slow re-probe that raises the ceiling again.
3. **Cookies are stored in plain text** in the `cookie` column of SQLite (needed to resume authenticated downloads). Revisit before the extension forwards real session cookies (consider DPAPI via `ProtectedData`, or not persisting them).
4. **Deleting a media item** removes the row and the final file, but yt-dlp `.part` / `.ytdl` fragments can remain in the download folder.
5. **Merge needs about 2x the file size** of free disk space (parts plus merged output). A pre-check is not implemented.
6. **Pause == Stop** except for the label shown.
7. **Speed limit is not global across engines:** the `RateLimiter` is shared by HTTP downloads only; each yt-dlp process gets its own `--limit-rate`.
8. **Thumbnails:** WPF cannot decode WebP, so some video thumbnails in the Add dialog stay blank (harmless).
9. **Playlists are rejected** with a message; only single videos are supported.
10. **Single-instance IPC validation:** `InstanceMutex`, named-pipe transport, and secondary-instance handoff are implemented in Phase 4A; continue regression testing startup, shutdown, mutex release, and concurrent requests.
11. **Category filter staleness:** when a media file name changes on completion, the grid is refreshed on `DownloadFinished` and on category change, not on every property change.
12. **Media items after restart** show percent derived from stored bytes (the in-memory `MediaPercent` is not persisted).
13. **Assumptions to re-check if they break:** WPF-UI is 4.x (3.x puts `SymbolRegular` etc. in a different namespace); Hardcodet namespace is `Hardcodet.Wpf.TaskbarNotification`.
14. **No automated tests** exist yet.

---

## 7. Next steps (in order)

1. **Verify Phase 3B** with the checklist in section 9; fix anything that fails.
2. **Verify Phase 1.1** against a connection-limited server and watch `MaxSegments` shrink in the DB.
3. **Phase 4B, browser integration:**
    - Create project `NovaDM.NativeHost` (console, .NET 10, self-contained single file) implementing the native messaging protocol: 4-byte little-endian length prefix, UTF-8 JSON, validation, timeouts, and forwarding each message to the existing desktop pipe.
    - Define the browser-to-app message contracts for ping, activation, direct downloads, and media requests, including versioning, request IDs, bounded fields, and sanitized errors.
    - Generate browser manifests: Chromium uses `allowed_origins` (`chrome-extension://<id>/`), Firefox uses `allowed_extensions`.
    - Add per-user registry registration at install or explicit setup (HKCU, no admin): Chrome `HKCU\Software\Google\Chrome\NativeMessagingHosts\<host>`, Edge `HKCU\Software\Microsoft\Edge\NativeMessagingHosts\<host>`, Opera uses the Chromium registration model, and Firefox `HKCU\Software\Mozilla\NativeMessagingHosts\<host>`. Values point to the full host manifest paths.
    - Implement the browser extension background layer (service worker in Chromium / compatible Firefox background scripts) using `connectNative` / `sendNativeMessage`.
    - Add browser download interception and media detection through `downloads.onCreated`, non-blocking `webRequest` handling for `.mp4`, `.m3u8`, `.mpd`, and media content types, plus the content-script floating overlay.
    - Hook incoming extension messages to `LinkPromptService.PromptAsync(url, referer, cookie, userAgent, force: true)` and `DownloadCoordinator.AddAsync` on the UI thread (`Application.Current.Dispatcher`).
    - Add scoped cookie forwarding only after security review; keep browser cookies transient, avoid logging them, and do not expand plaintext persistence without an approved protection strategy.

### Draft native messaging protocol (app <-> extension)

```jsonc
// extension -> app
{ "type": "download",  "url": "...", "referer": "...", "userAgent": "...", "cookie": "k=v; ...", "fileName": "optional", "silent": false }
{ "type": "media",     "pageUrl": "...", "streamUrl": "...", "title": "...", "referer": "...", "userAgent": "...", "cookie": "..." }
{ "type": "ping" }
// app -> extension
{ "type": "ack",   "accepted": true }
{ "type": "error", "message": "..." }
{ "type": "pong",  "version": "1.0.0" }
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

1. Open the solution in Visual Studio (.NET 10 SDK installed).
2. Make sure `Tools\yt-dlp.exe` and `Tools\ffmpeg.exe` exist in the project with **Copy to Output Directory = Copy if newer**.
3. Press **F5**. The first run creates `%LOCALAPPDATA%\NovaDM\downloads.db`; downloads go to the user's `Downloads` folder by default.
4. If the app seems not to start, check `App.xaml` has **no `StartupUri`** (the app creates `MainWindow` itself after initializing the coordinator).
5. Sanity tests: direct file (`https://proof.ovh.net/files/100Mb.dat`), a YouTube link, close mid-download and relaunch to confirm resume.
