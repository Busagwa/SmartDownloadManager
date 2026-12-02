# Release discipline

Agreed 2026-12-02. This file exists so the rule survives a context reset.

## The rule

**Every change goes on the todo list first. Nothing is shipped for a single edit.**

Releases are cut when the list for a component reaches **10 items**. That way the release notes describe
real, user-visible work instead of one typo fix per version - and each store round-trip (review, re-sign,
re-upload to four stores) carries ten changes instead of one.

Tracked per component, because they ship through different pipelines:

| Component | Ships to | Batch size |
|---|---|---|
| Browser extension | Edge, Chrome Web Store, Firefox, Opera | 10 items → `0.5.0` |
| Desktop app | GitHub installer, Microsoft Store (MSIX) | 10 items → `0.9.0` |

Report to the user when either list reaches or passes the threshold, and whenever an item is added that
is judged urgent.

## What may bypass the queue

An item ships immediately when waiting would harm someone. Any one of these qualifies:

- a security or privacy defect (data leak, unsafe file handling, credential exposure);
- a defect that produces **wrong output the user keeps** (corrupt file, junk file in history);
- something that **blocks a submission already in review** (store rejection that needs a package change);
- data loss, or a crash on startup.
- a fix that is already built and whose superseding version is the only way to close a defect users can hit
  today - count it in the next batch's notes rather than pretending it was batched.

Everything else waits. "It is a small fix" is not a reason to ship.

## How the notes get written

Each queued item records the user-visible change, not the implementation. The batch's release notes are
assembled from those lines, grouped as **Added / Changed / Fixed**, in the same wording the user will read
on the store page. Draft them when the batch is cut, not after.

## Completed work must still be listed

An item is not "done" when the code is committed - it is done when the package carrying it is uploaded to
every store that lists it. Anything committed but unshipped stays on the list under "built, waiting".
