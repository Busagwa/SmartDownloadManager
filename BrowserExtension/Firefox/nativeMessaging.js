const NativeHostName = "com.novadm.nativehost";

let nativePort;

function connectNative() {
    if (!nativePort) {
        nativePort = browser.runtime.connectNative(NativeHostName);
        nativePort.onDisconnect.addListener(() => {
            nativePort = undefined;
        });
    }

    return nativePort;
}

function sendNativeMessage(type, payload = {}) {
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

