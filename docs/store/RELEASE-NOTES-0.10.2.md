# NovaDM 0.10.2

A one-line-of-behaviour fix on top of 0.10.1: the playlist picker was still unreachable.

## Fixed

- **Pasting a playlist link no longer says "This link is a playlist. Paste the link of a single video."**
  That refusal was written in the Add dialog before the picker existed. A playlist with usable entries now
  opens the selection panel (the single-video quality card is hidden for it, since quality is chosen when each
  picked video starts).
- A playlist with no usable entries says so explicitly instead of showing the old message.

0.10.1 already fixed the second half (picked videos and scheduled videos now start through yt-dlp).

## Downloads

- `NovaDM-Setup-0.10.2.exe` - Windows 10/11 x64. Verify with `…exe.sha256.txt`.
- Microsoft Store: 0.10.2.0 (Windows 11).