# Publishing checklist

Everything here is free except the Chrome Web Store's one-time developer fee.

## 1. Build the packages

```
powershell -ExecutionPolicy Bypass -File build\Package-Extensions.ps1
```

Writes to `build/dist/extensions/`:

| File | Goes to |
|---|---|
| `NovaDM-Chromium-<version>.zip` | Chrome Web Store **and** Microsoft Edge Add-ons — **no `key`** field |
| `NovaDM-Chromium-<version>-sideload.zip` | Local "Load unpacked" only — keeps `key` so the pinned id matches the native host |
| `NovaDM-Firefox-<version>.zip` | addons.mozilla.org (AMO signs it) |

Edge rejects the manifest `key` ("The manifest shouldn't contain the key field"), and the Chrome Web
Store assigns its own id regardless, so **store packages are built without `key`** and the side-load
package keeps it.

Store ids are handled by `build\Add-StoreOrigin.ps1 -ExtensionId <id>`, which writes
`%LOCALAPPDATA%\NovaDM\extension-origins.json` and re-registers the host - no rebuild.
That has a consequence: a store build gets a **different extension id** from
`aabmcjpnkjpibbpdfkagnojbjjhiklcc`. After the first upload, copy the id the dashboard shows, add
`chrome-extension://<that-id>/` to `BrowserIntegrationDefaults` (native host allowed origins), rebuild,
reinstall and re-run `--register`. Until that app update ships, a store build can load but cannot reach
NovaDM.

## 2. Before submitting (30 minutes of tidying that saves a rejection)

- [ ] **Change the Firefox id** from `novadm@example.com` to a real domain, then update
      `BrowserIntegrationDefaults` and re-run `--register`. Reviewers dislike example.com ids, and
      shipping a different id later breaks the host allow-list.
- [ ] **Add a privacy policy URL.** Chrome and Edge both require one; a plain page on your site or a
      GitHub `PRIVACY.md` permalink is enough. Text to reuse is in `chromium-edge-listing.md`.
- [ ] **Screenshots at 1280×800.** Store pages with one real screenshot are approved faster than
      pages with none.
- [ ] **Say clearly that the desktop app is required**, in the first paragraph of the listing. This is
      the single most common reason an extension like this is rejected as "not functional".
- [ ] Version bump so the listing matches the package (`0.4.0` today).

## 3. Submit

| Store | Cost | Account | Notes |
|---|---|---|---|
| **Edge Add-ons** | Free | Partner Center | Fastest review; accepts the Chromium zip unchanged |
| **Firefox AMO** | Free | Mozilla account | Signs the package; removes the temporary-add-on pain |
| **Chrome Web Store** | One-time $5 | Google account | Slowest review; hardest about permissions |

## 4. After publishing

- The extension ID stays pinned by `key`, so **no desktop change is needed** for Chrome/Edge.
- For Firefox, the add-on id must match `allowed_extensions` in the host manifest (see section 2).
- Store installs update themselves — the "restart Chrome after every build" trap disappears for
  users, but not for your own side-loaded development copy.
- Keep the handoff document's section 0 in step: the app version and the extension version are
  separate and both matter.

## 5. The desktop app itself

The extension listing does not make the installer trusted. For the `.exe`:

- **Microsoft Store (MSIX)** — no registration fee any more, and Store-signed packages do not trigger
  SmartScreen. Requires MSIX packaging work (full-trust MSIX, native-messaging path).
- **SignPath Foundation / Certum open-source signing** — free, but reviewed and made for open-source
  projects; publisher name appears as the foundation/project.
- **Azure Trusted Signing** — about $10/month, the cheapest paid route to your own publisher name.
- Until then: unsigned builds work, but every new friend sees "Unknown publisher" and must choose
  "More info → Run anyway". Publish the SHA-256 next to the download so they can verify the file.
## Published listings

| Store | Status | Identity |
|---|---|---|
| **Microsoft Edge Add-ons** | **Published** 2026-11-28 | CRX ID `jnhbajgddgkieijjkckialhifdofobia`, Store ID `0RDCKC00XFN0` |
| **Opera add-ons** | Uploaded 2026-11-30, awaiting moderation | ID `ofdgbdjehpibjkofkfmdhfkpacpgifgl` (auto-publishing enabled) |
| **Firefox AMO** | **Published** 2026-12-02, version 0.4.2 | <https://addons.mozilla.org/addon/novadm-download-assistant/> - gecko id `novadm@users.noreply.github.com` |

Store page: <https://microsoftedge.microsoft.com/addons/detail/jnhbajgddgkieijjkckialhifdofobia>

That CRX ID is trusted by the native host since 0.7.3 (via
`%LOCALAPPDATA%\NovaDM\extension-origins.json`), so the published build can reach NovaDM. If the app is
reinstalled, the origins file survives and the installer's `--register` keeps honouring it; confirm with
`build\Add-StoreOrigin.ps1 -List`.

**Still missing for real users:** the listing says the desktop app is required, but there is no download
link, and the repository is private. Until an installer URL exists, the published extension cannot be made
to work by anyone who installs it from the store. That is the next blocking item.
### Installer release

| Item | Value |
|---|---|
| Release | `v0.7.3`, published 2026-11-28 |
| Page | <https://github.com/Busagwa/SmartDownloadManager/releases/tag/v0.7.3> |
| Permanent download link | <https://github.com/Busagwa/SmartDownloadManager/releases/latest> |
| Asset | `NovaDM-Setup-0.7.3.exe` (156,969,145 bytes) + `.sha256.txt` |
| SHA-256 | `4EC8EDD94115DEAC83D66582FBFAD379793E05897717F1227736DF49B37D8B80` |

The listings point at `/releases/latest`, so each new release becomes the download without editing them.
### Opera specifics

Opera's developer panel only exposes **Name, Slug, Category, Developer ID, ID** and two checkboxes. There are
no summary or description fields, and moderation fails with **"Detailed description missing for English"**
until the package itself carries both parts.

Opera's uploader validates the manifest with the **same 132-character limit Chrome uses**. Putting the summary
plus the long text in `description` fails at upload with:

```
manifest.json is invalid. ... The parser reported: '<text>' is too long
```

The older split-on-a-blank-line advice ([Opera staff post](https://forums.opera.com/topic/7744/how-to-add-multilingual-description/8))
cannot satisfy a 132-character limit, so the manifest carries the **84-character summary only** and the
detailed description goes in the panel's **Translations** tab (per language). The packaging script enforces
the limit and fails the build rather than shipping an invalid manifest again.

`build\Package-Extensions.ps1` emits `NovaDM-Chromium-<v>-opera.zip` for exactly this: keyless like the
Edge/Chrome package, but with the description rewritten to
"`<summary>`\n\n`<details>`". Upload that one to Opera, not the plain store package.

Opera will not accept a **replacement package at the version it already holds**, and deleting the add-on is
irreversible ("you will not be able to upload another add-on with the same name") - it would also discard the
extension id the native host trusts. So the Opera package carries its own version number
(`$operaVersion = '0.4.1'` in the script) and is uploaded as a **new version** of the same add-on.

Opera also assigns **its own extension id** (`ofdgbdjehpibjkofkfmdhfkpacpgifgl`), exactly like Edge, because
store packages cannot carry the manifest `key`. It is trusted by the host through the same
`extension-origins.json` mechanism. Opera reads the Chromium native-messaging registry key.

The optional "Promotional Image" tab wants exactly **300x188** -
`docs/store/artwork/tile-opera-300x188.png` is generated for it.
### If Opera returns "Submit error (500): Internal Server Error"

That is an Opera backend failure, not a metadata problem: the same submission succeeds later. Before blaming
the panel, confirm the package is sound - 13 entries, `manifest.json` valid JSON without a BOM, no zero-length
entries, description within 132 characters.

Recovery order that has worked:

1. Reload the version page, click **Cancel changes**, then redo the metadata and **Submit changes**.
2. Fill the optional **Service website URL** (`https://github.com/Busagwa/SmartDownloadManager`) - a 500 has
   been observed with it empty while the rest was complete.
3. Retry after a few hours; the failure is frequently transient.
4. If it still fails, use the version page's **Conversation** tab to ask the moderators to reset the
   submission - that tab exists precisely for stuck submissions.

Avoid deleting the add-on to escape this: deletion is irreversible, forfeits the name, and discards the
extension id the native host trusts.
### Microsoft Store: PUBLISHED (2026-12-04)

- Listing: <https://apps.microsoft.com/detail/9P5CH1WTWSQW>
- Title **NovaDM**, publisher **Busagwa**, **Free**
- Version **0.8.1.0**, `runFullTrust` only - no restricted capabilities
- First submission (0.8.0.0) was rejected under 10.6.3 because `unvirtualizedResources` was denied. It turned
  out not to be needed: with it removed, the packaged app still registered the native messaging host in the
  real HKCU and the extension's Hello/Health checks passed. Details:
  `docs\store\ms-certification-resubmission.md`.
- `MinVersion` is 10.0.22000 (Windows 11), which is where that was verified. Windows 10 is served by the
  standalone installer.
- Consequence: Store installs are signed by Microsoft, so **no SmartScreen warning** and updates arrive
  automatically - the original reason for packaging at all.

The IARC "Live Rating Notice" email needs no action: the ratings are generated and attached automatically.
## Brave

Brave is Chromium and has **no separate add-on store**: users install the Chrome Web Store listing, which uses
the same extension id (`cjfbmfigiapboicbadnhghadiechfeme`) and is already allowed by the native host manifest.

The one thing Brave needs that the other browsers do not is its own native messaging registration, because it
reads `HKCU\Software\BraveSoftware\Brave-Browser\NativeMessagingHosts` instead of Chrome's tree. NovaDM
registers it automatically from 0.10.0; for older builds run:

```
NovaDM.NativeHost.exe --register --browsers brave --host-exe "%LOCALAPPDATA%\NovaDM\NativeHost\NovaDM.NativeHost.exe"
```

Brave must be restarted after the key is written. Verified on Brave 159.1.101.63: overlay appears, click sends
the download and the app receives it ("Sent to NovaDM").