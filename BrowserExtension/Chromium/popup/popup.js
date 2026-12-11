import { sendNativeMessage } from "../nativeMessaging.js";

const status = document.getElementById("status");
const helloButton = document.getElementById("hello");
const healthButton = document.getElementById("health");
const downloads = document.getElementById("downloads");
const detected = document.getElementById("detected");
const takeover = document.getElementById("takeover");

async function send(type) {
    status.textContent = `Sending ${type}...`;
    try {
        const response = await sendNativeMessage(type);
        status.textContent = response.success ? `${type} succeeded.` : `${type} failed.`;
    } catch {
        status.textContent = "NovaDM is not running or not installed. Open NovaDM once, then reopen this popup.";
    }
}

helloButton.addEventListener("click", () => send("Hello"));
healthButton.addEventListener("click", () => send("Health"));
send("Health");

// ---------------------------------------------------------------- settings
async function loadSettings() {
    const settings = await chrome.runtime.sendMessage({ type: "getSettings" });
    takeover.checked = settings?.takeover !== false;
}

takeover.addEventListener("change", async () => {
    await chrome.runtime.sendMessage({ type: "setTakeover", enabled: takeover.checked });
});

loadSettings();

// ---------------------------------------------------------------- per-site takeover
async function loadSiteTakeover() {
    const row = document.getElementById("siteRow");
    const box = document.getElementById("siteTakeover");
    if (!row || !box) return;

    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (!tab || !tab.url) return;

    const state = await chrome.runtime.sendMessage({ type: "getSiteTakeover", url: tab.url });
    if (!state || !state.host) return;

    row.hidden = false;
    box.checked = state.enabled !== false;
    box.onchange = async () => {
        await chrome.runtime.sendMessage({ type: "setSiteTakeover", url: tab.url, enabled: box.checked });
    };
}

loadSiteTakeover();

// ---------------------------------------------------------------- detected media
function row(text) {
    const element = document.createElement("div");
    element.className = "row";
    element.textContent = text;
    return element;
}

async function loadDetected() {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    const items = tab ? await chrome.runtime.sendMessage({ type: "detected" }) : [];

    detected.replaceChildren();
    if (!items?.length) {
        // Say why, instead of "nothing detected": an obfuscated or DRM player exposes no download target,
        // and a MediaSource stream is real but has no URL anyone can fetch outside the player.
        const shape = (await chrome.runtime.sendMessage({ type: "novadm-page-state", tabId: tab?.id })) ?? {};
        if (shape.hasBlobOnly) {
            detected.textContent = "This player streams through MediaSource, so there is no file URL to hand over. Try playing it, then use the toolbar button again.";
        }
        else if (shape.hasIframe) {
            detected.textContent = "The video is inside an embedded player that does not expose a download link. NovaDM cannot capture this page.";
        }
        else {
            detected.textContent = "Nothing detected yet. Start the video, then reopen this popup.";
        }
        return;
    }

    // One click for the obvious case: the first item is the best-ranked candidate.
    const best = document.getElementById("best");
    if (best) {
        best.hidden = false;
        best.onclick = async () => {
            const result = await chrome.runtime.sendMessage({
                type: "sendDetected",
                url: items[0].url,
                pageUrl: tab?.url || items[0].url
            });
            best.textContent = result?.success ? "Sent to NovaDM." : "Could not send to NovaDM.";
        };
    }

    for (const item of items.slice(0, 8)) {
        const label = item.kind === "video" ? "Video: " : item.kind === "stream" ? "Stream: " : "File: ";
        const element = row(label + shorten(item.url));
        const button = document.createElement("button");
        button.type = "button";
        button.textContent = "Send to NovaDM";
        button.addEventListener("click", async () => {
            const result = await chrome.runtime.sendMessage({
                type: "sendDetected",
                url: item.url,
                pageUrl: tab?.url || item.url
            });
            element.textContent = result?.success ? "Sent to NovaDM." : "Could not send to NovaDM.";
        });
        element.append(button);
        detected.append(element);
    }
}

function shorten(url) {
    try {
        const parsed = new URL(url);
        const name = parsed.pathname.split("/").filter(Boolean).pop() || parsed.host;
        return decodeURIComponent(name).slice(0, 42);
    } catch {
        return url.slice(0, 42);
    }
}

loadDetected();

// ---------------------------------------------------------------- pending downloads
async function loadDownloads() {
    const pending = await chrome.runtime.sendMessage({ type: "pendingDownloads" });
    downloads.replaceChildren();
    if (!pending?.length) {
        downloads.textContent = "No pending downloads.";
        return;
    }

    for (const download of pending) {
        const element = row(download.filename || shorten(download.url));
        const approve = document.createElement("button");
        approve.type = "button";
        approve.textContent = "Send to NovaDM";
        approve.addEventListener("click", async () => {
            const result = await chrome.runtime.sendMessage({ type: "sendDownload", downloadId: download.downloadId });
            element.textContent = result?.success ? "Sent to NovaDM." : "Could not send to NovaDM.";
        });
        const ignore = document.createElement("button");
        ignore.type = "button";
        ignore.textContent = "Ignore";
        ignore.addEventListener("click", async () => {
            await chrome.runtime.sendMessage({ type: "ignoreDownload", downloadId: download.downloadId });
            element.remove();
        });
        element.append(approve, ignore);
        downloads.append(element);
    }
}

loadDownloads();
