// NovaDM Firefox background. Loaded as a classic script in the background page, so all of
// nativeMessaging.js, sniffer.js and downloadInterception.js are already in scope: no importScripts,
// which is a worker-only API and would throw here (it was aborting this whole script before).
//
// Each wiring step is isolated: a failure in the sniffer or the takeover must not stop the onMessage
// listeners below from registering, or the overlay silently stops answering.

try {
    if (typeof novadmRegisterSniffer === "function") novadmRegisterSniffer();
} catch (error) {
    console.error("NovaDM: media sniffer failed to start", error);
}

try {
    if (typeof registerDownloadObservation === "function") registerDownloadObservation();
} catch (error) {
    console.error("NovaDM: download takeover failed to start", error);
}

browser.runtime.onInstalled.addListener(() => {
    // removeAll first: creating the same menu id twice raises "duplicate id" on every update.
    browser.contextMenus.removeAll().then(() => {
        browser.contextMenus.create({
            id: "novadm-open",
            title: "Open NovaDM",
            contexts: ["page"]
        });

        browser.contextMenus.create({
            id: "novadm-download-link",
            title: "Download with NovaDM",
            contexts: ["link", "video", "audio"]
        });

        browser.contextMenus.create({
            id: "novadm-send-page",
        title: "Send this page to NovaDM (let NovaDM resolve it)",
        contexts: ["page"]
    });

    browser.menus.create({
        id: "novadm-download-detected",
            title: "Download the video on this page with NovaDM",
            contexts: ["page", "video", "audio"]
        });

        connectNative();
    }, () => {
        connectNative();
    });
});

browser.contextMenus.onClicked.addListener((info, tab) => {
    if (info.menuItemId === "novadm-open") return sendNativeMessage("Hello").catch(() => undefined);

    if (info.menuItemId === "novadm-download-link") {
        const url = info.linkUrl || info.srcUrl;
        return url ? novadmDownloadFor(url, info.pageUrl || tab?.url || url) : undefined;
    }

    if (info.menuItemId === "novadm-send-page") {
        const pageUrl = info.pageUrl || (tab && tab.url) || "";
        if (pageUrl) return novadmPromptFor(pageUrl, pageUrl);
        return Promise.resolve(undefined);
    }

    if (info.menuItemId === "novadm-download-detected") {
        const target = typeof tab?.id === "number" ? novadmBestFor(tab.id) : null;
        const pageUrl = info.pageUrl || tab?.url || "";
        return novadmPromptFor(target?.url || pageUrl, pageUrl);
    }

    return undefined;
});

browser.runtime.onStartup.addListener(() => {
    connectNative();
});

/** Ask NovaDM to show its floating prompt. Never throws. */
function novadmPromptFor(url, referer) {
    if (!url) return Promise.resolve({ success: false, error: "nothing to send" });

    return sendNativeMessage("Prompt", {
        url,
        referer: referer || url,
        userAgent: navigator.userAgent
    })
        .then((response) => ({ success: Boolean(response && response.success), error: response?.errorCode ?? null }))
        .catch((error) => ({ success: false, error: String(error && error.message ? error.message : error) }));
}

/** Start a download immediately, with no prompt. Used for explicit picks and button clicks. */
function novadmDownloadFor(url, referer) {
    if (!url) return Promise.resolve({ success: false, error: "nothing to send" });

    return sendNativeMessage("Download", {
        url,
        referer: referer || url,
        userAgent: navigator.userAgent
    })
        .then((response) => ({ success: Boolean(response && response.success), error: response?.errorCode ?? null }))
        .catch((error) => ({ success: false, error: String(error && error.message ? error.message : error) }));
}

// Keyboard shortcut: send the page the user is looking at.
browser.commands.onCommand.addListener((command) => {
    if (command !== "novadm-send-page") return undefined;
    return browser.tabs.query({ active: true, currentWindow: true }).then(([tab]) => {
        const pageUrl = tab && tab.url ? tab.url : "";
        return pageUrl ? novadmPromptFor(pageUrl, pageUrl) : undefined;
    });
});

// Firefox resolves an onMessage listener by the Promise it returns, so every branch returns one.
browser.runtime.onMessage.addListener((message, sender) => {
    const tabId = sender?.tab?.id;

    if (message && message.type === "novadm-capture") {
        // Only a manifest (HLS/DASH) is used automatically; a bare .mp4 may be an ad frame, and the
        // popup lists every candidate so the user can choose.
        const pageUrl = typeof message.pageUrl === "string" ? message.pageUrl : "";
        const target = typeof tabId === "number" ? novadmBestFor(tabId) : null;
        const chosen = target && target.kind === "stream" ? target : null;

        return novadmPromptFor(chosen?.url || pageUrl, pageUrl)
            .then((result) => ({ ...result, kind: chosen ? "stream" : "page" }));
    }

    if (message && message.type === "novadm-prompt") {
        // Compatibility with an overlay from an older install of this extension.
        const url = typeof message.url === "string" ? message.url : "";
        return novadmPromptFor(url, message.referer || url);
    }

    // The content script reports the <video> elements it can see, and whether the page embeds a player
    // iframe. Element sources outrank network observations, because ads are requests too.
    if (message && message.type === "novadm-video-elements") {
        if (typeof tabId === "number") {
            novadmNoteVideoElements(tabId, message.elements);
            if (typeof message.hasIframe === "boolean") novadmNotePageShape(tabId, { hasIframe: message.hasIframe });
        }
        return Promise.resolve({ ok: true });
    }

    // A popup has no sender.tab, so it passes the tab id it looked up itself.
    if (message && message.type === "novadm-page-state") {
        const stateTabId = typeof message.tabId === "number" ? message.tabId : tabId;
        return Promise.resolve(typeof stateTabId === "number"
            ? novadmGetPageState(stateTabId)
            : { hasVideoElement: false, hasBlobOnly: false, hasIframe: false });
    }

    if (message && message.type === "detected") {
        const detectedTabId = typeof message.tabId === "number" ? message.tabId : tabId;
        return Promise.resolve(typeof detectedTabId === "number" ? novadmGetDetected(detectedTabId) : []);
    }

    if (message && message.type === "sendDetected") {
        const url = typeof message.url === "string" ? message.url : "";
        return novadmDownloadFor(url, message.pageUrl || url);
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

        return novadmDownloadFor(download.url, download.referrer || download.url);
    }

    if (message && message.type === "getSiteTakeover") {
        return Promise.resolve(novadmGetSiteTakeover(message.url || ""));
    }

    if (message && message.type === "setSiteTakeover") {
        return novadmSetSiteTakeover(message.url || "", message.enabled !== false);
    }

    if (message && message.type === "getSettings") {
        return novadmLoadSettings().then((takeover) => ({ takeover }));
    }

    if (message && message.type === "setTakeover") {
        return novadmSetTakeover(message.enabled).then((takeover) => ({ takeover }));
    }

    return Promise.resolve(undefined);
});
