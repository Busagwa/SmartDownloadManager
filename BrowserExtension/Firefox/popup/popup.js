const status = document.getElementById("status");
const helloButton = document.getElementById("hello");
const healthButton = document.getElementById("health");
const downloads = document.getElementById("downloads");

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

async function loadDownloads() {
    const pending = await browser.runtime.sendMessage({ type: "pendingDownloads" });
    downloads.replaceChildren();
    if (!pending?.length) {
        downloads.textContent = "No pending downloads.";
        return;
    }

    for (const download of pending) {
        const row = document.createElement("div");
        row.textContent = download.filename || download.url;
        const approve = document.createElement("button");
        approve.textContent = "Send to NovaDM";
        approve.addEventListener("click", async () => {
            const result = await browser.runtime.sendMessage({ type: "sendDownload", downloadId: download.downloadId });
            row.textContent = result?.success ? "Sent to NovaDM." : "Could not send to NovaDM.";
        });
        const ignore = document.createElement("button");
        ignore.textContent = "Ignore";
        ignore.addEventListener("click", async () => {
            await browser.runtime.sendMessage({ type: "ignoreDownload", downloadId: download.downloadId });
            row.remove();
        });
        row.append(approve, ignore);
        downloads.append(row);
    }
}

loadDownloads();

// ---------------------------------------------------------------- media on this page
function novadmRow(text) {
    const element = document.createElement("div");
    element.className = "row";
    element.textContent = text;
    return element;
}

function novadmShorten(url) {
    try {
        const parsed = new URL(url);
        const name = parsed.pathname.split("/").filter(Boolean).pop() || parsed.host;
        return decodeURIComponent(name).slice(0, 48);
    }
    catch {
        return url.slice(0, 48);
    }
}

async function loadDetected() {
    const container = document.getElementById("detected");
    if (!container) return;

    const [tab] = await browser.tabs.query({ active: true, currentWindow: true });
    const items = tab ? await browser.runtime.sendMessage({ type: "detected", tabId: tab ? tab.id : undefined }) : [];

    container.replaceChildren();
    if (!items || !items.length) {
        const shape = (await browser.runtime.sendMessage({ type: "novadm-page-state", tabId: tab ? tab.id : undefined })) || {};
        if (shape.hasBlobOnly) {
            container.textContent = "This player streams through MediaSource, so there is no file URL to hand over. Start the video, then reopen this popup.";
        }
        else if (shape.hasIframe) {
            container.textContent = "The video is inside an embedded player that exposes no download link. NovaDM cannot capture this page.";
        }
        else {
            container.textContent = "Nothing detected yet. Start the video, then reopen this popup.";
        }
        return;
    }

    const bestButton = document.getElementById("best");
    if (bestButton) {
        bestButton.hidden = false;
        bestButton.onclick = async () => {
            const result = await browser.runtime.sendMessage({
                type: "sendDetected",
                url: items[0].url,
                pageUrl: tab ? tab.url : items[0].url
            });
            bestButton.textContent = result && result.success ? "Sent to NovaDM." : "Could not send to NovaDM.";
        };
    }

    for (const item of items.slice(0, 8)) {
        const label = item.kind === "video" ? "Video: " : item.kind === "stream" ? "Stream: " : "File: ";
        const element = novadmRow(label + novadmShorten(item.url));
        const button = document.createElement("button");
        button.type = "button";
        button.textContent = "Send to NovaDM";
        button.addEventListener("click", async () => {
            const result = await browser.runtime.sendMessage({
                type: "sendDetected",
                url: item.url,
                pageUrl: tab ? tab.url : item.url
            });
            element.textContent = result && result.success ? "Sent to NovaDM." : "Could not send to NovaDM.";
        });
        element.append(button);
        container.append(element);
    }
}

loadDetected();

// ---------------------------------------------------------------- per-site takeover
async function loadSiteTakeover() {
    const row = document.getElementById("siteRow");
    const box = document.getElementById("siteTakeover");
    if (!row || !box) return;

    const [tab] = await browser.tabs.query({ active: true, currentWindow: true });
    if (!tab || !tab.url) return;

    const state = await browser.runtime.sendMessage({ type: "getSiteTakeover", url: tab.url });
    if (!state || !state.host) return;

    row.hidden = false;
    box.checked = state.enabled !== false;
    box.onchange = async () => {
        await browser.runtime.sendMessage({ type: "setSiteTakeover", url: tab.url, enabled: box.checked });
    };
}

loadSiteTakeover();