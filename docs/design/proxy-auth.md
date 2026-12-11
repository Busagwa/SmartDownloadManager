# Design: proxy support and authenticated downloads (APP 4)

Status: approved 2026-12-11. Implementation starts with the proxy path and its offline proof; site
authentication (401 prompts) is the second half.

## Why this is second, not first

Every outbound request goes through `HttpRequestFactory.Create`, so a proxy has one place to live - unlike
playlists, which needed a new path everywhere. But a proxy mistake is *total*: nothing downloads. That is why
the plan and the test come before the code.

## Scope

| Path | Uses the proxy? |
|---|---|
| Segmented downloads and range requests (engine) | yes |
| The probe that discovers size, ranges and file name | yes |
| yt-dlp (video/audio, playlists) | yes, via `--proxy` |
| Tool updater (fetching yt-dlp from GitHub) | yes |
| Local IPC, browser native messaging | **no** - loopback only, never proxied |

## Settings

| Key | Meaning |
|---|---|
| `proxy_enabled` | `1` / `0` |
| `proxy_url` | `http://host:port`, `https://host:port` or `socks5://host:port` |
| `proxy_username` | optional |

**The proxy password is never written to disk.** It is asked for when needed and kept in memory for the
session. That avoids inventing an encryption scheme for the settings table, and means a stolen
`downloads.db` cannot leak a credential.

The tradeoff is honest: yt-dlp can only take credentials as part of `--proxy user:pass@host`, so when a
password is set it is visible in that process's command line for its lifetime. Logged arguments stay
excluded as they are today. Users who care can leave credentials empty and use a proxy that trusts the
session.

## Engine

- `DownloadManager.Proxy` holds the options; changing it rebuilds the shared `HttpClient` (the `SocketsHttpHandler`
  is configured once at construction, so a live edit needs a new handler and the old one disposed).
- `SocketsHttpHandler.Proxy = new WebProxy(new Uri(url))`, `UseProxy = true`,
  `Proxy.Credentials` when a username is present.
- Loopback bypass stays on: `BypassProxyOnLocal = true`, and `\\.\pipe\...` is unaffected by design.

## yt-dlp

`--proxy <url>` is appended by `AddNetworkArgs`, so every media call inherits it: probe, download, playlist.

## Site authentication (second half)

A `401` from the *target*, not the proxy, currently surfaces as `DownloadHttpException(401)`.

Plan:

1. `HttpProber` recognises a 401/407 and throws `AuthenticationRequiredException` carrying the host and realm.
2. The Add dialog shows a small prompt (user name + password + "remember user name only").
3. The retry sends `Authorization: Basic …` for that request and, when the user continues, for the item's
   future requests. The password lives in the item's memory only: `DownloadItem` already carries `Cookie`
   and `UserAgent`, but **no** password field will be added.
4. yt-dlp gets `--username/--password` for that invocation only.

Deliberately out of scope: NTLM/Negotiate, client certificates, per-site credential stores.

## Testing

`--selftest-proxy` starts an in-process `HttpListener` acting as a proxy and points the manager at it, then
downloads `http://novadm-proxy-test.invalid/file.bin` - a host that **cannot resolve**. Success proves the
bytes came through the proxy, because no other route exists. The test also asserts the proxy actually saw the
request, and that a request fails when the proxy is disabled.

No external proxy, no network, deterministic.

## Failure modes

| Situation | Behaviour |
|---|---|
| Proxy unreachable | The existing timeout/retry path reports it; a clear message names the proxy |
| Wrong credentials | Error says the proxy rejected the credentials (407), not "server error" |
| socks5 with authentication | yt-dlp supports it; the .NET handler does not - the settings text warns |
| Proxy disabled | Identical to today's behaviour |
