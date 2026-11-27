// Throwaway diagnostic: what can the NovaDM service worker actually see?
const port = process.argv[2] || "9901";
const endpoint = `http://127.0.0.1:${port}`;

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

(async () => {
  const list = await (await fetch(`${endpoint}/json/list`)).json();
  const workers = list.filter((t) => t.type === "service_worker");
  for (const w of workers) {
    const c = await connect(w.webSocketDebuggerUrl);
    const name = await c.send("Runtime.evaluate", { expression: "chrome.runtime.getManifest().name", returnByValue: true });
    console.log(`\n=== ${w.url}\n    name: ${JSON.stringify(name.result?.value)}`);
    if (/novadm/i.test(name.result?.value || "")) {
      for (const expression of [
        "typeof chrome",
        "typeof chrome.tabs",
        "typeof chrome.action",
        "typeof chrome.webRequest",
        "JSON.stringify(await chrome.tabs.query({}))",
        "(async () => { const [t] = await chrome.tabs.query({ active: true, currentWindow: true }); return t ? { id: t.id, url: t.url, title: t.title } : null; })()",
        "(async () => { const m = await import('./sniffer.js'); return Object.keys(m); })()",
        "(async () => { const [t] = await chrome.tabs.query({ active: true, currentWindow: true }); const m = await import('./sniffer.js'); return m.getDetected(t.id); })()"
      ]) {
        const r = await c.send("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true });
        const err = r.exceptionDetails?.exception?.description;
        console.log(`  ${expression.slice(0, 70)}`);
        console.log(`    -> ${err ? "THREW " + err.split("\n")[0] : JSON.stringify(r.result?.value)}`);
      }
    }
    c.close();
  }
})().catch((e) => console.log("diag failed: " + e.message));
