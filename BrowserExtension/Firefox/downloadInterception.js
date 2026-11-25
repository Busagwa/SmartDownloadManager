const pendingDownloads = new Map();

function registerDownloadObservation() {
    browser.downloads.onCreated.addListener((download) => {
        const normalized = normalizeDownload(download, "firefox");
        if (normalized) pendingDownloads.set(normalized.downloadId, normalized);
    });
}

function getPendingDownloads() {
    return [...pendingDownloads.values()];
}

function ignoreDownload(downloadId) {
    pendingDownloads.delete(downloadId);
}

function takeDownload(downloadId) {
    const download = pendingDownloads.get(downloadId);
    pendingDownloads.delete(downloadId);
    return download;
}

function normalizeDownload(download, browser) {
    if (!download || typeof download.id !== "number" || typeof download.url !== "string") return null;
    if (!/^https?:\/\//i.test(download.url)) return null;

    return {
        url: download.url,
        filename: typeof download.filename === "string" ? download.filename : "",
        browser,
        downloadId: download.id
    };
}