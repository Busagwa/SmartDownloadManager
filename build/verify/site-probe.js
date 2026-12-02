// Throwaway diagnostic: load a page in Chrome for Testing, record every network request, and report what
// kind of protection (if any) the player uses. Used to explain why a specific site's video is not offered.
//
// Usage: node site-probe.js <cdpPort> <url> [seconds]

const [, , portArg, url, secondsArg] = process.argv;
const port = portArg || '9600';
const seconds = Number(secondsArg || 20);

async function main() {
  const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
  const page = targets.find((t) => t.type === 'page');
  if (!page) throw new Error('no page target');

  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  const requests = new Map();
  const finished = [];

  const send = (method, params = {}) =>
    new Promise((resolve) => {
      const messageId = ++id;
      pending.set(messageId, resolve);
      ws.send(JSON.stringify({ id: messageId, method, params }));
    });

  await new Promise((resolve, reject) => {
    ws.addEventListener('open', resolve);
    ws.addEventListener('error', reject);
  });

  ws.addEventListener('message', (event) => {
    const message = JSON.parse(event.data);
    if (message.id && pending.has(message.id)) {
      pending.get(message.id)(message.result);
      pending.delete(message.id);
      return;
    }
    if (message.method === 'Network.requestWillBeSent') {
      requests.set(message.params.requestId, {
        url: message.params.request.url,
        type: message.params.type,
        status: null,
        mime: null,
        size: null,
      });
    }
    if (message.method === 'Network.responseReceived') {
      const entry = requests.get(message.params.requestId);
      if (entry) {
        entry.status = message.params.response.status;
        entry.mime = message.params.response.mimeType;
        entry.headers = message.params.response.headers;
      }
    }
    if (message.method === 'Network.loadingFinished') {
      const entry = requests.get(message.params.requestId);
      if (entry) {
        entry.size = message.params.encodedDataLength;
        finished.push(entry);
      }
    }
  });

  await send('Network.enable');
  await send('Page.enable');
  await send('Page.navigate', { url });
  await new Promise((r) => setTimeout(r, seconds * 1000));

  // What the player itself is doing: MSE, EME (DRM), or a plain <video> with a file URL.
  const probe = await send('Runtime.evaluate', {
    expression: `(() => {
      const videos = [...document.querySelectorAll('video')].map((v) => ({
        src: v.currentSrc || v.src || null,
        isBlob: (v.currentSrc || '').startsWith('blob:'),
        hasMse: typeof MediaSource !== 'undefined' && !!v.srcObject === false,
        type: v.getAttribute('type') || null
      }));
      const iframes = [...document.querySelectorAll('iframe')].map((f) => f.src).filter(Boolean);
      return {
        videos,
        iframes,
        mseInUse: typeof MediaSource !== 'undefined' && MediaSource.isTypeSupported('video/mp4; codecs="avc1.42E01E"'),
        widevineLikely: typeof navigator.requestMediaKeySystemAccess === 'function',
        scriptCount: document.scripts.length
      };
    })()`,
    returnByValue: true,
    awaitPromise: false,
  });

  console.log('=== player state ===');
  console.log(JSON.stringify(probe?.result?.value, null, 2));

  const interesting = finished
    .filter((r) => /m3u8|mpd|\.mp4|\.m4s|\.ts\b|\.webm|\.mkv|video\/|audio\/|octet-stream|mpegurl|dash/i.test(`${r.url} ${r.mime}`))
    .sort((a, b) => (b.size || 0) - (a.size || 0));

  console.log('\n=== media-ish responses, largest first ===');
  for (const r of interesting.slice(0, 25)) {
    console.log(`${String(r.status).padEnd(4)} ${String(r.mime || '-').padEnd(22)} ${String(Math.round((r.size || 0) / 1024)).padStart(7)} KB  ${r.type.padEnd(10)} ${r.url.slice(0, 150)}`);
  }

  console.log('\n=== counts by type ===');
  const byType = {};
  for (const r of finished) byType[r.type] = (byType[r.type] || 0) + 1;
  console.log(JSON.stringify(byType, null, 2));

  const embedded = finished.filter((r) => /wootly|embed|player/i.test(r.url)).slice(0, 10);
  if (embedded.length) {
    console.log('\n=== embed/player requests ===');
    for (const r of embedded) console.log(`${r.status} ${r.mime || '-'}  ${r.url.slice(0, 160)}`);
  }

  ws.close();
}

main().catch((error) => {
  console.error('probe failed:', error.message);
  process.exit(1);
});
