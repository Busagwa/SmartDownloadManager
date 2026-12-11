# Design: download scheduler, queue limits and priorities (APP 3)

Status: approved 2026-12-11. This is the last item of the 0.10.0 batch and the only one that changes how the
queue behaves for every existing user, so it is specified before it is written.

## Problem

Today a download starts the moment you add it and runs until it finishes; the only control is
"Simultaneous downloads" (`MaxConcurrentDownloads`). What people ask for instead:

- "Start this at 01:00 when my data is free."
- "Only download between 02:00 and 06:00."
- "This one is more important - do it before the other twenty."

## Decisions

### Priority orders the queue; it never preempts

Three levels: **High**, **Normal** (default), **Low**. A higher priority item starts **before** a lower one when
a slot frees up. It does **not** interrupt a running download: preemption would throw away partial segments and
make resume semantics complicated for very little gain.

### A schedule is a start rule, not a kill switch

- An item with a scheduled time is **`Scheduled`** until that time, then becomes eligible.
- The optional **window** (e.g. 02:00-06:00) only decides when *new* items may start.
- When the window closes, **running downloads are not stopped.** Stopping someone's 90%-complete download at
  06:00 is the kind of "helpful" behaviour that loses users. The design is explicit: the window gates starts.

### A manual start always wins

Pressing Resume (or "Download now") on a scheduled item starts it immediately, ignoring both schedule and
window. The user's click is consent; the scheduler only fills idle slots.

### Ordering rule

Among eligible items: higher priority first, then earlier `DateAdded`, then id. Deterministic, so the same
queue always produces the same order - which is also what the test asserts.

## Model changes

| Field | Type | Meaning |
|---|---|---|
| `Priority` | int (0=Low, 1=Normal, 2=High) | default 1 |
| `ScheduledAt` | DateTime? (UTC) | null = no schedule |
| `DownloadStatus.Scheduled` | new enum value | waiting for its time |

Migration: `ALTER TABLE downloads ADD COLUMN priority INTEGER NOT NULL DEFAULT 1` and
`ADD COLUMN scheduled_at TEXT`, guarded by a `PRAGMA table_info` check so an existing database upgrades in
place. Existing rows become Normal with no schedule - identical behaviour to today.

## Settings

| Key | Default | Meaning |
|---|---|---|
| `schedule_enabled` | 0 | use the window at all |
| `schedule_start` | 02:00 | window opens |
| `schedule_end` | 06:00 | window closes |

`MaxConcurrentDownloads` keeps its meaning and stays the slot count; the scheduler respects it.

## Engine shape

```
DownloadScheduler
  ComputeEligible(now, items, window) -> ordered list   // pure, testable
  Tick(now)                                          // starts eligible items into free slots
```

`ComputeEligible` is pure: given a clock, items and window it returns the order. That makes the whole policy
testable without downloading anything.

## UI

- **Priority**: a column (or the context menu when the column is too wide), plus High/Normal/Low in the
  right-click menu and the Add dialog.
- **Schedule**: right-click → *Schedule...* opens a small dialog (date, time, "repeat daily" left out for now).
  The row shows `Scheduled 18/12 01:00` and sorts last.
- **Status bar** already shows active count; add "N scheduled" when non-zero.

## Testing

`--selftest-schedule`: builds items in memory with mixed priorities, times and window settings, then asserts
`ComputeEligible`:

1. Out-of-window with the window enabled returns nothing.
2. A future `ScheduledAt` is excluded; moving the clock past it includes it.
3. Order is High → Normal → Low, then oldest first.
4. A manual start (flag) is returned even when out of window.

No network, no timers, deterministic.

## Out of scope

- Recurring schedules (daily/weekly) - a natural next step, not this one.
- Bandwidth calendars, per-site windows.
- Stopping running downloads at window close (see decision above).
