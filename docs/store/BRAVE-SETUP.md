# Making NovaDM work in Brave

Written for a user on **NovaDM 0.9.0** (the current release) whose two errors were:

1. `yt-dlp failed (exit code -1): Could not load PyInstaller's embedded PKG archive` - a damaged video tool.
2. `NovaDM: Specified native messaging host not found` - Brave could not find NovaDM at all.

Both are fixable in a few minutes. Brave is Chromium, so the Chrome Web Store extension is the right one; there
is no Brave version to install separately.

---

## Step 1 - update NovaDM

Install the current release: <https://github.com/Busagwa/SmartDownloadManager/releases/latest> (Windows 10/11)
or the Microsoft Store (Windows 11). **Open NovaDM once and leave it running** - the first launch is what sets
NovaDM up on the machine.

## Step 2 - repair the video tool

The `PyInstaller` error means the file
`%LOCALAPPDATA%\NovaDM\Tools\yt-dlp.exe` is truncated or was modified (antivirus, an interrupted copy, a disk
problem). Two ways to fix it, either is enough:

- **In the app:** Settings -> **Update video tools**. It downloads a verified copy and replaces the damaged one.
- **Manually:** delete `%LOCALAPPDATA%\NovaDM\Tools\yt-dlp.exe`, then reopen NovaDM and run *Update video
  tools*.

From version 0.10.0 NovaDM notices the damage itself, restores the bundled copy and retries - no user action.

## Step 3 - register NovaDM for Brave

Brave reads its own registry location, not Chrome's, and 0.9.0 does not write it. Run **one command** - no
administrator rights needed, it only touches your own user account:

```
reg add "HKCU\Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\com.novadm.nativehost" /ve /t REG_SZ /d "%LOCALAPPDATA%\NovaDM\NativeHost\com.novadm.nativehost.chrome.json" /f
```

Why this works: the manifest it points at lists *every* NovaDM extension id (Chrome Web Store, Edge, Opera and
the local test build), and Brave only checks that the id it is running is on that list. The file name mentions
Chrome but the contents are browser-neutral.

From 0.10.0 this happens automatically on first run, and `NovaDM.NativeHost.exe --register --browsers brave`
does the same thing explicitly.

## Step 4 - restart Brave completely

Registry keys are read when the browser starts. Close **every** Brave window - and check the tray icon, because
Brave keeps running in the background when "Continue running background apps" is enabled. Then open it again.

## Step 5 - install the extension

Install from the Chrome Web Store in Brave: <https://chromewebstore.google.com/detail/novadm-browser-integration/cjfbmfigiapboicbadnhghadiechfeme>

If you already installed it from the store, skip this step. If you previously loaded it as an unpacked
"developer mode" folder, **remove that copy and use the store one** - one copy is enough and the store build
updates itself.

## Step 6 - test

Open any page with a video (YouTube is the easiest), hover the video, and click **Download with NovaDM**. The
button should change to **Sent to NovaDM** and the download appears in the app.

If NovaDM is closed, the click starts it - that works from 0.9.0 onward and takes a few seconds the first time.

---

## Reassurance about the Chrome warning

Brave does **not** show *"This extension is not trusted by Enhanced Safe Browsing"*. That warning belongs to
Chrome's Enhanced Safe Browsing and reflects how new the extension is, not anything wrong with it. Nothing
needs to be done in Brave.

## If something still fails

| Symptom | Check |
|---|---|
| *native messaging host not found* still | `reg query "HKCU\Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\com.novadm.nativehost"` - must print the manifest path; then fully quit and reopen Brave |
| Button appears, click does nothing | In `brave://extensions`, open the extension's **service worker** console and look for the error; also check that `%LOCALAPPDATA%\NovaDM\NativeHost\NovaDM.NativeHost.exe` exists |
| Video downloads fail again | Settings -> **Update video tools**; the log at `%LOCALAPPDATA%\NovaDM\logs\media-tools.log` names the cause |
| Nothing at all happens | Make sure the app is installed (not just the extension) and has been opened once |

Logs live in `%LOCALAPPDATA%\NovaDM\logs\` - `media-tools.log` for video problems, `host.log` for the
browser bridge.
