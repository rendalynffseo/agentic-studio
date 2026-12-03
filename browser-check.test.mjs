import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {browserCheck, findBrowser, findSiteDir, serve} from './lib/browser-check.mjs';

function site() {
  const job = fs.mkdtempSync(path.join(os.tmpdir(), 'browser-check-'));
  const dir = path.join(job, 'site', 'dist');
  fs.mkdirSync(path.join(dir, 'about'), {recursive: true});
  fs.mkdirSync(path.join(job, 'artifacts'));
  fs.writeFileSync(path.join(job, 'brief.json'), '{}');
  const page = (title, body) => `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>${title}</title>
<style>a:focus{outline:2px solid #f80} nav ul{display:none} nav ul.open{display:block} body{margin:0;font-family:sans-serif}</style></head>
<body><header><nav><button aria-controls="menu" aria-expanded="false" onclick="const m=document.getElementById('menu');const o=m.classList.toggle('open');this.setAttribute('aria-expanded',String(o))">Menu</button>
<ul id="menu"><li><a href="/">Home</a></li><li><a href="/about/">About</a></li></ul></nav></header><main>${body}</main></body></html>`;
  fs.writeFileSync(path.join(dir, 'index.html'), page('Home', '<h1>Welcome</h1><p>Short text for the check.</p><a class="cta" href="/about/">Sign up now</a>'));
  fs.writeFileSync(path.join(dir, 'about', 'index.html'), page('About', '<h1>About</h1><p>About us.</p><div style="width:900px">too wide</div>'));
  return {job, dir, cleanup: () => fs.rmSync(job, {recursive: true, force: true})};
}

test('browser check finds the built site and serves clean URLs only from inside it', async () => {
  const s = site();
  try {
    assert.equal(findSiteDir(s.job), s.dir);
    const server = await serve(s.dir);
    try {
      assert.equal((await fetch(server.url + '/about/')).status, 200);
      assert.equal((await fetch(server.url + '/about')).status, 200);
      assert.equal((await fetch(server.url + '/missing/')).status, 404);
      assert.notEqual((await fetch(server.url + '/..%2f..%2fbrief.json')).status, 200);
    } finally { await server.close(); }
  } finally { s.cleanup(); }
});

test('real browser check: screenshots, keyboard menu, CTA click and a too-wide mobile page', {skip: !findBrowser() || typeof WebSocket !== 'function' ? 'no Edge/Chrome or Node without WebSocket' : false, timeout: 120000}, async () => {
  const s = site();
  try {
    const report = await browserCheck({job: s.job});
    assert.equal(report.tool, 'browser-check');
    assert.ok(fs.existsSync(path.join(s.job, 'artifacts', 'browser', 'home-mobile.png')));
    assert.ok(fs.existsSync(path.join(s.job, 'artifacts', 'browser-check.md')));
    assert.equal(report.keyboard.menu.opened, true, 'Enter on the menu button opens the menu');
    assert.equal(report.cta.click.fired, true);
    assert.equal(report.cta.destination.status, 200);
    assert.ok(report.problems.some(p => p.page === '/about/ (mobile)' && /wider than the screen/.test(p.message)));
    assert.equal(report.passed, false);
  } finally { s.cleanup(); }
});
