// NovaDM native messaging client (Firefox, classic script loaded into the background page/popup).
//
// Same contract as the Chromium module: one port, one permanent listener, a pending map keyed by
// requestId, and a settle-once guarantee (reply, timeout, disconnect, or postMessage failure).

const NovaDmNativeHostName = "com.novadm.nativehost";
const NOVADM_REQUEST_TIMEOUT_MS = 15000;

let novaDmPort = null;
const novaDmPending = new Map();

function novaDmHandleMessage(response) {
    const requestId = response && response.requestId;
    const entry = requestId ? novaDmPending.get(requestId) : undefined;
    if (!entry) return;

    clearTimeout(entry.timer);
    novaDmPending.delete(requestId);
    entry.resolve(response);
}

function novaDmHandleDisconnect() {
    const detail = browser.runtime.lastError && browser.runtime.lastError.message
        ? browser.runtime.lastError.message
        : "The NovaDM host disconnected.";

    novaDmPort = null;

    const entries = Array.from(novaDmPending.values());
    novaDmPending.clear();
    for (const entry of entries) {
        clearTimeout(entry.timer);
        entry.reject(new Error(detail));
    }
}

function connectNative() {
    if (novaDmPort) return novaDmPort;

    novaDmPort = browser.runtime.connectNative(NovaDmNativeHostName);
    novaDmPort.onMessage.addListener(novaDmHandleMessage);
    novaDmPort.onDisconnect.addListener(novaDmHandleDisconnect);
    return novaDmPort;
}

function sendNativeMessage(type, payload = {}) {
    let port;
    try {
        port = connectNative();
    } catch (error) {
        return Promise.reject(new Error("NovaDM is not installed: " + error.message));
    }

    const request = {
        protocolVersion: 1,
        requestId: crypto.randomUUID(),
        messageType: type,
        payload
    };

    return new Promise((resolve, reject) => {
        const timer = setTimeout(() => {
            if (!novaDmPending.delete(request.requestId)) return;
            reject(new Error("NovaDM did not answer in time."));
        }, NOVADM_REQUEST_TIMEOUT_MS);

        novaDmPending.set(request.requestId, { resolve, reject, timer });

        try {
            port.postMessage(request);
        } catch (error) {
            clearTimeout(timer);
            novaDmPending.delete(request.requestId);
            novaDmPort = null;
            reject(new Error("NovaDM is not reachable: " + error.message));
        }
    });
}
