// Exercises the NovaDM in-page overlay on a real page.
//
// Sequence: navigate -> wait for a laid-out video -> report whether a real pointer move shows the
// button (informational; layout under the pointer on sites like YouTube is not stable enough to
// assert) -> then dispatch the hover and click in a SINGLE evaluation, which is what a user does
// anyway (hover, click immediately) and which cannot race the page's re-rendering.
//
// The assertion is the button's own text: "Sent to NovaDM" means the page, the extension, the native
// host, the desktop pipe and the app all completed the round trip.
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
  const page = targets.find((t) => t.type === 'page');
  if (!page) { console.log('RESULT: no page target'); process.exit(1); }

  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let nextId = 0;
  const pending = new Map();
  const send = (method, params = {}) => new Promise((resolve) => {
    const id = ++nextId;
    pending.set(id, resolve);
    ws.send(JSON.stringify({ id, method, params }));
  });
  ws.onmessage = (e) => {
    const m = JSON.parse(e.data);
    if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id); }
  };
  await new Promise((r) => { ws.onopen = r; });

  await send('Page.enable');
  await send('Runtime.enable');
  await send('Page.navigate', { url });

  const evaluate = async (expression) => {
    const r = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
    if (r.result && r.result.exceptionDetails) return { __error: r.result.exceptionDetails.text || 'exception' };
    return r.result && r.result.result ? r.result.result.value : undefined;
  };

  // 1. Wait for a laid-out video.
  let ready = false;
  for (let i = 0; i < 60; i++) {
    await sleep(500);
    ready = await evaluate(`[...document.querySelectorAll('video')].some(v => { const r = v.getBoundingClientRect(); return r.width > 200 && r.height > 120; })`);
    if (ready) break;
  }
  if (!ready) { console.log('RESULT: no laid-out video element'); ws.close(); process.exit(2); }

  // The video can be laid out before the content script finishes its own start-up (YouTube is a
  // single-page app that hydrates late), so wait for the marker it sets on <html> before hovering.
  let marked = false;
  for (let i = 0; i < 30; i++) {
    marked = await evaluate(`document.documentElement.getAttribute('data-novadm-overlay') === 'loaded'`);
    if (marked) break;
    await sleep(500);
  }
  if (!marked) {
    const marker = await evaluate(`document.documentElement.getAttribute('data-novadm-overlay')`);
    console.log(`RESULT: content script did not start (marker=${JSON.stringify(marker)})`);
    ws.close();
    process.exit(3);
  }

  const info = await evaluate(`(() => {
    const cands = [...document.querySelectorAll('video')].map(v => ({ v, r: v.getBoundingClientRect() }))
      .filter(o => o.r.width > 100 && o.r.height > 60)
      .sort((a,b) => (b.r.width*b.r.height) - (a.r.width*a.r.height));
    const r = cands[0].r;
    return { title: document.title, href: location.href, w: Math.round(r.width), h: Math.round(r.height),
             marker: document.documentElement.getAttribute('data-novadm-overlay') };
  })()`);
  console.log(`page: ${info.title}`);
  console.log(`largest video ${info.w}x${info.h}; overlay marker: ${info.marker}`);

  // 2. Informational: does a real pointer move over the video show it?
  const H = 900;
  const info2 = await evaluate(`(() => {
    const cands = [...document.querySelectorAll('video')].map(v => ({ v, r: v.getBoundingClientRect() }))
      .filter(o => o.r.width > 100 && o.r.height > 60)
      .sort((a,b) => (b.r.width*b.r.height) - (a.r.width*a.r.height));
    const r = cands[0].r;
    return { x: Math.round(Math.min(Math.max(r.left + r.width / 2, 5), window.innerWidth - 5)),
             y: Math.round(Math.min(Math.max(r.top + Math.min(r.height / 2, 120), 5), window.innerHeight - 5)) };
  })()`);
  await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: info2.x, y: info2.y, button: 'none' });
  await sleep(500);
  const mouseShown = await evaluate(`!!document.getElementById('novadm-overlay-host')`);
  console.log(`real pointer move at ${info2.x},${info2.y} -> overlay present: ${mouseShown}`);

  // 3. Hover + click in one evaluation: no window for the page to re-render in between.
  const clicked = await evaluate(`(() => {
    const cands = [...document.querySelectorAll('video')].map(v => ({ v, r: v.getBoundingClientRect() }))
      .filter(o => o.r.width > 100 && o.r.height > 60)
      .sort((a,b) => (b.r.width*b.r.height) - (a.r.width*a.r.height));
    if (!cands.length) return { ok: false, reason: 'no video' };
    const { v, r } = cands[0];
    v.dispatchEvent(new PointerEvent('pointerover', {
      bubbles: true, composed: true,
      clientX: r.left + r.width / 2,
      clientY: r.top + Math.min(r.height / 2, 120)
    }));
    const host = document.getElementById('novadm-overlay-host');
    const btn = host && host.shadowRoot && host.shadowRoot.querySelector('button');
    if (!btn) return { ok: false, reason: 'no button after hover', marker: document.documentElement.getAttribute('data-novadm-overlay') };
    const label = btn.textContent;
    btn.click();
    return { ok: true, label };
  })()`);
  console.log('hover+click: ' + JSON.stringify(clicked));
  if (!clicked || !clicked.ok) { console.log('RESULT: FAIL ' + JSON.stringify(clicked)); ws.close(); process.exit(3); }

  // 4. Read the result the button puts on itself.
  let text = null;
  for (let i = 0; i < 24; i++) {
    await sleep(500);
    text = await evaluate(`(() => {
      const host = document.getElementById('novadm-overlay-host');
      const btn = host && host.shadowRoot && host.shadowRoot.querySelector('button');
      return btn ? btn.textContent : null;
    })()`);
    if (typeof text === 'string' && (text.includes('Sent to NovaDM') || text.includes('not running') || text.includes('NovaDM:'))) break;
  }

  console.log('button after click: ' + JSON.stringify(text));
  const ok = typeof text === 'string' && text.includes('Sent to NovaDM');
  console.log('RESULT: ' + (ok ? 'PASS' : 'FAIL'));
  ws.close();
  process.exit(ok ? 0 : 4);
})().catch((e) => { console.log('RESULT: driver failed: ' + e.message); process.exit(1); });
