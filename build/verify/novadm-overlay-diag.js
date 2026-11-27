// Diagnostic for the overlay: is the content script injected, and does a hover create the layer?
const http = require('node:http');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function getJson(url) {
  return new Promise((resolve, reject) => {
    const req = http.get(url, (res) => {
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
  const url = process.argv[3];

  const targets = await getJson(`http://127.0.0.1:${port}/json/list`);
  console.log('TARGETS:');
  for (const t of targets) console.log(`  [${t.type}] ${t.url}`);

  const page = targets.find((t) => t.type === 'page');
  if (!page) { console.log('no page target'); process.exit(1); }

  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  const contexts = [];
  const send = (method, params = {}) => new Promise((r) => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method, params })); });

  ws.onmessage = (e) => {
    const m = JSON.parse(e.data);
    if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id); return; }
    if (m.method === 'Runtime.executionContextCreated') {
      const c = m.params.context;
      contexts.push({ origin: c.origin, name: c.name, type: c.auxData && c.auxData.type, id: c.id });
    }
  };
  await new Promise((r) => { ws.onopen = r; });

  await send('Runtime.enable');
  await send('Page.enable');
  await send('Page.navigate', { url });
  await sleep(9000);

  const evaluate = async (expression) => {
    const r = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
    if (r.result && r.result.exceptionDetails) return { error: r.result.exceptionDetails.text };
    return r.result && r.result.result ? r.result.result.value : undefined;
  };

  console.log('\nEXECUTION CONTEXTS:');
  for (const c of contexts) console.log(`  type=${c.type} origin=${c.origin} name=${c.name}`);

  const state = await evaluate(`(() => ({
    title: document.title,
    href: location.href,
    videos: document.querySelectorAll('video').length,
    layer: !!document.getElementById('novadm-overlay-host'),
    marker: document.documentElement.getAttribute('data-novadm-overlay'),
    bodyChildren: document.body ? document.body.children.length : -1
  }))()`);
  console.log('\nPAGE STATE: ' + JSON.stringify(state));

  // Synthetic hover straight at the largest video: proves whether the content script's listener runs.
  const synthetic = await evaluate(`(() => {
    const vids = [...document.querySelectorAll('video')].map(v => ({ v, r: v.getBoundingClientRect() }))
      .filter(o => o.r.width > 100 && o.r.height > 60)
      .sort((a,b) => (b.r.width*b.r.height) - (a.r.width*a.r.height));
    if (!vids.length) return { ok: false, reason: 'no video' };
    const { v, r } = vids[0];
    v.dispatchEvent(new PointerEvent('pointerover', { bubbles: true, composed: true, clientX: r.left + r.width/2, clientY: r.top + r.height/2 }));
    return { ok: true, w: Math.round(r.width), h: Math.round(r.height) };
  })()`);
  console.log('SYNTHETIC HOVER: ' + JSON.stringify(synthetic));

  await sleep(700);
  const after = await evaluate(`(() => {
    const host = document.getElementById('novadm-overlay-host');
    if (!host) return { present: false };
    const b = host.shadowRoot && host.shadowRoot.querySelector('button');
    return { present: true, display: host.style.display, left: host.style.left, top: host.style.top, text: b ? b.textContent : null };
  })()`);
  console.log('AFTER SYNTHETIC: ' + JSON.stringify(after));

  ws.close();
  process.exit(0);
})().catch((e) => { console.log('diag failed: ' + e.message); process.exit(1); });
