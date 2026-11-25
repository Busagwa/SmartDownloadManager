import { connectNative, sendNativeMessage } from "./nativeMessaging.js";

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
