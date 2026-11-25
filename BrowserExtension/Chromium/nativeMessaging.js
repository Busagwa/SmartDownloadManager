const NativeHostName = "com.novadm.nativehost";

let nativePort;

export function connectNative() {
    if (!nativePort) {
        nativePort = chrome.runtime.connectNative(NativeHostName);
        nativePort.onDisconnect.addListener(() => {
            nativePort = undefined;
        });
    }

    return nativePort;
}

export function sendNativeMessage(type, payload = {}) {
    const port = connectNative();
    const request = {
        protocolVersion: 1,
        requestId: crypto.randomUUID(),
        messageType: type,
        payload
    };

    return new Promise((resolve, reject) => {
        const handleMessage = (response) => {
            port.onMessage.removeListener(handleMessage);
            resolve(response);
        };

        port.onMessage.addListener(handleMessage);
        port.postMessage(request);
    });
}

export { NativeHostName };
