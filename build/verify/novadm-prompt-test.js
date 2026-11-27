// Proves the extension -> native host -> desktop pipe -> app "Prompt" path without the overlay.
// Evaluated inside the extension's service worker, so `chrome` is the real API surface.
const http = require('node:http');

const EXT_ID = 'aabmcjpnkjpibbpdfkagnojbjjhiklcc';
const HOST = 'com.novadm.nativehost';
const url = process.argv[3];

function getJson(target) {
  return new Promise((resolve, reject) => {
    const req = http.get(target, (res) => {
      let b = ''; res.setEncoding('utf8');
      res.on('data', (c) => { b += c; });
      res.on('end', () => { try { resolve(JSON.parse(b)); } catch (e) { reject(e); } });
    });
    req.on('error', reject);
    req.setTimeout(5000, () => req.destroy(new Error('timeout')));
  });
}

(async () => {
  const port = process.argv[2];
  const targets = await getJson(`http://127.0.0.1:${port}/json/list`);
  const sw = targets.find((t) => t.type === 'service_worker' && t.url.includes(EXT_ID));
  if (!sw) { console.log('RESULT: extension service worker not found'); process.exit(1); }

  const ws = new WebSocket(sw.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  const send = (m, p = {}) => new Promise((r) => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method: m, params: p })); });
  ws.onmessage = (e) => { const m = JSON.parse(e.data); if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id); } };
  await new Promise((r) => { ws.onopen = r; });
  await send('Runtime.enable');

  const expression = `(async () => {
    const reply = await new Promise((resolve) => {
      let port;
      const finish = (v) => { clearTimeout(timer); resolve(v); };
      const timer = setTimeout(() => { try { if (port) port.disconnect(); } catch {} finish({ ok: false, error: 'timeout' }); }, 12000);
      try { port = chrome.runtime.connectNative(${JSON.stringify(HOST)}); }
      catch (e) { finish({ ok: false, error: 'connect threw: ' + e.message }); return; }
      port.onMessage.addListener((m) => finish({ ok: true, response: m }));
      port.onDisconnect.addListener(() => finish({ ok: false, error: 'disconnected', lastError: chrome.runtime.lastError ? chrome.runtime.lastError.message : null }));
      port.postMessage({
        protocolVersion: 1,
        requestId: crypto.randomUUID(),
        messageType: 'Prompt',
        payload: { url: ${JSON.stringify(url)}, referer: ${JSON.stringify(url)}, userAgent: navigator.userAgent }
      });
    });
    return JSON.stringify(reply);
  })()`;

  const result = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
  const value = result.result && result.result.result ? result.result.result.value : undefined;
  console.log('Prompt reply: ' + value);
  const ok = typeof value === 'string' && value.includes('"success":true');
  console.log('RESULT: ' + (ok ? 'PASS' : 'FAIL'));
  ws.close();
  process.exit(ok ? 0 : 2);
})().catch((e) => { console.log('driver failed: ' + e.message); process.exit(1); });
