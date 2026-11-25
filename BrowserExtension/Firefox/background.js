importScripts("nativeMessaging.js");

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
