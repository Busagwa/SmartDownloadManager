# NovaDM 0.10.1

A fix for two playlist/scheduler routing bugs found while preparing the 0.10.0 manual checks. Everything else
is identical to 0.10.0.

## Fixed

- **A video picked from a playlist now downloads through yt-dlp.** In 0.10.0 the picked entries were queued as
  ordinary HTTP downloads, so starting one fetched the video page and failed with *"That link is a web page, not
  a file."* Each pick is now registered as a media item (same path as a single video) with the title from the
  playlist as its file name.
- **A scheduled video also starts through yt-dlp.** The scheduler pump used to hand every due item to the HTTP
  engine; it now asks the coordinator first, which routes media items to the media job.

## Upgrading from 0.10.0

Replace the installed 0.10.0 with this build. No database change - the playlist and schedule settings are the
same.

## Downloads

- `NovaDM-Setup-0.10.1.exe` - Windows 10/11 x64, self-contained. Verify with `…exe.sha256.txt`.
- Microsoft Store: <https://apps.microsoft.com/detail/9P5CH1WTWSQW> (Windows 11 package; 0.10.1.0).
