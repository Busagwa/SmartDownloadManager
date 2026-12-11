# Design: playlist and channel downloads (APP 5)

Status: approved by the product owner on 2026-12-11 ("hit it"). Implementation starts with the model and
parser, then the dialog.

## What happens today

`YtDlpService.ProbeAsync` runs yt-dlp with `-J --no-playlist --flat-playlist`. For a playlist URL the flat dump
returns `_type: "playlist"` with an `entries` array, and `ParseInfo` already detects that and returns
`MediaInfo { IsPlaylist = true, PlaylistEntryCount = N }` - but nothing else. The dialog then treats it as a
single video, so a channel URL either downloads one item or fails.

## Goals

1. A playlist or channel link offers **what it contains**, with titles and durations.
2. The user picks entries; the picks are queued as ordinary downloads, so pause/resume/retry behave as they do
   for any other item.
3. **A 500-video channel can never be queued by accident.** There is a default selection and a hard ceiling.
4. No change to the behaviour of a single-video link - the existing path stays exactly as it is.

## Data flow

```
URL -> yt-dlp -J --flat-playlist -> entries[] (id, title, url, webpage_url, duration)
    -> MediaInfo.PlaylistEntries
    -> dialog: checkbox list, "Select all / none / first 10"
    -> AddManyAsync(requests) -> items inserted Paused (no probe) -> user starts, or starts immediately
```

**Deliberately no per-entry probe at selection time.** Probing 100 entries would take 100+ seconds and 100
processes; the flat dump is one process. Size and exact name are discovered when each download starts, which
`DownloadJob.PrepareAsync` already does.

## Entry URL resolution

Flat entries are inconsistent across extractors:

| Field | Meaning | Use |
|---|---|---|
| `webpage_url` | absolute page URL | **preferred** |
| `url` | absolute for most sites, a bare id for some (YouTube flat) | used only when it parses as absolute http(s) |

If neither is absolute, the entry is **skipped and counted**, and the dialog says how many were skipped rather
than silently queueing fewer items.

## Limits

| Limit | Value | Why |
|---|---|---|
| Entries fetched from yt-dlp | `--playlist-end 500` | Keeps the dump bounded for huge channels |
| Default selection | first **10** | The common case is "the next few episodes" |
| Hard ceiling per add | **100** | Beyond that it is a batch job, not a download |
| Queueing | respects `MaxConcurrentDownloads` | Existing behaviour; no new scheduler |

Selecting more than 100 is refused with a message, not silently truncated.

## Failure modes

| Situation | Behaviour |
|---|---|
| Playlist with zero usable entries | Dialog says so; nothing queued |
| Some entries lack a usable URL | Those are skipped, count shown |
| yt-dlp cannot read the playlist | Existing `MediaToolException` path - unchanged |
| One entry fails later | That item errors on its own; the rest continue (already true) |
| Duplicate entries | `AddAsync` refuses duplicates, so re-adding a playlist is safe |

## UI

Inside the existing **Add download** dialog, when the probe reports a playlist:

```
This link contains 42 videos            [Select all] [Select none] [First 10]

[x] 1. Title one                        12:04
[x] 2. Title two                        08:31
[ ] 3. Title three                      --
...
[ ] 40. ...
Showing 1-10 of 42            [Show more]

Save to [ folder ]   Connections [8]
                        [Cancel] [Download later] [Download now (2)]
```

The list is virtualised by paging in tens rather than a real virtual list - simpler and enough for 500 rows.
Single-video behaviour is untouched: the panel only appears for `IsPlaylist`.

## Testing

- `--selftest-playlist <fixture.json>`: parses a saved flat-playlist dump and asserts entry count, title, and
  URL resolution rules (absolute preferred, bare ids skipped). Deterministic, no network.
- Optional `--selftest-playlist-live <url>` for a real playlist, network permitting.
- Manual: queue 3 entries, confirm three paused items appear and download independently.

## Explicitly out of scope

- Per-entry format selection (quality is chosen per download as today, when it starts).
- Automatic "new episodes" subscription - that is a different feature and needs its own design.
- Downloading a playlist as a single archive.
