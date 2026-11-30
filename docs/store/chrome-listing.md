# Chrome Web Store submission — NovaDM Browser Integration

Package: `build\dist\extensions\NovaDM-Chromium-0.4.0.zip` (keyless — the store assigns the ID)
Dashboard: <https://chrome.google.com/webstore/devconsole> ($5 one-time, per developer account)

## Before you start

- A Google account you will keep: the $5 is tied to it permanently and cannot be transferred.
- A payment method for the one-time registration fee.
- **Trader status (EU DSA).** The console asks whether you are a "trader" under the Digital Services Act.
  Choose **non-trader** for a free personal project — the extension then is not listed in the EU. Choosing
  trader requires a verified business address and contact details shown publicly.

## Listing tab

| Field | Value |
|---|---|
| Name | `NovaDM Download Assistant` |
| Short description (132 max) | `Adds a Download button over videos and sends downloads to the NovaDM app on your PC.` |
| Detailed description | the 1,457-character block from `listing-text-final.md` |
| Category | `Productivity` |
| Language | `English (United States)` |
| Store icon | from the package (128×128) |
| Screenshots | `01-button-over-video.png` (1280×800) plus the two 640×400 popup shots |
| Promotional images | optional: `tile-small-440x280.png`, `tile-large-1400x560.png` |

## Privacy tab — single purpose

```
NovaDM Download Assistant hands download URLs from the browser to the NovaDM download manager installed
on the same computer. It adds a download button over videos, reports the media a page has loaded, and -
when the user turns it on - takes over browser downloads so the file continues in NovaDM.
```

## Privacy tab — permission justifications

Each box must explain what the permission is used for. Paste these verbatim.

**`nativeMessaging`**
```
Required for the extension's only function: it sends the download URL to the NovaDM desktop application the
user installed, through a native messaging host registered on that computer. No data leaves the machine;
the message is a URL and a request type, sent over a local pipe to a program the user chose to install.
```

**`contextMenus`**
```
Adds a "Download with NovaDM" item to the right-click menu on links and videos, so the user can send
something to NovaDM without opening the popup.
```

**`downloads`**
```
Used only when the user enables "Take over browser downloads": the extension notices that a download has
started, cancels the browser's copy, and passes the URL to NovaDM so the download continues there with
resume support. When takeover is off, this permission does nothing.
```

**`webRequest`**
```
Observation only. It reads the URLs of media requests (.m3u8, .mpd, .mp4 and similar) so the popup can list
what the current page has loaded and offer it to the user. It never blocks, redirects or modifies a request,
and no request data is stored or transmitted anywhere except to the local NovaDM application.
```

**`storage`**
```
Stores two small preferences locally: whether download takeover is enabled, and the last detected media per
tab so the popup can display it. Nothing is synced or uploaded.
```

**Host permission (`<all_urls>`)**
```
A video can appear on any website, and the media itself is usually served from a different domain (a CDN or
an embedded player), so no fixed list of sites can cover it. The extension reads the page's media request
URLs and the page address in order to offer the download, and sends them only to the NovaDM application on
the same computer - never to a server. It does not read page text, form fields, passwords or cookies.
```

## Privacy tab — data usage

| Question | Answer |
|---|---|
| Collects personally identifiable information | No |
| Collects health information | No |
| Collects financial and payment information | No |
| Collects authentication information | No |
| Collects personal communications | No |
| Collects location | No |
| Collects web history | No — page and media URLs are processed in memory and handed to a local program; nothing is stored remotely or transmitted to the developer |
| Collects user activity | No |
| Collects website content | No |
| Uses remote code | **No** |
| Has a privacy policy | Yes — the public gist URL |

## Distribution tab

| Field | Value |
|---|---|
| Visibility | Public |
| Regions | All regions where the extension can be listed |
| Pricing | Free |
| Payments | None |

## What to expect

- Review typically takes **1–3 business days** for a first submission; permission reviews with host access
  can take longer.
- The most common rejection for this class of extension is an **unclear single purpose** or a **broad host
  permission without justification**. Both are answered above; if a rejection arrives, fix the exact field
  named in the email and resubmit — it does not cost anything extra.
- After approval, note the new extension ID from the dashboard and register it with the native host:

```
powershell -ExecutionPolicy Bypass -File build\Add-StoreOrigin.ps1 -ExtensionId <chrome-web-store-id>
```

  Without that step the store build installs and then fails with "native messaging host not found", exactly
  as happened with Edge and Opera.
