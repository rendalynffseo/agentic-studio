#!/usr/bin/env node
// SEO indexing agent: audit built output, generate sitemaps, verify the live site, submit to search engines,
// and record real index coverage. Works for every Agentic Studio user: each user connects their own
// Google account once (`setup`), stored in their own profile. See templates/INDEXING.md.
import fs from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {spawn} from 'node:child_process';
import {prepareLive, addSitemapLastmod, writeFeed, webSubPing, ensureHomepageLatestPosts, auditSite, scanSite, buildSitemap, normalizeOrigin, liveCheck, ensureIndexNowKey, findIndexNowKey, submitIndexNow,
  loadServiceAccount, saveServiceAccount, googleKeyPath, googleAccessToken, gscSubmitSitemap, gscInspect, sitemapUrls,
  listGscSites, resolveProperty, siteIndexNowKey, keyIsLive, searchStatus,
  googleClient, googleSignIn, googleAuth, googleTokenPath, loadGoogleAccount, googleVerificationFile, googleVerifyAndAdd} from './seo-indexing.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const [command, ...rest] = process.argv.slice(2);
const opts = {};
for (let i = 0; i < rest.length; i++) {
  if (!rest[i].startsWith('--')) continue;
  const key = rest[i].slice(2), next = rest[i + 1];
  opts[key] = next === undefined || next.startsWith('--') ? true : (i++, next);
}
const read = file => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^﻿/, ''));
const brief = opts.job ? read(path.join(opts.job, 'brief.json')) : {};
function fail(message) { console.error(message); process.exit(2); }
function briefOrigin() {
  const value = [brief.domain, brief.existing_site].find(v => typeof v === 'string' && v.trim());
  if (!value) return null;
  try { return normalizeOrigin(/^https?:\/\//i.test(value) ? value : 'https://' + value.trim()); } catch { return null; }
}
const originOf = () => opts.origin ? normalizeOrigin(opts.origin) : briefOrigin() || fail('Pass --origin https://example.com or set the production domain in the brief.');
function save(result, fallback) {
  const target = opts.save || (opts.job ? path.join(opts.job, fallback) : null);
  if (target) { fs.mkdirSync(path.dirname(target), {recursive: true}); fs.writeFileSync(target, JSON.stringify(result, null, 2) + '\n'); console.error(`Saved ${target}`); }
  return target;
}
function markdown(result, file) {
  if (!file) return;
  fs.writeFileSync(file.replace(/\.json$/, '.md'), [`# ${result.title}`, '', `Generated ${result.generated_at} for ${result.origin}.`, '', ...result.lines].join('\n') + '\n');
}

const NOT_CONNECTED = 'Google is not connected on this computer. In Agentic Studio open Setup > Search engine indexing > Sign in with Google.';
/** Google access for this user: token plus the Search Console property covering the origin (explicit, brief, auto-detected or auto-added). */
async function google(origin, scope, {autoAdd = false} = {}) {
  const auth = await googleAuth({root, scope});
  if (!auth) return {error: NOT_CONNECTED};
  let property = opts.property || brief.search_console_property || '';
  if (!property) {
    const match = resolveProperty(origin, await listGscSites({token: auth.token}));
    if (match) property = match.property;
    else if (autoAdd) {
      const added = await googleVerifyAndAdd({origin, token: auth.token});
      if (!added.verified || !added.added) return {error: `${origin} is not in the Search Console of ${auth.email} yet, and automatic verification did not succeed (${added.error}). Publish once with Publish website > Live so the Google verification file is included, then select Submit now.`, email: auth.email};
      property = added.property;
    } else return {error: `${origin} is not in the Search Console of ${auth.email} yet. Agentic adds it automatically after your next production publish.`, email: auth.email};
  }
  return {token: auth.token, property, email: auth.email, kind: auth.kind};
}

function openBrowser(url) {
  if (process.platform === 'win32') spawn('rundll32.exe', ['url.dll,FileProtocolHandler', url], {detached: true, stdio: 'ignore', windowsHide: true}).unref();
  else spawn(process.platform === 'darwin' ? 'open' : 'xdg-open', [url], {detached: true, stdio: 'ignore'}).unref();
}

/** Folders where a build's site-root files usually live, used to find or place the IndexNow key. */
function outputDirs() {
  if (typeof opts.dir === 'string') return [path.resolve(opts.dir)];
  if (typeof opts.project === 'string') return [siteRootDir(path.resolve(opts.project))].filter(Boolean);
  if (!brief.project_path) return [];
  const project = path.resolve(root, brief.project_path);
  return ['dist', 'out', 'build', 'public', '.'].map(d => path.join(project, d)).filter(d => fs.existsSync(path.join(d, 'index.html')));
}

/** The folder whose files are served at the site root after deployment: public/ for framework builds, else a static root. */
function siteRootDir(project) {
  if (fs.existsSync(path.join(project, 'public')) && fs.existsSync(path.join(project, 'package.json'))) return path.join(project, 'public');
  return [project, ...['dist', 'out', 'build', 'public'].map(d => path.join(project, d))].find(d => fs.existsSync(path.join(d, 'index.html'))) || null;
}

async function submitFlow(origin, confirm) {
  const live = await liveCheck({origin, sitemap: opts.sitemap});
  const urls = live.results.filter(r => r.ok).map(r => r.url);
  const engines = String(opts.engines || 'indexnow,google').split(',').map(s => s.trim());
  const report = {tool: 'seo-agent', version: 1, generated_at: new Date().toISOString(), origin, dry_run: !confirm, live_check: {passed: live.passed, counts: live.counts, blocked: live.results.filter(r => !r.ok)}, urls, submissions: []};
  if (!urls.length) report.submissions.push({engine: 'all', submitted: false, error: 'No live URL passed the crawlability check; fix blockers before submitting.'});
  else if (!confirm) report.submissions.push({engine: 'all', submitted: false, note: `Dry run. Re-run with --confirm to submit ${urls.length} URLs to: ${engines.join(', ')}.`});
  else {
    if (engines.includes('indexnow')) {
      const candidates = [...new Set([typeof opts.key === 'string' ? opts.key : null, siteIndexNowKey(origin), ...outputDirs().map(findIndexNowKey)].filter(Boolean))];
      let key = null;
      for (const candidate of candidates) if (await keyIsLive(origin, candidate)) { key = candidate; break; }
      report.submissions.push(key ? await submitIndexNow({origin, key, urls}) : {engine: 'indexnow', submitted: false, error: 'The IndexNow key file is not on the live site yet. Publish with Publish website > Live (added automatically), or use "Save IndexNow file" in the Search engines window and republish.'});
    }
    if (engines.includes('google')) {
      const g = await google(origin, 'https://www.googleapis.com/auth/webmasters', {autoAdd: true}).catch(e => ({error: e.message}));
      report.submissions.push(g.error ? {engine: 'google-search-console', submitted: false, error: g.error} : await gscSubmitSitemap({property: g.property, sitemapUrl: live.sitemap.url, token: g.token}));
      // Blog feed: Google reads it as a second sitemap, and the WebSub ping tells Google's feed hub that new posts are out.
      const feedUrl = origin + '/feed.xml';
      const feed = await fetch(feedUrl).then(async r => r.ok && /<(feed|rss)\b/i.test(await r.text())).catch(() => false);
      if (!g.error) report.submissions.push(await removeStaleSitemaps({property: g.property, token: g.token, keep: [live.sitemap.url, feedUrl]}).catch(e => ({engine: 'google-cleanup', submitted: false, error: e.message})));
      if (feed) {
        if (!g.error) report.submissions.push({...await gscSubmitSitemap({property: g.property, sitemapUrl: feedUrl, token: g.token}), engine: 'google-feed'});
        report.submissions.push(await webSubPing({feedUrl}).catch(e => ({engine: 'websub', feed: feedUrl, submitted: false, error: e.message})));
      }
    }
  }
  report.passed = report.submissions.some(s => s.submitted);
  return {live, report};
}
// Old sitemaps (e.g. from a previous WordPress site) that now 404 confuse Google and show errors in Search Console.
async function removeStaleSitemaps({property, token, keep}) {
  const headers = {authorization: `Bearer ${token}`};
  const res = await fetch(`https://www.googleapis.com/webmasters/v3/sites/${encodeURIComponent(property)}/sitemaps`, {headers});
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data.error?.message || `HTTP ${res.status}`);
  const removed = [];
  for (const map of data.sitemap || []) {
    if (keep.includes(map.path)) continue;
    const status = await fetch(map.path, {redirect: 'manual'}).then(r => r.status).catch(() => 0);
    if (status !== 404 && status !== 410) continue;
    const del = await fetch(`https://www.googleapis.com/webmasters/v3/sites/${encodeURIComponent(property)}/sitemaps/${encodeURIComponent(map.path)}`, {method: 'DELETE', headers});
    if (del.ok) removed.push(map.path);
  }
  return {engine: 'google-cleanup', submitted: false, removed, note: removed.length ? `Removed ${removed.length} old sitemap(s) that no longer exist on the site` : 'No old sitemaps to remove'};
}

function submissionLines(report) {
  return [report.dry_run ? '**Dry run — nothing was sent.**' : '', `Live check: ${report.live_check.counts.indexable}/${report.live_check.counts.checked} URLs indexable.`, '',
    ...report.submissions.map(s => `- **${s.engine}**: ${s.submitted ? 'submitted' : 'not submitted'}${s.error ? ` — ${s.error}` : ''}${s.note ? ` — ${s.note}` : ''}${s.responses ? ` — ${s.responses.map(r => `HTTP ${r.status} ${r.meaning}`).join(', ')}` : ''}${s.property ? ` — property ${s.property}, HTTP ${s.status}` : ''}`), '',
    'Submission requests crawling. It does not guarantee indexing or rankings. Check coverage with `seo-agent inspect` after 3–14 days.'];
}
function saveLive(live) {
  const file = save(live, 'artifacts/indexing-live-check.json');
  markdown({...live, title: 'Live crawlability check', lines: [
    `Result: **${live.passed ? 'PASS' : 'FAIL'}** — ${live.counts.indexable}/${live.counts.checked} URLs crawlable and indexable. robots.txt HTTP ${live.robots.status}. Sitemap ${live.sitemap.url}${live.sitemap.error ? ` (error: ${live.sitemap.error})` : ''}.`, '',
    '| URL | HTTP | Problems |', '|---|---|---|', ...live.results.map(r => `| ${r.url} | ${r.status ?? '-'} | ${r.problems.join('; ') || 'none'} |`)]}, file);
}

const commands = {
  async setup() {
    const keyFile = opts['key-file'] || fail('Pass --key-file <path to the service-account JSON key downloaded from Google Cloud>');
    const account = saveServiceAccount(keyFile);
    const token = await googleAccessToken(account, 'https://www.googleapis.com/auth/webmasters.readonly');
    const sites = await listGscSites({token});
    console.log(JSON.stringify({connected: true, stored_at: googleKeyPath(), service_account_email: account.client_email, properties: sites,
      next_step: sites.length ? 'Connected. Sites listed here can be submitted and inspected.' : `Connected, but no sites are shared yet. In Search Console add ${account.client_email} as an Owner of each site (Settings > Users and permissions).`}, null, 2));
    if (opts['delete-source']) fs.unlinkSync(keyFile);
  },

  async 'google-login'() {
    const client = googleClient(root);
    if (!client) fail('Sign in with Google is not enabled in this copy of Agentic Studio yet (the publisher has not added a Google client ID). Use Advanced > service-account key instead.');
    console.error('Opening Google sign-in in your browser…');
    const {email} = await googleSignIn({client, openBrowser});
    console.log(JSON.stringify({connected: true, kind: 'google_account', email}, null, 2));
  },

  async 'google-logout'() {
    const account = loadGoogleAccount();
    if (account) await fetch('https://oauth2.googleapis.com/revoke?token=' + encodeURIComponent(account.refresh_token), {method: 'POST'}).catch(() => {});
    if (fs.existsSync(googleTokenPath())) fs.unlinkSync(googleTokenPath());
    console.log(JSON.stringify({connected: false}, null, 2));
  },

  /** Before a production publish: put Google's verification file in the site if the site is not in Search Console yet. */
  async 'google-prepare'() {
    const origin = originOf(), dir = outputDirs()[0];
    const auth = await googleAuth({root, scope: 'https://www.googleapis.com/auth/webmasters'}).catch(() => null);
    if (!auth || !dir) return console.log(JSON.stringify({needed: false, reason: !auth ? 'google_not_connected' : 'no_site_folder'}));
    if (resolveProperty(origin, await listGscSites({token: auth.token}))) return console.log(JSON.stringify({needed: false, reason: 'already_in_search_console'}));
    const file = await googleVerificationFile({origin, token: auth.token});
    fs.writeFileSync(path.join(dir, file.name), file.content);
    console.log(JSON.stringify({needed: true, file: path.join(dir, file.name)}));
  },

  // One-click Search Console: verify the site with Google's proof file and add it, or say what is missing.
  // Result step: sign_in | done | publish | error.
  async 'google-connect'() {
    const origin = originOf(), dir = outputDirs()[0];
    let auth;
    try { auth = await googleAuth({root, scope: 'https://www.googleapis.com/auth/webmasters'}); } catch (error) { return console.log(JSON.stringify({step: 'sign_in', message: error.message})); }
    if (!auth) return console.log(JSON.stringify({step: 'sign_in', message: 'Sign in with Google first.'}));
    try {
      const existing = resolveProperty(origin, await listGscSites({token: auth.token}));
      if (existing) return console.log(JSON.stringify({step: 'done', property: existing.property, email: auth.email, already: true}));
      const file = await googleVerificationFile({origin, token: auth.token});
      if (dir) fs.writeFileSync(path.join(dir, file.name), file.content);
      const live = await fetch(`${origin}/${file.name}`).then(async r => r.ok && (await r.text()).includes(file.content.split(': ')[1])).catch(() => false);
      if (!live) return console.log(JSON.stringify({step: 'publish', file: file.name, email: auth.email, saved_in_site: Boolean(dir)}));
      const added = await googleVerifyAndAdd({origin, token: auth.token});
      if (added.verified && added.added) {
        const sitemap = await gscSubmitSitemap({property: added.property, sitemapUrl: `${origin}/sitemap.xml`, token: auth.token}).catch(() => null);
        return console.log(JSON.stringify({step: 'done', property: added.property, email: auth.email, sitemap_submitted: Boolean(sitemap?.submitted)}));
      }
      return console.log(JSON.stringify({step: 'error', message: added.error || 'Google could not verify the site yet. Try again in a few minutes.'}));
    } catch (error) { return console.log(JSON.stringify({step: 'error', message: error.message})); }
  },

  async status() {
    const out = {google: {connected: false, sign_in_available: Boolean(googleClient(root))}, origin: null};
    try {
      const auth = await googleAuth({root, scope: 'https://www.googleapis.com/auth/webmasters.readonly'});
      if (auth) {
        Object.assign(out.google, {connected: true, kind: auth.kind, email: auth.email});
        out.google.properties = await listGscSites({token: auth.token});
        const origin = opts.origin ? normalizeOrigin(opts.origin) : briefOrigin();
        if (origin) { out.origin = origin; out.google.property_for_origin = brief.search_console_property || resolveProperty(origin, out.google.properties)?.property || null; }
      }
    } catch (error) { out.google.error = error.message; }
    console.log(JSON.stringify(out, null, 2));
  },

  async audit() {
    const dir = opts.dir || outputDirs()[0] || fail('Pass --dir <built output directory>');
    const result = auditSite({dir, origin: originOf(), mode: opts.mode || 'production'});
    const file = save(result, 'artifacts/seo-audit.json');
    markdown({...result, title: `SEO indexability audit (${result.mode})`, lines: [
      `Result: **${result.passed ? 'PASS' : 'FAIL'}** — ${result.counts.pages} pages, ${result.counts.indexable} indexable, ${result.counts.errors} errors, ${result.counts.warnings} warnings.`, '',
      '## Errors', ...(result.errors.length ? result.errors.map(e => `- \`${e.code}\` ${e.page || ''} ${e.message}`) : ['- none']), '',
      '## Warnings', ...(result.warnings.length ? result.warnings.map(e => `- \`${e.code}\` ${e.page || ''} ${e.message}`) : ['- none']), '',
      'A passing local audit means the build is ready to be crawled. It is not evidence that any page is indexed or ranks.']}, file);
    console.log(JSON.stringify({passed: result.passed, counts: result.counts, errors: result.errors.slice(0, 30)}, null, 2));
    process.exitCode = result.passed ? 0 : 1;
  },

  async sitemap() {
    const dir = opts.dir || fail('Pass --dir <built output directory>');
    const origin = originOf(), xml = buildSitemap(scanSite(dir), origin);
    if (!opts.write) return console.log(xml);
    fs.writeFileSync(path.join(dir, 'sitemap.xml'), xml);
    const robotsFile = path.join(dir, 'robots.txt');
    if (!fs.existsSync(robotsFile)) fs.writeFileSync(robotsFile, `User-agent: *\nAllow: /\n\nSitemap: ${origin}/sitemap.xml\n`);
    else if (!/^\s*sitemap\s*:/im.test(fs.readFileSync(robotsFile, 'utf8'))) fs.appendFileSync(robotsFile, `\nSitemap: ${origin}/sitemap.xml\n`);
    console.log(`Wrote ${path.join(dir, 'sitemap.xml')} (${(xml.match(/<url>/g) || []).length} URLs). Rebuilding the site may overwrite it; prefer adding lastmod to the site's own build.`);
  },

  async feed() {
    const dir = outputDirs()[0] || fail('Pass --dir <site root folder> or --project <deploy folder>');
    const origin = opts.origin ? normalizeOrigin(opts.origin) : briefOrigin() || fail('Pass --origin https://your-domain');
    const blogPath = typeof opts['blog-path'] === 'string' ? opts['blog-path'] : brief.blog_path || '/blog/';
    console.log(JSON.stringify({dir, ...writeFeed({dir, origin, blogPath})}, null, 2));
  },

  // Before every live publish: canonicals, complete sitemap, robots.txt, homepage links to new posts, feed.
  async 'prepare-live'() {
    const dir = outputDirs()[0] || fail('Pass --dir <site root folder> or --project <deploy folder>');
    const origin = opts.origin ? normalizeOrigin(opts.origin) : briefOrigin() || fail('Pass --origin https://your-domain');
    const blogPath = typeof opts['blog-path'] === 'string' ? opts['blog-path'] : brief.blog_path || '/blog/';
    console.log(JSON.stringify({dir, ...prepareLive({dir, origin, blogPath, authors: Array.isArray(brief.authors) ? brief.authors : []})}, null, 2));
  },

  async 'latest-posts'() {
    const dir = outputDirs()[0] || fail('Pass --dir <site root folder> or --project <deploy folder>');
    const origin = opts.origin ? normalizeOrigin(opts.origin) : briefOrigin() || fail('Pass --origin https://your-domain');
    const blogPath = typeof opts['blog-path'] === 'string' ? opts['blog-path'] : brief.blog_path || '/blog/';
    console.log(JSON.stringify({dir, ...ensureHomepageLatestPosts({dir, origin, blogPath, ...(typeof opts.heading === 'string' ? {heading: opts.heading} : {})})}, null, 2));
  },

  async 'sitemap-dates'() {
    const dir = outputDirs()[0] || fail('Pass --dir <site root folder> or --project <deploy folder>');
    console.log(JSON.stringify({dir, ...addSitemapLastmod(dir)}, null, 2));
  },

  async 'indexnow-key'() {
    const dir = outputDirs()[0] || fail('Pass --dir <site root folder> or --project <deploy folder>');
    const origin = opts.origin ? normalizeOrigin(opts.origin) : briefOrigin();
    const {key, created} = ensureIndexNowKey(dir, typeof opts.key === 'string' ? opts.key : origin ? siteIndexNowKey(origin) : undefined);
    console.log(JSON.stringify({key, file: path.join(dir, `${key}.txt`), created, note: 'Deploy this file at the site root before submitting.'}, null, 2));
  },

  async 'live-check'() {
    const live = await liveCheck({origin: originOf(), sitemap: opts.sitemap, urls: opts.url ? [opts.url] : undefined});
    saveLive(live);
    console.log(JSON.stringify({passed: live.passed, counts: live.counts, blocked: live.results.filter(r => !r.ok)}, null, 2));
    process.exitCode = live.passed ? 0 : 1;
  },

  async submit() {
    const origin = originOf();
    if (opts.job) {
      if (brief.deployment_authorized !== true) fail('The brief does not authorize deployment, so the site must not be submitted to search engines.');
      if (brief.indexing_submission === 'off') fail('The brief sets indexing_submission to "off".');
    }
    const {report} = await submitFlow(origin, Boolean(opts.confirm));
    const file = save(report, 'artifacts/indexing-submission.json');
    markdown({...report, title: 'Search engine submission', lines: submissionLines(report)}, file);
    console.log(JSON.stringify({dry_run: report.dry_run, urls: report.urls.length, submissions: report.submissions}, null, 2));
    process.exitCode = opts.confirm && !report.passed ? 1 : 0;
  },

  /**
   * Run by the desktop worker (outside the model sandbox, which has no network) before the indexing agent starts.
   * Network steps happen here deterministically, gated by the brief; the agent then reviews the saved evidence.
   */
  async 'runtime-index'() {
    if (!opts.job) fail('Pass --job <job directory>');
    const out = {tool: 'seo-agent', version: 1, generated_at: new Date().toISOString(), origin: opts.origin ? normalizeOrigin(opts.origin) : briefOrigin(), actions: []};
    const finish = () => { save(out, 'artifacts/indexing-runtime.json'); console.log(JSON.stringify(out, null, 2)); };
    if (!out.origin) { out.status = 'no_origin'; out.actions.push('No production domain in the brief; nothing was checked or submitted.'); return finish(); }
    const dirs = outputDirs();
    if (dirs.length) {
      const {key, created} = ensureIndexNowKey(dirs[0], siteIndexNowKey(out.origin));
      if (created) out.actions.push(`Added IndexNow key file ${key}.txt to ${dirs[0]}; it is used once that folder is published.`);
    }
    // --after-production-deploy: called by the desktop right after the user consented to and completed a production deploy.
    const deployedNow = Boolean(opts['after-production-deploy'] || opts['user-approved']);
    const authorized = brief.indexing_submission !== 'off' && (deployedNow || (brief.deployment_authorized === true && brief.deployment_target !== 'preview'));
    out.submission_authorized = authorized;
    const recent = (() => { try { const prior = read(path.join(opts.job, 'artifacts/indexing-submission.json')); return prior.dry_run === false && prior.passed && Date.now() - Date.parse(prior.generated_at) < 864e5; } catch { return false; } })();
    if (recent && !opts.force && !deployedNow) { out.status = 'already_submitted'; out.actions.push('A successful submission was saved in the last 24 hours; not resubmitting.'); return finish(); }
    const {live, report} = await submitFlow(out.origin, authorized);
    saveLive(live);
    const file = save(report, 'artifacts/indexing-submission.json');
    markdown({...report, title: 'Search engine submission', lines: submissionLines(report)}, file);
    out.status = !live.results.some(r => r.ok) ? 'blocked' : authorized ? (report.passed ? 'submitted' : 'submission_failed') : 'not_authorized';
    out.trigger = deployedNow ? 'production_deploy' : 'workflow';
    out.actions.push(authorized ? (deployedNow ? 'Submitted crawlable URLs after the user-approved production deploy.' : 'Submitted crawlable URLs per the brief authorization.') : 'Submission not authorized (indexing_submission is off, or no approved production deploy); ran the live check only.');
    finish();
  },

  /** Plain-language checklist for the desktop "Search engines" window. Read-only: nothing is submitted. */
  async 'site-status'() {
    const origin = originOf();
    const g = {connected: false};
    try {
      const auth = await googleAuth({root, scope: 'https://www.googleapis.com/auth/webmasters.readonly'});
      if (auth) {
        Object.assign(g, {connected: true, email: auth.email, kind: auth.kind, token: auth.token});
        g.property = opts.property || brief.search_console_property || resolveProperty(origin, await listGscSites({token: auth.token}))?.property || null;
      }
    } catch (error) { g.error = error.message; }
    let lastSubmission = null;
    try { const prior = read(path.join(opts.job, 'artifacts/indexing-submission.json')); if (prior.dry_run === false) lastSubmission = prior; } catch {}
    const status = await searchStatus({origin, key: siteIndexNowKey(origin), google: g, lastSubmission});
    delete g.token;
    status.indexnow_key = siteIndexNowKey(origin);
    saveLive(status.live_check);
    save({...status, live_check: undefined}, 'artifacts/search-status.json');
    console.log(JSON.stringify({...status, live_check: {counts: status.live_check.counts}}, null, 2));
  },

  async inspect() {
    const origin = originOf();
    const g = await google(origin, 'https://www.googleapis.com/auth/webmasters.readonly');
    if (g.error) fail(g.error);
    const urls = opts.url ? [opts.url] : (await sitemapUrls(opts.sitemap || origin + '/sitemap.xml')).slice(0, Number(opts.limit) || 50);
    const results = [];
    for (const url of urls) results.push(await gscInspect({property: g.property, url, token: g.token}));
    const indexed = results.filter(r => r.verdict === 'PASS').length;
    const report = {tool: 'seo-agent', version: 1, generated_at: new Date().toISOString(), origin, property: g.property, source: 'Google Search Console URL Inspection API', counts: {inspected: results.length, indexed, not_indexed: results.length - indexed}, results};
    const file = save(report, 'artifacts/index-coverage.json');
    markdown({...report, title: 'Google index coverage', lines: [`${indexed}/${results.length} inspected URLs are indexed on Google (verdict PASS).`, '', '| URL | Verdict | Coverage | Last crawl |', '|---|---|---|---|',
      ...results.map(r => `| ${r.url} | ${r.verdict || r.error} | ${r.coverage_state || ''} | ${r.last_crawl_time || 'never'} |`)]}, file);
    console.log(JSON.stringify(report.counts, null, 2));
  },
};

if (!commands[command]) {
  console.log(`Usage: node lib/seo-agent.mjs <command> [options]
  google-login                                                            Sign in with Google (opens the browser; once per user)
  google-logout
  google-prepare --project <deploy folder> --origin <https://site>         Add Google's verification file before publishing
  setup        --key-file <service-account.json>                          Advanced: connect with a service-account key instead
  status       [--origin <https://site> | --job <job>]                    Show connection and which property covers a site
  site-status  --job <job> | --origin <https://site>                       Plain-language search visibility checklist (incl. what Google has read and indexed)
  sitemap-dates --dir <site root> | --project <folder>                   Add or refresh <lastmod> dates in an existing sitemap.xml
  feed         --dir|--project --origin <https://site> [--blog-path /blog/]  Write feed.xml (Atom + WebSub hub) for blog posts
  latest-posts --dir|--project --origin <https://site> [--blog-path] [--heading]  Make the homepage link to the newest posts
  prepare-live --dir|--project --origin <https://site> [--blog-path]   Canonicals, sitemap, robots.txt, newest-post links and feed before a live publish
  runtime-index --job <job> [--project <deploy folder>] [--after-production-deploy|--user-approved]
  audit        --dir <out> --origin <https://site> [--mode production|preview] [--job <job>]
  sitemap      --dir <out> --origin <https://site> [--write]
  indexnow-key --dir <out> [--key <key>]
  live-check   --origin <https://site> [--sitemap <url>] [--job <job>]
  submit       --origin <https://site> --job <job> [--dir <out>|--key k] [--engines indexnow,google] [--confirm]
  inspect      --origin <https://site> --job <job> [--property sc-domain:site.com] [--limit 50]
--origin defaults to the brief's domain; the Search Console property is detected automatically.`);
  process.exit(command ? 2 : 0);
}
await commands[command]();
