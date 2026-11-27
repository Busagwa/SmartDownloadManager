// Deterministic fixture page for the overlay test, served over plain HTTP on a mapped
// www.youtube.com origin. Keeps the test independent of YouTube's constantly re-rendering DOM.
// The video is covered by an absolutely positioned div on purpose: that is exactly the case the
// overlay's geometry fallback exists for.
const http = require('node:http');

const port = Number(process.argv[2] || 8080);

const html = `<!doctype html>
<html><head><meta charset="utf-8"><title>NovaDM overlay fixture</title>
<style>
  html,body { margin:0; background:#0f1115; font-family:system-ui,sans-serif; color:#cbd5e1; }
  #wrap { position:relative; width:800px; height:450px; margin:80px auto; }
  video { display:block; width:800px; height:450px; background:linear-gradient(135deg,#1e293b,#0f172a); }
  #player-overlay { position:absolute; inset:0; display:flex; align-items:center; justify-content:center;
                    background:rgba(0,0,0,.18); font-size:15px; }
  h1 { text-align:center; font-size:15px; font-weight:500; margin-top:20px; color:#94a3b8; }
</style></head>
<body>
  <div id="wrap">
    <video id="probe" muted playsinline></video>
    <div id="player-overlay">a player overlay sits on top of the video (tests the geometry fallback)</div>
  </div>
  <h1>NovaDM overlay fixture</h1>
</body></html>`;

http.createServer((req, res) => {
  res.writeHead(200, { 'content-type': 'text/html; charset=utf-8', 'cache-control': 'no-store' });
  res.end(html);
}).listen(port, '127.0.0.1', () => console.log(`fixture on http://127.0.0.1:${port}/`));
