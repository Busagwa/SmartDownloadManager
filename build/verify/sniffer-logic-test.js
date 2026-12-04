// Regression test for the sniffer's URL classification, run with plain Node (no browser).
//
// Loads the Firefox background script in a sandbox with the WebExtension APIs stubbed, then asserts the
// classification rules that a real site got wrong: an embed page served as a cross-origin iframe must not
// be offered as media, and a query string must not make a page look like a file.
//
//   node build\verify\sniffer-logic-test.js

const fs = require('fs');
const path = require('path');
const vm = require('vm');

const root = path.resolve(__dirname, '..', '..');
const source = fs.readFileSync(path.join(root, 'BrowserExtension', 'Firefox', 'sniffer.js'), 'utf8');

const noopListener = { addListener() { }, removeListener() { } };
const sandbox = {
  self: {},
  console,
  browser: {
    webRequest: { onBeforeRequest: noopListener, onHeadersReceived: noopListener },
    tabs: { onUpdated: noopListener, onRemoved: noopListener },
    action: { setBadgeText() { }, setBadgeBackgroundColor() { } },
  },
  URL,
  Date,
  Map,
  Set,
  String,
};
vm.createContext(sandbox);
vm.runInContext(source, sandbox, { filename: 'sniffer.js' });

let failures = 0;
function check(name, actual, expected) {
  const pass = actual === expected;
  if (!pass) failures++;
  console.log(`  [${pass ? 'PASS' : 'FAIL'}] ${name}${pass ? '' : `  (got ${JSON.stringify(actual)}, want ${JSON.stringify(expected)})`}`);
}

console.log('rankFor: what counts as media');
check('plain .mp4 path', sandbox.novadmRankFor('https://cdn.example/movie.mp4', null), 2);
check('.mkv with query', sandbox.novadmRankFor('https://cdn.example/movie.mkv?token=abc', null), 2);
check('HLS manifest', sandbox.novadmRankFor('https://cdn.example/master.m3u8', null), 3);
check('DASH manifest by content type', sandbox.novadmRankFor('https://cdn.example/stream', 'application/dash+xml'), 3);
check('video by content type', sandbox.novadmRankFor('https://cdn.example/play', 'video/mp4'), 2);

console.log('\nrankFor: things that must NOT count');
check('embed page (Goojara/Wootly case)', sandbox.novadmRankFor('https://web.wootly.ch/e/I9OapChSzPoPhQUxRfRocQ/1796236246/4762375476/18GFEEE4', null), 0);
check('embed page with .mp4 in the query string', sandbox.novadmRankFor('https://web.wootly.ch/e/token/4762375476/18GFEEE4?file=movie.mp4', null), 0);
check('page with .mp4 in the fragment', sandbox.novadmRankFor('https://site.example/watch#movie.mp4', null), 0);
check('HTML document', sandbox.novadmRankFor('https://site.example/watch', 'text/html'), 0);
check('image', sandbox.novadmRankFor('https://site.example/poster.jpg', null), 0);

console.log('\nconsider: resource types');
sandbox.novadmConsider(1, 'https://web.wootly.ch/e/token/18GFEEE4', null, 'sub_frame');
check('sub_frame is ignored', sandbox.novadmGetDetected(1).length, 0);
sandbox.novadmConsider(2, 'https://cdn.example/movie.mp4', null, 'media');
check('media request is kept', sandbox.novadmGetDetected(2).length, 1);

console.log('\nconsider: stream fragments');
sandbox.novadmConsider(3, 'https://cdn.example/hls/seg-14.ts', null, 'xmlhttprequest');
sandbox.novadmConsider(3, 'https://cdn.example/hls/chunk_0031.m4s', null, 'xmlhttprequest');
sandbox.novadmConsider(3, 'https://cdn.example/hls/1080p_00042.mp4', null, 'xmlhttprequest');
checks: {
  const detected = sandbox.novadmGetDetected(3).length;
  if (detected !== 0) { failures++; console.log(`  [FAIL] fragments skipped  (got ${detected})`); }
  else console.log('  [PASS] fragments skipped');
}

console.log('\nbadge display');
check('zero is blank', sandbox.novadmBadgeTextFor(0), '');
check('single digit', sandbox.novadmBadgeTextFor(3), '3');
check('nine', sandbox.novadmBadgeTextFor(9), '9');
check('ten becomes 9+', sandbox.novadmBadgeTextFor(10), '9+');
check('the old cap of 25 becomes 9+', sandbox.novadmBadgeTextFor(25), '9+');

console.log('');
if (failures === 0) { console.log('RESULT: PASS'); process.exit(0); }
console.log(`RESULT: FAIL (${failures} check(s))`);
process.exit(1);
console.log('\ndedupe and element ranking');
nb: {
  // The same CDN path with two different signed tokens is one video, not two.
  const before = sandbox.novadmGetDetected(11).length;
  sandbox.novadmConsider(11, 'https://cdn.example/movie.mp4?token=aaa', null, 'media');
  sandbox.novadmConsider(11, 'https://cdn.example/movie.mp4?token=bbb', null, 'media');
  const after = sandbox.novadmGetDetected(11).length;
  if (after - before !== 1) { failures++; console.log(`  [FAIL] dedupe by path (added ${after - before})`); }
  else console.log('  [PASS] dedupe by path');
}