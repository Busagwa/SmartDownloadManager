import { sendNativeMessage } from "../nativeMessaging.js";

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
        status.textContent = "Native host unavailable.";
    }
}

helloButton.addEventListener("click", () => send("Hello"));
healthButton.addEventListener("click", () => send("Health"));
send("Health");

async function loadDownloads() {
    const pending = await chrome.runtime.sendMessage({ type: "pendingDownloads" });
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
            const result = await chrome.runtime.sendMessage({ type: "sendDownload", downloadId: download.downloadId });
            row.textContent = result?.success ? "Sent to NovaDM." : "Could not send to NovaDM.";
        });
        const ignore = document.createElement("button");
        ignore.textContent = "Ignore";
        ignore.addEventListener("click", async () => {
            await chrome.runtime.sendMessage({ type: "ignoreDownload", downloadId: download.downloadId });
            row.remove();
        });
        row.append(approve, ignore);
        downloads.append(row);
    }
}

loadDownloads();
