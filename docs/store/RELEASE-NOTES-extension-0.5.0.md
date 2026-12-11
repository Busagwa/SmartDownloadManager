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
