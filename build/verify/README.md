# Browser verification harness

Scripts used to prove the browser side actually works, rather than only that it compiles. They drive a
real browser over CDP (Chromium, Opera) or WebDriver/Marionette (Firefox) and assert on what the user
would see: the button's own text.

## Prerequisites

| Need | Why | Where |
|---|---|---|
| **Chrome for Testing** | Branded Chrome 137+ refuses `--load-extension`, so an unpacked extension cannot be loaded from the command line | `%TEMP%\cft\chrome-win64\chrome.exe` — download `chrome-win64.zip` from `storage.googleapis.com/chrome-for-testing-public/<version>/win64/` |
| Node.js 20+ | Runs the CDP drivers and the fixture server | `node` on PATH |
| geckodriver | Only for the Firefox test (temporary add-on install) | `%TEMP%\geckodriver\geckodriver.exe` |
| Installed NovaDM with the native host registered | The point of the test is the real app | `%LOCALAPPDATA%\Programs\NovaDM` + `--verify` passing |

**NovaDM must not be running elevated**, or the medium-integrity browser host cannot open its pipe and every
test reports `request_failed`. Start it from the Start menu.

## Order

```
# 1. test copies of the extension (they add an http://localhost match and keep the manifest key)
powershell -ExecutionPolicy Bypass -File build\verify\prepare-test-extension.ps1

# 2. fixture page on http://localhost:8080
node build\verify\novadm-overlay-page.js 8080

# 3. a browser with the test copy loaded
"%TEMP%\cft\chrome-win64\chrome.exe" --user-data-dir="%TEMP%\novadm-test-profile" ^
  --load-extension="%TEMP%\ext-http-test" --remote-debugging-port=9540 ^
  --no-first-run --window-size=1400,900 about:blank

# 4. the assertions
node build\verify\novadm-overlay-test.js 9540 http://localhost:8080/     # expects "Sent to NovaDM"
node build\verify\novadm-prompt-test.js  9540 https://www.youtube.com/watch?v=aqz-KE-bpKQ
```

## What each script does

| Script | Assertion |
|---|---|
| `novadm-overlay-page.js` | Serves a deterministic page whose `<video>` is covered by a div — the case the overlay's geometry fallback exists for. |
| `novadm-overlay-test.js` | Navigates, moves the real pointer, reads the shadow-DOM button, clicks it, and waits for the text `Sent to NovaDM`. Reports whether the real pointer or a synthetic event produced the button. |
| `novadm-prompt-test.js` | Calls `chrome.runtime.connectNative` from the extension's service worker and sends `Prompt`; the app must answer `success: true`. Isolates the transport from the page. |
| `novadm-hello-health-test.js` | The original transport check: `Hello` (answered by the host itself) and `Health` (answered by the app through the pipe). Use it to tell a host problem from an app problem. |
| `novadm-overlay-diag.js` | Not an assertion — prints page title/url, the execution contexts, whether the content script ran (`<html data-novadm-overlay>`), and what a synthetic hover produces. Use this first when the overlay does not appear. |
| `novadm-firefox-test.ps1` | geckodriver session, temporary add-on install, navigate, hover, click, read the button. **Passes** as of 0.5.2. |
| `novadm-ui-browser-extension.ps1` | Drives the in-app "Browser extension" toolbar button through UI Automation, prints the window contents, screenshots it to `%TEMP%\novadm-browser-extension-window.png`, and closes it. Run it after any XAML change - symbol and resource names only resolve at load time. |
| `prepare-test-extension.ps1` | Builds the two test copies and the Firefox XPI. |

## Why a test copy instead of the installed extension

Product manifests match `https://` for the real sites only; the fixture lives on `http://localhost`, which
no product pattern covers. The copy adds exactly that one match and keeps the manifest `key`, so the
extension id is unchanged and the already-registered native host still accepts it. Nothing about the
shipping extension changes.

## Firefox XPI pitfall

Do not build the test package with `ZipFile.CreateFromDirectory`: on .NET Framework it names entries
`content\overlay.js` with a **backslash**, and Firefox then cannot resolve the content script inside the
package. The add-on still installs and its root-level background scripts still load, so the only symptom is
"no button ever appears" - which cost an entire debugging session. `prepare-test-extension.ps1` writes the
entries itself with forward slashes.

## Troubleshooting

- `RESULT: no laid-out video element` — the fixture server is not running, or the page did not load.
- `RESULT: FAIL overlay did not appear` — run `novadm-overlay-diag.js`: if `marker` is `null` the content
  script never ran; if `marker` is `loaded` the hover did not reach the handler.
- `NovaDM: desktop_timeout` in the button text — the desktop app is not running.
- `NovaDM: request_failed` — the app is running at a different integrity level (elevated), or the pipe was
  left in a bad state; restart the app.
## Recently added (2026-12-02)

| Script | What it does |
|---|---|
| `sniffer-logic-test.js` | Plain Node, no browser. Asserts URL classification: a real `.mp4` counts, an embed page does not, a query string cannot make a page look like a file, fragments are ignored, the badge caps at `9+`. Encodes the Goojara/Wootly case as a regression test. |
| `site-probe.js` | Loads a URL in Chrome for Testing over CDP and reports every media-ish request, the iframe graph, and whether the player uses MediaSource. Use it to explain why a specific site cannot be captured. |

Removed as dead weight: `_diag-sw.js`, `_diag-firefox-console.ps1`, `novadm-sniff-test.js` (superseded,
never referenced by the docs).