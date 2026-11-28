# Firefox listing copy (addons.mozilla.org)

Upload `build/dist/extensions/NovaDM-Firefox-0.4.1.zip`. AMO signs the package, so no
self-signing is needed and the temporary-add-on step disappears for users.

## Name

`NovaDM Download Assistant`

## Summary (max 250 characters)

`Sends the video you are watching, or any download you start, to the NovaDM download manager on your PC. Requires the NovaDM desktop app.`

## Description

Same body as the Chromium listing (`chromium-edge-listing.md`), plus:

```
FIREFOX NOTES

• Firefox only allows unsigned add-ons as temporary add-ons, so install NovaDM from this page rather
  than loading the folder manually - the version here is signed by Mozilla and survives restarts.
• The desktop application must be installed; this add-on is the bridge to it.

GET THE APP
NovaDM runs on Windows 10 and 11. Download it free from:
https://github.com/Busagwa/SmartDownloadManager/releases/latest
Install the app first, then use this extension. The in-app "Browser extension" button shows how to load
the extension and opens the folder for you.
```

## Categories / tags

Category: Download Management. Tags: download, downloader, video, media, youtube.

## Technical notes for review

- **Manifest V2.** The add-on uses `background.scripts` (a background page), `browser.webRequest`
  in observation mode, `browser.downloads`, `browser.storage`, `browser.contextMenus` and
  `nativeMessaging`. AMO still signs MV2 and warns; a WebExtension MV3 migration is tracked in the
  handoff document (`PROJECT_CONTEXT.md`, section 7).
- **The `browser_specific_settings.gecko.id` is `novadm@users.noreply.github.com`** (permanent as of
  version 0.4.1). It matches `BrowserIntegrationDefaults.FirefoxExtensionId` and the registered host
  manifest, so nothing else needs changing before submission. Do not change it after the first upload:
  AMO treats the id as the add-on's identity and a new id means a new listing.
- **No remote code**, no `eval`, no injected third-party scripts. The only network activity is the
  user's own pages plus the local native-messaging channel.

## Screenshots

1280×800 PNG, same three as the Chromium listing.
## AMO requires a data-collection declaration (since 2025-11-03)

New submissions are rejected without it:

```
The "data_collection_permissions" property is missing.
```

The manifest declares it under `browser_specific_settings.gecko`:

```json
"data_collection_permissions": {
  "required": ["none"]
}
```

`none` is correct for NovaDM: the extension transmits nothing off the device - it talks only to the local
NovaDM application over native messaging. If a future version ever collected anything, this block would
have to list the categories (for example `browsingActivity`, `websiteContent`) and the store would show
them to users at install time.

Source: <https://developer.mozilla.org/en-US/docs/Mozilla/Add-ons/WebExtensions/manifest.json/browser_specific_settings>
## AMO submission questions that are easy to get wrong

| Question | Answer | Why |
|---|---|---|
| "Do You Need to Submit Source Code?" (code generators, minifiers, webpack, template engines) | **No** | The package is hand-written source: no bundler, no minifier, no transpiler. Saying yes would oblige us to ship a source package plus build steps that reproduce the exact submitted file. |
| "This add-on is experimental" | No | It is a released, supported build. |
| "requires payment, non-free services or software, or additional hardware" | **Yes** | It requires the NovaDM desktop application. AMO then shows users a notice; hiding it invites rejection. |
| License | All Rights Reserved until a `LICENSE` file exists | The repository is public but unlicensed. Add MIT (or another OSI license) before switching, which is also a prerequisite for free OSS code signing. |
| Version history | 0.4.0 placeholder id → 0.4.1 permanent id → **0.4.2** adds `data_collection_permissions` | 0.4.0 and 0.4.1 were rejected by AMO validation. |