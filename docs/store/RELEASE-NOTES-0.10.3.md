# NovaDM 0.10.3

Fixes what the first real playlist test exposed: the playlist picker works, but "Simultaneous downloads" did not
apply to video jobs.

## Fixed

- **Simultaneous downloads now limits yt-dlp (video) jobs too.** Before, "Download now (N)" started every picked
  video at once regardless of the setting; with 3 allowed the test showed 8 running and YouTube answered some of
  them with HTTP 403. Media jobs now share the same slot count as ordinary downloads: extras wait as
  Queued and start as slots free.
- Pausing or deleting a waiting video removes it from the line; Pause All also clears it.

## Unchanged, but worth knowing

- **Connections per download applies to direct file downloads only.** A video is fetched by yt-dlp as its own
  process with one connection per stream - the per-download connection count is not used (and the picker does
  not offer it for playlists).

## Downloads

- `NovaDM-Setup-0.10.3.exe` - Windows 10/11 x64. Verify with `…exe.sha256.txt`.
- Microsoft Store: 0.10.3.0 (Windows 11).