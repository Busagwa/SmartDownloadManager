// A neutral demo page for store screenshots: a dark player panel with a title, so the screenshot
// shows the NovaDM button over something that looks like a video, without a real site's branding or
// the debug text of the test fixture.
//
// Usage: node novadm-shot-page.js [port]

const port = Number(process.argv[2] || "8081");
const http = await import("node:http");

const html = `<!doctype html>
<html lang="en"><head><meta charset="utf-8">
<title>Episode 1</title>
<style>
  :root { color-scheme: dark; }
  * { box-sizing: border-box; }
  body { margin:0; background:#0f1116; color:#e8ecf2;
         font:15px/1.5 system-ui, "Segoe UI", sans-serif; }
  header { padding:18px 28px; display:flex; align-items:center; gap:10px;
           border-bottom:1px solid #1e2430; }
  .mark { width:26px; height:26px; border-radius:7px;
          background:linear-gradient(135deg,#3B82F6,#1D4ED8); position:relative; }
  .mark::after { content:""; position:absolute; left:11px; top:6px; width:4px; height:9px;
                 background:#fff; border-radius:2px; }
  main { max-width:1100px; margin:0 auto; padding:24px 28px 40px; }
  .player { position:relative; width:100%; aspect-ratio:16/9; border-radius:14px; overflow:hidden;
            background:radial-gradient(120% 120% at 20% 0%, #24304a 0%, #131a26 45%, #0b0f15 100%);
            box-shadow:0 24px 60px rgba(0,0,0,.5); }
  video { width:100%; height:100%; display:block; object-fit:cover; }
  .scrim { position:absolute; inset:0; background:linear-gradient(180deg, rgba(0,0,0,.15), rgba(0,0,0,.55)); }
  .play { position:absolute; left:50%; top:50%; transform:translate(-50%,-50%);
          width:76px; height:76px; border-radius:50%; background:rgba(255,255,255,.14);
          border:1px solid rgba(255,255,255,.4); display:grid; place-items:center; }
  .play::after { content:""; margin-left:5px; border-left:20px solid #fff;
                 border-top:12px solid transparent; border-bottom:12px solid transparent; }
  h1 { margin:18px 0 4px; font-size:22px; font-weight:600; }
  p { margin:0; color:#9aa6b8; }
</style></head>
<body>
  <header><div class="mark"></div><strong>NovaDM</strong></header>
  <main>
    <div class="player">
      <video muted playsinline></video>
      <div class="scrim"></div>
      <div class="play"></div>
    </div>
    <h1>The Art of Deception &mdash; Season 1, Episode 1</h1>
    <p>Hover the video and click &ldquo;Download with NovaDM&rdquo;.</p>
  </main>
</body></html>`;

http.createServer((request, response) => {
  response.writeHead(200, { "content-type": "text/html; charset=utf-8" });
  response.end(html);
}).listen(port, "127.0.0.1", () => console.log(`demo page on http://localhost:${port}/`));
