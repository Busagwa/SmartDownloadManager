# NovaDM Browser Integration — store listing copy

Copy for the Chrome Web Store and Microsoft Edge Add-ons. Both take the same zip
(`build/dist/extensions/NovaDM-Chromium-<version>.zip`).

## Name

`NovaDM Download Assistant`

## Short description (max 132 characters)

`Sends the video you are watching, or any download you start, to the NovaDM download manager on your PC.`

## Detailed description

```
NovaDM is a Windows download manager. This extension connects your browser to it, so downloads
happen in NovaDM instead of the browser.

WHAT IT DOES

• A "Download with NovaDM" button appears over the video you are watching. Click it and NovaDM
  shows its title and quality options, then downloads it.
• Media the page loads in the background (.m3u8, .mpd, .mp4) is detected and offered, so player
  pages with no visible video element still work.
• When you start a download in the browser, NovaDM takes it over: the browser copy is cancelled and
  the file goes into NovaDM's queue with resume, multiple connections and a speed limit.
• Right-click any link or video for "Download with NovaDM".

WHAT YOU NEED

The NovaDM desktop application must be installed on the same PC. The extension is only the bridge:
without the desktop app it can do nothing, and it will tell you so instead of failing silently.

GET THE APP
NovaDM runs on Windows 10 and 11. Download it free from:
https://github.com/Busagwa/SmartDownloadManager/releases/latest
Install the app first, then use this extension. The in-app "Browser extension" button shows how to load
the extension and opens the folder for you.

PRIVACY

• Nothing is uploaded. This extension has no servers.
• The page address and the media addresses it detects are sent to the NovaDM application on your
  own computer over a local connection.
• No analytics, no tracking, no accounts, no advertising.
• Settings (the download-takeover switch) are stored locally in your browser.
```

## Category

Productivity (Chrome) / Productivity (Edge)

## Single purpose statement (required by Chrome Web Store)

```
This extension has one purpose: to hand downloads from the browser to the NovaDM desktop download
manager running on the same computer.
```

## Permission justifications (the review form asks for each one)

| Permission | Justification |
|---|---|
| `nativeMessaging` | The entire function: it talks to the locally installed NovaDM application. No remote endpoint is used. |
| `host_permissions: <all_urls>` | The in-page button must work on any site the user watches a video on, and detected media can come from any domain (CDNs, iframes). Nothing is read from pages except the video geometry and the media requests they make. |
| `webRequest` | Observational only. It lists media responses (.m3u8/.mpd/.mp4) so the user can download them. It never blocks, redirects or modifies a request. |
| `downloads` | To detect a download the user started, cancel the browser's own copy, and hand the URL to NovaDM. |
| `storage` | Remembers one setting: whether browser downloads are taken over. |
| `contextMenus` | Adds the "Download with NovaDM" right-click item. |

## Data usage answers (Chrome Web Store "Privacy practices")

- Does it collect personally identifiable information? **No**
- Health, financial, authentication, personal communications, location, web history? **No**
  (page URLs and media URLs are processed locally and never transmitted off the device)
- Does it sell data to third parties? **No**
- Is it used for purposes unrelated to the single purpose? **No**
- Remote code? **No** — all JavaScript ships inside the package.

## Screenshots

1280×800 PNG, in `build/dist/extensions/screenshots/`:

1. `01-button-over-video.png` — the floating button over a video.
2. `02-popup-detected-media.png` — the toolbar popup listing detected media.
3. `03-popup-settings.png` — the takeover switch.

## Notes for the reviewer

- The extension is inert without the desktop app, and says "NovaDM is not running" in that case.
  That is expected behaviour, not a broken submission.
- The desktop app (NovaDM-Setup-*.exe) is the companion download; it registers the native messaging
  host per user, with no administrator rights.
- Edge Add-ons: the same zip is accepted; Edge does not support Chrome's `key` field differently, and
  the pinned id keeps the native host allow-list valid.
