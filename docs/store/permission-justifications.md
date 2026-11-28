# Permission justifications — paste-ready (Edge Add-ons and Chrome Web Store)

Both stores ask the same thing: one justification per permission, a single-purpose statement, and a
data-usage declaration. Each field allows 1000 characters; the texts below are deliberately specific
("what it does, why nothing less works") because vague answers are the most common rejection cause.

---

## Single purpose statement

```
This extension has one purpose: to hand downloads from the browser to the NovaDM desktop download
manager running on the same computer.
```

---

## nativeMessaging

```
This extension's only purpose is to hand downloads to the NovaDM desktop application installed on the
same PC. nativeMessaging is the only mechanism a browser extension can use to reach a local program;
there is no server, no remote endpoint, and no other network traffic. Without this permission the
extension cannot do anything at all, which is why the permission is core rather than optional.
```

## contextMenus

```
Adds two right-click items that are the primary way to start a download without hovering a video:
"Download with NovaDM" on a link, video or audio element, and "Download the video on this page" on the
page itself. They only appear in the context menu and perform no background work.
```

## downloads

```
Used to notice a download the user starts in the browser, cancel the browser's own copy, and pass the
URL to NovaDM so the file continues there with resume and multiple connections. The extension reads
only the URL and referrer of downloads it is handing over; nothing about the download history is stored
or transmitted anywhere.
```

## webRequest

```
Observational only. Streaming sites load media (.m3u8, .mpd, .mp4) through JavaScript, so the page
address alone cannot identify the video. The extension reads request URLs and response Content-Type
headers so it can offer those media items to the user. It never blocks, modifies, redirects or cancels
a request, and the values are only passed to the local NovaDM application.
```

## storage

```
Stores a single setting: whether browser downloads should be taken over by NovaDM (the switch in the
toolbar popup). Nothing else is written, and the value never leaves the device.
```

## Host permissions (all sites / `http://*/*` and `https://*/*`)

```
The in-page download button must work on whichever site the user watches a video on, and media is
often served from a different domain than the page (CDNs and iframe players), so a fixed site list
cannot cover it. The content script only reads the geometry of <video> elements and the addresses of
media requests; it does not read page text, form fields, passwords, cookies or browsing history. Every
value stays on the device: it is sent only to the local NovaDM application over native messaging.
```

---

## The rest of the Privacy page

| Question | Answer |
|---|---|
| Remote code | **No.** All JavaScript ships inside the package; nothing is fetched or evaluated at runtime. |
| Data collected | **None.** No analytics, no telemetry, no accounts, no advertising. |
| Data sold / shared | **No.** |
| Used for purposes unrelated to the single purpose | **No.** |
| Used to determine creditworthiness | **No.** |
| Privacy policy URL | The public gist URL (see `PRIVACY.md`). |

**One nuance, answered honestly:** if a form offers "website content" as a data category and insists on
a selection, the correct answer is that this extension *processes* the current page address and media
addresses locally but never transmits them off the device. Say that in the justification rather than
ticking a category and leaving it unexplained — a false "collects nothing" that appears to contradict
the code is worse than a clear "processes locally, never transmitted".

---

## Reviewer note (paste where the form allows free text)

```
The extension is inert without the NovaDM desktop application, and says so ("NovaDM is not running")
instead of failing silently. That is expected behaviour, not a broken submission. The desktop app is
distributed separately and registers the native messaging host per user with no administrator rights.
```
