# Step-by-step: where to create accounts and what to upload

Follow this in order. Each step says which account, which URL, which file, and what to type.

> **One account covers two stores.** Microsoft Edge Add-ons *and* Microsoft Store both use **Partner
> Center**, so creating it once gives you both.

---

## Step 0 — Do these four things first (30 minutes, prevents rejection)

**0.1 Make a public privacy-policy URL.** Every store asks for one, and your repository is currently
**private**, so a `github.com/Busagwa/.../blob/...` link will 404 for reviewers. Pick one:

- **Easiest:** open <https://gist.github.com>, paste the contents of
  `docs/store/PRIVACY.md`, create it as a **public** gist, and copy its URL.
- Or make the repository public (you will need that anyway if you apply to SignPath/Certum for free
  signing), then use
  `https://github.com/Busagwa/SmartDownloadManager/blob/main/docs/store/PRIVACY.md`.

**0.2 Change the Firefox add-on id.** It is `novadm@example.com` today and reviewers dislike example
domains. Edit `BrowserExtension/Firefox/manifest.json` →
`browser_specific_settings.gecko.id`, change it to something on a domain you own (for example
`novadm@busagwa.dev`), then update the same id in
`NovaDM.NativeHost/BrowserIntegrationDefaults.cs`, rebuild, reinstall, and re-run:

```
"%LOCALAPPDATA%\Programs\NovaDM\NativeHost\NovaDM.NativeHost.exe" --register
```

Skip 0.2 only if you accept a likely rejection.

**0.3 Rebuild the store packages** (they carry the new Firefox id and the current code):

```
powershell -ExecutionPolicy Bypass -File build\Package-Extensions.ps1
```

**0.4 Collect the upload assets** (already in the repo):

| Asset | Path | Used by |
|---|---|---|
| Chromium store package | `build/dist/extensions/NovaDM-Chromium-0.4.0.zip` (**no `key`**) | Edge, Chrome |
| Chromium sideload package | `build/dist/extensions/NovaDM-Chromium-0.4.0-sideload.zip` (keeps `key`) | local "Load unpacked" only |
| Firefox package | `build/dist/extensions/NovaDM-Firefox-0.4.0.zip` | Firefox AMO |
| Store logo 300×300 | `docs/store/artwork/store-logo-300.png` | Edge (required), Chrome (optional tile) |
| Icon 128×128 | `docs/store/artwork/store-icon-128.png` | Chrome listing, AMO |
| Screenshot 1280×800 | `build/dist/extensions/screenshots/01-button-over-video.png` | all three |
| Screenshots 640×400 | `.../02-popup-detected-media.png`, `.../03-popup-settings.png` | all three |
| Listing text | `docs/store/chromium-edge-listing.md`, `docs/store/firefox-listing.md` | copy/paste |
| Privacy policy URL | from step 0.1 | all three |

---

## Step 1 — Microsoft Edge Add-ons (free, fastest approval — start here)

**Account:** Partner Center (Microsoft account or work account).

1. Create/sign in at <https://partner.microsoft.com/dashboard> — registration is **free**.
2. Open the Edge programme: <https://partner.microsoft.com/dashboard/microsoftedge/overview>
3. **Create new extension** → name it `NovaDM Download Assistant`.
4. **Packages** → upload `NovaDM-Chromium-0.4.0.zip`. This is the package **without `key`**: Edge
   rejects the field outright with *"The manifest shouldn't contain the key field."*
   *(Upload the same Chromium zip here as for Chrome. Do not upload the Firefox zip.)*
5. **Store listing** (per language, e.g. English):
   - Display name, short description, detailed description → paste from
     `docs/store/chromium-edge-listing.md`.
   - Category: **Productivity**. Language: English.
   - **Store logo:** `store-logo-300.png` (required, 300×300).
   - **Screenshots:** the three PNGs (1280×800 and 640×400 are both accepted).
   - Search terms: `download manager, downloader, video download, youtube`.
6. **Privacy** → paste the privacy-policy URL from step 0.1, and answer the data-usage questions:
   *no data collected, no data sold, not used for unrelated purposes*.
7. **Properties / Availability** → public, all markets.
8. **Submit**. Typical review: a few hours to ~3 business days. You get an email; the listing appears
   in the Edge Add-ons store.

---

## Step 2 — Firefox addons.mozilla.org (free, and it signs the package for you)

**Account:** Mozilla account (free).

1. Sign in / register at <https://addons.mozilla.org/developers/>.
2. **Submit a New Add-on** → upload `NovaDM-Firefox-0.4.0.zip`.
3. Choose **"On this site"** (listed publicly) — that is what gives users automatic updates and
   removes the temporary-add-on dance.
4. AMO **signs it automatically**; there is nothing to buy and no certificate to manage.
5. Fill the listing:
   - Name `NovaDM Download Assistant`, summary and description → `docs/store/firefox-listing.md`.
   - Category: **Download Management**. Tags: download, downloader, video, media.
   - License: pick one (MIT if you plan to open-source it, otherwise "All Rights Reserved").
   - Icon: AMO uses the icons inside the package (`icons/icon48.png`, `icon128.png`) — already there.
   - Screenshots: the same three PNGs.
   - **Privacy policy URL** from step 0.1.
6. Submit for review. Unlisted/self-distribution is signed instantly; a listed add-on goes through
   human review (typically 1–7 days for a new add-on).

> AMO will warn that this is **Manifest V2**. It still signs MV2 today, but a future MV3 migration is
> tracked in `PROJECT_CONTEXT.md` §7.

---

## Step 3 — Chrome Web Store ($5 one-time, slowest review)

**Account:** Google account, plus a **one-time $5 developer registration** (non-refundable).

1. Go to the developer dashboard: <https://chrome.google.com/webstore/devconsole>
2. Accept the developer agreement and **pay the $5** registration fee. (Reference:
   <https://developer.chrome.com/docs/webstore/register>)
3. **New item** → upload `NovaDM-Chromium-0.4.0.zip` (the same keyless package as Edge; Chrome also
   ignores the manifest `key` for store items and assigns its own id).
4. **Store listing** tab:
   - Description → `docs/store/chromium-edge-listing.md`.
   - Category **Productivity**, language English.
   - **Graphic assets:** at least one screenshot (1280×800 or 640×400). Store icon comes from the
     manifest; the small promo tile is optional.
5. **Privacy practices** tab — this is where Chrome rejects people:
   - **Single purpose:** paste the single-purpose statement from the listing doc.
   - **Permission justifications:** paste each row of the justification table
     (`nativeMessaging`, host access, `webRequest`, `downloads`, `storage`, `contextMenus`).
   - **Are you using remote code?** No.
   - **Data usage:** tick nothing (no data collected) — then confirm the three "I do not sell / do not
     use for unrelated purposes / do not use for creditworthiness" checkboxes.
   - **Privacy policy URL** from step 0.1.
6. **Distribution** → public, all regions.
7. **Submit for review.** New items with broad host permissions typically take **1–3 weeks**, and
   "broad host permissions" is the usual pushback — the justification table is written to answer it.

---

## Step 4 (optional, free) — winget, so people can install with one command

**Account:** GitHub account (you already have one).

1. Install the tool: `winget install Microsoft.WingetCreate`
2. From the folder with your installer:
   `wingetcreate new https://github.com/Busagwa/SmartDownloadManager/releases/download/v0.7.2/NovaDM-Setup-0.7.2.exe`
3. It opens a browser to authenticate, builds a manifest, and submits a PR to
   <https://github.com/microsoft/winget-pkgs>.
4. Upload `NovaDM-Setup-0.7.2.exe` as a **GitHub Release asset first** — winget needs a stable URL.
   (Your repo is private; either make it public or host the exe somewhere public.)
5. After merge, users install with: `winget install NovaDM.NovaDM`.

This is free and gives your installer a trust signal, but it does **not** remove the SmartScreen
warning — the file is still unsigned.

---

## Step 5 (optional) — sign the desktop app without paying

Two routes, both free, both reviewed:

**A. SignPath Foundation** (open-source only)
1. Apply at <https://about.signpath.io/foundation> → "Apply for Free Code Signing".
2. Apply with the GitHub org/repo that publishes releases; they require the project to be open source
   and built from a public CI.
3. If approved, signing happens in their pipeline and the publisher appears as *SignPath Foundation*.
   Note: applications are declined sometimes — two OSS projects now report that publicly.

**B. Certum open-source certificate**
1. See <https://certum.eu/> → code signing → open-source programme.
2. Free certificate for OSS, issued after identity verification; can be stored on a virtual card (no
   hardware token).
3. When you have the `.pfx`, sign every build with the pipeline that is already wired up:
   ```
   powershell -ExecutionPolicy Bypass -File build\Build-Installer.ps1 -PfxPath .\novadm.pfx -PfxPassword 'secret'
   ```

**C. If you would rather pay nothing and still get no warning:** publish the app through the
**Microsoft Store** (same Partner Center account as Edge, now with **no registration fee**). This
requires packaging as **MSIX**; Store-signed packages do not trigger SmartScreen. That packaging work
is not done yet — it is the next engineering task, not an account problem.

---

## What goes where — one table

| Account / console | URL | File to upload | Cost |
|---|---|---|---|
| Partner Center → Edge Add-ons | <https://partner.microsoft.com/dashboard/microsoftedge/overview> | `NovaDM-Chromium-0.4.0.zip` | Free |
| Mozilla AMO | <https://addons.mozilla.org/developers/> | `NovaDM-Firefox-0.4.0.zip` | Free |
| Chrome Web Store | <https://chrome.google.com/webstore/devconsole> | `NovaDM-Chromium-0.4.0.zip` | $5 once |
| Partner Center → Microsoft Store | <https://partner.microsoft.com/dashboard> | MSIX of the app (not built yet) | Free |
| winget-pkgs | <https://github.com/microsoft/winget-pkgs> | PR from `wingetcreate` | Free |
| SignPath Foundation | <https://about.signpath.io/foundation> | application, not a file | Free |

## After the first approval

- Bump the extension version (`BrowserExtension/*/manifest.json`) for every update; stores reject a
  re-upload with the same version.
- Keep the Chromium `key` in the manifest. It pins the extension id, which is what the installed
  native host allows — remove it and every store user breaks with
  "Specified native messaging host not found".
- Store installs update themselves, so your friends no longer need "Load unpacked" or a Chrome
  restart.
