importScripts("nativeMessaging.js");
importScripts("downloadInterception.js");

registerDownloadObservation();

browser.runtime.onInstalled.addListener(() => {
    browser.contextMenus.create({
        id: "novadm-open",
        title: "Open NovaDM",
        contexts: ["page"]
    });

    connectNative();
});

browser.contextMenus.onClicked.addListener(async (info) => {
    if (info.menuItemId !== "novadm-open") return;

    await sendNativeMessage("Hello");
});

browser.runtime.onStartup.addListener(() => {
    connectNative();
});

browser.runtime.onMessage.addListener((message) => {
    if (message?.type === "pendingDownloads") return Promise.resolve(getPendingDownloads());

    if (message?.type === "ignoreDownload") {
        ignoreDownload(message.downloadId);
        return Promise.resolve({ success: true });
    }

    if (message?.type === "sendDownload") {
        const download = takeDownload(message.downloadId);
        if (!download) return Promise.resolve({ success: false });

        return sendNativeMessage("AddUrl", { url: download.url, startImmediately: true })
            .then((response) => ({ success: response.success }))
            .catch(() => ({ success: false }));
    }

    return false;
});
