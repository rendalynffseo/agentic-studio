#!/usr/bin/env node
// Real-browser QA evidence. The AI sandbox has no browser it can drive, so the desktop runner (outside the
// sandbox) opens the built site in headless Microsoft Edge or Google Chrome and saves what it saw:
// desktop + mobile screenshots, layout/image/console problems, keyboard menu and focus checks, and the primary
// CTA click and destination. QA and accessibility agents cite artifacts/browser-check.json and the screenshots.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import http from 'node:http';
import {spawn, spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';

const VIEWPORTS = {desktop: {width: 1366, height: 900, mobile: false}, mobile: {width: 390, height: 844, mobile: true}};
const MAX_PAGES = 8;
const CTA_TEXT = /sign ?up|register|join|get started|start now|play now|claim|download|create (an )?account|subscribe|contact|book|buy|order/i;
const MIME = {'.html': 'text/html; charset=utf-8', '.css': 'text/css', '.js': 'text/javascript', '.mjs': 'text/javascript', '.json': 'application/json',
  '.svg': 'image/svg+xml', '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.gif': 'image/gif', '.webp': 'image/webp', '.avif': 'image/avif',
  '.ico': 'image/x-icon', '.woff': 'font/woff', '.woff2': 'font/woff2', '.ttf': 'font/ttf', '.xml': 'application/xml', '.txt': 'text/plain', '.webmanifest': 'application/manifest+json', '.mp4': 'video/mp4'};

// No Edge or Chrome: install Google Chrome for this Windows user (no admin) with winget.
export function installBrowser() {
  if (process.platform !== 'win32') throw new Error('Install Google Chrome or Microsoft Edge to run browser checks.');
  spawnSync('winget.exe', ['install', '--id', 'Google.Chrome', '-e', '--silent', '--scope', 'user', '--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity'], {windowsHide: true, timeout: 15 * 60 * 1000, stdio: 'ignore'});
  if (!findBrowser()) throw new Error('Windows could not install a browser automatically. Install Microsoft Edge or Google Chrome.');
}

export function findBrowser(env = process.env) {
  const candidates = [env.AGENTIC_BROWSER];
  for (const base of [env['ProgramFiles(x86)'], env.ProgramFiles, env.LOCALAPPDATA].filter(Boolean)) {
    candidates.push(path.join(base, 'Microsoft', 'Edge', 'Application', 'msedge.exe'));
    candidates.push(path.join(base, 'Google', 'Chrome', 'Application', 'chrome.exe'));
  }
  candidates.push('/Applications/Google Chrome.app/Contents/MacOS/Google Chrome', '/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge',
    '/usr/bin/google-chrome', '/usr/bin/chromium', '/usr/bin/chromium-browser', '/usr/bin/microsoft-edge');
  for (const file of candidates) if (file && fs.existsSync(file)) return {path: file, name: /edge/i.test(file) ? 'Microsoft Edge' : /chrom/i.test(file) ? 'Google Chrome' : 'Browser'};
  return null;
}

const read = file => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^﻿/, ''));
const hasIndex = dir => { try { return fs.statSync(path.join(dir, 'index.html')).isFile(); } catch { return false; } };

// The built site: explicit --dir, the folder the voice check used, the job's build output, or the shared domain folder.
export function findSiteDir(job, {dir, root} = {}) {
  const candidates = [];
  if (dir) candidates.push(path.resolve(dir));
  try { const report = read(path.join(job, 'artifacts', 'voice-check.json')); if (report?.dir) candidates.push(path.resolve(job, report.dir)); } catch {}
  for (const sub of ['site/dist', 'site/build', 'site/out', 'site/_site', 'site/public', 'site', 'public', 'dist', 'build']) candidates.push(path.join(job, sub));
  try {
    const brief = read(path.join(job, 'brief.json'));
    for (const value of [brief.website_folder, brief.project_path]) if (typeof value === 'string' && value) candidates.push(path.resolve(root || path.dirname(path.dirname(job)), value));
    const domain = String(brief.domain || '').replace(/^https?:\/\//, '').replace(/\/.*$/, '').toLowerCase();
    if (domain && root) candidates.push(path.join(root, 'sites', domain.replace(/[^a-z0-9.-]/g, '-') + '-website'), path.join(root, 'sites', domain));
  } catch {}
  return candidates.find(hasIndex) || null;
}

function pagesOf(dir) {
  const pages = ['/'];
  const walk = (folder, depth) => {
    if (depth > 3 || pages.length >= MAX_PAGES) return;
    for (const entry of fs.readdirSync(folder, {withFileTypes: true})) {
      if (pages.length >= MAX_PAGES) return;
      if (entry.name.startsWith('.') || entry.name === 'node_modules' || entry.name === 'assets') continue;
      const full = path.join(folder, entry.name);
      if (entry.isDirectory()) { if (hasIndex(full)) pages.push('/' + path.relative(dir, full).split(path.sep).join('/') + '/'); walk(full, depth + 1); }
      else if (depth === 0 && /\.html$/i.test(entry.name) && !/^(index|404|500)\.html$/i.test(entry.name) && !/^google[0-9a-f]+\.html$|^yandex_/i.test(entry.name))
        pages.push('/' + entry.name);
    }
  };
  walk(dir, 0);
  return pages;
}

export function serve(dir) {
  const root = path.resolve(dir);
  const server = http.createServer((request, response) => {
    let pathname;
    try { pathname = decodeURIComponent(new URL(request.url, 'http://local').pathname); } catch { response.writeHead(400).end(); return; }
    let file = path.resolve(root, '.' + pathname);
    if (file !== root && !file.startsWith(root + path.sep)) { response.writeHead(403).end(); return; }
    const options = pathname.endsWith('/') ? [path.join(file, 'index.html')] : [file, file + '.html', path.join(file, 'index.html')];
    file = options.find(option => { try { return fs.statSync(option).isFile(); } catch { return false; } });
    if (!file) {
      const missing = path.join(root, '404.html');
      response.writeHead(404, {'content-type': MIME['.html']});
      response.end(fs.existsSync(missing) ? fs.readFileSync(missing) : 'Not found');
      return;
    }
    response.writeHead(200, {'content-type': MIME[path.extname(file).toLowerCase()] || 'application/octet-stream', 'cache-control': 'no-store'});
    fs.createReadStream(file).pipe(response);
  });
  return new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(0, '127.0.0.1', () => resolve({url: 'http://127.0.0.1:' + server.address().port, close: () => new Promise(done => server.close(done))}));
  });
}

// ---------- Chrome DevTools Protocol (needs Node's built-in WebSocket, Node 22+) ----------

class Cdp {
  constructor(socket) {
    this.socket = socket; this.id = 0; this.pending = new Map(); this.listeners = new Set();
    socket.addEventListener('message', event => {
      const message = JSON.parse(typeof event.data === 'string' ? event.data : Buffer.from(event.data).toString());
      if (message.id && this.pending.has(message.id)) {
        const {resolve, reject, timer} = this.pending.get(message.id); this.pending.delete(message.id); clearTimeout(timer);
        if (message.error) reject(new Error(message.error.message)); else resolve(message.result);
      } else for (const listener of this.listeners) listener(message);
    });
  }
  send(method, params = {}, timeout = 30000) {
    const id = ++this.id;
    this.socket.send(JSON.stringify({id, method, params}));
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => { if (this.pending.delete(id)) reject(new Error(method + ' timed out')); }, timeout);
      this.pending.set(id, {resolve, reject, timer});
    });
  }
  once(method, timeout = 20000) {
    return new Promise(resolve => {
      const timer = setTimeout(() => { this.listeners.delete(listener); resolve(null); }, timeout);
      const listener = message => { if (message.method === method) { clearTimeout(timer); this.listeners.delete(listener); resolve(message.params); } };
      this.listeners.add(listener);
    });
  }
  async evaluate(expression) {
    const result = await this.send('Runtime.evaluate', {expression, returnByValue: true, awaitPromise: true});
    if (result.exceptionDetails) throw new Error(result.exceptionDetails.exception?.description || result.exceptionDetails.text);
    return result.result.value;
  }
}

async function launch(browser, profile) {
  const holder = {};
  try { return await startBrowser(browser, profile, holder); } catch (error) { endTree(holder.child); throw error; }
}

async function startBrowser(browser, profile, holder) {
  const child = holder.child = spawn(browser.path, ['--headless=new', '--remote-debugging-port=0', '--user-data-dir=' + profile, '--no-first-run',
    '--no-default-browser-check', '--disable-extensions', '--disable-gpu', '--hide-scrollbars', '--mute-audio', 'about:blank'], {windowsHide: true, stdio: ['ignore', 'ignore', 'pipe']});
  const endpoint = await new Promise((resolve, reject) => {
    let text = '';
    const timer = setTimeout(() => reject(new Error('The browser did not start within 30 seconds')), 30000);
    child.stderr.on('data', data => { text += data; const match = text.match(/DevTools listening on (ws:\/\/[^\s]+)/); if (match) { clearTimeout(timer); resolve(match[1]); } });
    child.once('error', error => { clearTimeout(timer); reject(error); });
    child.once('exit', code => { clearTimeout(timer); reject(new Error('The browser closed during start (code ' + code + ')')); });
  });
  const base = 'http://' + new URL(endpoint).host;
  const version = await fetch(base + '/json/version').then(r => r.json()).catch(() => ({}));
  let target = await fetch(base + '/json/new?about:blank', {method: 'PUT'}).then(r => r.ok ? r.json() : null).catch(() => null);
  if (!target) target = await fetch(base + '/json/new?about:blank').then(r => r.json());
  const socket = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => { socket.addEventListener('open', resolve, {once: true}); socket.addEventListener('error', () => reject(new Error('Could not connect to the browser')), {once: true}); });
  return {cdp: new Cdp(socket), version: version.Browser || '', close: async () => {
    // Ask the browser to quit, then end the whole process tree so no headless helpers are left running.
    try {
      const browserSocket = new WebSocket(endpoint);
      await new Promise(resolve => { browserSocket.addEventListener('open', () => { browserSocket.send(JSON.stringify({id: 1, method: 'Browser.close'})); setTimeout(resolve, 800); }, {once: true}); browserSocket.addEventListener('error', resolve, {once: true}); setTimeout(resolve, 2000); });
    } catch {}
    try { socket.close(); } catch {}
    endTree(child);
  }};
}

function endTree(child) {
  if (!child?.pid) return;
  if (process.platform === 'win32') spawnSync('taskkill.exe', ['/PID', String(child.pid), '/T', '/F'], {windowsHide: true, stdio: 'ignore'});
  else try { child.kill('SIGKILL'); } catch {}
  try { child.stderr?.destroy(); } catch {}
}

const METRICS = `(() => {
  const visible = el => { const r = el.getBoundingClientRect(), s = getComputedStyle(el); return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none' && Number(s.opacity) > 0; };
  const main = document.querySelector('main') || document.body;
  const words = (main.innerText || '').trim().split(/\\s+/).filter(Boolean).length;
  const images = [...document.images];
  const hero = (main.querySelector('img') || images[0]) || null;
  const cta = [...document.querySelectorAll('a[href], button')].filter(el => visible(el) && (${CTA_TEXT}.test(el.innerText || el.getAttribute('aria-label') || '') || /cta|btn|button/i.test(el.className || '')))
    .slice(0, 6).map(el => { const r = el.getBoundingClientRect(); const hit = document.elementFromPoint(Math.min(innerWidth - 1, Math.max(0, r.left + r.width / 2)), Math.min(innerHeight - 1, Math.max(0, r.top + r.height / 2)));
      return {text: (el.innerText || el.getAttribute('aria-label') || '').trim().slice(0, 80), href: el.href || '', target: el.target || '', rel: el.rel || '',
        top: Math.round(r.top + scrollY), in_first_screen: r.top < innerHeight, clickable: r.top >= innerHeight || r.bottom <= 0 ? null : !!hit && (hit === el || el.contains(hit) || hit.contains(el))}; });
  return {
    title: document.title, lang: document.documentElement.lang || '',
    h1: [...document.querySelectorAll('h1')].map(h => h.innerText.trim().slice(0, 120)),
    words, overflow_x: document.documentElement.scrollWidth > innerWidth + 1, page_width: document.documentElement.scrollWidth, viewport_width: innerWidth,
    images: images.length, broken_images: images.filter(img => img.complete && img.naturalWidth === 0 && img.currentSrc).map(img => img.currentSrc).slice(0, 10),
    images_without_alt: images.filter(img => !img.hasAttribute('alt')).map(img => img.currentSrc).slice(0, 10),
    featured_image: hero ? {src: hero.currentSrc || hero.src, alt: hero.getAttribute('alt') || '', loaded: hero.complete && hero.naturalWidth > 0, width: hero.naturalWidth} : null,
    nav_links: document.querySelectorAll('nav a[href], header a[href]').length, cta
  };
})()`;

const MENU = `(() => {
  const visible = el => { const r = el.getBoundingClientRect(), s = getComputedStyle(el); return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none'; };
  const toggle = [...document.querySelectorAll('[aria-controls][aria-expanded], .menu-toggle, .nav-toggle, .hamburger, button[aria-label*="menu" i], button[class*="menu" i], button[class*="nav" i]')].find(visible);
  if (!toggle) return null;
  toggle.setAttribute('data-agentic-toggle', '1'); toggle.focus();
  const id = toggle.getAttribute('aria-controls'); const menu = id ? document.getElementById(id) : null;
  return {label: (toggle.innerText || toggle.getAttribute('aria-label') || '').trim().slice(0, 60), expanded_before: toggle.getAttribute('aria-expanded'), focused: document.activeElement === toggle,
    menu_visible_before: menu ? visible(menu) : null};
})()`;

const MENU_AFTER = `(() => {
  const visible = el => { const r = el.getBoundingClientRect(), s = getComputedStyle(el); return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none'; };
  const toggle = document.querySelector('[data-agentic-toggle]'); if (!toggle) return null;
  const id = toggle.getAttribute('aria-controls'); const menu = id ? document.getElementById(id) : (toggle.closest('header, nav') || document).querySelector('nav ul, nav [class*="menu"], [class*="menu"] ul');
  const links = menu ? [...menu.querySelectorAll('a[href]')].filter(visible).length : 0;
  return {expanded_after: toggle.getAttribute('aria-expanded'), menu_visible_after: menu ? visible(menu) : null, visible_menu_links: links};
})()`;

const FOCUS = `(() => { const el = document.activeElement; if (!el || el === document.body) return null; const s = getComputedStyle(el), r = el.getBoundingClientRect();
  return {tag: el.tagName.toLowerCase(), text: (el.innerText || el.getAttribute('aria-label') || el.getAttribute('href') || '').trim().slice(0, 60),
    visible: r.width > 0 && r.height > 0, focus_style: s.outlineStyle !== 'none' && parseFloat(s.outlineWidth) > 0 || s.boxShadow !== 'none'}; })()`;

async function key(cdp, name, code) {
  for (const type of ['keyDown', 'keyUp']) await cdp.send('Input.dispatchKeyEvent', {type, key: name, code: name, windowsVirtualKeyCode: code, nativeVirtualKeyCode: code, ...(type === 'keyDown' && name === 'Enter' ? {text: '\r'} : {})});
}

async function destination(href) {
  if (!/^https?:/i.test(href)) return {checked: false, note: 'Not a web link'};
  try {
    const response = await fetch(href, {redirect: 'follow', signal: AbortSignal.timeout(15000), headers: {'user-agent': 'Mozilla/5.0 (agenticPower QA check)'}});
    return {checked: true, status: response.status, final_url: response.url, ok: response.status < 400 || [401, 403, 405, 429].includes(response.status)};
  } catch (error) { return {checked: true, status: 0, ok: null, note: 'Could not reach it from this PC: ' + error.message}; }
}

async function inspect(cdp, base, route, viewport, shots, problems) {
  const events = {errors: [], failed: []};
  const listener = message => {
    if (message.method === 'Runtime.exceptionThrown') events.errors.push((message.params.exceptionDetails.exception?.description || message.params.exceptionDetails.text || '').split('\n')[0].slice(0, 200));
    if (message.method === 'Log.entryAdded' && message.params.entry.level === 'error' && !/favicon/i.test(message.params.entry.url || '')) events.errors.push((message.params.entry.text || '').slice(0, 200));
    if (message.method === 'Network.responseReceived' && message.params.response.status >= 400 && message.params.response.url.startsWith(base) && !/favicon/i.test(message.params.response.url))
      events.failed.push(message.params.response.status + ' ' + message.params.response.url.slice(base.length));
  };
  cdp.listeners.add(listener);
  try {
    const size = VIEWPORTS[viewport];
    await cdp.send('Emulation.setDeviceMetricsOverride', {width: size.width, height: size.height, deviceScaleFactor: 1, mobile: size.mobile});
    await cdp.send('Emulation.setTouchEmulationEnabled', {enabled: size.mobile});
    const loaded = cdp.once('Page.loadEventFired', 8000);
    const navigation = await cdp.send('Page.navigate', {url: base + route});
    if (navigation.errorText) throw new Error(navigation.errorText);
    await loaded;
    await new Promise(r => setTimeout(r, 700));
    const metrics = await cdp.evaluate(METRICS);
    // Mobile browsers widen the layout to fit an over-wide page, so compare with the real screen width.
    metrics.viewport_width = size.width; metrics.overflow_x = metrics.page_width > size.width + 1;
    const name = (route === '/' ? 'home' : route.replace(/^\/|\/$/g, '').replace(/[^a-z0-9]+/gi, '-').slice(0, 60)) + '-' + viewport + '.png';
    const shot = await cdp.send('Page.captureScreenshot', {format: 'png'});
    fs.writeFileSync(path.join(shots.dir, name), Buffer.from(shot.data, 'base64'));
    const result = {screenshot: shots.relative + '/' + name, ...metrics, console_errors: [...new Set(events.errors)].slice(0, 10), failed_requests: [...new Set(events.failed)].slice(0, 10)};
    const where = route + ' (' + viewport + ')';
    if (metrics.overflow_x) problems.push({severity: 'error', page: where, message: 'The page is wider than the screen (' + metrics.page_width + 'px on a ' + metrics.viewport_width + 'px screen), so visitors must scroll sideways.'});
    for (const src of metrics.broken_images) problems.push({severity: 'error', page: where, message: 'Image does not load: ' + src});
    for (const failed of result.failed_requests) problems.push({severity: 'error', page: where, message: 'A file the page needs is missing: ' + failed});
    for (const error of result.console_errors) problems.push({severity: 'warning', page: where, message: 'Script error: ' + error});
    if (metrics.h1.length !== 1) problems.push({severity: 'warning', page: where, message: 'The page has ' + metrics.h1.length + ' main headings (h1); one is best.'});
    return result;
  } finally { cdp.listeners.delete(listener); }
}

async function runCdp(browser, base, pages, shots, problems) {
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'agentic-browser-'));
  const session = await launch(browser, profile);
  const {cdp} = session;
  try {
    for (const domain of ['Page', 'Runtime', 'Log', 'Network']) await cdp.send(domain + '.enable');
    const results = [];
    for (const route of pages) {
      const entry = {route};
      for (const viewport of ['desktop', 'mobile']) {
        try { entry[viewport] = await inspect(cdp, base, route, viewport, shots, problems); }
        catch (error) { entry[viewport] = {error: error.message}; problems.push({severity: 'error', page: route + ' (' + viewport + ')', message: 'The page did not load: ' + error.message}); }
      }
      results.push(entry);
    }

    // Keyboard: Tab through the homepage on desktop; open the menu with the keyboard on mobile.
    const keyboard = {tab_order: [], menu: null};
    await cdp.send('Emulation.setDeviceMetricsOverride', {width: 1366, height: 900, deviceScaleFactor: 1, mobile: false});
    let loaded = cdp.once('Page.loadEventFired', 8000); await cdp.send('Page.navigate', {url: base + '/'}); await loaded; await new Promise(r => setTimeout(r, 400));
    for (let i = 0; i < 12; i++) { await key(cdp, 'Tab', 9); const focus = await cdp.evaluate(FOCUS); if (focus) keyboard.tab_order.push(focus); }
    if (keyboard.tab_order.length === 0) problems.push({severity: 'error', page: '/ (desktop)', message: 'The Tab key does not reach any link or button.'});
    else if (!keyboard.tab_order.some(f => f.focus_style)) problems.push({severity: 'warning', page: '/ (desktop)', message: 'Keyboard focus has no visible outline, so keyboard users cannot see where they are.'});
    await cdp.send('Emulation.setDeviceMetricsOverride', {width: 390, height: 844, deviceScaleFactor: 1, mobile: true});
    loaded = cdp.once('Page.loadEventFired', 8000); await cdp.send('Page.navigate', {url: base + '/'}); await loaded; await new Promise(r => setTimeout(r, 400));
    const menu = await cdp.evaluate(MENU);
    if (menu) {
      await key(cdp, 'Enter', 13); await new Promise(r => setTimeout(r, 400));
      keyboard.menu = {...menu, ...(await cdp.evaluate(MENU_AFTER)), method: 'Focused the menu button and pressed Enter in a 390px-wide mobile view'};
      const shot = await cdp.send('Page.captureScreenshot', {format: 'png'});
      fs.writeFileSync(path.join(shots.dir, 'home-mobile-menu-open.png'), Buffer.from(shot.data, 'base64'));
      keyboard.menu.screenshot = shots.relative + '/home-mobile-menu-open.png';
      const opened = keyboard.menu.expanded_after === 'true' || keyboard.menu.menu_visible_after === true || keyboard.menu.visible_menu_links > 0;
      keyboard.menu.opened = opened;
      if (!opened) problems.push({severity: 'error', page: '/ (mobile)', message: 'The mobile menu button does not open the menu with the keyboard (Enter).'});
    } else keyboard.menu = {found: false, note: 'No collapsible menu button on mobile; the menu links are shown directly.'};

    // Primary CTA: click it on the homepage (navigation is held back so the click itself is observed), then check where it goes.
    let cta = null;
    loaded = cdp.once('Page.loadEventFired', 8000); await cdp.send('Page.navigate', {url: base + '/'}); await loaded; await new Promise(r => setTimeout(r, 300));
    const first = (results[0]?.mobile?.cta || []).find(c => c.href) || (results[0]?.desktop?.cta || []).find(c => c.href);
    if (first) {
      const click = await cdp.evaluate(`new Promise(resolve => {
        const el = [...document.querySelectorAll('a[href]')].find(a => a.href === ${JSON.stringify(first.href)}); if (!el) return resolve({fired: false});
        el.scrollIntoView({block: 'center'});
        el.addEventListener('click', e => { resolve({fired: true, default_prevented_by_site: e.defaultPrevented, href: el.href}); e.preventDefault(); }, {once: true});
        el.click(); setTimeout(() => resolve({fired: false}), 1500);
      })`);
      const target = first.href.startsWith(base) ? {checked: true, local: true, ...(await destination(first.href))} : await destination(first.href);
      cta = {label: first.text, href: first.href.startsWith(base) ? first.href.slice(base.length) || '/' : first.href, in_first_screen_mobile: first.in_first_screen, clickable: first.clickable,
        click: {...click, method: 'Real click in headless browser; navigation held back to record the click event'}, destination: target};
      if (!click.fired) problems.push({severity: 'error', page: '/', message: 'Clicking the main button "' + first.text + '" did nothing.'});
      if (target.checked && target.ok === false) problems.push({severity: 'error', page: '/', message: 'The main button goes to a page that answers ' + target.status + ': ' + first.href});
      if (first.clickable === false) problems.push({severity: 'error', page: '/ (mobile)', message: 'Something covers the main button "' + first.text + '", so it cannot be tapped.'});
    } else problems.push({severity: 'warning', page: '/', message: 'No clear call-to-action button (Sign up, Join, Get started…) was found on the homepage.'});
    return {pages: results, keyboard, cta, version: session.version, mode: 'devtools'};
  } finally {
    await session.close();
    setTimeout(() => { try { fs.rmSync(profile, {recursive: true, force: true}); } catch {} }, 1500).unref();
  }
}

// Older Node without WebSocket: screenshots and rendered HTML only (no interaction).
async function runBasic(browser, base, pages, shots, problems) {
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'agentic-browser-'));
  const results = [];
  try {
    for (const route of pages) {
      const entry = {route};
      for (const viewport of ['desktop', 'mobile']) {
        const size = VIEWPORTS[viewport];
        const name = (route === '/' ? 'home' : route.replace(/^\/|\/$/g, '').replace(/[^a-z0-9]+/gi, '-').slice(0, 60)) + '-' + viewport + '.png';
        const common = ['--headless=new', '--disable-gpu', '--no-first-run', '--hide-scrollbars', '--user-data-dir=' + profile, '--window-size=' + size.width + ',' + size.height];
        spawnSync(browser.path, [...common, '--screenshot=' + path.join(shots.dir, name), base + route], {timeout: 60000, windowsHide: true});
        const dom = spawnSync(browser.path, [...common, '--dump-dom', base + route], {timeout: 60000, windowsHide: true, encoding: 'utf8', maxBuffer: 20e6}).stdout || '';
        entry[viewport] = {screenshot: fs.existsSync(path.join(shots.dir, name)) ? shots.relative + '/' + name : null, title: (dom.match(/<title[^>]*>([^<]*)/i) || [])[1] || '',
          h1: [...dom.matchAll(/<h1[^>]*>([\s\S]*?)<\/h1>/gi)].map(m => m[1].replace(/<[^>]+>/g, '').trim())};
      }
      results.push(entry);
    }
  } finally { try { fs.rmSync(profile, {recursive: true, force: true}); } catch {} }
  problems.push({severity: 'warning', page: '-', message: 'Keyboard, menu and button clicks were not tested: update Node.js to version 22 or newer for full browser checks.'});
  return {pages: results, keyboard: null, cta: null, version: '', mode: 'screenshots-only'};
}

export async function browserCheck({job, dir, root} = {}) {
  job = path.resolve(job);
  const site = findSiteDir(job, {dir, root});
  if (!site) throw new Error('No built website (index.html) was found for this task yet.');
  const browser = findBrowser();
  if (!browser) throw new Error('Microsoft Edge or Google Chrome was not found on this PC.');
  const artifacts = path.join(job, 'artifacts');
  const shots = {dir: path.join(artifacts, 'browser'), relative: 'artifacts/browser'};
  fs.mkdirSync(shots.dir, {recursive: true});
  for (const old of fs.readdirSync(shots.dir)) if (old.endsWith('.png')) fs.rmSync(path.join(shots.dir, old), {force: true});
  const server = await serve(site);
  const problems = [];
  let outcome;
  try {
    const pages = pagesOf(site);
    outcome = typeof WebSocket === 'function' ? await runCdp(browser, server.url, pages, shots, problems) : await runBasic(browser, server.url, pages, shots, problems);
  } finally { await server.close(); }
  const report = {
    tool: 'browser-check', checked_at: new Date().toISOString(), passed: !problems.some(p => p.severity === 'error'),
    browser: {name: browser.name, version: outcome.version, mode: outcome.mode, run_by: 'agenticPower desktop (outside the AI sandbox)'},
    site_dir: site, local_url: 'served on 127.0.0.1 during the check', viewports: VIEWPORTS,
    pages: outcome.pages, keyboard: outcome.keyboard, cta: outcome.cta, problems
  };
  fs.writeFileSync(path.join(artifacts, 'browser-check.json'), JSON.stringify(report, null, 2));
  fs.writeFileSync(path.join(artifacts, 'browser-check.md'), summary(report));
  return report;
}

function summary(report) {
  const lines = ['# Browser check', '', `Real ${report.browser.name} ${report.browser.version} (${report.browser.mode}), run by the agenticPower desktop on ${report.checked_at}.`,
    `Result: ${report.passed ? 'passed' : 'problems found'}. Site folder: ${report.site_dir}`, '', '## Pages', ''];
  for (const page of report.pages) for (const viewport of ['desktop', 'mobile']) {
    const v = page[viewport] || {};
    lines.push(`- ${page.route} ${viewport}: ${v.error ? 'did not load: ' + v.error : `title "${v.title}", ${v.words ?? '?'} words, screenshot ${v.screenshot}` + (v.overflow_x ? ', WIDER THAN SCREEN' : '') + (v.featured_image ? `, featured image ${v.featured_image.loaded ? 'loads' : 'DOES NOT LOAD'}` : '')}`);
  }
  if (report.keyboard) {
    lines.push('', '## Keyboard', '', `- Tab reached ${report.keyboard.tab_order.length} items; visible focus outline: ${report.keyboard.tab_order.some(f => f.focus_style) ? 'yes' : 'no'}.`);
    const menu = report.keyboard.menu;
    lines.push(menu && menu.found !== false ? `- Mobile menu button "${menu.label}": Enter ${menu.opened ? 'opens' : 'DOES NOT open'} the menu (aria-expanded ${menu.expanded_before} → ${menu.expanded_after}). Screenshot ${menu.screenshot}.` : '- ' + (menu?.note || 'Menu not checked.'));
  }
  if (report.cta) lines.push('', '## Main button', '', `- "${report.cta.label}" → ${report.cta.href}. Click event ${report.cta.click.fired ? 'fired' : 'DID NOT fire'}. Destination: ${report.cta.destination.checked ? (report.cta.destination.status || 'unreachable') + (report.cta.destination.final_url ? ' at ' + report.cta.destination.final_url : '') : report.cta.destination.note}.`);
  lines.push('', '## Problems', '', ...(report.problems.length ? report.problems.map(p => `- ${p.severity.toUpperCase()} ${p.page}: ${p.message}`) : ['- None found.']), '');
  return lines.join('\n');
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const arg = name => { const i = process.argv.indexOf(name); return i > 0 ? process.argv[i + 1] : undefined; };
  browserCheck({job: arg('--job'), dir: arg('--dir'), root: path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')})
    .then(report => { console.log(summary(report)); process.exitCode = report.passed ? 0 : 2; })
    .catch(error => { console.error(error.message); process.exitCode = 1; });
}
