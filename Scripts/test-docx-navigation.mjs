// Run with node Scripts/test-docx-navigation.mjs. Exercise the actual WebView script.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';

const source = readFileSync(new URL('../QuickLook.Plugin/QuickLook.Plugin.OfficeViewer/DocxToHtml.cs', import.meta.url), 'utf8');
const script = source.match(/const string NavigationScript = """([\s\S]*?)""";/)[1];
const positions = Array.from({length: 1000}, (_, i) => i * 200);
const events = {}, messages = [], frames = [];
let reads = 0;
function listen(name, callback) { events[name] = callback; }
const context = {
  officeNavTargets: positions.map((_, i) => i),
  scrollY: 0, innerHeight: 500,
  window: {addEventListener: listen}, doc: {}, fitPage() {},
  requestAnimationFrame(callback) { return frames.push(callback); },
  ResizeObserver: class { observe() {} },
  chrome: {webview: {postMessage(text) { messages.push(JSON.parse(text).index); }}},
  document: {
    addEventListener: listen, fonts: {addEventListener: listen},
    documentElement: {scrollHeight: 200000},
    getElementById(i) {
      return {getBoundingClientRect() {
        reads++;
        return {top: positions[i] - context.scrollY};
      }};
    }
  }
};
function flush() {
  assert.equal(frames.length, 1);
  frames.shift()();
}
runInNewContext(script, context);
flush();
for (let i = 1; i <= 990; i++) {
  context.scrollY = i * 200;
  events.scroll();
  events.scroll();
  flush();
  assert.equal(messages.at(-1), i);
}
assert.equal(reads, 1000, 'scrolling must reuse heading positions');
assert.equal(messages.length, 991);
context.scrollY = 199500;
events.scroll();
flush();
assert.equal(messages.at(-1), 999);
context.scrollY = 0;
positions[0] = 400;
positions[2] = 0;
events.resize();
events.loadingdone();
events.load();
flush();
assert.equal(messages.at(-1), 2, 'bookmark order may differ from document order');
assert.equal(reads, 2000, 'layout events in one frame share a refresh');
events.scroll();
flush();
assert.equal(messages.length, 993, 'same heading must not notify the host twice');
console.log('DOCX navigation passed: 1000 headings, 990 scroll frames, one layout refresh');
