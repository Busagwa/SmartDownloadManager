// Opens a page in Chrome for Testing with the NovaDM extension loaded, waits for the player to start,
// then asks the extension's service worker what media it saw on that tab.
//
// Usage: node novadm-sniff-test.js <cdpPort> <url> [waitMs]
//
// The interesting number is "detected": a streaming site almost never exposes a <video> src, so if
// the sniffer is silent there is nothing for the overlay to send and the site needs a different
// approach.

const port = process.argv[2] || "9900";
const url = process.argv[3];
const waitMs = Number(process.argv[4] || "15000");

if (!url) {
  console.error("usage: node novadm-sniff-test.js <cdpPort> <url> [waitMs]");
  process.exit(2);
}

const endpoint = `http://127.0.0.1:${port}`;

async function targets() {
  const response = await fetch(`${endpoint}/json/list`);
  return response.json();
}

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
    socket.addEventListener("error", () => reject(new Error("websocket error")));
    socket.addEventListener("message", (event) => {
      const message = JSON.parse(event.data);
      if (message.id && pending.has(message.id)) {
        const { res, rej } = pending.get(message.id);
        pending.delete(message.id);
        message.error ? rej(new Error(JSON.stringify(message.error))) : res(message.result);
      }
    });
  });
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

(async () => {
  let list = await targets();

  // Reuse the blank tab Chrome opened at startup, or create one.
  let page = list.find((t) => t.type === "page");
  if (!page) {
    await fetch(`${endpoint}/json/new?about:blank`);
    await sleep(500);
    list = await targets();
    page = list.find((t) => t.type === "page");
  }

  const pageClient = await connect(page.webSocketDebuggerUrl);
  await pageClient.send("Page.enable");
  await pageClient.send("Page.navigate", { url });

  console.log(`navigated: ${url}`);
  console.log(`waiting ${Math.round(waitMs / 1000)}s for the player...`);
  await sleep(waitMs);

  const title = await pageClient.send("Runtime.evaluate", { expression: "document.title", returnByValue: true });

  // Several extensions can have a background.js (Chrome ships its own), so identify ours by name.
  const workers = (await targets()).filter((t) => t.type === "service_worker" && /background\.js/.test(t.url));
  let sw = null;
  for (const worker of workers) {
    const client = await connect(worker.webSocketDebuggerUrl);
    const identity = await client.send("Runtime.evaluate", {
      expression: "chrome.runtime.getManifest().name",
      returnByValue: true
    });
    const name = identity.result?.value || "";
    if (/novadm/i.test(name)) { sw = client; break; }
    client.close();
  }

  if (!sw) {
    console.log("RESULT: FAIL NovaDM service worker not found (is the extension loaded?)");
    process.exit(3);
  }

  const probe = await sw.send("Runtime.evaluate", {
    expression: `(async () => {
      const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
      const badge = await chrome.action.getBadgeText({ tabId: tab.id });
      const detected = self.__novaDmCapture ? self.__novaDmCapture.getDetected(tab.id) : [];
      return { url: tab.url, badge, detected };
    })()`,
    awaitPromise: true,
    returnByValue: true
  });

  const value = probe.result?.value || {};
  if (!probe.result) {
    console.log("probe failed: " + JSON.stringify(probe.exceptionDetails?.exception?.description || probe));
  }
  console.log(`page title : ${title.result?.value || ""}`);
  console.log(`tab url    : ${value.url || ""}`);
  console.log(`badge      : ${JSON.stringify(value.badge)}`);
  const detected = value.detected || [];
  console.log(`detected   : ${detected.length}`);

  for (const item of detected.slice(0, 10)) {
    const short = item.url.length > 130 ? item.url.slice(0, 130) + "..." : item.url;
    console.log(`  [${item.kind}] ${short}`);
  }

  console.log(detected.length ? "RESULT: PASS" : "RESULT: nothing detected");
  process.exit(detected.length ? 0 : 1);
})().catch((error) => {
  console.log("RESULT: FAIL " + error.message);
  process.exit(4);
});
