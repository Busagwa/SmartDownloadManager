import { connectNative, sendNativeMessage } from "./nativeMessaging.js";
import { getPendingDownloads, ignoreDownload, registerDownloadObservation, takeDownload } from "./downloadInterception.js";

registerDownloadObservation();

chrome.runtime.onInstalled.addListener(() => {
    // Recreating the menu on update throws "Cannot create item with duplicate id" unless the old
    // one is removed first, and the failure surfaces only as an unchecked runtime.lastError.
    chrome.contextMenus.removeAll(() => {
        chrome.contextMenus.create({
            id: "novadm-open",
            title: "Open NovaDM",
            contexts: ["page"]
        });

        connectNative();
    });
});

chrome.contextMenus.onClicked.addListener(async (info) => {
    if (info.menuItemId !== "novadm-open") return;

    try {
        await sendNativeMessage("Hello");
    } catch {
        // The popup reports connectivity; a context-menu click has nowhere to show an error.
    }
});

chrome.runtime.onStartup.addListener(() => {
    connectNative();
});

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
    if (message?.type === "novadm-prompt") {
        // Sent by the in-page overlay. The host forwards it to NovaDM, which shows its floating
        // prompt and answers immediately, so this resolves in milliseconds.
        const url = typeof message.url === "string" ? message.url : "";
        const referer = typeof message.referer === "string" ? message.referer : url;

        sendNativeMessage("Prompt", {
            url,
            referer,
            userAgent: navigator.userAgent
        })
            .then((response) => sendResponse({ success: response.success, error: response.errorCode || null }))
            .catch((error) => sendResponse({ success: false, error: String(error && error.message ? error.message : error) }));

        return true; // keep the channel open for the async response
    }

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
