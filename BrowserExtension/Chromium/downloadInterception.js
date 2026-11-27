// Takes over a browser download so NovaDM fetches it instead of the browser.
//
// The order matters: the host is asked whether the desktop app is reachable BEFORE the browser
// download is cancelled. If NovaDM is closed we must not cancel anything, or the user loses the
// download entirely - which is exactly the kind of "helpful" behaviour that makes people uninstall
// a download manager.

import { sendNativeMessage } from "./nativeMessaging.js";

const SETTING_KEY = "novadmTakeover";
const pending = new Map();

let takeoverEnabled = true;

function browserApi() {
    return typeof browser !== "undefined" ? browser : chrome;
}

export async function loadSettings() {
    try {
        const stored = await browserApi().storage.local.get({ [SETTING_KEY]: true });
        takeoverEnabled = stored[SETTING_KEY] !== false;
    } catch {
        takeoverEnabled = true;
    }
    return takeoverEnabled;
}

export async function setTakeover(enabled) {
    takeoverEnabled = enabled !== false;
    try {
        await browserApi().storage.local.set({ [SETTING_KEY]: takeoverEnabled });
    } catch {
        // The in-memory value still applies for this session.
    }
    return takeoverEnabled;
}

export function isTakeoverEnabled() {
    return takeoverEnabled;
}

export function registerDownloadObservation() {
    // The listener MUST be attached synchronously during worker startup. An MV3 service worker is
    // event-driven: a listener registered after an await is not in place when the event fires and
    // the worker may not even be woken for it. That bug made takeover silently do nothing.
    browserApi().downloads.onCreated.addListener((download) => {
        void handleCreated(download);
    });

    // Settings load in parallel; the default (takeover on) applies until they arrive.
    void loadSettings();
}

async function handleCreated(download) {
    const normalized = normalizeDownload(download);
    if (!normalized) return;

    // Never fight our own traffic, or another extension's.
    if (download.byExtensionId) return;

    if (!takeoverEnabled) {
        pending.set(normalized.downloadId, normalized);
        return;
    }

    let appReachable = false;
    try {
        const health = await sendNativeMessage("Health");
        appReachable = Boolean(health && health.success);
    } catch {
        appReachable = false;
    }

    if (!appReachable) {
        // Leave the browser download alone and keep the entry for the popup.
        pending.set(normalized.downloadId, normalized);
        return;
    }

    try {
        await browserApi().downloads.cancel(download.id);
        await browserApi().downloads.erase({ id: download.id });
    } catch {
        pending.set(normalized.downloadId, normalized);
        return;
    }

    try {
        // "Download", not "Prompt": the user clicked a download button, so the file goes straight
        // into the queue instead of bouncing back as a floating window asking again.
        await sendNativeMessage("Download", {
            url: normalized.url,
            referer: normalized.referrer || normalized.url,
            userAgent: navigator.userAgent
        });
    } catch {
        // The browser copy is already cancelled; the popup still lists it so it can be retried.
        pending.set(normalized.downloadId, normalized);
    }
}

export function getPendingDownloads() {
    return [...pending.values()];
}

export function ignoreDownload(downloadId) {
    pending.delete(downloadId);
}

export function takeDownload(downloadId) {
    const download = pending.get(downloadId);
    pending.delete(downloadId);
    return download;
}

function normalizeDownload(download) {
    if (!download || typeof download.id !== "number" || typeof download.url !== "string") return null;
    if (!/^https?:\/\//i.test(download.url)) return null;

    return {
        url: download.url,
        filename: typeof download.filename === "string" ? download.filename : "",
        referrer: typeof download.referrer === "string" ? download.referrer : "",
        browser: "chromium",
        downloadId: download.id
    };
}
