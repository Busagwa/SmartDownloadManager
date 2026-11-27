// Drives Chrome's extension service worker over CDP to call connectNative and report the reply.
// This is the end-to-end check: Chrome -> extension context -> NovaDM.NativeHost.exe (-> NovaDM IPC).
const http = require('node:http');

const EXT_ID = 'aabmcjpnkjpibbpdfkagnojbjjhiklcc';
const HOST = 'com.novadm.nativehost';

function getJson(url) {
  return new Promise((resolve, reject) => {
    const req = http.get(url, (res) => {
      let body = '';
      res.setEncoding('utf8');
      res.on('data', (chunk) => { body += chunk; });
      res.on('end', () => { try { resolve(JSON.parse(body)); } catch (e) { reject(e); } });
    });
    req.on('error', reject);
    req.setTimeout(5000, () => req.destroy(new Error('timeout')));
  });
}

function buildExpression(messageType) {
  // Runs inside the extension's service worker, so `chrome` is the real extension API surface.
  return `(async () => {
    const reply = await new Promise((resolve) => {
      let port;
      const finish = (value) => { clearTimeout(timer); resolve(value); };
      const timer = setTimeout(() => {
        try { if (port) port.disconnect(); } catch (e) {}
        finish({ ok: false, error: 'timeout waiting for host reply' });
      }, 8000);
      try {
        port = chrome.runtime.connectNative(${JSON.stringify(HOST)});
      } catch (e) {
        finish({ ok: false, error: 'connectNative threw: ' + e.message });
        return;
      }
      port.onMessage.addListener((message) => finish({ ok: true, response: message }));
      port.onDisconnect.addListener(() => finish({
        ok: false,
        error: 'port disconnected',
        lastError: chrome.runtime.lastError ? chrome.runtime.lastError.message : null
      }));
      port.postMessage({
        protocolVersion: 1,
        requestId: crypto.randomUUID(),
        messageType: ${JSON.stringify(messageType)},
        payload: {}
      });
    });
    return JSON.stringify(reply);
  })()`;
}

(async () => {
  const port = process.argv[2] || '9300';
  const targets = await getJson(`http://127.0.0.1:${port}/json/list`);
  const target = targets.find((t) => t.url.startsWith(`chrome-extension://${EXT_ID}/`));
  if (!target) {
    console.log('RESULT: extension target not found');
    process.exit(1);
  }
  console.log(`target: ${target.type} ${target.url}`);

  const socket = new WebSocket(target.webSocketDebuggerUrl);
  let nextId = 0;
  const pending = new Map();
  const send = (method, params = {}) => new Promise((resolve) => {
    const id = ++nextId;
    pending.set(id, resolve);
    socket.send(JSON.stringify({ id, method, params }));
  });
  socket.onmessage = (event) => {
    const message = JSON.parse(event.data);
    if (message.id && pending.has(message.id)) {
      pending.get(message.id)(message);
      pending.delete(message.id);
    }
  };
  socket.onerror = (event) => console.log('socket error: ' + (event.message || 'unknown'));
  await new Promise((resolve) => { socket.onopen = resolve; });
  await send('Runtime.enable');

  for (const messageType of ['Hello', 'Health']) {
    const result = await send('Runtime.evaluate', {
      expression: buildExpression(messageType),
      awaitPromise: true,
      returnByValue: true
    });
    if (result.result && result.result.exceptionDetails) {
      console.log(`${messageType}: EXCEPTION ${JSON.stringify(result.result.exceptionDetails.text)}`);
      continue;
    }
    const value = result.result && result.result.result && result.result.result.value;
    console.log(`${messageType}: ${value}`);
  }

  socket.close();
  process.exit(0);
})().catch((error) => {
  console.log('RESULT: driver failed: ' + error.message);
  process.exit(1);
});
