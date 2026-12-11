import { connectNative, sendNativeMessage } from "./nativeMessaging.js";
import {
    getPendingDownloads,
    getSiteTakeover,
    ignoreDownload,
    loadSettings,
    registerDownloadObservation,
    setSiteTakeover,
    setTakeover,
    takeDownload
} from "./downloadInterception.js";
import { bestFor, getDetected, getPageState, notePageShape, noteVideoElements, registerSniffer } from "./sniffer.js";

registerSniffer();
void registerDownloadObservation();

chrome.runtime.onInstalled.addListener(() => {
    // Recreating the menu on update throws "Cannot create item with duplicate id" unless the old
    // one is removed first, and the failure surfaces only as an unchecked runtime.lastError.
    chrome.contextMenus.removeAll(() => {
        chrome.contextMenus.create({
            id: "novadm-open",
            title: "Open NovaDM",
            contexts: ["page"]
        });

        chrome.contextMenus.create({
            id: "novadm-download-link",
            title: "Download with NovaDM",
            contexts: ["link", "video", "audio"]
        });

        // Always hands the page URL itself to NovaDM, so yt-dlp can resolve sites whose player exposes no
        // media request at all (an obfuscated embed, for example).
        chrome.contextMenus.create({
            id: "novadm-send-page",
            title: "Send this page to NovaDM (let NovaDM resolve it)",
            contexts: ["page"]
        });

        chrome.contextMenus.create({
            id: "novadm-download-detected",
            title: "Download the video on this page with NovaDM",
            contexts: ["page", "video", "audio"]
        });

        connectNative();
    });
});

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
    if (info.menuItemId === "novadm-open") {
        try {
            await sendNativeMessage("Hello");
        } catch {
            // The popup reports connectivity; a context-menu click has nowhere to show an error.
        }
        return;
    }

    if (info.menuItemId === "novadm-download-link") {
        const url = info.linkUrl || info.srcUrl;
        if (url) await downloadFor(url, info.pageUrl || tab?.url || url);
        return;
    }

    if (info.menuItemId === "novadm-send-page") {
        const pageUrl = info.pageUrl || tab?.url || "";
        if (pageUrl) await promptFor(pageUrl, pageUrl);
        return;
    }

    if (info.menuItemId === "novadm-download-detected") {
        const target = typeof tab?.id === "number" ? bestFor(tab.id) : null;
        const pageUrl = info.pageUrl || tab?.url || "";
        // Fall back to the page URL: sites yt-dlp understands (YouTube and friends) resolve from it.
        await promptFor(target?.url || pageUrl, pageUrl);
    }
});

chrome.runtime.onStartup.addListener(() => {
    connectNative();
});

// Keyboard shortcut: send the page the user is looking at without hunting for the menu.
chrome.commands.onCommand.addListener(async (command) => {
    if (command !== "novadm-send-page") return;
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (tab?.url) await promptFor(tab.url, tab.url);
});

/** Ask NovaDM to show its floating prompt for a URL. Never throws. */
async function promptFor(url, referer) {
    if (!url) return { success: false, error: "nothing to send" };

    try {
        const response = await sendNativeMessage("Prompt", {
            url,
            referer: referer || url,
            userAgent: navigator.userAgent
        });
        return { success: Boolean(response && response.success), error: response?.errorCode ?? null };
    } catch (error) {
        return { success: false, error: String(error && error.message ? error.message : error) };
    }
}

/** Start a download immediately, with no prompt. Used for explicit picks and button clicks. */
async function downloadFor(url, referer) {
    if (!url) return { success: false, error: "nothing to send" };

    try {
        const response = await sendNativeMessage("Download", {
            url,
            referer: referer || url,
            userAgent: navigator.userAgent
        });
        return { success: Boolean(response && response.success), error: response?.errorCode ?? null };
    } catch (error) {
        return { success: false, error: String(error && error.message ? error.message : error) };
    }
}

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
    const tabId = sender?.tab?.id;

    // The content script reports the <video> elements it can see, and whether the page embeds a player
    // iframe. Elements rank above anything merely observed on the wire.
    if (message?.type === "novadm-video-elements") {
        const tabId = sender?.tab?.id;
        if (typeof tabId === "number") {
            noteVideoElements(tabId, message.elements);
            if (typeof message.hasIframe === "boolean") notePageShape(tabId, { hasIframe: message.hasIframe });
        }
        sendResponse({ ok: true });
        return false;
    }

    if (message?.type === "novadm-page-state") {
        // The popup has no sender.tab, so it passes the tab id it already looked up. Keeping this
        // synchronous matters: an async listener returns before sendResponse and closes the channel.
        const tabId = typeof message.tabId === "number" ? message.tabId : sender?.tab?.id;
        sendResponse(typeof tabId === "number"
            ? getPageState(tabId)
            : { hasVideoElement: false, hasBlobOnly: false, hasIframe: false });
        return false;
    }

    if (message?.type === "getSiteTakeover") {
        sendResponse(getSiteTakeover(message.url ?? ""));
        return false;
    }

    if (message?.type === "setSiteTakeover") {
        setSiteTakeover(message.url ?? "", message.enabled !== false).then((state) => sendResponse(state));
        return true; // async response
    }

    if (message?.type === "novadm-capture") {
        // Sent by the in-page overlay when the user clicks the button.
        //
        // Only a manifest (HLS/DASH) is used automatically: those are what streaming sites serve and
        // what yt-dlp needs. A bare .mp4 is NOT used automatically, because ad frames on these sites
        // serve .mp4s too - the popup lists every candidate so the user can pick the real one, and
        // pages yt-dlp understands (YouTube and friends) resolve from their URL anyway.
        const pageUrl = typeof message.pageUrl === "string" ? message.pageUrl : "";
        const target = typeof tabId === "number" ? bestFor(tabId) : null;
        const chosen = target && target.kind === "stream" ? target : null;

        promptFor(chosen?.url || pageUrl, pageUrl)
            .then((result) => sendResponse({ ...result, kind: chosen ? "stream" : "page" }));

        return true; // keep the channel open for the async response
    }

    if (message?.type === "detected") {
        sendResponse(typeof tabId === "number" ? getDetected(tabId) : []);
        return false;
    }

    if (message?.type === "sendDetected") {
        const url = typeof message.url === "string" ? message.url : "";
        downloadFor(url, message.pageUrl || url).then((result) => sendResponse(result));
        return true;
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

        downloadFor(download.url, download.referrer || download.url)
            .then((result) => sendResponse(result));
        return true;
    }

    if (message?.type === "getSettings") {
        void loadSettings().then((takeover) => sendResponse({ takeover }));
        return true;
    }

    if (message?.type === "setTakeover") {
        void setTakeover(message.enabled).then((takeover) => sendResponse({ takeover }));
        return true;
    }

    return false;
});
