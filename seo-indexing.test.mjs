import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {spawnSync} from 'node:child_process';
import crypto from 'node:crypto';
import {auditSite, buildSitemap, scanSite, parseRobots, robotsAllows, liveCheck, submitIndexNow, ensureIndexNowKey,
  resolveProperty, saveServiceAccount, loadServiceAccount, googleKeyPath, siteIndexNowKey, searchStatus} from './lib/seo-indexing.mjs';

test('Sign in with Google stores only this user\'s refresh token and refreshes access tokens', async () => {
  const {googleSignIn, googleAuth, loadGoogleAccount} = await import('./lib/seo-indexing.mjs');
  const env = {AGENTIC_USER_SETTINGS_DIR: fs.mkdtempSync(path.join(os.tmpdir(), 'seo-oauth-')), AGENTIC_GOOGLE_CLIENT_ID: 'client-1', AGENTIC_GOOGLE_CLIENT_SECRET: 's'};
  const idToken = 'x.' + Buffer.from(JSON.stringify({email: 'owner@example.com'})).toString('base64url') + '.y';
  const scope = 'openid email https://www.googleapis.com/auth/webmasters https://www.googleapis.com/auth/siteverification';
  const fetchImpl = async (url, init) => {
    const body = new URLSearchParams(init.body);
    if (body.get('grant_type') === 'authorization_code') { assert.equal(body.get('code'), 'abc'); assert.ok(body.get('code_verifier')); return {ok: true, json: async () => ({refresh_token: 'r1', access_token: 'a1', id_token: idToken, scope})}; }
    assert.equal(body.get('refresh_token'), 'r1');
    return {ok: true, json: async () => ({access_token: 'a2'})};
  };
  const openBrowser = url => { const u = new URL(url); assert.equal(u.searchParams.get('code_challenge_method'), 'S256'); fetch(`${u.searchParams.get('redirect_uri')}/?code=abc&state=${u.searchParams.get('state')}`).catch(() => {}); };
  const {email} = await googleSignIn({client: {client_id: 'client-1', client_secret: 's'}, openBrowser, env, fetchImpl, timeoutMs: 5000});
  assert.equal(email, 'owner@example.com');
  assert.equal(loadGoogleAccount(env).refresh_token, 'r1');
  const auth = await googleAuth({root: '.', scope: 'x', env, fetchImpl});
  assert.deepEqual([auth.kind, auth.email, auth.token], ['google_account', 'owner@example.com', 'a2']);
});

test('each user gets one stable IndexNow key per site that survives rebuilds', () => {
  const env = {AGENTIC_USER_SETTINGS_DIR: fs.mkdtempSync(path.join(os.tmpdir(), 'seo-key-'))};
  const key = siteIndexNowKey('https://example.com', env);
  assert.match(key, /^[a-f0-9]{32}$/);
  assert.equal(siteIndexNowKey('https://www.example.com', env), key);
  assert.notEqual(siteIndexNowKey('https://other.example', env), key);
  assert.notEqual(siteIndexNowKey('https://example.com', {AGENTIC_USER_SETTINGS_DIR: fs.mkdtempSync(path.join(os.tmpdir(), 'seo-key2-'))}), key);
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-out-'));
  assert.equal(ensureIndexNowKey(dir, key).created, true);
  assert.equal(ensureIndexNowKey(dir, key).created, false);
  assert.equal(fs.readFileSync(path.join(dir, key + '.txt'), 'utf8'), key);
});

test('search status explains each item in plain language with a fix', async () => {
  const html = page('/', 'Home');
  const routes = {
    [`${origin}/robots.txt`]: {body: `User-agent: *\nAllow: /\nSitemap: ${origin}/sitemap.xml`},
    [`${origin}/sitemap.xml`]: {body: `<urlset><url><loc>${origin}/</loc></url></urlset>`},
    [`${origin}/`]: {body: html},
  };
  const fetchImpl = async url => { const hit = routes[url] ?? {status: 404, body: ''}; return {status: hit.status ?? 200, url, headers: new Headers(), text: async () => hit.body}; };
  const status = await searchStatus({origin, key: 'abcd1234', google: {connected: false}, fetchImpl});
  const byId = Object.fromEntries(status.items.map(i => [i.id, i]));
  assert.equal(byId.crawlable.state, 'ok');
  assert.equal(byId.sitemap.state, 'ok');
  assert.equal(byId.indexnow.state, 'warn');
  assert.match(byId.indexnow.fix, /Save IndexNow file/);
  assert.match(byId.google.fix, /Sign in with Google/);
  routes[`${origin}/abcd1234.txt`] = {body: 'abcd1234'};
  const ready = await searchStatus({origin, key: 'abcd1234', google: {connected: true, email: 'bot@x', property: 'sc-domain:example.com'}, fetchImpl});
  assert.equal(ready.ready, true);
});

test('Search Console property is detected per site; each user stores their own key outside the workspace', () => {
  const sites = [{property: 'https://blog.example.com/', permission: 'siteOwner'}, {property: 'sc-domain:example.com', permission: 'siteOwner'}, {property: 'sc-domain:other.org', permission: 'siteUnverifiedUser'}];
  assert.equal(resolveProperty('https://www.example.com', sites).property, 'sc-domain:example.com');
  assert.equal(resolveProperty('https://blog.example.com', [sites[0]]).property, 'https://blog.example.com/');
  assert.equal(resolveProperty('https://other.org', sites), null);
  assert.equal(resolveProperty('https://notexample.com', sites), null);
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-user-')), env = {AGENTIC_USER_SETTINGS_DIR: home};
  const {privateKey} = crypto.generateKeyPairSync('rsa', {modulusLength: 2048});
  const keyFile = path.join(home, 'download.json');
  fs.writeFileSync(keyFile, JSON.stringify({type: 'service_account', client_email: 'bot@p.iam.gserviceaccount.com', private_key: privateKey.export({type: 'pkcs8', format: 'pem'})}));
  assert.equal(loadServiceAccount(env), null);
  saveServiceAccount(keyFile, env);
  assert.equal(loadServiceAccount(env).client_email, 'bot@p.iam.gserviceaccount.com');
  assert.ok(googleKeyPath(env).startsWith(home));
  fs.writeFileSync(keyFile, '{"type":"authorized_user"}');
  assert.throws(() => saveServiceAccount(keyFile, env), /service-account/);
});

test('runtime indexing step does nothing without a production domain', () => {
  const job = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-rt-'));
  fs.writeFileSync(path.join(job, 'brief.json'), JSON.stringify({deployment_authorized: true}));
  const result = spawnSync(process.execPath, ['lib/seo-agent.mjs', 'runtime-index', '--job', job], {encoding: 'utf8'});
  assert.equal(result.status, 0, result.stderr);
  assert.equal(JSON.parse(fs.readFileSync(path.join(job, 'artifacts/indexing-runtime.json'), 'utf8')).status, 'no_origin');
});
import {validate} from './workflow.mjs';

const origin = 'https://example.com';
const words = Array.from({length: 320}, (_, i) => 'word' + i).join(' ');
const page = (route, title, links = [], extra = '') => `<!doctype html><html lang="en"><head><title>${title}</title><meta name="description" content="About ${title}"><link rel="canonical" href="${origin}${route}">${extra}</head><body><nav>${links.map(l => `<a href="${l}">x</a>`).join('')}</nav><main><h1>${title}</h1><p>${words}</p></main></body></html>`;
function site(files) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-site-'));
  for (const [file, body] of Object.entries(files)) { fs.mkdirSync(path.dirname(path.join(dir, file)), {recursive: true}); fs.writeFileSync(path.join(dir, file), body); }
  return dir;
}
const good = () => ({
  'index.html': page('/', 'Home', ['/blog/', '/blog/first-post/']),
  'blog/index.html': page('/blog/', 'Blog', ['/', '/blog/first-post/']),
  'blog/first-post/index.html': page('/blog/first-post/', 'First post', ['/blog/'], '<script type="application/ld+json">{"@type":"BlogPosting"}</script>'),
  '404.html': '<html><head><meta name="robots" content="noindex"></head><body>Not found</body></html>',
  'robots.txt': `User-agent: *\nAllow: /\nSitemap: ${origin}/sitemap.xml\n`,
});

test('a well-linked build with a generated sitemap passes the production audit', () => {
  const dir = site(good());
  fs.writeFileSync(path.join(dir, 'sitemap.xml'), buildSitemap(scanSite(dir), origin));
  const result = auditSite({dir, origin});
  assert.equal(result.passed, true, JSON.stringify(result.errors));
  assert.equal(result.counts.indexable, 3);
  const xml = fs.readFileSync(path.join(dir, 'sitemap.xml'), 'utf8');
  assert.match(xml, /<lastmod>\d{4}-\d\d-\d\d<\/lastmod>/);
  assert.ok(!xml.includes('404'));
});

test('orphans, broken links, sitemap gaps, bad canonicals and invalid JSON-LD are blocking errors', () => {
  const files = good();
  files['blog/orphan/index.html'] = page('/blog/orphan/', 'Orphan', ['/missing/']);
  files['bad/index.html'] = page('/bad/', 'Bad', [], '<script type="application/ld+json">{oops</script>').replace(`${origin}/bad/`, 'https://other.example/bad/');
  files['index.html'] = page('/', 'Home', ['/blog/', '/blog/first-post/', '/bad/']);
  files['sitemap.xml'] = `<urlset><url><loc>${origin}/</loc></url><url><loc>${origin}/gone/</loc></url></urlset>`;
  const codes = auditSite({dir: site(files), origin}).errors.map(e => e.code);
  for (const code of ['orphan_page', 'broken_link', 'sitemap_unbuilt', 'sitemap_omits_page', 'canonical_off_origin', 'jsonld_invalid']) assert.ok(codes.includes(code), `${code} in ${codes}`);
});

test('robots rules use longest match; preview mode requires blocking', () => {
  const robots = parseRobots('User-agent: *\nDisallow: /private\nAllow: /private/ok\n\nUser-agent: Googlebot\nDisallow: /\n');
  assert.equal(robotsAllows(robots, '/private/x', 'bingbot'), false);
  assert.equal(robotsAllows(robots, '/private/ok/y', 'bingbot'), true);
  assert.equal(robotsAllows(robots, '/', 'Googlebot'), false);
  const dir = site(good());
  assert.equal(auditSite({dir, origin, mode: 'preview'}).passed, false);
  fs.writeFileSync(path.join(dir, 'robots.txt'), 'User-agent: *\nDisallow: /\n');
  assert.equal(auditSite({dir, origin, mode: 'preview'}).passed, true);
});

function mockFetch(routes) {
  const calls = [];
  const fn = async (url, init = {}) => {
    calls.push({url, init});
    const hit = routes[url] ?? {status: 404, body: 'nf'};
    const status = hit.status ?? 200;
    return {status, url, ok: status < 300, headers: new Headers(hit.headers || {}), text: async () => hit.body ?? '', json: async () => JSON.parse(hit.body || '{}')};
  };
  fn.calls = calls;
  return fn;
}

test('live check flags sign-in walls and noindex; IndexNow submits only after the key is live', async () => {
  const files = good();
  const fetchImpl = mockFetch({
    [`${origin}/robots.txt`]: {body: files['robots.txt']},
    [`${origin}/sitemap.xml`]: {body: `<urlset><url><loc>${origin}/</loc></url><url><loc>${origin}/blog/</loc></url><url><loc>${origin}/private/</loc></url></urlset>`},
    [`${origin}/`]: {body: files['index.html']},
    [`${origin}/blog/`]: {body: files['blog/index.html'], headers: {'x-robots-tag': 'noindex'}},
    [`${origin}/private/`]: {status: 401, body: '<title>Sign in required</title>'},
    [`${origin}/abcd1234.txt`]: {body: 'abcd1234'},
    'https://api.indexnow.org/indexnow': {status: 202},
  });
  const live = await liveCheck({origin, fetchImpl});
  assert.equal(live.passed, false);
  assert.deepEqual(live.results.filter(r => r.ok).map(r => r.url), [`${origin}/`]);
  assert.ok(live.results.find(r => r.url.endsWith('/private/')).problems.some(p => /sign-in/.test(p)));
  const sent = await submitIndexNow({origin, key: 'abcd1234', urls: [`${origin}/`], fetchImpl});
  assert.equal(sent.submitted, true);
  assert.deepEqual(JSON.parse(fetchImpl.calls.at(-1).init.body).urlList, [`${origin}/`]);
  assert.equal((await submitIndexNow({origin, key: 'zzzz9999', urls: [`${origin}/`], fetchImpl})).submitted, false);
  const dir = site({});
  const {key} = ensureIndexNowKey(dir);
  assert.equal(ensureIndexNowKey(dir).key, key);
});

test('the queue rejects technical SEO without a passing audit and fake indexing submissions', () => {
  const job = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-job-'));
  fs.mkdirSync(path.join(job, 'artifacts'));
  fs.writeFileSync(path.join(job, 'brief.json'), JSON.stringify({workflow_team: 'specialist'}));
  fs.writeFileSync(path.join(job, 'artifacts/evidence.md'), 'checked');
  const handoff = (task, extra = {}) => fs.writeFileSync(path.join(job, task.artifact), JSON.stringify({stage_id: task.id, agent: task.agent, summary: 's', handoff: 'h', decisions: [], assumptions: [], sources: [], outputs: task.required_outputs, checks: [{name: 'c', passed: true, evidence: 'artifacts/evidence.md'}], limitations: [], ...extra}));
  const write = (file, value) => fs.writeFileSync(path.join(job, 'artifacts', file), JSON.stringify(value));

  const seoTask = {id: '08', agent: 'technical-seo-agent', artifact: 'artifacts/08.json', required_outputs: ['artifacts/seo-audit.json']};
  const audit = extra => write('seo-audit.json', {tool: 'seo-agent', generated_at: 'now', mode: 'production', passed: true, errors: [], ...extra});
  handoff(seoTask);
  audit({passed: false, errors: [{}]});
  assert.throws(() => validate(job, seoTask), /blocking errors/);
  audit({mode: 'preview'});
  assert.throws(() => validate(job, seoTask), /indexing_blocker/);
  handoff(seoTask, {indexing_blocker: 'Signup destination not supplied'});
  validate(job, seoTask);

  const idxTask = {id: '19', agent: 'indexing-agent', artifact: 'artifacts/19.json', required_outputs: ['artifacts/indexing-report.json']};
  handoff(idxTask);
  write('live.json', {tool: 'seo-agent', results: []});
  write('sub.json', {tool: 'seo-agent', dry_run: true, submissions: [{submitted: false}]});
  write('indexing-report.json', {status: 'submitted', notes: 'n', live_check_evidence: 'artifacts/live.json', submission_evidence: 'artifacts/sub.json'});
  assert.throws(() => validate(job, idxTask), /non-dry-run/);
  write('indexing-report.json', {status: 'ready_pending_deployment', notes: 'Not deployed; deployment_authorized is false'});
  validate(job, idxTask);
});

test('sitemap dates are added from page dates without changing the sitemap otherwise', async () => {
  const {addSitemapLastmod} = await import('./lib/seo-indexing.mjs');
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-lastmod-'));
  fs.mkdirSync(path.join(dir, 'blog', 'post'), {recursive: true});
  fs.writeFileSync(path.join(dir, 'index.html'), '<html><body><h1>Home</h1></body></html>');
  fs.writeFileSync(path.join(dir, 'blog', 'post', 'index.html'), '<script type="application/ld+json">{"dateModified":"2026-01-05"}</script><h1>Post</h1>');
  fs.utimesSync(path.join(dir, 'index.html'), new Date('2026-02-01'), new Date('2026-02-01'));
  fs.utimesSync(path.join(dir, 'blog', 'post', 'index.html'), new Date('2025-12-01'), new Date('2025-12-01'));
  fs.writeFileSync(path.join(dir, 'sitemap.xml'), '<?xml version="1.0"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n  <url><loc>https://example.com/</loc></url>\n  <url><loc>https://example.com/blog/post/</loc><lastmod>2025-01-01</lastmod></url>\n  <url><loc>https://example.com/missing/</loc></url>\n</urlset>\n');
  const result = addSitemapLastmod(dir);
  const xml = fs.readFileSync(path.join(dir, 'sitemap.xml'), 'utf8');
  assert.equal(result.updated, 2);
  assert.match(xml, /<loc>https:\/\/example.com\/<\/loc><lastmod>2026-02-01<\/lastmod>/);
  assert.match(xml, /<loc>https:\/\/example.com\/blog\/post\/<\/loc><lastmod>2026-01-05<\/lastmod>/);
  assert.match(xml, /<loc>https:\/\/example.com\/missing\/<\/loc><\/url>/);
  assert.equal(addSitemapLastmod(dir).updated, 0, 'running again changes nothing');
});

test('Google progress reports an unread sitemap, old sitemaps and pages not yet on Google', async () => {
  const {googleProgress} = await import('./lib/seo-indexing.mjs');
  const fetchImpl = async (url, options = {}) => {
    const json = body => ({ok: true, status: 200, json: async () => body});
    if (url.includes('/sitemaps')) return json({sitemap: [
      {path: 'https://example.com/sitemap.xml', lastSubmitted: '2026-11-30T15:00:00Z', isPending: true, errors: '0'},
      {path: 'https://example.com/post-sitemap.xml', lastSubmitted: '2025-02-21T01:00:00Z', lastDownloaded: '2025-02-21T01:00:00Z', errors: '0'}]});
    if (url.endsWith('post-sitemap.xml')) return {ok: false, status: 404};
    if (url.includes('urlInspection')) {
      const inspected = JSON.parse(options.body).inspectionUrl;
      return json({inspectionResult: {indexStatusResult: inspected === 'https://example.com/' ? {verdict: 'PASS', coverageState: 'Submitted and indexed'} : {verdict: 'NEUTRAL', coverageState: 'URL is unknown to Google'}}});
    }
    throw new Error('unexpected ' + url);
  };
  const items = await googleProgress({origin: 'https://example.com', property: 'https://example.com/', token: 't', urls: ['https://example.com/', 'https://example.com/blog/new/'], fetchImpl});
  const byId = Object.fromEntries(items.map(i => [i.id, i]));
  assert.equal(byId.google_sitemap.state, 'wait');
  assert.match(byId.google_sitemap.detail, /has not read it yet/);
  assert.equal(byId.google_old_sitemaps.state, 'warn');
  assert.match(byId.google_old_sitemaps.detail, /post-sitemap\.xml/);
  assert.equal(byId.google_index.state, 'wait');
  assert.match(byId.google_index.detail, /1 of 2 pages are on Google\. Not yet: \/blog\/new\/ \(Google has not found it yet\)\./);
  assert.match(byId.google_index.fix, /Request indexing/);
});

test('blog feed, WebSub ping and homepage links to new posts', async () => {
  const {writeFeed, webSubPing, ensureHomepageLatestPosts} = await import('./lib/seo-indexing.mjs');
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-feed-'));
  const page = (rel, html, date) => { const f = path.join(dir, rel); fs.mkdirSync(path.dirname(f), {recursive: true}); fs.writeFileSync(f, html); fs.utimesSync(f, new Date(date), new Date(date)); };
  page('index.html', '<html><head><title>Site</title></head><body><nav><a href="/blog/">Blog</a></nav><main><h1>Home</h1></main></body></html>', '2026-01-01');
  page('blog/index.html', '<main><h1>Blog</h1></main>', '2026-01-01');
  page('blog/old/index.html', '<head><meta name="description" content="Old one"></head><main><h1>Old post</h1></main>', '2026-01-02');
  page('blog/new/index.html', '<main><h1>New &amp; better</h1></main>', '2026-03-01');
  page('blog/hidden/index.html', '<head><meta name="robots" content="noindex"></head><main><h1>Hidden</h1></main>', '2026-04-01');
  assert.deepEqual(writeFeed({dir, origin: 'https://example.com'}), {written: true, entries: 2});
  const feed = fs.readFileSync(path.join(dir, 'feed.xml'), 'utf8');
  assert.match(feed, /<link rel="hub" href="https:\/\/pubsubhubbub.appspot.com\/"\/>/);
  assert.ok(feed.indexOf('blog/new/') < feed.indexOf('blog/old/'), 'newest first');
  assert.ok(!feed.includes('hidden'), 'noindex posts are left out');
  fs.writeFileSync(path.join(dir, 'feed.xml'), '<rss>site feed</rss>');
  assert.equal(writeFeed({dir, origin: 'https://example.com'}).written, false, 'a feed the site ships itself is kept');
  assert.equal(ensureHomepageLatestPosts({dir, origin: 'https://example.com'}).changed, true);
  const home = fs.readFileSync(path.join(dir, 'index.html'), 'utf8');
  assert.match(home, /<li><a href="\/blog\/new\/">New &amp; better<\/a><\/li>\n<li><a href="\/blog\/old\/">Old post<\/a><\/li>\n<\/ul>\n<\/section>\n<!-- agentic:latest-posts:end -->\n<\/main>/);
  assert.equal(ensureHomepageLatestPosts({dir, origin: 'https://example.com'}).changed, false, 'running again changes nothing');
  let sent;
  const ping = await webSubPing({feedUrl: 'https://example.com/feed.xml', fetchImpl: async (url, options) => { sent = {url, body: String(options.body)}; return {status: 204, ok: true}; }});
  assert.equal(ping.submitted, true);
  assert.equal(sent.url, 'https://pubsubhubbub.appspot.com/');
  assert.match(sent.body, /hub\.mode=publish&hub\.url=https%3A%2F%2Fexample\.com%2Ffeed\.xml/);
});

test('structured data checks catch incomplete products, unsigned reviews and risky ratings', async () => {
  const {schemaProblems} = await import('./lib/seo-indexing.mjs');
  const codes = items => schemaProblems(items, true).map(p => p.code).sort();
  assert.deepEqual(codes([{'@type': 'Organization', name: 'Site'},
    {'@type': 'Product', name: 'Pad', offers: {'@type': 'Offer', price: '1499', priceCurrency: 'PHP'},
      review: {'@type': 'Review', author: {'@type': 'Person', name: 'Ana'}, reviewRating: {ratingValue: '4.5'}}},
    {'@type': 'BlogPosting', headline: 'Post', author: {'@type': 'Person', name: 'Ana'}}]), []);
  assert.deepEqual(codes([{'@type': 'Product', name: 'Bare'}, {'@type': 'BlogPosting', headline: 'H'},
    {'@type': 'SoftwareApplication', name: 'App', aggregateRating: {ratingValue: 5}, review: {reviewRating: {}}}]),
    ['aggregate_rating', 'article_without_author', 'no_site_schema', 'product_schema_incomplete', 'review_without_author', 'review_without_rating']);
  assert.equal(schemaProblems([{'@type': 'Product', name: 'Bare'}]).find(p => p.code === 'product_schema_incomplete').error, true);
  assert.ok(!schemaProblems([{'@type': 'Product', name: 'Bare', aggregateRating: {}}]).find(p => p.code === 'aggregate_rating').error, 'ratings are a warning, not an error');
});

test('prepare-live adds canonicals, a complete sitemap and robots.txt before a live publish', async () => {
  const {prepareLive} = await import('./lib/seo-indexing.mjs');
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-live-'));
  const put = (rel, html, date = '2026-01-10') => { const f = path.join(dir, rel); fs.mkdirSync(path.dirname(f), {recursive: true}); fs.writeFileSync(f, html); fs.utimesSync(f, new Date(date), new Date(date)); };
  put('index.html', '<html><head><title>Home</title></head><body><main><h1>Home</h1><a href="/blog/">Blog</a><a href="/blog/a/">A</a></main></body></html>');
  put('blog/index.html', '<html><head><title>Blog</title></head><body><main><h1>Blog</h1><a href="/blog/a/">A</a></main></body></html>');
  put('blog/a/index.html', '<html><head><title>A</title></head><body><main><h1>A</h1></main></body></html>', '2026-02-02');
  put('private/index.html', '<html><head><meta name="robots" content="noindex"></head><body>x</body></html>');
  put('google0123456789abcdef.html', 'google-site-verification: google0123456789abcdef.html');
  fs.writeFileSync(path.join(dir, 'robots.txt'), 'User-agent: *\nAllow: /\n');
  const report = prepareLive({dir, origin: 'https://example.com'});
  assert.equal(report.canonicals_added, 3);
  assert.equal(report.sitemap, 'created');
  assert.equal(report.robots, 'sitemap line added');
  const home = fs.readFileSync(path.join(dir, 'index.html'), 'utf8');
  assert.match(home, /<link rel="canonical" href="https:\/\/example.com\/">\n/);
  assert.equal(fs.statSync(path.join(dir, 'index.html')).mtime.toISOString().slice(0, 10), '2026-01-10', 'page dates are kept');
  const sitemap = fs.readFileSync(path.join(dir, 'sitemap.xml'), 'utf8');
  assert.match(sitemap, /<loc>https:\/\/example.com\/blog\/a\/<\/loc><lastmod>2026-02-02<\/lastmod>/);
  assert.ok(!sitemap.includes('private') && !sitemap.includes('google0123'), 'noindex pages and verification files stay out');
  assert.match(fs.readFileSync(path.join(dir, 'robots.txt'), 'utf8'), /Sitemap: https:\/\/example.com\/sitemap.xml/);
  const again = prepareLive({dir, origin: 'https://example.com'});
  assert.equal(again.canonicals_added, 0);
  assert.equal(again.sitemap, 'ok');
});

test('auto schema adds Organization/WebSite, BlogPosting with author and a byline, without duplicating existing schema', async () => {
  const {autoSchema, schemaProblems, parsePage} = await import('./lib/seo-indexing.mjs');
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-schema-'));
  const put = (rel, html) => { const f = path.join(dir, rel); fs.mkdirSync(path.dirname(f), {recursive: true}); fs.writeFileSync(f, html); };
  put('index.html', '<html><head><title>Guides | Example Site</title></head><body><header><img src="/logo.png" alt="Example"></header><main><h1>Home</h1></main></body></html>');
  put('about/index.html', '<html><head><title>About</title></head><body><main><h1>About us</h1></main></body></html>');
  put('blog/post/index.html', '<html><head><title>Post</title><meta name="description" content="A post"></head><body><main><h1>My post</h1><time datetime="2026-11-20">Nov 20</time><img src="/p.webp" alt="p"></main></body></html>');
  put('guide/index.html', '<html><head><title>Guide</title><script type="application/ld+json">{"@context":"https://schema.org","@type":"WebPage","name":"Guide"}</script></head><body><main><h1>Guide</h1></main></body></html>');
  const result = autoSchema({dir, origin: 'https://example.com', authors: [{name: 'Ana Cruz', job_title: 'Editor', url: '/about/'}]});
  assert.deepEqual(result, {pages_updated: 4, bylines_added: 1, author: 'Ana Cruz'});
  const read = rel => fs.readFileSync(path.join(dir, rel), 'utf8');
  const types = rel => parsePage(read(rel)).jsonld.flatMap(b => b.types);
  assert.deepEqual(types('index.html'), ['Organization', 'WebSite']);
  assert.deepEqual(types('guide/index.html'), ['WebPage', 'BreadcrumbList'], 'existing schema is not duplicated; breadcrumbs are added');
  const post = read('blog/post/index.html');
  assert.match(post, /"@type":"BlogPosting","headline":"My post","description":"A post"/);
  assert.match(post, /"datePublished":"2026-11-20"/);
  assert.match(post, /"author":\{"@type":"Person","name":"Ana Cruz","jobTitle":"Editor","url":"https:\/\/example.com\/about\/"\}/);
  assert.match(post, /By <a href="\/about\/" rel="author">Ana Cruz<\/a>, Editor · Updated/);
  assert.match(post, /"@type":"BreadcrumbList","itemListElement":\[\{"@type":"ListItem","position":1,"name":"Home","item":"https:\/\/example.com\/"\},\{"@type":"ListItem","position":2,"name":"Blog"/);
  assert.match(post, /<nav class="agentic-breadcrumbs" aria-label="Breadcrumb"[^>]*><a href="\/">Home<\/a> <span aria-hidden="true">›<\/span> <a href="\/blog\/">Blog<\/a> <span aria-hidden="true">›<\/span> <span aria-current="page">My post<\/span><\/nav>/);
  assert.deepEqual(schemaProblems(parsePage(post).jsonld.flatMap(b => b.items || [])), []);
  assert.equal(autoSchema({dir, origin: 'https://example.com', authors: [{name: 'Ana Cruz', job_title: 'Editor', url: '/about/'}]}).pages_updated, 0, 'running again changes nothing');
  const noAuthor = fs.mkdtempSync(path.join(os.tmpdir(), 'seo-schema-'));
  fs.mkdirSync(path.join(noAuthor, 'blog', 'x'), {recursive: true});
  fs.writeFileSync(path.join(noAuthor, 'blog', 'x', 'index.html'), '<html><head><title>X</title></head><body><main><h1>X</h1></main></body></html>');
  autoSchema({dir: noAuthor, origin: 'https://example.com', authors: [{name: 'Bo', url: '/missing/'}]});
  const x = fs.readFileSync(path.join(noAuthor, 'blog', 'x', 'index.html'), 'utf8');
  assert.ok(!x.includes('/missing/'), 'an author link to a missing page is left out');
});
