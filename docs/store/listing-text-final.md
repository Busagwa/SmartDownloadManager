# Final listing text (copy-paste)

Used by the Microsoft Edge Add-ons, Chrome Web Store and Opera listing forms.

## Detailed description (Edge requires >= 250 characters)

```text
NovaDM Browser Integration connects your browser to the NovaDM download manager on your PC, so downloads happen in NovaDM instead of the browser.

WHAT IT DOES
- Adds a "Download with NovaDM" button over the video you are watching. Click it and NovaDM shows the title and quality options, then downloads it.
- Detects media the page loads in the background (.m3u8, .mpd, .mp4), so player pages with no visible video element still work.
- Takes over downloads you start in the browser: the browser copy is cancelled and the file continues in NovaDM's queue with resume, multiple connections and a speed limit.
- Right-click any link or video to send it to NovaDM.
- The toolbar popup lists what was detected on the current page and lets you send any item.

WHAT YOU NEED
The NovaDM desktop application must be installed on the same PC. This extension is only the bridge: without the desktop app it cannot do anything, and it says so instead of failing silently.

GET THE APP
Download NovaDM free for Windows 10 and 11:
https://github.com/Busagwa/SmartDownloadManager/releases/latest
Install the app first, then use this extension.

PRIVACY
- Nothing is uploaded. The extension has no servers.
- The page address and the media addresses it detects are sent only to the NovaDM application on your own computer, over a local connection.
- No analytics, no tracking, no accounts, no advertising.
- The download-takeover setting is stored locally in your browser.
```

## Short description / summary (<= 132 characters)

```text
Adds a Download button over videos and sends downloads to the NovaDM app on your PC.
```

## Notes

- Edge, Chrome and Edge Add-ons all accept this text unchanged; Opera takes its text from the package
  manifest (see PUBLISHING.md).
- The GET THE APP block is essential: reviewers and users both need to know the extension alone does
  nothing without the desktop app.