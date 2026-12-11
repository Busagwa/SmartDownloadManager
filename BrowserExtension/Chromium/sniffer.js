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

/**
 * Best target first. A URL that a <video> element is actually playing beats anything merely observed in
 * the network, because ads and pre-rolls are also "media requests" while the element is what the user sees.
 */
const RANK_ELEMENT = 4;
/** HLS/DASH manifests are the next best target: one URL, whole title, no fragment concatenation. */
const RANK_MANIFEST = 3;
const RANK_CONTAINER = 2;

const MAX_PER_TAB = 25;
const tabs = new Map(); // tabId -> Map(key -> { url, rank, at })
// What the page looks like from the content script's point of view: used to explain "nothing to capture"
// instead of silently doing nothing on an obfuscated or DRM player.
const pageStates = new Map(); // tabId -> { hasVideoElement, hasBlobOnly, hasIframe }

/**
 * Dedupe key: origin + path, ignoring the query string. Signed CDN URLs carry a different token on every
 * request, so keying on the full URL stored the same video five times and listed it five times.
 */
function keyFor(url) {
    try {
        const parsed = new URL(url);
        return parsed.origin + parsed.pathname;
    }
    catch {
        return url;
    }
}

// A segmented stream (HLS/DASH) fetches hundreds of chunks named like "seg-14.ts", "chunk_0031.m4s" or
// "1080p_00042.mp4". Each is a fragment of ONE video, not a separate download, so they are ignored: the
// manifest is the right target, and counting fragments pinned the toolbar badge at the cap ("25") on any
// player page while telling the user nothing.
const SEGMENT_URL = /\.(ts|m4s)(?:[?#]|$)|[\/_-](?:seg|chunk|frag|part|segment)[-_]?\d+\.(?:mp4|m4s|ts|aac|m4a)(?:[?#]|$)|\/\d{3,}\.(?:mp4|m4s|ts)(?:[?#]|$)|\/\d{3,4}p[_-]\d+\.(?:mp4|m4s|ts|aac|m4a)(?:[?#]|$)/i;

function isSegment(url) {
    return SEGMENT_URL.test(url);
}

/**
 * The path without query or fragment. Extension matching must use this: an embed URL such as
 * ".../e/<token>/4762375476/18GFEEE4?file=movie.mp4" matched on the query string and got offered as a
 * video, so NovaDM downloaded a 1.5 KB HTML page under the name "18GFEEE4".
 */
function pathOf(url) {
    try {
        return new URL(url).pathname;
    }
    catch {
        return url.split(/[?#]/)[0];
    }
}

/**
 * Requests that can never be the media itself. A cross-origin player iframe (Wootly, Voe, Doodstream and
 * friends) is served as a Document; offering that page is always wrong.
 */
const NON_MEDIA_RESOURCE_TYPES = new Set([
    "main_frame", "sub_frame", "document", "stylesheet", "script", "image", "font", "ping", "manifest", "csp_report",
]);

/** The badge shows a count of what can be downloaded; two digits do not fit, so cap the display. */
function badgeTextFor(count) {
    if (count <= 0) return "";
    return count > 9 ? "9+" : String(count);
}

function browserApi() {
    return typeof browser !== "undefined" ? browser : chrome;
}

function rankFor(url, contentType) {
    if (typeof contentType === "string" && HLS_OR_DASH_TYPE.test(contentType)) return RANK_MANIFEST;
    if (typeof contentType === "string" && MEDIA_TYPE.test(contentType)) return RANK_CONTAINER;

    // Path only: a query string must never make a page look like a media file.
    const path = pathOf(url);
    if (/\.(m3u8|mpd)$/i.test(path)) return RANK_MANIFEST;
    if (MEDIA_EXTENSION.test(path)) return RANK_CONTAINER;
    return 0;
}

function consider(tabId, url, contentType, resourceType) {
    if (typeof tabId !== "number" || tabId < 0) return;
    if (typeof url !== "string" || !/^https?:/i.test(url)) return;
    if (resourceType && NON_MEDIA_RESOURCE_TYPES.has(resourceType)) return;
    if (typeof contentType === "string" && /^text\/|json|javascript/i.test(contentType) && !MEDIA_EXTENSION.test(pathOf(url))) return;

    const rank = rankFor(url, contentType);
    if (rank === 0) return;
    if (isSegment(url)) return;

    let media = tabs.get(tabId);
    if (!media) tabs.set(tabId, (media = new Map()));

    // Re-seeing the same media with a better rank (headers arriving after the request, or the element
    // playing what we only sniffed) upgrades the entry instead of adding a duplicate.
    const key = keyFor(url);
    const previous = media.get(key);
    if (previous && previous.rank >= rank) return;

    media.set(key, { url, rank, at: Date.now() });
    while (media.size > MAX_PER_TAB) media.delete(media.keys().next().value);

    updateBadge(tabId);
}

function updateBadge(tabId) {
    const api = browserApi();
    const count = tabs.get(tabId)?.size ?? 0;
    const text = badgeTextFor(count);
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
            consider(details.tabId, details.url, contentType, details.type);
        },
        filter,
        ["responseHeaders"]);

    // A navigation starts a new page: forget the previous page's media.
    api.tabs.onUpdated.addListener((tabId, changeInfo) => {
        if (changeInfo.status === "loading") {
            tabs.delete(tabId);
            pageStates.delete(tabId);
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
        .map(({ url, rank, at, duration }) => ({ url, at, duration: duration ?? null, kind: kindFor(rank) }));
}

/** The URL to hand to NovaDM for this tab, or null when nothing was detected. */
export function bestFor(tabId) {
    return getDetected(tabId)[0] ?? null;
}

export function forget(tabId) {
    tabs.delete(tabId);
    pageStates.delete(tabId);
    updateBadge(tabId);
}

function kindFor(rank) {
    if (rank >= RANK_ELEMENT) return "video";
    if (rank === RANK_MANIFEST) return "stream";
    return "file";
}

/**
 * Called with what the content script found in the page. A <video> element that is actually playing is the
 * strongest signal we can get: it is the thing the user is looking at, whatever the network looked like.
 *
 * blob: sources are MediaSource streams - the element is real but there is no URL to download. They are
 * recorded as page state so the popup can explain why nothing can be offered, instead of pretending the
 * page has no video.
 */
export function noteVideoElements(tabId, elements) {
    if (typeof tabId !== "number" || tabId < 0 || !Array.isArray(elements)) return;

    const state = pageStates.get(tabId) ?? { hasVideoElement: false, hasBlobOnly: false, hasIframe: false };
    pageStates.set(tabId, state);

    for (const element of elements) {
        if (!element || typeof element !== "object") continue;
        const src = typeof element.src === "string" ? element.src : "";
        const isBlob = src.startsWith("blob:");
        const plausible = (element.width ?? 0) >= 200 && (element.height ?? 0) >= 120;
        const longEnough = !Number.isFinite(element.duration) || !(element.duration > 0) || element.duration >= 5;

        state.hasVideoElement = true;
        if (isBlob) {
            if (plausible && longEnough) state.hasBlobOnly = true;
            continue;
        }
        if (!/^https?:/i.test(src) || !plausible || !longEnough) continue;

        // A tiny or very short element is almost always an autoplaying ad: record it, but without the
        // element rank, so it cannot outrank the real feature.
        const bonus = element.duration >= 30 || element.width >= 640;
        let media = tabs.get(tabId);
        if (!media) tabs.set(tabId, (media = new Map()));
        const key = keyFor(src);
        const previous = media.get(key);
        const rank = bonus ? RANK_ELEMENT : RANK_CONTAINER;
        if (previous && previous.rank >= rank) continue;
        // Duration comes from the element itself, so the popup can show it without another request.
        media.set(key, { url: src, rank, at: Date.now(), duration: Number.isFinite(element.duration) ? element.duration : null });
        while (media.size > MAX_PER_TAB) media.delete(media.keys().next().value);
    }

    updateBadge(tabId);
}

/** What the popup needs to explain a page it cannot capture. */
export function getPageState(tabId) {
    return pageStates.get(tabId) ?? { hasVideoElement: false, hasBlobOnly: false, hasIframe: false };
}

/** The content script reports whether the page embeds a cross-origin player iframe. */
export function notePageShape(tabId, shape) {
    if (typeof tabId !== "number" || tabId < 0) return;
    const state = pageStates.get(tabId) ?? { hasVideoElement: false, hasBlobOnly: false, hasIframe: false };
    if (shape && typeof shape.hasIframe === "boolean") state.hasIframe = shape.hasIframe;
    pageStates.set(tabId, state);
}

// Diagnostics hook for build\verify: dynamic import() is disallowed inside a service worker, so the
// harness cannot import this module to assert on what was captured. Harmless in production - it only
// exposes reads of state that is already in memory.
self.__novaDmCapture = { getDetected, bestFor, forget };
