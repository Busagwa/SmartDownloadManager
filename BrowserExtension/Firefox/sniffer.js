// Firefox media sniffer (classic script: the MV2 background page shares one global scope, so every
// name here is prefixed with novadm to avoid colliding with the other background scripts).
//
// Same purpose as the Chromium module: a streaming site exposes no usable <video> src, so we watch
// what the page actually requests and remember the .m3u8/.mpd/.mp4 per tab.

const NOVADM_MEDIA_EXTENSION = /\.(m3u8|mpd|mp4|m4v|webm|mkv|mov|flv|mp3|m4a)(?:[?#]|$)/i;
const NOVADM_HLS_OR_DASH_TYPE = /mpegurl|dash\+xml/i;
const NOVADM_MEDIA_TYPE = /^(?:video|audio)\//i;
const NOVADM_RANK_MANIFEST = 3;
const NOVADM_RANK_CONTAINER = 2;
const NOVADM_MAX_PER_TAB = 25;

// A segmented stream fetches hundreds of chunks named like "seg-14.ts", "chunk_0031.m4s" or
// "1080p_00042.mp4". Each is a fragment of ONE video, so counting them pinned the toolbar badge at the
// cap ("25") on any player page. They are skipped; the manifest is the correct download target.
const NOVADM_SEGMENT_URL = /\.(ts|m4s)(?:[?#]|$)|[\/_-](?:seg|chunk|frag|part|segment)[-_]?\d+\.(?:mp4|m4s|ts|aac|m4a)(?:[?#]|$)|\/\d{3,}\.(?:mp4|m4s|ts)(?:[?#]|$)|\/\d{3,4}p[_-]\d+\.(?:mp4|m4s|ts|aac|m4a)(?:[?#]|$)/i;

function novadmBadgeTextFor(count) {
    if (count <= 0) return "";
    return count > 9 ? "9+" : String(count);
}

const novadmTabs = new Map();

// Path without query or fragment. Matching an extension against the whole URL let an embed URL like
// ".../e/<token>/4762375476/18GFEEE4?file=movie.mp4" count as a video, so NovaDM downloaded a 1.5 KB
// HTML page named "18GFEEE4".
function novadmPathOf(url) {
    try {
        return new URL(url).pathname;
    }
    catch {
        return url.split(/[?#]/)[0];
    }
}

// A cross-origin player iframe is a Document; offering that page is always wrong.
const NOVADM_NON_MEDIA_TYPES = new Set([
    "main_frame", "sub_frame", "document", "stylesheet", "script", "image", "font", "ping", "beacon", "csp_report",
]);

function novadmRankFor(url, contentType) {
    if (typeof contentType === "string" && NOVADM_HLS_OR_DASH_TYPE.test(contentType)) return NOVADM_RANK_MANIFEST;
    if (typeof contentType === "string" && NOVADM_MEDIA_TYPE.test(contentType)) return NOVADM_RANK_CONTAINER;

    const path = novadmPathOf(url);
    if (/\.(m3u8|mpd)$/i.test(path)) return NOVADM_RANK_MANIFEST;
    if (NOVADM_MEDIA_EXTENSION.test(path)) return NOVADM_RANK_CONTAINER;
    return 0;
}

function novadmUpdateBadge(tabId) {
    const action = browser.action ?? browser.browserAction;
    if (!action) return;

    const count = novadmTabs.get(tabId)?.size ?? 0;
    try {
        action.setBadgeText({ tabId, text: novadmBadgeTextFor(count) });
        action.setBadgeBackgroundColor?.({ tabId, color: "#1E6FD9" });
    } catch {
        // Cosmetic only.
    }
}

function novadmConsider(tabId, url, contentType, resourceType) {
    if (typeof tabId !== "number" || tabId < 0) return;
    if (typeof url !== "string" || !/^https?:/i.test(url)) return;
    if (resourceType && NOVADM_NON_MEDIA_TYPES.has(resourceType)) return;
    if (typeof contentType === "string" && /^text\/|json|javascript/i.test(contentType) && !NOVADM_MEDIA_EXTENSION.test(novadmPathOf(url))) return;

    const rank = novadmRankFor(url, contentType);
    if (rank === 0) return;
    if (NOVADM_SEGMENT_URL.test(url)) return;

    let media = novadmTabs.get(tabId);
    if (!media) novadmTabs.set(tabId, (media = new Map()));

    const previous = media.get(url);
    if (previous && previous.rank >= rank) return;

    media.set(url, { url, rank, at: Date.now() });
    while (media.size > NOVADM_MAX_PER_TAB) media.delete(media.keys().next().value);

    novadmUpdateBadge(tabId);
}

function novadmRegisterSniffer() {
    const filter = {
        urls: ["<all_urls>"],
        types: ["media", "xmlhttprequest", "other", "object", "sub_frame"]
    };

    browser.webRequest.onBeforeRequest.addListener(
        (details) => novadmConsider(details.tabId, details.url, null, details.type),
        filter);

    browser.webRequest.onHeadersReceived.addListener(
        (details) => {
            const headers = details.responseHeaders ?? [];
            const contentType = headers.find((h) => h.name.toLowerCase() === "content-type")?.value;
            novadmConsider(details.tabId, details.url, contentType, details.type);
        },
        filter,
        ["responseHeaders"]);

    browser.tabs.onUpdated.addListener((tabId, changeInfo) => {
        if (changeInfo.status === "loading") {
            novadmTabs.delete(tabId);
            novadmUpdateBadge(tabId);
        }
    });

    browser.tabs.onRemoved.addListener((tabId) => novadmTabs.delete(tabId));
}

function novadmGetDetected(tabId) {
    const media = novadmTabs.get(tabId);
    if (!media) return [];

    return [...media.values()]
        .sort((a, b) => (b.rank - a.rank) || (b.at - a.at))
        .map(({ url, rank }) => ({ url, kind: rank === NOVADM_RANK_MANIFEST ? "stream" : "file" }));
}

function novadmBestFor(tabId) {
    return novadmGetDetected(tabId)[0] ?? null;
}

// Diagnostics hook for build\verify (a Firefox background page cannot be asked to import a module).
self.__novaDmCapture = { getDetected: novadmGetDetected, bestFor: novadmBestFor };
