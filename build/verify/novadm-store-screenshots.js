// Captures the store screenshots (1280x800) from a real browser with the extension loaded.
//
// Usage: node novadm-store-screenshots.js <cdpPort> <outDir> [extensionId]
//
// The hover is a real CDP mouse move, not a synthetic event, so the screenshot shows exactly what a
// user sees when the pointer reaches the video.

const port = process.argv[2] || "9970";
const outDir = process.argv[3];
const extensionId = process.argv[4] || "aabmcjpnkjpibbpdfkagnojbjjhiklcc";
const pageUrl = process.argv[5] || "http://localhost:8080/";
const endpoint = `http://127.0.0.1:${port}`;

if (!outDir) {
  console.error("usage: node novadm-store-screenshots.js <cdpPort> <outDir> [extensionId]");
  process.exit(2);
}

const fs = await import("node:fs/promises");
const path = await import("node:path");
await fs.mkdir(outDir, { recursive: true });

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function connect(wsUrl) {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(wsUrl);
    const pending = new Map();
    let nextId = 1;
    socket.addEventListener("open", () => resolve({
      send(method, params = {}) {
        const id = nextId++;
        socket.send(JSON.stringify({ id, method, params }));
        return new Promise((res, rej) => pending.set(id, { res, rej }));
      },
      close() { socket.close(); }
    }));
    socket.addEventListener("error", () => reject(new Error("socket error")));
    socket.addEventListener("message", (event) => {
      const m = JSON.parse(event.data);
      if (m.id && pending.has(m.id)) {
        const { res, rej } = pending.get(m.id);
        pending.delete(m.id);
        m.error ? rej(new Error(JSON.stringify(m.error))) : res(m.result);
      }
    });
  });
}

async function capture(client, name) {
  const shot = await client.send("Page.captureScreenshot", { format: "png", captureBeyondViewport: false });
  const file = path.join(outDir, name);
  await fs.writeFile(file, Buffer.from(shot.data, "base64"));
  const { size } = await fs.stat(file);
  console.log(`  ${name}  (${Math.round(size / 1024)} KB)`);
}

const list = await (await fetch(`${endpoint}/json/list`)).json();
const page = list.find((t) => t.type === "page");
if (!page) { console.log("RESULT: FAIL no page target"); process.exit(3); }

const client = await connect(page.webSocketDebuggerUrl);
await client.send("Page.enable");
await client.send("Runtime.enable");
await client.send("Emulation.setDeviceMetricsOverride", {
  width: 1280, height: 800, deviceScaleFactor: 1, mobile: false
});

// 1. Fixture page with the floating button over the video.
console.log("capturing the in-page button...");
await client.send("Page.navigate", { url: pageUrl });
await sleep(6000);

const rect = await client.send("Runtime.evaluate", {
  expression: `(() => {
    const v = [...document.querySelectorAll('video')]
      .map(v => ({ v, r: v.getBoundingClientRect() }))
      .sort((a,b) => (b.r.width*b.r.height) - (a.r.width*a.r.height))[0];
    if (!v) return null;
    return { x: Math.round(v.r.left + v.r.width/2), y: Math.round(v.r.top + Math.min(v.r.height/2, 120)) };
  })()`,
  returnByValue: true
});

const moveTo = rect.result?.value;
if (!moveTo) { console.log("RESULT: FAIL no video on the fixture page"); process.exit(4); }

await client.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: moveTo.x, y: moveTo.y, buttons: 0 });
await sleep(700);
await capture(client, "01-button-over-video.png");

// 2/3. The popup, as a page. It is designed for a browser popup (about 360 px wide), so 640x400 is
// the right canvas: stores accept 1280x800 or 640x400, and a narrow body keeps the layout natural.
console.log("capturing the popup...");
await client.send("Emulation.setDeviceMetricsOverride", {
  width: 640, height: 400, deviceScaleFactor: 1, mobile: false
});
await client.send("Page.navigate", { url: `chrome-extension://${extensionId}/popup/popup.html` });
await sleep(2500);
await client.send("Runtime.evaluate", {
  expression: "document.body.style.width='360px';document.body.style.margin='0 auto';"
});
await sleep(400);
await capture(client, "02-popup-detected-media.png");

await client.send("Runtime.evaluate", { expression: "window.scrollTo(0, document.body.scrollHeight)" });
await sleep(400);
await capture(client, "03-popup-settings.png");

console.log("RESULT: PASS");
client.close();
