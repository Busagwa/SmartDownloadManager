// Firefox download handling: observe, and take over when NovaDM can actually take the file.
//
// The listener is attached synchronously inside registerDownloadObservation() because a background
// page/worker must have its listener in place before the event fires - a listener added after an
// await misses events.

const novadmPendingDownloads = new Map();
const NOVADM_TAKEOVER_KEY = "novadmTakeover";

let novadmTakeoverEnabled = true;

function novadmLoadSettings() {
    return browser.storage.local.get({ [NOVADM_TAKEOVER_KEY]: true })
        .then((stored) => {
            novadmTakeoverEnabled = stored[NOVADM_TAKEOVER_KEY] !== false;
            return novadmTakeoverEnabled;
        })
        .catch(() => novadmTakeoverEnabled);
}

function novadmSetTakeover(enabled) {
    novadmTakeoverEnabled = enabled !== false;
    return browser.storage.local.set({ [NOVADM_TAKEOVER_KEY]: novadmTakeoverEnabled })
        .then(() => novadmTakeoverEnabled)
        .catch(() => novadmTakeoverEnabled);
}

function registerDownloadObservation() {
    browser.downloads.onCreated.addListener((download) => {
        void novadmHandleCreated(download);
    });

    void novadmLoadSettings();
}

async function novadmHandleCreated(download) {
    const normalized = normalizeDownload(download);
    if (!normalized) return;
    if (download.byExtensionId) return;

    if (!novadmTakeoverEnabled) {
        novadmPendingDownloads.set(normalized.downloadId, normalized);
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
        // NovaDM is closed: leave the browser download untouched.
        novadmPendingDownloads.set(normalized.downloadId, normalized);
        return;
    }

    try {
        await browser.downloads.cancel(download.id);
        await browser.downloads.erase({ id: download.id });
    } catch {
        novadmPendingDownloads.set(normalized.downloadId, normalized);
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
        novadmPendingDownloads.set(normalized.downloadId, normalized);
    }
}

function getPendingDownloads() {
    return [...novadmPendingDownloads.values()];
}

function ignoreDownload(downloadId) {
    novadmPendingDownloads.delete(downloadId);
}

function takeDownload(downloadId) {
    const download = novadmPendingDownloads.get(downloadId);
    novadmPendingDownloads.delete(downloadId);
    return download;
}

function normalizeDownload(download) {
    if (!download || typeof download.id !== "number" || typeof download.url !== "string") return null;
    if (!/^https?:\/\//i.test(download.url)) return null;

    return {
        url: download.url,
        filename: typeof download.filename === "string" ? download.filename : "",
        referrer: typeof download.referrer === "string" ? download.referrer : "",
        browser: "firefox",
        downloadId: download.id
    };
}
