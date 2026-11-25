import { connectNative, sendNativeMessage } from "./nativeMessaging.js";
import { getPendingDownloads, ignoreDownload, registerDownloadObservation, takeDownload } from "./downloadInterception.js";

registerDownloadObservation();

chrome.runtime.onInstalled.addListener(() => {
    chrome.contextMenus.create({
        id: "novadm-open",
        title: "Open NovaDM",
        contexts: ["page"]
    });

    connectNative();
});

chrome.contextMenus.onClicked.addListener(async (info) => {
    if (info.menuItemId !== "novadm-open") return;

    await sendNativeMessage("Hello");
});

chrome.runtime.onStartup.addListener(() => {
    connectNative();
});

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
    if (message?.type === "pendingDownloads") {
        sendResponse(getPendingDownloads());
        return false;
    }

    if (message?.type === "ignoreDownload") {
        ignoreDownload(message.downloadId);
        sendResponse({ success: true });
        return false;
    }

    if (message?.type === "sendDownload") {
        const download = takeDownload(message.downloadId);
        if (!download) {
            sendResponse({ success: false });
            return false;
        }

        sendNativeMessage("AddUrl", { url: download.url, startImmediately: true })
            .then((response) => sendResponse({ success: response.success }))
            .catch(() => sendResponse({ success: false }));
        return true;
    }

    return false;
});
