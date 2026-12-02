import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import {voiceCheck, checkSite, homepageWordRange, articlePages} from './lib/voice-check.mjs';
import {validate} from './workflow.mjs';

const root = path.dirname(fileURLToPath(import.meta.url));
const POOL = ['market', 'stall', 'price', 'noon', 'rice', 'vendor', 'street', 'corner', 'coffee', 'bread', 'morning', 'counter',
  'fish', 'basket', 'sunday', 'jeep', 'fare', 'route', 'neighbor', 'kitchen', 'garden', 'mango', 'stove', 'window', 'ticket',
  'school', 'bridge', 'river', 'shop', 'receipt', 'change', 'coin', 'aunt', 'cousin', 'table', 'bench', 'umbrella', 'rain', 'tricycle', 'barangay'];
const LENGTHS = [4, 18, 9, 27, 12, 6, 22, 15, 31, 8, 11, 24];
// Deterministic prose with varied sentence lengths and openings (no filler or stock phrases).
function prose(words) {
  const paragraphs = []; let sentence = [], paragraph = [], total = 0, i = 0;
  while (total < words) {
    const length = LENGTHS[i % LENGTHS.length];
    sentence = Array.from({length}, (_, k) => POOL[(i * 7 + k * 13 + (k ? i : 0)) % POOL.length]);
    sentence[0] = sentence[0][0].toUpperCase() + sentence[0].slice(1);
    paragraph.push(sentence.join(' ') + '.'); total += length; i++;
    if (paragraph.length === 2 + (i % 4)) { paragraphs.push(paragraph.join(' ')); paragraph = []; }
  }
  if (paragraph.length) paragraphs.push(paragraph.join(' '));
  return paragraphs;
}
function page(words, extra = '') {
  const paragraphs = prose(words), sections = [];
  for (let s = 0; s * 6 < paragraphs.length; s++)
    sections.push(`<h2>Section ${s + 1} heading</h2>` + paragraphs.slice(s * 6, s * 6 + 6).map(p => `<p>${p}</p>`).join(''));
  return `<!doctype html><html lang="en"><head><title>T</title></head><body><nav>Home Blog</nav><main><h1>Title</h1>${sections.join('')}${extra}</main><footer>Footer</footer></body></html>`;
}

test('word range follows the brief target and stays within 2000–5000', () => {
  assert.deepEqual(homepageWordRange({}), {min: 2000, max: 5000, target: null});
  assert.deepEqual(homepageWordRange({homepage_word_target: 4500}), {min: 4000, max: 5000, target: 4500});
  assert.deepEqual(homepageWordRange({homepage_word_target: 5000}), {min: 4500, max: 5000, target: 5000});
  assert.deepEqual(homepageWordRange({homepage_word_target: 2000}), {min: 2000, max: 2500, target: 2000});
  assert.throws(() => homepageWordRange({homepage_word_target: 6000}), /2000 to 5000/);
});

test('natural copy passes; stock AI phrases, recaps, dashes and monotone rhythm fail', () => {
  const clean = voiceCheck({html: page(1500)});
  assert.equal(clean.passed, true, JSON.stringify(clean.issues));
  const stock = voiceCheck({html: page(1500, "<p>In today's fast-paced world, let's delve into the tapestry of options.</p><h2>Conclusion</h2><p>Look no further.</p>")});
  const codes = stock.issues.map(i => i.code);
  assert.equal(stock.passed, false);
  assert.ok(codes.includes('stock_phrase') && codes.includes('recap_ending'));
  assert.ok(stock.issues.find(i => i.code === 'stock_phrase').examples.length > 0, 'findings quote the line to rewrite');
  const dashes = voiceCheck({text: Array.from({length: 40}, (_, i) => `Rice ${POOL[i % 40]} stall — fish and bread at noon.`).join(' ')});
  assert.ok(dashes.issues.some(i => i.code === 'em_dashes'));
  const monotone = voiceCheck({text: Array.from({length: 40}, (_, i) => `${POOL[i % 40]} market stall sells fresh fish every single morning here.`.replace(/^./, c => c.toUpperCase())).join(' ')});
  assert.ok(monotone.issues.some(i => i.code === 'monotone_sentences'));
  const filler = voiceCheck({text: prose(600).join(' ') + ' A seamless, robust and cutting-edge journey. Leverage the seamless landscape. Seamless robust leverage.'});
  assert.ok(filler.issues.some(i => i.code === 'filler_words'));
});

test('site check covers the homepage and blog posts and enforces the homepage length', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'voice-site-'));
  const write = (file, html) => { fs.mkdirSync(path.dirname(path.join(dir, file)), {recursive: true}); fs.writeFileSync(path.join(dir, file), html); };
  write('index.html', page(3000));
  write('blog/index.html', page(200));
  write('blog/first-post/index.html', page(900));
  write('blog/tag/rice/index.html', page(100));
  write('about/index.html', page(300, '<p>Delve.</p>'));
  const brief = {homepage_word_target: 4500, blog_enabled: true};
  const report = checkSite({dir, brief});
  assert.deepEqual(report.pages.map(p => p.route), ['/', '/blog/first-post/']);
  assert.equal(report.passed, false);
  assert.match(report.pages[0].issues[0].message, /3\d{3} words; this website needs 4000–5000/);
  write('index.html', page(4500));
  assert.equal(checkSite({dir, brief}).passed, true);
  assert.deepEqual(articlePages([{route: '/'}], {homepage_scope: 'preserve'}).length, 0);
  const cli = spawnSync(process.execPath, [path.join(root, 'lib/voice-check.mjs'), '--dir', dir, '--brief', writeBrief(dir, brief)], {encoding: 'utf8'});
  assert.equal(cli.status, 0, cli.stderr);
});
function writeBrief(dir, brief) { const file = path.join(dir, '..', path.basename(dir) + '-brief.json'); fs.writeFileSync(file, JSON.stringify(brief)); return file; }

test('QA cannot pass a human-voice brief without a real passing voice check', () => {
  const job = fs.mkdtempSync(path.join(os.tmpdir(), 'voice-job-'));
  const site = fs.mkdtempSync(path.join(os.tmpdir(), 'voice-built-'));
  const write = (file, value) => { fs.mkdirSync(path.dirname(path.join(job, file)), {recursive: true}); fs.writeFileSync(path.join(job, file), typeof value === 'string' ? value : JSON.stringify(value)); };
  fs.writeFileSync(path.join(site, 'index.html'), page(300));
  fs.mkdirSync(path.join(site, 'blog', 'post'), {recursive: true});
  fs.writeFileSync(path.join(site, 'blog', 'post', 'index.html'), page(900, "<p>In today's fast-paced world we delve deeper.</p>"));
  write('brief.json', {homepage_scope: 'preserve', blog_enabled: true, writing_voice: 'human'});
  const task = {id: '09', agent: 'qa-agent', artifact: 'artifacts/handoff.json'};
  const handoff = outputs => write(task.artifact, {stage_id: task.id, agent: task.agent, summary: 'QA', handoff: 'Review',
    decisions: [], assumptions: [], sources: [], limitations: [], outputs, checks: [{name: 'QA', passed: true, evidence: 'artifacts/qa.md'}]});
  write('artifacts/qa.md', '# QA evidence');
  handoff(['artifacts/qa.md']);
  assert.throws(() => validate(job, task), /human voice check/);
  // A hand-written "passed" report is re-checked against the real built files.
  write('artifacts/voice-check.json', {tool: 'voice-check', dir: site, passed: true, pages: []});
  handoff(['artifacts/qa.md', 'artifacts/voice-check.json']);
  assert.throws(() => validate(job, task), /Human voice check failed on \/blog\/post\//);
  fs.writeFileSync(path.join(site, 'blog', 'post', 'index.html'), page(900));
  assert.doesNotThrow(() => validate(job, task));
  write('brief.json', {homepage_scope: 'preserve', blog_enabled: true, writing_voice: 'off'});
  handoff(['artifacts/qa.md']);
  assert.doesNotThrow(() => validate(job, task));
});

test('keep-existing-pages tasks are only judged on the pages they add or change', async () => {
  const {checkSite, taskBaseline} = await import('./lib/voice-check.mjs');
  const robotic = '<html><body><main><h1>Old</h1>' + Array.from({length: 30}, (_, i) => `<p>${POOL[i % 40].replace(/^./, c => c.toUpperCase())} market stall sells fresh fish every single morning here.</p>`).join('') + '</main></body></html>';
  const live = fs.mkdtempSync(path.join(os.tmpdir(), 'voice-live-'));
  const built = fs.mkdtempSync(path.join(os.tmpdir(), 'voice-task-'));
  for (const dir of [live, built]) {
    fs.writeFileSync(path.join(dir, 'index.html'), page(300));
    fs.mkdirSync(path.join(dir, 'blog', 'old'), {recursive: true});
    fs.writeFileSync(path.join(dir, 'blog', 'old', 'index.html'), robotic);
  }
  fs.mkdirSync(path.join(built, 'blog', 'new'), {recursive: true});
  fs.writeFileSync(path.join(built, 'blog', 'new', 'index.html'), page(900));
  const brief = {homepage_scope: 'preserve', blog_enabled: true};
  const baseline = {files: null, folder: live};
  const report = checkSite({dir: built, brief, baseline});
  assert.equal(report.passed, true, 'an untouched older page does not block the task');
  const old = report.pages.find(p => p.route === '/blog/old/');
  assert.equal(old.legacy, true); assert.equal(old.legacy_passed, false);
  assert.equal(checkSite({dir: built, brief}).passed, false, 'without a baseline the old page would fail');
  fs.writeFileSync(path.join(built, 'blog', 'old', 'index.html'), robotic.replace('<h1>Old</h1>', '<h1>Old</h1><p>Edited by the task to add one more robotic line here today.</p>'));
  assert.equal(checkSite({dir: built, brief, baseline}).passed, false, 'a page the task changed is judged');
  assert.equal(taskBaseline('nowhere', {homepage_scope: 'build'}), null, 'full builds are always judged in full');
});
