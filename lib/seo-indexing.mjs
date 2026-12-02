// Indexability audit, sitemap generation, live crawl checks and search-engine submission.
// Node.js 18+, no dependencies. Credentials are read from the environment and never saved.
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';

const SKIP_DIRS = new Set(['node_modules', '.git', '.vercel', '.next', '.cache']);
const decode = s => String(s ?? '').replace(/&nbsp;|&#160;|&#xA0;/gi, ' ').replace(/&amp;/gi, '&').replace(/&quot;/gi, '"').replace(/&#39;|&apos;/gi, "'").replace(/&lt;/gi, '<').replace(/&gt;/gi, '>');
const strip = html => decode(String(html).replace(/<[^>]*>/g, ' ')).replace(/\s+/g, ' ').trim();
const attr = (tag, name) => tag.match(new RegExp(`\\b${name}\\s*=\\s*(?:"([^"]*)"|'([^']*)'|([^\\s>]+))`, 'i'))?.slice(1).find(v => v !== undefined);

export function normalizeOrigin(value) {
  const url = new URL(String(value || '').trim());
  if (url.protocol !== 'https:' && !['localhost', '127.0.0.1'].includes(url.hostname)) throw new Error('Origin must use HTTPS');
  if (url.username || url.password) throw new Error('Origin must not contain credentials');
  return url.origin;
}

export function routeFor(relativeFile) {
  const file = relativeFile.split(path.sep).join('/');
  if (file === 'index.html') return '/';
  if (file.endsWith('/index.html')) return '/' + file.slice(0, -'index.html'.length);
  return '/' + file;
}

export function scanSite(dir) {
  const root = path.resolve(dir), pages = [];
  (function walk(current) {
    for (const entry of fs.readdirSync(current, {withFileTypes: true})) {
      if (entry.isDirectory()) { if (!SKIP_DIRS.has(entry.name)) walk(path.join(current, entry.name)); continue; }
      if (!/\.html?$/i.test(entry.name)) continue;
      const file = path.join(current, entry.name), relative = path.relative(root, file);
      pages.push({file: relative.split(path.sep).join('/'), route: routeFor(relative), mtime: fs.statSync(file).mtime, html: fs.readFileSync(file, 'utf8')});
    }
  })(root);
  return pages.sort((a, b) => a.route.localeCompare(b.route));
}

// Visible HTML, its body, and the main content (main/article, else body without header/nav/footer).
export function pageRegions(html) {
  const visible = String(html).replace(/<!--[^]*?-->|<(script|style|template|noscript)\b[^>]*>[^]*?<\/\1\s*>/gi, '');
  const body = visible.match(/<body\b[^>]*>([^]*?)<\/body\s*>/i)?.[1] ?? visible;
  const main = body.match(/<(main|article)\b[^>]*>([^]*)<\/\1\s*>/i)?.[2] ?? body.replace(/<(header|nav|footer)\b[^>]*>[^]*?<\/\1\s*>/gi, '');
  return {visible, body, main};
}
export const countWords = text => String(text).split(/\s+/).filter(w => /[\p{L}\p{N}]/u.test(w)).length;
export const htmlText = strip;

// Heading outline problems inside the main content: skipped levels (H2 -> H4) and empty headings.
export function headingProblems(html) {
  const {main} = pageRegions(html), problems = [];
  let previous = 0;
  for (const m of main.matchAll(/<h([1-6])\b[^>]*>([\s\S]*?)<\/h\1\s*>/gi)) {
    const level = Number(m[1]), text = m[2].replace(/<[^>]+>/g, '').replace(/\s+/g, ' ').trim();
    if (!text) problems.push({code: 'heading_empty', message: `An empty <h${level}> heading`});
    if (previous && level > previous + 1) problems.push({code: 'heading_skip', message: `Heading jumps from H${previous} to H${level} at "${text.slice(0, 60)}". Use H${previous + 1} so the outline stays in order`});
    previous = level;
  }
  return problems;
}

// Rich-result rules that commonly break: incomplete Product/App markup, reviews without an author or rating,
// articles without an author, and ratings that must come from real users.
export function schemaProblems(items, homepage = false) {
  const problems = [], types = item => [].concat(item?.['@type'] || []);
  const all = []; const walk = n => { if (!n || typeof n !== 'object') return; if (Array.isArray(n)) return n.forEach(walk); all.push(n); if (n['@graph']) walk(n['@graph']); };
  walk(items);
  for (const item of all) {
    const t = types(item);
    const name = item.name || item.headline || t.join('/');
    if (t.some(x => /^(Product|SoftwareApplication|MobileApplication|VideoGame)$/.test(x))) {
      if (!item.name) problems.push({error: true, code: 'product_schema_incomplete', message: `${t[0]} schema has no name`});
      if (!item.offers && !item.review && !item.aggregateRating) problems.push({error: true, code: 'product_schema_incomplete', message: `${t[0]} "${name}" needs offers (price), a review or a rating for rich results`});
      for (const offer of [].concat(item.offers || [])) if (offer && (offer.price === undefined || !offer.priceCurrency)) problems.push({error: true, code: 'offer_incomplete', message: `Offer for "${name}" needs price and priceCurrency`});
      if (t.some(x => /^(SoftwareApplication|MobileApplication|VideoGame)$/.test(x)) && !item.review && !item.aggregateRating)
        problems.push({code: 'app_without_review', message: `App "${name}" has no review or rating, so Google will not show it as an app rich result. Add your own honest rating and review in Products, apps & reviews`});
    }
    for (const review of [].concat(item.review || [])) {
      if (!review?.author?.name) problems.push({error: true, code: 'review_without_author', message: `Review of "${name}" needs the reviewer's name (author)`});
      if (!review?.reviewRating?.ratingValue) problems.push({error: true, code: 'review_without_rating', message: `Review of "${name}" needs reviewRating.ratingValue`});
    }
    if (item.aggregateRating) problems.push({code: 'aggregate_rating', message: `"${name}" has AggregateRating. Keep it only if it comes from real ratings collected from users on this site; invented ratings can trigger a Google penalty`});
    if (t.some(x => /^(BlogPosting|Article|NewsArticle)$/.test(x)) && !item.author) problems.push({code: 'article_without_author', message: `${t[0]} "${name}" has no author. Add the author (name and profile link) for better trust signals`});
  }
  if (homepage && !all.some(i => types(i).some(x => /^(Organization|WebSite|LocalBusiness|Corporation|OnlineStore)$/.test(x))))
    problems.push({code: 'no_site_schema', message: 'Homepage has no Organization or WebSite structured data'});
  return problems;
}

export function parsePage(html) {
  const head = html.match(/<head\b[^>]*>([^]*?)<\/head\s*>/i)?.[1] ?? html;
  const metas = [...head.matchAll(/<meta\b[^>]*>/gi)].map(m => m[0]);
  const meta = name => metas.find(t => (attr(t, 'name') || attr(t, 'property') || '').toLowerCase() === name);
  const links = [...head.matchAll(/<link\b[^>]*>/gi)].map(m => m[0]);
  const canonicalTag = links.find(t => (attr(t, 'rel') || '').toLowerCase().split(/\s+/).includes('canonical'));
  const {visible, body, main} = pageRegions(html);
  const jsonld = [...html.matchAll(/<script\b[^>]*type\s*=\s*["']?application\/ld\+json["']?[^>]*>([^]*?)<\/script\s*>/gi)].map(m => {
    try { const data = JSON.parse(m[1]); const items = Array.isArray(data) ? data : data['@graph'] || [data]; return {valid: true, types: items.map(i => i?.['@type']).flat().filter(Boolean), items}; }
    catch (error) { return {valid: false, error: error.message}; }
  });
  return {
    title: strip(head.match(/<title\b[^>]*>([^]*?)<\/title\s*>/i)?.[1] ?? ''),
    description: decode(attr(meta('description') || '', 'content') || '').trim(),
    robots: (attr(meta('robots') || '', 'content') || '').toLowerCase(),
    canonical: canonicalTag ? decode(attr(canonicalTag, 'href') || '').trim() : '',
    lang: attr(html.match(/<html\b[^>]*>/i)?.[0] || '', 'lang') || '',
    og_title: decode(attr(meta('og:title') || '', 'content') || ''),
    h1: [...visible.matchAll(/<h1\b[^>]*>([^]*?)<\/h1\s*>/gi)].map(m => strip(m[1])),
    words: countWords(strip(main)),
    hrefs: [...body.matchAll(/<a\b[^>]*>/gi)].map(m => ({href: decode(attr(m[0], 'href') || ''), rel: (attr(m[0], 'rel') || '').toLowerCase()})).filter(l => l.href),
    images_missing_alt: [...body.matchAll(/<img\b[^>]*>/gi)].filter(m => attr(m[0], 'alt') === undefined).length,
    jsonld,
  };
}

export function parseRobots(text) {
  const groups = []; let current = null, lastWasAgent = false;
  const sitemaps = [];
  for (const raw of String(text || '').split(/\r?\n/)) {
    const line = raw.replace(/#.*/, '').trim(); if (!line) continue;
    const [key, ...rest] = line.split(':'); const field = key.trim().toLowerCase(), value = rest.join(':').trim();
    if (field === 'sitemap') { sitemaps.push(value); continue; }
    if (field === 'user-agent') { if (!lastWasAgent) groups.push(current = {agents: [], rules: []}); current.agents.push(value.toLowerCase()); lastWasAgent = true; continue; }
    lastWasAgent = false;
    if (current && (field === 'allow' || field === 'disallow')) current.rules.push({allow: field === 'allow', path: value});
  }
  return {groups, sitemaps};
}

export function robotsAllows(robots, pathname, agent = 'googlebot') {
  const parsed = typeof robots === 'string' ? parseRobots(robots) : robots;
  const group = parsed.groups.find(g => g.agents.some(a => a !== '*' && agent.toLowerCase().includes(a))) || parsed.groups.find(g => g.agents.includes('*'));
  if (!group) return true;
  let best = null;
  for (const rule of group.rules) {
    if (!rule.path) continue;
    const pattern = new RegExp('^' + rule.path.replace(/[.+?^{}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*').replace(/\\\$$|\$$/, '$'));
    if (pattern.test(pathname) && (!best || rule.path.length > best.path.length || (rule.path.length === best.path.length && rule.allow))) best = rule;
  }
  return best ? best.allow : true;
}

export function parseSitemap(xml) {
  const text = String(xml || '');
  const entries = [...text.matchAll(/<(url|sitemap)\b[^>]*>([^]*?)<\/\1\s*>/gi)].map(m => ({
    kind: m[1].toLowerCase(),
    loc: decode(m[2].match(/<loc\b[^>]*>([^]*?)<\/loc\s*>/i)?.[1]?.trim() ?? ''),
    lastmod: m[2].match(/<lastmod\b[^>]*>([^]*?)<\/lastmod\s*>/i)?.[1]?.trim() ?? '',
  }));
  return {index: /<sitemapindex\b/i.test(text), entries};
}

const isNoindex = robots => /\b(noindex|none)\b/.test(robots || '');
// Error pages and search-engine verification files are not content pages (never in the sitemap, audit or feed).
const isNotFoundPage = page => /^(404|500)\.html?$/i.test(page.file) || /(^|\/)404\/index\.html?$/i.test(page.file) ||
  /^(google[0-9a-f]{8,}|BingSiteAuth|yandex_[0-9a-f]+)\.(html?|xml)$/i.test(page.file);

function canonicalTarget(page, origin) {
  if (!page.meta.canonical) return {status: 'missing'};
  let url; try { url = new URL(page.meta.canonical); } catch { return {status: 'relative'}; }
  if (url.origin !== origin) return {status: 'off_origin', url: url.href};
  return {status: url.pathname === page.route ? 'self' : 'other', url: url.href};
}

/** Decide which built pages should be indexed. */
export function indexablePages(pages, origin) {
  return pages.filter(page => {
    page.meta ??= parsePage(page.html);
    return !isNotFoundPage(page) && !isNoindex(page.meta.robots) && canonicalTarget(page, origin).status !== 'other' && canonicalTarget(page, origin).status !== 'off_origin';
  });
}

export function buildSitemap(pages, origin) {
  const esc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
  const urls = indexablePages(pages, origin).map(p => `  <url><loc>${esc(origin + p.route)}</loc><lastmod>${p.mtime.toISOString().slice(0, 10)}</lastmod></url>`);
  return `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n${urls.join('\n')}\n</urlset>\n`;
}

/**
 * Audit a built static site. mode "production" requires everything needed for discovery and indexing;
 * mode "preview" requires that the build cannot be indexed.
 */
export function auditSite({dir, origin, mode = 'production'}) {
  origin = normalizeOrigin(origin);
  const root = path.resolve(dir), errors = [], warnings = [];
  const issue = (list, code, message, page) => list.push({code, message, ...(page ? {page} : {})});
  const pages = scanSite(root).map(p => ({...p, meta: parsePage(p.html)}));
  if (!pages.length) issue(errors, 'no_pages', 'No HTML pages found in the output directory');
  const robotsFile = path.join(root, 'robots.txt'), sitemapFile = path.join(root, 'sitemap.xml');
  const robotsText = fs.existsSync(robotsFile) ? fs.readFileSync(robotsFile, 'utf8') : null;
  const robots = parseRobots(robotsText || '');
  const sitemap = fs.existsSync(sitemapFile) ? parseSitemap(fs.readFileSync(sitemapFile, 'utf8')) : null;
  const routes = new Set(pages.map(p => p.route));
  const inbound = new Map(pages.map(p => [p.route, 0]));

  if (mode === 'preview') {
    const exposed = pages.filter(p => !isNoindex(p.meta.robots) && !isNotFoundPage(p));
    if (robotsText === null || robotsAllows(robots, '/')) for (const p of exposed) issue(errors, 'preview_indexable', 'Preview page is crawlable and lacks noindex', p.route);
    return finish();
  }

  if (robotsText === null) issue(errors, 'robots_missing', 'robots.txt is missing');
  else {
    if (!robotsAllows(robots, '/')) issue(errors, 'robots_blocks_root', 'robots.txt blocks Googlebot from the homepage');
    if (!robots.sitemaps.length) issue(warnings, 'robots_no_sitemap', 'robots.txt does not declare a Sitemap line');
    for (const s of robots.sitemaps) { try { if (new URL(s).origin !== origin) issue(errors, 'robots_sitemap_origin', `robots.txt Sitemap points to another origin: ${s}`); } catch { issue(errors, 'robots_sitemap_invalid', `robots.txt Sitemap is not an absolute URL: ${s}`); } }
  }
  if (/\.vercel\.app$|\.netlify\.app$|\.pages\.dev$|chatgpt\.site$/i.test(new URL(origin).hostname)) issue(warnings, 'hosting_origin', 'Canonical origin is a hosting subdomain; use the owned custom domain when it is connected');

  const titles = new Map(), descriptions = new Map();
  for (const page of pages) {
    const m = page.meta, special = isNotFoundPage(page);
    for (const link of m.hrefs) {
      if (/^(mailto:|tel:|javascript:|#)/i.test(link.href)) continue;
      let url; try { url = new URL(link.href, origin + page.route); } catch { issue(errors, 'bad_link', `Unparseable link: ${link.href}`, page.route); continue; }
      if (url.origin !== origin) continue;
      let target = decodeURI(url.pathname);
      if (!routes.has(target) && routes.has(target + '/')) target += '/';
      if (!routes.has(target) && routes.has(target.replace(/\/$/, '') + '.html')) target = target.replace(/\/$/, '') + '.html';
      const asset = !/\.html?$/i.test(target) && /\.[a-z0-9]{2,5}$/i.test(target);
      if (asset) { if (!fs.existsSync(path.join(root, target))) issue(errors, 'broken_asset_link', `Linked file missing: ${url.pathname}`, page.route); continue; }
      if (!routes.has(target)) { issue(errors, 'broken_link', `Internal link has no built page: ${url.pathname}`, page.route); continue; }
      if (target !== page.route && !link.rel.includes('nofollow')) inbound.set(target, inbound.get(target) + 1);
    }
    for (const block of m.jsonld) if (!block.valid) issue(errors, 'jsonld_invalid', `Structured data is not valid JSON: ${block.error}`, page.route);
    for (const problem of schemaProblems(m.jsonld.filter(b => b.valid).flatMap(b => b.items || []), page.route === '/')) issue(problem.error ? errors : warnings, problem.code, problem.message, page.route);
    if (special) continue;
    if (isNoindex(m.robots)) { issue(warnings, 'noindex', 'Page is noindex and will not be indexed', page.route); continue; }
    if (!m.title) issue(errors, 'title_missing', 'Missing <title>', page.route);
    else { titles.set(m.title, [...(titles.get(m.title) || []), page.route]); if (m.title.length > 65) issue(warnings, 'title_long', `Title is ${m.title.length} characters and may be truncated`, page.route); }
    if (!m.description) issue(warnings, 'description_missing', 'Missing meta description', page.route);
    else descriptions.set(m.description, [...(descriptions.get(m.description) || []), page.route]);
    const canonical = canonicalTarget(page, origin);
    if (canonical.status === 'missing') issue(errors, 'canonical_missing', 'Missing canonical link', page.route);
    if (canonical.status === 'relative') issue(errors, 'canonical_relative', 'Canonical must be an absolute URL', page.route);
    if (canonical.status === 'off_origin') issue(errors, 'canonical_off_origin', `Canonical points to another origin: ${canonical.url}`, page.route);
    if (canonical.status === 'other') issue(warnings, 'canonical_other', `Canonical points to a different page: ${canonical.url}`, page.route);
    if (m.h1.length !== 1) issue(warnings, 'h1_count', `Page has ${m.h1.length} <h1> elements`, page.route);
    for (const problem of headingProblems(page.html)) issue(warnings, problem.code, problem.message, page.route);
    if (!m.lang) issue(warnings, 'lang_missing', '<html> has no lang attribute', page.route);
    if (m.images_missing_alt) issue(warnings, 'img_alt', `${m.images_missing_alt} image(s) without alt attribute`, page.route);
    if (m.words < 300) issue(warnings, 'thin_content', `Only ${m.words} words of main content`, page.route);
  }
  for (const [title, list] of titles) if (list.length > 1) issue(warnings, 'title_duplicate', `Duplicate title "${title}" on ${list.join(', ')}`);
  for (const [, list] of descriptions) if (list.length > 1) issue(warnings, 'description_duplicate', `Duplicate meta description on ${list.join(', ')}`);

  const indexable = indexablePages(pages, origin);
  for (const page of indexable) if (page.route !== '/' && !inbound.get(page.route)) issue(errors, 'orphan_page', 'No internal link points to this page, so crawlers may not discover it', page.route);

  if (!sitemap) issue(errors, 'sitemap_missing', 'sitemap.xml is missing');
  else {
    const listed = new Set();
    for (const entry of sitemap.entries) {
      let url; try { url = new URL(entry.loc); } catch { issue(errors, 'sitemap_bad_loc', `Invalid sitemap URL: ${entry.loc}`); continue; }
      if (url.origin !== origin) { issue(errors, 'sitemap_origin', `Sitemap URL uses another origin: ${entry.loc}`); continue; }
      if (sitemap.index) continue;
      listed.add(url.pathname);
      const page = pages.find(p => p.route === url.pathname);
      if (!page) issue(errors, 'sitemap_unbuilt', `Sitemap lists a URL with no built page: ${entry.loc}`);
      else if (!indexable.includes(page)) issue(errors, 'sitemap_non_indexable', `Sitemap lists a noindex, non-canonical or error page: ${entry.loc}`);
      if (!robotsAllows(robots, url.pathname)) issue(errors, 'sitemap_blocked', `Sitemap URL is blocked by robots.txt: ${entry.loc}`);
    }
    if (!sitemap.index) {
      for (const page of indexable) if (!listed.has(page.route)) issue(errors, 'sitemap_omits_page', 'Indexable page is missing from sitemap.xml', page.route);
      if (sitemap.entries.length && sitemap.entries.some(e => !e.lastmod)) issue(warnings, 'sitemap_no_lastmod', 'Sitemap entries lack <lastmod>; regenerate with seo-agent sitemap --write');
    }
  }
  for (const page of indexable) if (robotsText !== null && !robotsAllows(robots, page.route)) issue(errors, 'robots_blocks_page', 'robots.txt blocks this indexable page', page.route);
  return finish(indexable);

  function finish(indexable = []) {
    return {
      tool: 'seo-agent', version: 1, generated_at: new Date().toISOString(), mode, origin, output_directory: root,
      passed: errors.length === 0,
      counts: {pages: pages.length, indexable: indexable.length, errors: errors.length, warnings: warnings.length},
      indexable_urls: indexable.map(p => origin + p.route),
      errors, warnings,
      pages: pages.map(p => ({route: p.route, file: p.file, title: p.meta.title, words: p.meta.words, robots: p.meta.robots || 'index,follow', canonical: p.meta.canonical, inbound_links: inbound.get(p.route) || 0, structured_data: p.meta.jsonld.filter(b => b.valid).flatMap(b => b.types)})),
    };
  }
}

// ---------- Live checks (network) ----------

async function fetchText(url, fetchImpl, options = {}) {
  const response = await fetchImpl(url, {redirect: 'follow', headers: {'user-agent': 'Mozilla/5.0 (compatible; AgenticSEOCheck/1.0)'}, signal: AbortSignal.timeout(20000), ...options});
  return {status: response.status, url: response.url || url, headers: response.headers, text: await response.text()};
}

export async function sitemapUrls(sitemapUrl, fetchImpl = fetch, depth = 0) {
  const res = await fetchText(sitemapUrl, fetchImpl);
  if (res.status !== 200) throw new Error(`Sitemap ${sitemapUrl} returned HTTP ${res.status}`);
  const parsed = parseSitemap(res.text);
  if (!parsed.index) return parsed.entries.map(e => e.loc);
  if (depth > 2) return [];
  const nested = [];
  for (const entry of parsed.entries) nested.push(...await sitemapUrls(entry.loc, fetchImpl, depth + 1));
  return nested;
}

/** Fetch the live site the way a crawler would and report every reason a URL cannot be indexed. */
export async function liveCheck({origin, urls, sitemap, fetchImpl = fetch}) {
  origin = normalizeOrigin(origin);
  const robotsRes = await fetchText(origin + '/robots.txt', fetchImpl).catch(e => ({status: 0, text: '', error: e.message}));
  const robots = parseRobots(robotsRes.status === 200 ? robotsRes.text : '');
  const sitemapUrl = sitemap || robots.sitemaps[0] || origin + '/sitemap.xml';
  let list = urls, sitemapError = null;
  if (!list?.length) list = await sitemapUrls(sitemapUrl, fetchImpl).catch(e => { sitemapError = e.message; return [origin + '/']; });
  const results = [];
  for (const url of [...new Set(list)]) {
    const result = {url, ok: false, problems: []};
    try {
      const u = new URL(url);
      if (u.origin !== origin) result.problems.push('URL is on another origin');
      if (robotsRes.status === 200 && !robotsAllows(robots, u.pathname)) result.problems.push('Blocked by robots.txt');
      const res = await fetchText(url, fetchImpl);
      result.status = res.status; result.final_url = res.url;
      if (res.status !== 200) result.problems.push(`HTTP ${res.status}`);
      if (res.url && res.url !== url) result.problems.push(`Redirects to ${res.url}`);
      const header = (res.headers.get('x-robots-tag') || '').toLowerCase();
      if (isNoindex(header)) result.problems.push(`X-Robots-Tag: ${header}`);
      const meta = parsePage(res.text);
      result.title = meta.title; result.canonical = meta.canonical; result.robots = meta.robots || 'index,follow';
      if (isNoindex(meta.robots)) result.problems.push(`meta robots: ${meta.robots}`);
      if (!meta.canonical) result.problems.push('No canonical link');
      else if (new URL(meta.canonical, url).href !== url) result.problems.push(`Canonical points to ${meta.canonical}`);
      const auth = res.status === 401 || res.status === 403 || /vercel\.com\/sso|<title>[^<]*(log ?in|sign ?in)/i.test(res.text);
      if (auth) result.problems.push('Page appears to require sign-in (deployment protection)');
    } catch (error) { result.problems.push(error.message); }
    result.ok = result.problems.length === 0;
    results.push(result);
  }
  return {
    tool: 'seo-agent', version: 1, generated_at: new Date().toISOString(), origin,
    robots: {status: robotsRes.status, sitemaps: robots.sitemaps, homepage_allowed: robotsAllows(robots, '/')},
    sitemap: {url: sitemapUrl, error: sitemapError},
    passed: !sitemapError && robotsRes.status === 200 && results.length > 0 && results.every(r => r.ok),
    counts: {checked: results.length, indexable: results.filter(r => r.ok).length, blocked: results.filter(r => !r.ok).length},
    results,
  };
}

// ---------- IndexNow (Bing, Yandex, Seznam, Naver, Yep; not Google) ----------

export function findIndexNowKey(dir) {
  if (!fs.existsSync(dir)) return null;
  for (const name of fs.readdirSync(dir)) {
    const m = name.match(/^([a-zA-Z0-9-]{8,128})\.txt$/);
    if (m && fs.readFileSync(path.join(dir, name), 'utf8').trim() === m[1]) return m[1];
  }
  return null;
}

/**
 * Stable IndexNow key for one site and one user: derived from a private per-user secret and the site's host,
 * so every rebuild and every deploy uses the same key without storing anything in the site or job.
 * IndexNow keys are public by design (served at /<key>.txt); the secret only keeps keys unguessable per user.
 */
export function siteIndexNowKey(origin, env = process.env) {
  const dir = userSettingsDir(env), file = path.join(dir, 'indexnow-secret');
  if (!fs.existsSync(file)) { fs.mkdirSync(dir, {recursive: true}); fs.writeFileSync(file, crypto.randomBytes(32).toString('hex'), {mode: 0o600}); }
  const host = new URL(normalizeOrigin(origin)).hostname.toLowerCase().replace(/^www\./, '');
  return crypto.createHmac('sha256', fs.readFileSync(file, 'utf8').trim()).update(host).digest('hex').slice(0, 32);
}

export function ensureIndexNowKey(dir, key) {
  if (key) {
    if (!/^[a-zA-Z0-9-]{8,128}$/.test(key)) throw new Error('IndexNow key must be 8-128 letters, digits or dashes');
    const file = path.join(dir, `${key}.txt`);
    const created = !(fs.existsSync(file) && fs.readFileSync(file, 'utf8').trim() === key);
    if (created) fs.writeFileSync(file, key);
    return {key, created};
  }
  const existing = findIndexNowKey(dir);
  if (existing) return {key: existing, created: false};
  key = crypto.randomBytes(16).toString('hex');
  if (!/^[a-zA-Z0-9-]{8,128}$/.test(key)) throw new Error('IndexNow key must be 8-128 letters, digits or dashes');
  fs.writeFileSync(path.join(dir, `${key}.txt`), key);
  return {key, created: true};
}

export async function submitIndexNow({origin, key, urls, fetchImpl = fetch, endpoint = 'https://api.indexnow.org/indexnow'}) {
  origin = normalizeOrigin(origin);
  const keyLocation = `${origin}/${key}.txt`;
  const keyRes = await fetchText(keyLocation, fetchImpl).catch(e => ({status: 0, text: '', error: e.message}));
  if (keyRes.status !== 200 || keyRes.text.trim() !== key) return {engine: 'indexnow', submitted: false, error: `Key file ${keyLocation} is not live (HTTP ${keyRes.status}); deploy it first`};
  const results = [];
  for (let i = 0; i < urls.length; i += 10000) {
    const batch = urls.slice(i, i + 10000);
    const res = await fetchImpl(endpoint, {method: 'POST', headers: {'content-type': 'application/json; charset=utf-8'}, body: JSON.stringify({host: new URL(origin).host, key, keyLocation, urlList: batch}), signal: AbortSignal.timeout(30000)});
    results.push({status: res.status, count: batch.length, body: (await res.text()).slice(0, 500)});
  }
  const meaning = {200: 'accepted', 202: 'accepted; key validation pending', 400: 'bad request', 403: 'key not valid', 422: 'URLs do not belong to host or key mismatch', 429: 'too many requests'};
  return {engine: 'indexnow', endpoint, key_location: keyLocation, submitted: results.every(r => r.status === 200 || r.status === 202), responses: results.map(r => ({...r, meaning: meaning[r.status] || 'unexpected'}))};
}

export async function keyIsLive(origin, key, fetchImpl = fetch) {
  try { const res = await fetchText(`${normalizeOrigin(origin)}/${key}.txt`, fetchImpl); return res.status === 200 && res.text.trim() === key; } catch { return false; }
}

/**
 * Plain-language search visibility checklist for one website, for the desktop "Search engines" window.
 * Each item: {id, label, state: ok|warn|fail, detail, fix}.
 */
export async function searchStatus({origin, key, google, lastSubmission, fetchImpl = fetch}) {
  origin = normalizeOrigin(origin);
  const items = [];
  const add = (id, label, state, detail, fix = '') => items.push({id, label, state, detail, fix});
  const live = await liveCheck({origin, fetchImpl});
  const ok = live.results.filter(r => r.ok).length, total = live.results.length;
  const walled = live.results.some(r => r.problems.some(p => /sign-in/.test(p)));
  add('crawlable', 'Search engines can open your pages', ok === total && total ? 'ok' : ok ? 'warn' : 'fail',
    `${ok} of ${total} pages can be crawled and indexed.`,
    walled ? 'Your site asks visitors to sign in. Turn off deployment protection or the password for the public production site.'
      : ok === total ? '' : 'Open the live check report to see each blocked page (noindex, wrong canonical, error or redirect), then fix and republish.');
  add('sitemap', 'Sitemap and robots.txt', live.sitemap.error ? 'fail' : live.robots.status !== 200 ? 'warn' : 'ok',
    live.sitemap.error ? `Sitemap problem: ${live.sitemap.error}` : `Sitemap found at ${live.sitemap.url}${live.robots.status === 200 ? '' : '; robots.txt is missing'}.`,
    live.sitemap.error || live.robots.status !== 200 ? 'Rebuild the site with the Agentic workflow (it creates both files) or add sitemap.xml and robots.txt to the site root, then republish.' : '');
  const keyLive = key ? await keyIsLive(origin, key, fetchImpl) : false;
  add('indexnow', 'Instant indexing for Bing, Yandex, Naver, Seznam and Yep (IndexNow)', keyLive ? 'ok' : 'warn',
    keyLive ? 'Your IndexNow key file is live. New and updated pages are sent instantly after each production publish.' : 'Your IndexNow key file is not on the live site yet.',
    keyLive ? '' : 'Publish once with Publish website > Live (the key is added automatically). If you publish another way, choose "Save IndexNow file", put the file in your site\'s main folder (or public/ folder), and republish.');
  if (!google?.connected) add('google', 'Google', 'warn', 'Google is not connected on this computer, so Google is not notified automatically.', 'Use step 1 of the Google Search Console box above: Sign in with Google (one time).');
  else if (!google.property) add('google', 'Google', 'warn', `Signed in as ${google.email}. This site is not in your Search Console yet.`, 'Select Add to Google Search Console in the box above. No codes needed.');
  else add('google', 'Google', 'ok', `Connected as ${google.email}. Search Console property: ${google.property}.`);
  if (lastSubmission) add('submitted', 'Last submission', lastSubmission.passed ? 'ok' : 'warn',
    `${new Date(lastSubmission.generated_at).toLocaleString()}: ${lastSubmission.submissions.map(s => `${s.engine === 'google-search-console' ? 'Google sitemap' : s.engine === 'google-feed' ? 'Google blog feed' : s.engine === 'websub' ? 'new-post ping' : s.engine === 'google-cleanup' ? `old sitemaps removed: ${(s.removed || []).length}` : s.engine === 'indexnow' ? 'IndexNow' : s.engine} ${s.submitted ? 'accepted' : 'not sent'}`).join(', ')}.`,
    lastSubmission.passed ? '' : 'Fix the items above, then select Submit now.');
  else add('submitted', 'Last submission', 'warn', 'This site has not been submitted from Agentic yet.', 'Select Submit now when the items above are green.');
  if (google?.connected && google.property && google.token) {
    try {
      const progress = await googleProgress({origin, property: google.property, token: google.token,
        urls: live.results.filter(r => r.ok).map(r => r.url), fetchImpl});
      items.push(...progress);
    } catch (error) { add('google_index', 'Pages on Google', 'warn', `Could not read Google's status right now: ${error.message}`, 'Select Check again later.'); }
  }
  return {tool: 'seo-agent', version: 1, generated_at: new Date().toISOString(), origin,
    ready: items.every(i => i.state === 'ok' || i.state === 'wait' || i.id === 'submitted'), items, live_check: live};
}

const day = value => { const d = new Date(value); return isNaN(d) ? String(value) : d.toLocaleDateString('en-US', {month: 'short', day: 'numeric', year: 'numeric'}); };

/**
 * What Google has actually done: whether it has read the sitemap, old sitemaps still listed in Search Console,
 * and which pages are on Google (URL Inspection). State "wait" means nothing to fix yet.
 */
export async function googleProgress({origin, property, token, urls = [], fetchImpl = fetch, limit = 20}) {
  origin = normalizeOrigin(origin);
  const items = [], add = (id, label, state, detail, fix = '') => items.push({id, label, state, detail, fix});
  const res = await fetchImpl(`https://www.googleapis.com/webmasters/v3/sites/${encodeURIComponent(property)}/sitemaps`, {headers: {authorization: `Bearer ${token}`}});
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data.error?.message || `HTTP ${res.status}`);
  const maps = data.sitemap || [], mine = maps.find(m => m.path === origin + '/sitemap.xml');
  if (!mine) add('google_sitemap', 'Google has your sitemap', 'warn', 'Your sitemap is not in your Search Console yet.', 'Select Submit now. Agentic sends it to Google for you.');
  else if (Number(mine.errors) > 0) add('google_sitemap', 'Google has your sitemap', 'fail', `Google found ${mine.errors} error(s) in your sitemap.`, 'Open Search Console > Sitemaps to see the errors, fix them and republish.');
  else if (!mine.lastDownloaded || mine.isPending) add('google_sitemap', 'Google has your sitemap', 'wait',
    `Sent to Google on ${day(mine.lastSubmitted)}. Google has not read it yet. This usually takes a few hours to a few days; nothing to fix.`);
  else add('google_sitemap', 'Google has your sitemap', 'ok', `Google read your sitemap on ${day(mine.lastDownloaded)}.`);
  const stale = [];
  for (const m of maps.filter(m => m !== mine)) {
    try { const r = await fetchImpl(m.path, {method: 'GET', redirect: 'manual'}); if (r.status !== 200) stale.push(m.path); } catch { stale.push(m.path); }
  }
  if (stale.length) add('google_old_sitemaps', 'Old sitemaps in Search Console', 'warn',
    `Search Console still lists ${stale.length} sitemap(s) that no longer exist on your site: ${stale.map(p => p.replace(origin, '')).join(', ')}.`,
    'Open Search Console > Sitemaps and remove them, so Google only reads your current sitemap.');
  const checked = [];
  for (const url of urls.slice(0, limit)) checked.push(await gscInspect({property, url, token, fetchImpl}));
  const ok = checked.filter(r => !r.error), indexed = ok.filter(r => r.verdict === 'PASS');
  if (!ok.length) return items;
  const missing = ok.filter(r => r.verdict !== 'PASS'), path = u => u.replace(origin, '') || '/';
  const crawledNotIndexed = missing.filter(r => /crawled/i.test(r.coverage_state || ''));
  const list = missing.slice(0, 6).map(r => `${path(r.url)} (${(r.coverage_state || 'not on Google yet').replace('URL is unknown to Google', 'Google has not found it yet')})`).join('; ');
  add('google_index', 'Pages on Google', missing.length === 0 ? 'ok' : crawledNotIndexed.length ? 'warn' : 'wait',
    `${indexed.length} of ${ok.length} pages are on Google.` + (missing.length ? ` Not yet: ${list}${missing.length > 6 ? `; and ${missing.length - 6} more` : ''}.` : ''),
    missing.length === 0 ? '' : crawledNotIndexed.length
      ? 'Google visited some pages but chose not to show them yet. Make those pages more useful and different from each other, and link to them from your homepage and other posts.'
      : 'New pages usually appear within days to a few weeks. To speed up your most important pages: in Search Console, open URL inspection, paste the page address and select Request indexing (about 10 per day).');
  return items;
}

// ---------- Faster discovery: blog feed, WebSub ping, homepage links to new posts ----------

const FEED_MARK = '<!-- agentic:feed -->';
const LATEST_START = '<!-- agentic:latest-posts:start -->', LATEST_END = '<!-- agentic:latest-posts:end -->';
const xmlEscape = s => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

/** Blog posts of a built site, newest first. */
export function blogPosts(dir, origin, blogPath = '/blog/') {
  origin = normalizeOrigin(origin);
  const blog = '/' + String(blogPath || '/blog/').replace(/^\/+|\/+$/g, '') + '/';
  return scanSite(dir).map(p => ({...p, meta: parsePage(p.html)}))
    .filter(p => p.route.startsWith(blog) && p.route !== blog && !/\/(page|tag|tags|category|categories|author)\//.test(p.route.slice(blog.length - 1)) && !isNoindex(p.meta.robots))
    .map(p => ({route: p.route, url: origin + p.route, title: p.meta.h1[0] || p.meta.title || p.route, summary: p.meta.description, updated: pageDate(p.html, p.mtime) || new Date()}))
    .sort((a, b) => b.updated - a.updated);
}

/** Atom feed of the newest posts, declaring Google's WebSub hub. Google also accepts it as a sitemap. */
export function buildFeed({dir, origin, blogPath = '/blog/', limit = 30}) {
  origin = normalizeOrigin(origin);
  const posts = blogPosts(dir, origin, blogPath).slice(0, limit);
  if (!posts.length) return null;
  const home = scanSite(dir).find(p => p.route === '/');
  const site = home ? parsePage(home.html).title || origin : origin;
  const blog = '/' + String(blogPath || '/blog/').replace(/^\/+|\/+$/g, '') + '/';
  const entries = posts.map(p => `  <entry>\n    <title>${xmlEscape(p.title)}</title>\n    <link href="${xmlEscape(p.url)}"/>\n    <id>${xmlEscape(p.url)}</id>\n    <updated>${p.updated.toISOString()}</updated>\n${p.summary ? `    <summary>${xmlEscape(p.summary)}</summary>\n` : ''}  </entry>`);
  return `<?xml version="1.0" encoding="utf-8"?>\n${FEED_MARK}\n<feed xmlns="http://www.w3.org/2005/Atom">\n  <title>${xmlEscape(site)}</title>\n  <id>${origin}${blog}</id>\n  <link rel="alternate" href="${origin}${blog}"/>\n  <link rel="self" href="${origin}/feed.xml"/>\n  <link rel="hub" href="https://pubsubhubbub.appspot.com/"/>\n  <updated>${posts[0].updated.toISOString()}</updated>\n${entries.join('\n')}\n</feed>\n`;
}

/** Write feed.xml unless the site already ships its own feed. */
export function writeFeed({dir, origin, blogPath}) {
  const file = path.join(path.resolve(dir), 'feed.xml');
  if (fs.existsSync(file) && !fs.readFileSync(file, 'utf8').includes(FEED_MARK)) return {written: false, reason: 'the site already has its own feed.xml'};
  const xml = buildFeed({dir, origin, blogPath});
  if (!xml) return {written: false, reason: 'no blog posts'};
  if (fs.existsSync(file) && fs.readFileSync(file, 'utf8') === xml) return {written: false, reason: 'unchanged', entries: (xml.match(/<entry>/g) || []).length};
  fs.writeFileSync(file, xml);
  return {written: true, entries: (xml.match(/<entry>/g) || []).length};
}

/** Tell Google's WebSub hub that the feed changed, so subscribers (including Google) fetch it promptly. */
export async function webSubPing({feedUrl, fetchImpl = fetch}) {
  const res = await fetchImpl('https://pubsubhubbub.appspot.com/', {method: 'POST', headers: {'content-type': 'application/x-www-form-urlencoded'},
    body: new URLSearchParams({'hub.mode': 'publish', 'hub.url': feedUrl})});
  return {engine: 'websub', feed: feedUrl, status: res.status, submitted: res.status === 204 || res.ok};
}

/**
 * Make sure the homepage links to the newest posts (Google re-crawls an indexed homepage often and follows its links).
 * Adds or refreshes a small managed "Latest articles" list only when the homepage does not already link to them.
 */
export function ensureHomepageLatestPosts({dir, origin, blogPath = '/blog/', count = 5, heading = 'Latest articles'}) {
  const file = path.join(path.resolve(dir), 'index.html');
  if (!fs.existsSync(file)) return {changed: false, reason: 'no homepage'};
  const posts = blogPosts(dir, origin, blogPath).slice(0, count);
  let html = fs.readFileSync(file, 'utf8');
  const a = html.indexOf(LATEST_START), b = html.indexOf(LATEST_END);
  const without = a >= 0 && b > a ? html.slice(0, a) + html.slice(b + LATEST_END.length) : html;
  const linked = new Set(parsePage(without).hrefs.map(l => { try { return new URL(l.href, normalizeOrigin(origin) + '/').pathname; } catch { return ''; } }));
  const missing = posts.slice(0, 3).filter(p => !linked.has(p.route));
  if (!posts.length || !missing.length) {
    if (without !== html) { fs.writeFileSync(file, without); return {changed: true, removed: true}; }
    return {changed: false, reason: posts.length ? 'homepage already links the newest posts' : 'no blog posts'};
  }
  const esc = s => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  const block = `${LATEST_START}\n<section class="agentic-latest-posts" aria-labelledby="agentic-latest-posts-title" style="width:calc(100% - 2rem);max-width:65ch;margin:2rem auto">\n<h2 id="agentic-latest-posts-title">${esc(heading)}</h2>\n<ul>\n${posts.map(p => `<li><a href="${esc(p.route)}">${esc(p.title)}</a></li>`).join('\n')}\n</ul>\n</section>\n${LATEST_END}`;
  let out;
  if (a >= 0 && b > a) out = html.slice(0, a) + block + html.slice(b + LATEST_END.length);
  else {
    const close = without.search(/<\/main\s*>/i) >= 0 ? without.search(/<\/main\s*>/i) : without.search(/<\/body\s*>/i);
    if (close < 0) return {changed: false, reason: 'homepage has no main or body element'};
    out = without.slice(0, close) + block + '\n' + without.slice(close);
  }
  if (out === html) return {changed: false, reason: 'unchanged'};
  fs.writeFileSync(file, out);
  return {changed: true, posts: posts.length};
}

/**
 * Everything a live site needs before Google can index it, applied right before every live publish:
 * self-canonical on each indexable page, a complete sitemap with lastmod, robots.txt pointing to it,
 * homepage links to the newest posts and the blog feed. Page dates are preserved (canonicals are not a content change).
 */
export function prepareLive({dir, origin, blogPath = '/blog/', authors = []}) {
  origin = normalizeOrigin(origin);
  const root = path.resolve(dir), report = {canonicals_added: 0, sitemap: 'ok', sitemap_added_urls: 0, robots: 'ok'};
  for (const page of scanSite(root)) {
    const meta = parsePage(page.html);
    if (isNoindex(meta.robots) || isNotFoundPage({...page, meta}) || meta.canonical) continue;
    const head = page.html.search(/<\/head\s*>/i);
    if (head < 0) continue;
    const file = path.join(root, page.file), stat = fs.statSync(file);
    fs.writeFileSync(file, page.html.slice(0, head) + `<link rel="canonical" href="${origin}${page.route}">\n` + page.html.slice(head));
    fs.utimesSync(file, stat.atime, stat.mtime);
    report.canonicals_added++;
  }
  const sitemapFile = path.join(root, 'sitemap.xml');
  const pages = scanSite(root);
  if (!fs.existsSync(sitemapFile)) { fs.writeFileSync(sitemapFile, buildSitemap(pages, origin)); report.sitemap = 'created'; }
  else {
    let xml = fs.readFileSync(sitemapFile, 'utf8');
    if (/<urlset\b/i.test(xml)) {
      const listed = new Set([...xml.matchAll(/<loc>\s*([^<]+?)\s*<\/loc>/gi)].map(m => m[1].replace(/&amp;/g, '&')));
      const missing = indexablePages(pages, origin).filter(p => !listed.has(origin + p.route));
      if (missing.length) {
        xml = xml.replace(/<\/urlset\s*>/i, missing.map(p => `  <url><loc>${origin}${p.route}</loc></url>\n`).join('') + '</urlset>');
        fs.writeFileSync(sitemapFile, xml);
        report.sitemap_added_urls = missing.length; report.sitemap = 'updated';
      }
    }
  }
  const dates = addSitemapLastmod(root);
  if (dates.changed && report.sitemap === 'ok') report.sitemap = 'dates updated';
  const robotsFile = path.join(root, 'robots.txt');
  if (!fs.existsSync(robotsFile)) { fs.writeFileSync(robotsFile, `User-agent: *\nAllow: /\n\nSitemap: ${origin}/sitemap.xml\n`); report.robots = 'created'; }
  else {
    const text = fs.readFileSync(robotsFile, 'utf8');
    if (/^\s*Disallow:\s*\/\s*$/im.test(text) && !/^\s*Allow:\s*\/\s*$/im.test(text)) report.robots = 'blocks the whole site';
    if (!/^\s*Sitemap:/im.test(text)) { fs.writeFileSync(robotsFile, text.replace(/\s*$/, '') + `\n\nSitemap: ${origin}/sitemap.xml\n`); if (report.robots === 'ok') report.robots = 'sitemap line added'; }
  }
  report.latest_posts = ensureHomepageLatestPosts({dir: root, origin, blogPath});
  report.feed = writeFeed({dir: root, origin, blogPath});
  report.schema = autoSchema({dir: root, origin, blogPath, authors});
  return report;
}

const AUTO_START = '<!-- agentic:auto-schema:start -->', AUTO_END = '<!-- agentic:auto-schema:end -->';
const BYLINE_START = '<!-- agentic:byline:start -->', BYLINE_END = '<!-- agentic:byline:end -->';
const CRUMBS_START = '<!-- agentic:breadcrumbs:start -->', CRUMBS_END = '<!-- agentic:breadcrumbs:end -->';
const htmlEscape = s => String(s ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
const ldScript = data => `<script type="application/ld+json">${JSON.stringify(data).replace(/</g, '\\u003c')}</script>`;

/**
 * Baseline structured data for every page, kept in one managed block per page (replaced on each run):
 * Organization + WebSite on the homepage, BlogPosting on posts (with the site's author when one is set,
 * plus a visible byline), WebPage elsewhere. Types the page already declares itself are never duplicated.
 */
export function autoSchema({dir, origin, blogPath = '/blog/', authors = []}) {
  origin = normalizeOrigin(origin);
  const root = path.resolve(dir);
  const blog = '/' + String(blogPath || '/blog/').replace(/^\/+|\/+$/g, '') + '/';
  const pages = scanSite(root);
  let author = (authors || []).find(a => a && a.name) || null;
  // Only link an author profile that exists: a full https link, or a page on this site.
  if (author?.url && author.url.startsWith('/')) {
    const route = author.url.split(/[?#]/)[0];
    if (!pages.some(p => p.route === route || p.route === route.replace(/\/?$/, '/'))) author = {...author, url: ''};
  } else if (author?.url && !/^https?:\/\//i.test(author.url)) author = {...author, url: ''};
  const home = pages.find(p => p.route === '/');
  const homeMeta = home ? parsePage(home.html) : {};
  // Site name: og:site_name, else the header brand (logo alt text or brand link text), else the shortest title part, else the domain.
  const header = home?.html.match(/<header\b[\s\S]*?<\/header>/i)?.[0] || '';
  const brandLink = header.match(/<a\b[^>]*(?:class=["'][^"']*(?:brand|logo)[^"']*["']|href=["']\/["'])[^>]*>([\s\S]*?)<\/a>/i)?.[1] || '';
  const brandAlt = brandLink.match(/<img\b[^>]*alt=["']([^"']+)["']/i)?.[1] || '';
  const brandText = brandLink.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ').trim();
  const titleParts = (homeMeta.title || '').split(/\s[|–—-]\s/).map(t => t.trim()).filter(Boolean).sort((a, b) => a.length - b.length);
  const siteName = (home && (home.html.match(/<meta[^>]+property=["']og:site_name["'][^>]*content=["']([^"']+)["']/i)?.[1])) ||
    (brandAlt && brandAlt.length <= 60 ? brandAlt : '') || (brandText && brandText.length <= 60 ? brandText : '') ||
    (titleParts[0] && titleParts[0].length <= 40 ? titleParts[0] : '') || new URL(origin).hostname.replace(/^www\./, '');
  // Logo: only an image inside the header's brand link or one marked as a logo (never a banner).
  const logo = brandLink.match(/<img\b[^>]*src=["']([^"']+)["']/i)?.[1] || header.match(/<img\b(?=[^>]*(?:class|alt|src)=["'][^"']*logo)[^>]*src=["']([^"']+)["']/i)?.[1];
  const organization = {'@type': 'Organization', name: siteName, url: origin + '/', ...(logo ? {logo: new URL(logo, origin + '/').href} : {})};
  const person = author ? {'@type': 'Person', name: author.name, ...(author.job_title ? {jobTitle: author.job_title} : {}), ...(author.url ? {url: new URL(author.url, origin + '/').href} : {})} : null;
  let pagesChanged = 0, bylines = 0;
  for (const page of pages) {
    const meta = parsePage(page.html);
    if (isNoindex(meta.robots) || isNotFoundPage({...page, meta})) continue;
    let html = page.html;
    const a = html.indexOf(AUTO_START), b = html.indexOf(AUTO_END);
    if (a >= 0 && b > a) html = html.slice(0, a) + html.slice(b + AUTO_END.length).replace(/^\n/, '');
    const own = parsePage(html).jsonld.filter(x => x.valid).flatMap(x => x.types || []);
    const has = re => own.some(t => re.test(t));
    const url = meta.canonical || origin + page.route;
    const isPost = page.route.startsWith(blog) && page.route !== blog && !/\/(page|tag|tags|category|categories|author)\//.test(page.route.slice(blog.length - 1));
    const image = html.match(/<main\b[\s\S]*?<img\b[^>]*src=["']([^"']+)["']/i)?.[1];
    // The byline's own "Updated" date is not the publish date.
    const published = html.replace(/<!-- agentic:byline:start -->[\s\S]*?<!-- agentic:byline:end -->/g, '').match(/<time\b[^>]*datetime=["']([^"']+)["']/i)?.[1];
    const modified = pageDate(html, fs.statSync(path.join(root, page.file)).mtime);
    const items = [];
    if (page.route === '/') {
      if (!has(/^(Organization|Corporation|LocalBusiness|OnlineStore)$/)) items.push({'@context': 'https://schema.org', ...organization});
      if (!has(/^WebSite$/)) items.push({'@context': 'https://schema.org', '@type': 'WebSite', name: siteName, url: origin + '/'});
    } else if (isPost) {
      if (!has(/^(BlogPosting|Article|NewsArticle|TechArticle)$/)) items.push({'@context': 'https://schema.org', '@type': 'BlogPosting',
        headline: meta.h1[0] || meta.title, ...(meta.description ? {description: meta.description} : {}), url, mainEntityOfPage: url,
        ...(image ? {image: new URL(image, origin + '/').href} : {}),
        ...(published ? {datePublished: published} : modified ? {datePublished: modified.toISOString().slice(0, 10)} : {}),
        ...(modified ? {dateModified: modified.toISOString().slice(0, 10)} : {}),
        author: person || organization, publisher: organization});
    } else if (!has(/^(WebPage|AboutPage|ContactPage|CollectionPage|FAQPage|Article|BlogPosting)$/)) {
      items.push({'@context': 'https://schema.org', '@type': page.route === blog ? 'CollectionPage' : 'WebPage', name: meta.h1[0] || meta.title, url,
        ...(meta.description ? {description: meta.description} : {}), ...(person ? {author: person} : {})});
    }
    // Breadcrumbs (Search Console "Breadcrumbs" enhancement): schema on every inner page, plus a small visible
    // trail when the page shows none, because the markup should match what visitors see.
    if (page.route !== '/') {
      const c = html.indexOf(CRUMBS_START), d = html.indexOf(CRUMBS_END);
      if (c >= 0 && d > c) html = html.slice(0, c) + html.slice(d + CRUMBS_END.length).replace(/^\n/, '');
      const trail = [{name: 'Home', url: origin + '/'}];
      if (isPost) {
        const blogPage = pages.find(p => p.route === blog);
        trail.push({name: blogPage ? (parsePage(blogPage.html).h1[0] || 'Blog') : 'Blog', url: origin + blog});
      }
      trail.push({name: meta.h1[0] || meta.title || page.route, url});
      if (!has(/^BreadcrumbList$/)) items.push({'@context': 'https://schema.org', '@type': 'BreadcrumbList',
        itemListElement: trail.map((t, i) => ({'@type': 'ListItem', position: i + 1, name: t.name, ...(i < trail.length - 1 ? {item: t.url} : {})}))});
      const visible = /<nav\b[^>]*(?:aria-label=["'][^"']*breadcrumb|class=["'][^"']*(?:crumb|breadcrumb))/i.test(html) || /class=["'][^"']*breadcrumb/i.test(html);
      const h1 = html.search(/<h1\b/i);
      if (!visible && h1 >= 0) {
        const links = trail.map((t, i) => i < trail.length - 1 ? `<a href="${htmlEscape(new URL(t.url).pathname)}">${htmlEscape(t.name)}</a>` : `<span aria-current="page">${htmlEscape(t.name)}</span>`).join(' <span aria-hidden="true">›</span> ');
        html = html.slice(0, h1) + `${CRUMBS_START}<nav class="agentic-breadcrumbs" aria-label="Breadcrumb" style="font-size:.9em;opacity:.85;margin:0 0 .6rem">${links}</nav>${CRUMBS_END}\n` + html.slice(h1);
      }
    }
    // Visible byline on posts when the site has an author and the page has none yet.
    if (isPost && person && !html.includes(BYLINE_START) && !/class=["'][^"']*\bbyline\b/i.test(html)) {
      const h1 = html.search(/<\/h1\s*>/i);
      if (h1 >= 0) {
        const close = html.slice(h1).match(/<\/h1\s*>/i)[0];
        const link = author.url ? `<a href="${htmlEscape(author.url)}" rel="author">${htmlEscape(author.name)}</a>` : htmlEscape(author.name);
        const day = modified || new Date();
        const shown = day.toLocaleDateString('en-US', {month: 'short', day: 'numeric', year: 'numeric'});
        const data = htmlEscape(JSON.stringify({name: author.name, job_title: author.job_title || '', url: author.url || '', bio: author.bio || ''}));
        html = html.slice(0, h1 + close.length) + `${BYLINE_START}\n<p class="agentic-byline" data-agentic-author="${data}" style="margin:.5rem 0 1rem;opacity:.85;font-size:.95em">By ${link}${author.job_title ? ', ' + htmlEscape(author.job_title) : ''} · Updated <time datetime="${day.toISOString().slice(0, 10)}">${shown}</time></p>\n${BYLINE_END}` + html.slice(h1 + close.length);
        bylines++;
      }
    }
    if (items.length) {
      const head = html.search(/<\/head\s*>/i);
      if (head >= 0) html = html.slice(0, head) + AUTO_START + items.map(ldScript).join('') + AUTO_END + '\n' + html.slice(head);
    }
    if (html !== page.html) {
      const file = path.join(root, page.file), stat = fs.statSync(file);
      fs.writeFileSync(file, html); fs.utimesSync(file, stat.atime, stat.mtime);
      pagesChanged++;
    }
  }
  return {pages_updated: pagesChanged, bylines_added: bylines, author: author ? author.name : null};
}

/** Pick the date a page was last changed: structured-data dateModified/datePublished or the file time, whichever is newer. */
export function pageDate(html, mtime) {
  let best = mtime instanceof Date && !isNaN(mtime) ? mtime : null;
  const found = [...String(html).matchAll(/"date(?:Modified|Published)"\s*:\s*"([^"]+)"|<meta[^>]+property=["']article:modified_time["'][^>]+content=["']([^"']+)["']/gi)].map(m => new Date(m[1] || m[2]));
  for (const d of found) if (!isNaN(d) && d <= new Date() && (!best || d > best)) best = d;
  return best;
}

/** Add or refresh <lastmod> in an existing sitemap.xml (urlset), keeping everything else as built. */
export function addSitemapLastmod(dir) {
  const file = path.join(path.resolve(dir), 'sitemap.xml');
  if (!fs.existsSync(file)) return {changed: false, reason: 'no sitemap.xml'};
  const xml = fs.readFileSync(file, 'utf8');
  if (!/<urlset\b/i.test(xml)) return {changed: false, reason: 'not a urlset sitemap'};
  const pages = new Map(scanSite(dir).map(p => [p.route, p]));
  let updated = 0, total = 0;
  const out = xml.replace(/<url>([\s\S]*?)<\/url>/gi, (block, inner) => {
    total++;
    const loc = inner.match(/<loc>\s*([^<]+?)\s*<\/loc>/i)?.[1];
    let route; try { route = decodeURIComponent(new URL(loc.replace(/&amp;/g, '&')).pathname); } catch { return block; }
    const page = pages.get(route) || pages.get(route.endsWith('/') ? route : route + '/');
    if (!page) return block;
    const date = pageDate(page.html, page.mtime)?.toISOString().slice(0, 10);
    if (!date) return block;
    const existing = inner.match(/<lastmod>\s*([^<]+?)\s*<\/lastmod>/i);
    if (existing && existing[1].slice(0, 10) >= date) return block;
    updated++;
    return existing ? block.replace(existing[0], `<lastmod>${date}</lastmod>`) : block.replace(/<\/loc>/i, `</loc><lastmod>${date}</lastmod>`);
  });
  if (updated) fs.writeFileSync(file, out);
  return {changed: updated > 0, updated, total};
}

// ---------- Google Search Console (service account) ----------

/** Per-user settings live in the user's profile, never in the shared workspace, jobs or sites. */
export function userSettingsDir(env = process.env) {
  if (env.AGENTIC_USER_SETTINGS_DIR) return env.AGENTIC_USER_SETTINGS_DIR;
  const base = env.APPDATA || (env.XDG_CONFIG_HOME) || path.join(env.HOME || env.USERPROFILE || '.', '.config');
  return path.join(base, 'agenticPower');
}
export const googleKeyPath = (env = process.env) => path.join(userSettingsDir(env), 'google-search-console.json');

export function readServiceAccount(file) {
  const account = JSON.parse(fs.readFileSync(file, 'utf8').replace(/^﻿/, ''));
  if (account.type !== 'service_account' || !account.client_email || !account.private_key) throw new Error('This is not a Google service-account JSON key (expected type "service_account" with client_email and private_key).');
  return account;
}

/** Environment override first, then the key this user connected with `seo-agent setup`. */
export function loadServiceAccount(env = process.env) {
  const file = env.GSC_SERVICE_ACCOUNT_FILE || env.GOOGLE_APPLICATION_CREDENTIALS || (fs.existsSync(googleKeyPath(env)) ? googleKeyPath(env) : null);
  return file ? readServiceAccount(file) : null;
}

export function saveServiceAccount(sourceFile, env = process.env) {
  const account = readServiceAccount(sourceFile);
  fs.mkdirSync(userSettingsDir(env), {recursive: true});
  fs.writeFileSync(googleKeyPath(env), JSON.stringify(account), {mode: 0o600});
  return account;
}

// ---------- Sign in with Google (installed-app OAuth, PKCE, loopback redirect) ----------
// The client ID belongs to the app publisher (config/google-oauth.json), not to each user. Google documents that an
// installed app's client secret is not confidential. Each user's refresh token stays in their own profile.

export const GOOGLE_SCOPES = ['openid', 'email', 'https://www.googleapis.com/auth/webmasters', 'https://www.googleapis.com/auth/siteverification'];
export const googleTokenPath = (env = process.env) => path.join(userSettingsDir(env), 'google-account.json');

export function googleClient(root, env = process.env) {
  if (env.AGENTIC_GOOGLE_CLIENT_ID) return {client_id: env.AGENTIC_GOOGLE_CLIENT_ID, client_secret: env.AGENTIC_GOOGLE_CLIENT_SECRET || ''};
  try { const c = JSON.parse(fs.readFileSync(path.join(root, 'config', 'google-oauth.json'), 'utf8')); return c.client_id ? c : null; } catch { return null; }
}

export function loadGoogleAccount(env = process.env) {
  try { const a = JSON.parse(fs.readFileSync(googleTokenPath(env), 'utf8')); return a.refresh_token ? a : null; } catch { return null; }
}

export async function googleSignIn({client, openBrowser, env = process.env, fetchImpl = fetch, timeoutMs = 300000}) {
  const http = await import('node:http');
  const verifier = crypto.randomBytes(48).toString('base64url');
  const challenge = crypto.createHash('sha256').update(verifier).digest('base64url');
  const state = crypto.randomBytes(16).toString('hex');
  const server = http.createServer();
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const redirect = `http://127.0.0.1:${server.address().port}`;
  const url = 'https://accounts.google.com/o/oauth2/v2/auth?' + new URLSearchParams({client_id: client.client_id, redirect_uri: redirect, response_type: 'code', scope: GOOGLE_SCOPES.join(' '), access_type: 'offline', prompt: 'consent', code_challenge: challenge, code_challenge_method: 'S256', state});
  try {
    const code = await new Promise((resolve, reject) => {
      const timer = setTimeout(() => reject(new Error('Sign-in timed out. Select Sign in with Google to try again.')), timeoutMs);
      server.on('request', (req, res) => {
        const q = new URL(req.url, redirect).searchParams;
        if (!q.get('code') && !q.get('error')) { res.writeHead(404); res.end(); return; }
        const ok = q.get('state') === state && q.get('code');
        res.writeHead(200, {'content-type': 'text/html; charset=utf-8'});
        res.end(`<!doctype html><meta charset="utf-8"><title>Agentic Studio</title><body style="font-family:system-ui;background:#2b3026;color:#f3ead2;display:grid;place-items:center;height:90vh"><div><h2>${ok ? 'Google is connected ✔' : 'Sign-in was not completed'}</h2><p>You can close this tab and return to Agentic Studio.</p></div>`);
        clearTimeout(timer);
        ok ? resolve(q.get('code')) : reject(new Error(q.get('error') === 'access_denied' ? 'Sign-in was cancelled.' : 'Sign-in failed: ' + (q.get('error') || 'state mismatch')));
      });
      openBrowser(url);
    });
    const res = await fetchImpl('https://oauth2.googleapis.com/token', {method: 'POST', headers: {'content-type': 'application/x-www-form-urlencoded'}, body: new URLSearchParams({code, client_id: client.client_id, client_secret: client.client_secret || '', redirect_uri: redirect, grant_type: 'authorization_code', code_verifier: verifier})});
    const data = await res.json();
    if (!res.ok || !data.refresh_token) throw new Error('Google did not complete sign-in: ' + (data.error_description || data.error || 'no refresh token'));
    const email = JSON.parse(Buffer.from(String(data.id_token || '..').split('.')[1] || '', 'base64url').toString() || '{}').email || '';
    const missing = GOOGLE_SCOPES.filter(s => s.startsWith('https') && !String(data.scope || '').includes(s));
    if (missing.length) throw new Error('Please tick every permission on the Google screen (Search Console access is required), then sign in again.');
    fs.mkdirSync(userSettingsDir(env), {recursive: true});
    fs.writeFileSync(googleTokenPath(env), JSON.stringify({email, refresh_token: data.refresh_token, client_id: client.client_id, connected_at: new Date().toISOString()}), {mode: 0o600});
    return {email};
  } finally { server.close(); }
}

/** One access token for this user: their signed-in Google account first, else an advanced service-account key. */
export async function googleAuth({root, scope, env = process.env, fetchImpl = fetch}) {
  const account = loadGoogleAccount(env);
  if (account) {
    const client = googleClient(root, env);
    if (!client || client.client_id !== account.client_id) throw new Error('Google sign-in needs to be renewed. Select Sign in with Google again.');
    const res = await fetchImpl('https://oauth2.googleapis.com/token', {method: 'POST', headers: {'content-type': 'application/x-www-form-urlencoded'}, body: new URLSearchParams({client_id: client.client_id, client_secret: client.client_secret || '', refresh_token: account.refresh_token, grant_type: 'refresh_token'})});
    const data = await res.json();
    if (!res.ok) throw new Error(data.error === 'invalid_grant' ? 'Google access was removed or expired. Select Sign in with Google again.' : `Google token refresh failed: ${data.error_description || data.error}`);
    return {kind: 'google_account', email: account.email, token: data.access_token};
  }
  const sa = loadServiceAccount(env);
  if (sa) return {kind: 'service_account', email: sa.client_email, token: await googleAccessToken(sa, scope, fetchImpl)};
  return null;
}

// ---------- Automatic Search Console ownership (Site Verification API, FILE method) ----------

export async function googleVerificationFile({origin, token, fetchImpl = fetch}) {
  const res = await fetchImpl('https://www.googleapis.com/siteVerification/v1/token', {method: 'POST', headers: {authorization: `Bearer ${token}`, 'content-type': 'application/json'}, body: JSON.stringify({site: {type: 'SITE', identifier: normalizeOrigin(origin) + '/'}, verificationMethod: 'FILE'})});
  const data = await res.json();
  if (!res.ok) throw new Error(`Google verification token failed: ${data.error?.message || res.status}`);
  return {name: data.token, content: `google-site-verification: ${data.token}`};
}

/** Verify ownership with the deployed file, then add the URL-prefix property to Search Console. */
export async function googleVerifyAndAdd({origin, token, fetchImpl = fetch}) {
  const site = normalizeOrigin(origin) + '/';
  const verify = await fetchImpl('https://www.googleapis.com/siteVerification/v1/webResource?verificationMethod=FILE', {method: 'POST', headers: {authorization: `Bearer ${token}`, 'content-type': 'application/json'}, body: JSON.stringify({site: {type: 'SITE', identifier: site}})});
  if (!verify.ok) { const d = await verify.json().catch(() => ({})); return {verified: false, error: d.error?.message || `HTTP ${verify.status}`}; }
  const add = await fetchImpl(`https://www.googleapis.com/webmasters/v3/sites/${encodeURIComponent(site)}`, {method: 'PUT', headers: {authorization: `Bearer ${token}`}});
  return {verified: true, added: add.ok, property: site, error: add.ok ? undefined : `Search Console add failed: HTTP ${add.status}`};
}

export async function listGscSites({token, fetchImpl = fetch}) {
  const res = await fetchImpl('https://www.googleapis.com/webmasters/v3/sites', {headers: {authorization: `Bearer ${token}`}});
  const data = await res.json();
  if (!res.ok) throw new Error(`Search Console site list failed: ${data.error?.message || res.status}`);
  return (data.siteEntry || []).map(s => ({property: s.siteUrl, permission: s.permissionLevel}));
}

/** Pick the Search Console property that covers an origin: a Domain property first, then a matching URL-prefix property. */
export function resolveProperty(origin, sites) {
  const host = new URL(origin).hostname.toLowerCase();
  const usable = sites.filter(s => s.permission !== 'siteUnverifiedUser');
  const domain = usable.filter(s => s.property.startsWith('sc-domain:')).map(s => ({...s, d: s.property.slice(10).toLowerCase()}))
    .filter(s => host === s.d || host.endsWith('.' + s.d)).sort((a, b) => b.d.length - a.d.length)[0];
  if (domain) return {property: domain.property, permission: domain.permission};
  const prefix = usable.filter(s => !s.property.startsWith('sc-domain:') && (origin + '/').startsWith(s.property)).sort((a, b) => b.property.length - a.property.length)[0];
  return prefix ? {property: prefix.property, permission: prefix.permission} : null;
}

export async function googleAccessToken(account, scope, fetchImpl = fetch) {
  const b64 = v => Buffer.from(typeof v === 'string' ? v : JSON.stringify(v)).toString('base64url');
  const now = Math.floor(Date.now() / 1000);
  const unsigned = `${b64({alg: 'RS256', typ: 'JWT'})}.${b64({iss: account.client_email, scope, aud: 'https://oauth2.googleapis.com/token', iat: now, exp: now + 3600})}`;
  const signature = crypto.sign('RSA-SHA256', Buffer.from(unsigned), account.private_key).toString('base64url');
  const res = await fetchImpl('https://oauth2.googleapis.com/token', {method: 'POST', headers: {'content-type': 'application/x-www-form-urlencoded'}, body: new URLSearchParams({grant_type: 'urn:ietf:params:oauth:grant-type:jwt-bearer', assertion: `${unsigned}.${signature}`})});
  const data = await res.json();
  if (!res.ok) throw new Error(`Google token request failed: ${data.error_description || data.error || res.status}`);
  return data.access_token;
}

export async function gscSubmitSitemap({property, sitemapUrl, token, fetchImpl = fetch}) {
  const url = `https://www.googleapis.com/webmasters/v3/sites/${encodeURIComponent(property)}/sitemaps/${encodeURIComponent(sitemapUrl)}`;
  const res = await fetchImpl(url, {method: 'PUT', headers: {authorization: `Bearer ${token}`}});
  const body = await res.text();
  return {engine: 'google-search-console', sitemap: sitemapUrl, property, status: res.status, submitted: res.ok, error: res.ok ? undefined : body.slice(0, 500)};
}

export async function gscInspect({property, url, token, fetchImpl = fetch}) {
  const res = await fetchImpl('https://searchconsole.googleapis.com/v1/urlInspection/index:inspect', {method: 'POST', headers: {authorization: `Bearer ${token}`, 'content-type': 'application/json'}, body: JSON.stringify({inspectionUrl: url, siteUrl: property})});
  const data = await res.json();
  if (!res.ok) return {url, error: data.error?.message || `HTTP ${res.status}`};
  const r = data.inspectionResult?.indexStatusResult || {};
  return {url, verdict: r.verdict, coverage_state: r.coverageState, indexing_state: r.indexingState, robots_txt_state: r.robotsTxtState, page_fetch_state: r.pageFetchState, last_crawl_time: r.lastCrawlTime, google_canonical: r.googleCanonical, user_canonical: r.userCanonical, referring_sitemaps: r.sitemap, link: data.inspectionResult?.inspectionResultLink};
}
