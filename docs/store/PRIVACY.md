# NovaDM Browser Integration — Privacy Policy

Last updated: 2026-11-27

NovaDM Browser Integration is a browser extension that connects your browser to the **NovaDM
desktop download manager** installed on your own computer. This policy explains exactly what it does
with your data. It is short because the extension does very little.

## Summary

**Nothing is collected, transmitted to us, sold, or shared.** The extension has no servers and makes
no network requests of its own.

## What the extension processes, and where it goes

| Data | Why | Where it goes |
|---|---|---|
| The address (URL) of the page you are on | To identify the video or file you want | Sent to the NovaDM application **on your computer** over a local connection (native messaging) |
| Media addresses the page requests (`.m3u8`, `.mpd`, `.mp4`) | To offer the stream a player is using | Same: local NovaDM application only |
| The URL of a download you start | So NovaDM can continue it | Same: local NovaDM application only |
| Your browser's user-agent string and the page as referrer | Some servers reject downloads without them | Same: local NovaDM application only |
| One setting: whether downloads are taken over | To remember your choice | Stored locally in your browser (`storage.local`) |

No data is sent to the developer of this extension or to any third party. There is no analytics, no
telemetry, no advertising, no account, and no tracking of any kind.

## What the extension does not do

- It does not read the content of the pages you visit beyond the video element's geometry and the
  media requests the page itself makes.
- It does not collect browsing history, form data, passwords, or personal communications.
- It does not execute remote code. Every script is contained in the installed package.
- It does not use cookies or identifiers to recognise you.

## Permissions and why they are needed

| Permission | Reason |
|---|---|
| `nativeMessaging` | The extension's entire purpose: talk to the local NovaDM application. |
| Host access to all sites | The download button must work on whichever site you are watching a video on, and media can be served from any domain. |
| `webRequest` | Observational only, to list media the page loads. Requests are never blocked or modified. |
| `downloads` | To detect a download you started and hand it to NovaDM. |
| `storage` | To remember the one setting. |
| `contextMenus` | The "Download with NovaDM" right-click item. |

## Data stored by the desktop application

Downloads, settings and logs are stored by the NovaDM **application** on your computer, under
`%LOCALAPPDATA%\NovaDM`. That is governed by the application's own behaviour: it never uploads
anything either. Logs are local text files you can read, and they redact cookies and URL query
strings.

## Removing your data

Uninstalling the extension removes its stored setting. Uninstalling the NovaDM application removes
its program files; download history and logs under `%LOCALAPPDATA%\NovaDM` can be deleted manually.

## Changes

If this policy ever changes, the updated version will be published at this same address with a new
date. If a future version were to collect anything, that would be an opt-in feature and described
here first.

## Contact

Open an issue on the project's GitHub repository: <https://github.com/Busagwa/SmartDownloadManager>
