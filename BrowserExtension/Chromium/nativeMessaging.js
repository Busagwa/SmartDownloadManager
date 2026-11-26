// Native messaging client for the NovaDM host.
//
// One port, one permanent message listener, and a pending map keyed by requestId. Every request
// settles exactly once: a reply, a timeout, a disconnect, or a postMessage failure. Without that,
// a request whose host dies leaves the caller's promise pending forever, which in a content-script
// click reads as "the button does nothing".

const NativeHostName = "com.novadm.nativehost";
const RequestTimeoutMs = 15000;

let nativePort = null;
const pending = new Map();

function handleMessage(response) {
    const requestId = response && response.requestId;
    const entry = requestId ? pending.get(requestId) : undefined;
    if (!entry) return; // Orphan or unsolicited reply: ignore rather than throw.

    clearTimeout(entry.timer);
    pending.delete(requestId);
    entry.resolve(response);
}

function handleDisconnect() {
    const detail = chrome.runtime.lastError && chrome.runtime.lastError.message
        ? chrome.runtime.lastError.message
        : "The NovaDM host disconnected.";

    nativePort = null;

    const entries = Array.from(pending.values());
    pending.clear();
    for (const entry of entries) {
        clearTimeout(entry.timer);
        entry.reject(new Error(detail));
    }
}

export function connectNative() {
    if (nativePort) return nativePort;

    nativePort = chrome.runtime.connectNative(NativeHostName);
    nativePort.onMessage.addListener(handleMessage);
    nativePort.onDisconnect.addListener(handleDisconnect);
    return nativePort;
}

export function sendNativeMessage(type, payload = {}) {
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
            if (!pending.delete(request.requestId)) return;
            reject(new Error("NovaDM did not answer in time."));
        }, RequestTimeoutMs);

        pending.set(request.requestId, { resolve, reject, timer });

        try {
            port.postMessage(request);
        } catch (error) {
            clearTimeout(timer);
            pending.delete(request.requestId);
            nativePort = null;
            reject(new Error("NovaDM is not reachable: " + error.message));
        }
    });
}

export { NativeHostName };
