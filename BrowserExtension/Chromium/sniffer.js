// Listens to what the page actually fetches and remembers media URLs per tab.
//
// This is what makes a movie site work. YouTube can be resolved from the page URL because yt-dlp
// knows YouTube, but a random streaming site serves an obfuscated player that requests an .m3u8 or
// an .mp4 through JavaScript; the page URL alone tells us nothing. Observing the requests is the
// same technique IDM uses, and it needs no per-site knowledge.
//
// MV3 cannot block or modify a request, but it can observe it, which is all we need.

const MEDIA_EXTENSION = /\.(m3u8|mpd|mp4|m4v|webm|mkv|mov|flv|mp3|m4a)(?:[?#]|$)/i;
const HLS_OR_DASH_TYPE = /mpegurl|dash\+xml/i;
const MEDIA_TYPE = /^(?:video|audio)\//i;

/** HLS/DASH manifests are the best target: one URL, whole title, no fragment concatenation. */
const RANK_MANIFEST = 3;
const RANK_CONTAINER = 2;

const MAX_PER_TAB = 25;
const tabs = new Map(); // tabId -> Map(url -> { url, rank, at })

function browserApi() {
    return typeof browser !== "undefined" ? browser : chrome;
}

function rankFor(url, contentType) {
    if (typeof contentType === "string" && HLS_OR_DASH_TYPE.test(contentType)) return RANK_MANIFEST;
    if (typeof contentType === "string" && MEDIA_TYPE.test(contentType)) return RANK_CONTAINER;
    if (/\.(m3u8|mpd)(?:[?#]|$)/i.test(url)) return RANK_MANIFEST;
    if (MEDIA_EXTENSION.test(url)) return RANK_CONTAINER;
    return 0;
}

function consider(tabId, url, contentType) {
    if (typeof tabId !== "number" || tabId < 0) return;
    if (typeof url !== "string" || !/^https?:/i.test(url)) return;

    const rank = rankFor(url, contentType);
    if (rank === 0) return;

    let media = tabs.get(tabId);
    if (!media) tabs.set(tabId, (media = new Map()));

    // Re-seeing a URL with a better rank (headers arriving after the request) upgrades the entry.
    const previous = media.get(url);
    if (previous && previous.rank >= rank) return;

    media.set(url, { url, rank, at: Date.now() });
    while (media.size > MAX_PER_TAB) media.delete(media.keys().next().value);

    updateBadge(tabId);
}

function updateBadge(tabId) {
    const api = browserApi();
    const count = tabs.get(tabId)?.size ?? 0;
    const text = count > 0 ? String(count) : "";
    try {
        const action = api.action ?? api.browserAction;
        action?.setBadgeText({ tabId, text });
        action?.setBadgeBackgroundColor?.({ tabId, color: "#1E6FD9" });
    } catch {
        // Badge updates are cosmetic.
    }
}

export function registerSniffer() {
    const api = browserApi();
    const webRequest = api.webRequest;
    if (!webRequest) return;

    const filter = {
        urls: ["<all_urls>"],
        types: ["media", "xmlhttprequest", "other", "object", "sub_frame"]
    };

    webRequest.onBeforeRequest.addListener((details) => consider(details.tabId, details.url), filter, []);

    webRequest.onHeadersReceived.addListener(
        (details) => {
            const headers = details.responseHeaders ?? [];
            const contentType = headers.find((h) => h.name.toLowerCase() === "content-type")?.value;
            consider(details.tabId, details.url, contentType);
        },
        filter,
        ["responseHeaders"]);

    // A navigation starts a new page: forget the previous page's media.
    api.tabs.onUpdated.addListener((tabId, changeInfo) => {
        if (changeInfo.status === "loading") {
            tabs.delete(tabId);
            updateBadge(tabId);
        }
    });

    api.tabs.onRemoved.addListener((tabId) => tabs.delete(tabId));
}

/** Detected media for a tab, best target first. */
export function getDetected(tabId) {
    const media = tabs.get(tabId);
    if (!media) return [];

    return [...media.values()]
        .sort((a, b) => (b.rank - a.rank) || (b.at - a.at))
        .map(({ url, rank }) => ({ url, kind: rank === RANK_MANIFEST ? "stream" : "file" }));
}

/** The URL to hand to NovaDM for this tab, or null when nothing was detected. */
export function bestFor(tabId) {
    return getDetected(tabId)[0] ?? null;
}

export function forget(tabId) {
    tabs.delete(tabId);
    updateBadge(tabId);
}

// Diagnostics hook for build\verify: dynamic import() is disallowed inside a service worker, so the
// harness cannot import this module to assert on what was captured. Harmless in production - it only
// exposes reads of state that is already in memory.
self.__novaDmCapture = { getDetected, bestFor, forget };
