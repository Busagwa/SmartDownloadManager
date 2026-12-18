# NovaDM 0.10.4

## Fixed

- **A video that fails part-way is retried automatically.** YouTube often answers a stream request with
  `HTTP Error 403: Forbidden` (or drops the connection) during a large batch; the app used to leave the item as
  Error until you pressed Resume by hand. Such transient failures are now retried twice, 8 s and 16 s later.
  A permanent error (unsupported link, 404) is not retried. Pressing Resume yourself resets the retry count.

## Known cause, not yet addressed

The video tool warns: *"No supported JavaScript runtime could be found"* - yt-dlp's YouTube extractor now wants
a JS runtime (Deno) to handle signatures reliably, and one is not installed. This makes 403s more likely.
Bundling Deno is on the list for a future release.

## Tip

For large YouTube batches keep **Simultaneous downloads at 2-3**; 5 works but 403s are more frequent.

## Downloads

- `NovaDM-Setup-0.10.4.exe` - Windows 10/11 x64. Verify with `…exe.sha256.txt`.
- Microsoft Store: 0.10.4.0 (Windows 11).