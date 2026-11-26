// NovaDM Firefox background. Loaded as a classic script in the background page, so all of
// nativeMessaging.js and downloadInterception.js are already in scope: no importScripts, which is a
// worker-only API and would throw here (it was aborting this whole script before).

registerDownloadObservation();

browser.runtime.onInstalled.addListener(() => {
    // removeAll first: creating the same menu id twice raises "duplicate id" on every update.
    browser.contextMenus.removeAll().then(() => {
        browser.contextMenus.create({
            id: "novadm-open",
            title: "Open NovaDM",
            contexts: ["page"]
        });

        connectNative();
    }, () => {
        browser.contextMenus.create({
            id: "novadm-open",
            title: "Open NovaDM",
            contexts: ["page"]
        });
    });
});

browser.contextMenus.onClicked.addListener((info) => {
    if (info.menuItemId !== "novadm-open") return undefined;
    return sendNativeMessage("Hello").catch(() => undefined);
});

browser.runtime.onStartup.addListener(() => {
    connectNative();
});

// Firefox resolves an onMessage listener by the Promise it returns, so every branch returns one.
browser.runtime.onMessage.addListener((message) => {
    if (message && message.type === "novadm-prompt") {
        const url = typeof message.url === "string" ? message.url : "";
        const referer = typeof message.referer === "string" ? message.referer : url;

        return sendNativeMessage("Prompt", {
            url,
            referer,
            userAgent: navigator.userAgent
        })
            .then((response) => ({ success: response.success, error: response.errorCode || null }))
            .catch((error) => ({ success: false, error: String(error && error.message ? error.message : error) }));
    }

    if (message && message.type === "pendingDownloads") {
        return Promise.resolve(getPendingDownloads());
    }

    if (message && message.type === "ignoreDownload") {
        ignoreDownload(message.downloadId);
        return Promise.resolve({ success: true });
    }

    if (message && message.type === "sendDownload") {
        const download = takeDownload(message.downloadId);
        if (!download) return Promise.resolve({ success: false });

        return sendNativeMessage("AddUrl", { url: download.url, startImmediately: true })
            .then((response) => ({ success: response.success }))
            .catch(() => ({ success: false }));
    }

    return Promise.resolve(undefined);
});
